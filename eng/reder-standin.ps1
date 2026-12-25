<#
.SYNOPSIS
    Plays Reder's part from source to bytecode: analyzes a project over `rede-lang server --stdio`, keeps the IR in
    memory, compiles it by piping it to `redec compile -`, and prints the bytecode listing.

.DESCRIPTION
    Steps, each reported as it happens:
      1. Read the project (rede.project.json) and its capability packages' sources, as Reder reads its own project.
      2. Start rede-lang's server; send initialize (protocol handshake).
      3. Send rede/analyze with every document inline; show the diagnostics.
      4. Shut the server down (shutdown, exit).
      5. If the IR is complete, send it to redec on stdin and write the .redebc; otherwise refuse to build.
      6. Show `redec dump` of the result.

    Works in Windows PowerShell 5.1 and PowerShell 7.

.EXAMPLE
    ./eng/reder-standin.ps1 -Project C:\path\to\my-project
    ./eng/reder-standin.ps1 -Project . -ShowIr -KeepIr
#>
[CmdletBinding()]
param(
    # A directory containing rede.project.json, or the manifest file itself.
    [string] $Project = '.',

    # rede-lang executable; defaults to the newest version installed by Rede.Language's eng/install-local.ps1.
    [string] $RedeLang = '',

    # redec executable; defaults to this repository's Debug build.
    [string] $Redec = '',

    # Where to write the bytecode; defaults to <project>/out/program.redebc.
    [string] $Output = '',

    # Print the IR received from the server.
    [switch] $ShowIr,

    # Also save the IR received from the server next to the bytecode (program.ir.json).
    [switch] $KeepIr
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$onWindows = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT
$exeSuffix = if ($onWindows) { '.exe' } else { '' }
$utf8 = New-Object System.Text.UTF8Encoding($false)

# ---- Locate tools and the project ----

if (-not $RedeLang) {
    $root = if ($onWindows) { Join-Path $env:LOCALAPPDATA 'Rede\toolchains\rede-lang' } else { Join-Path $HOME '.local/share/rede/toolchains/rede-lang' }
    $newest = Get-ChildItem $root -Directory -ErrorAction SilentlyContinue | Sort-Object { [version]($_.Name -replace '-.*$', '') } | Select-Object -Last 1
    if (-not $newest) { throw "No rede-lang installed under $root. Run Rede.Language's eng/install-local.ps1 -NoAot first, or pass -RedeLang." }
    $RedeLang = Join-Path $newest.FullName "rede-lang$exeSuffix"
}
if (-not $Redec) {
    $Redec = Join-Path $PSScriptRoot "../src/Rede.Compiler.Cli/bin/Debug/net11.0/redec$exeSuffix"
}
if (-not (Test-Path $Redec)) { throw "redec not found at $Redec. Run 'dotnet build Rede.Compiler.slnx' in Rede.Compiler, or pass -Redec." }
$Redec = (Resolve-Path $Redec).Path

$manifestPath = (Resolve-Path $Project).Path
if (Test-Path $manifestPath -PathType Container) { $manifestPath = Join-Path $manifestPath 'rede.project.json' }
if (-not (Test-Path $manifestPath)) { throw "No rede.project.json at $manifestPath." }
$projectDir = Split-Path $manifestPath -Parent
if (-not $Output) { $Output = Join-Path $projectDir 'out/program.redebc' }
$Output = [System.IO.Path]::GetFullPath($Output)

function Write-Step([string] $text) { Write-Host ''; Write-Host $text -ForegroundColor Cyan }
function Write-Detail([string] $text) { Write-Host "   $text" }

# Rede's JSON files may contain // comments; Windows PowerShell's ConvertFrom-Json doesn't accept them.
function Read-JsonFile([string] $path) {
    $text = [System.IO.File]::ReadAllText($path)
    $text = [regex]::Replace($text, '("(?:[^"\\]|\\.)*")|//[^\r\n]*', '$1')
    return $text | ConvertFrom-Json
}

# Paths are sent relative to the project directory with '/', so they match what `rede-lang analyze` prints there.
function Get-RelativePath([string] $path) {
    $full = [System.IO.Path]::GetFullPath($path)
    $base = [System.IO.Path]::GetFullPath($projectDir).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    if ($full.StartsWith($base, [System.StringComparison]::OrdinalIgnoreCase)) { $full = $full.Substring($base.Length) }
    return $full.Replace('\', '/')
}

function Read-Sources([string] $directory, $paths) {
    foreach ($path in @($paths)) {
        $full = Join-Path $directory $path
        $files = if (Test-Path $full -PathType Container) { Get-ChildItem $full -Recurse -Filter *.rede | Sort-Object FullName } else { Get-Item $full }
        foreach ($file in $files) {
            [ordered]@{ path = (Get-RelativePath $file.FullName); text = [System.IO.File]::ReadAllText($file.FullName) }
        }
    }
}

# ---- 1. The project ----

Write-Step "1. Read the project: $manifestPath"
$manifest = Read-JsonFile $manifestPath
$documents = @(Read-Sources $projectDir $manifest.sources)
foreach ($document in $documents) { Write-Detail "source     $($document.path)" }
$capabilities = @()
if ($manifest.PSObject.Properties.Name -contains 'capabilities') {
    foreach ($designation in @($manifest.capabilities)) {
        $packageDir = Join-Path $projectDir $designation.path
        $package = Read-JsonFile (Join-Path $packageDir 'rede.capability.json')
        $capabilityDocuments = @(Read-Sources $packageDir $package.sources)
        $capabilities += [ordered]@{ id = $designation.id; version = $designation.version; documents = $capabilityDocuments }
        Write-Detail "capability $($designation.id)@$($designation.version): $(@($capabilityDocuments | ForEach-Object { $_.path }) -join ', ')"
    }
}

# ---- Server framing (LSP-style: Content-Length header, then UTF-8 JSON) ----

function Send([System.IO.Stream] $stream, [string] $json) {
    $body = $utf8.GetBytes($json)
    $header = [System.Text.Encoding]::ASCII.GetBytes("Content-Length: $($body.Length)`r`n`r`n")
    $stream.Write($header, 0, $header.Length)
    $stream.Write($body, 0, $body.Length)
    $stream.Flush()
}

function Receive([System.IO.Stream] $stream) {
    $headerBytes = New-Object System.Collections.Generic.List[byte]
    while ($true) {
        $b = $stream.ReadByte()
        if ($b -lt 0) { throw 'The server closed its output before responding.' }
        $headerBytes.Add([byte]$b)
        $n = $headerBytes.Count
        if ($n -ge 4 -and $headerBytes[$n - 4] -eq 13 -and $headerBytes[$n - 3] -eq 10 -and $headerBytes[$n - 2] -eq 13 -and $headerBytes[$n - 1] -eq 10) { break }
    }
    $header = [System.Text.Encoding]::ASCII.GetString($headerBytes.ToArray())
    if ($header -notmatch 'Content-Length:\s*(\d+)') { throw "Bad header: $header" }
    $buffer = New-Object byte[] ([int]$Matches[1])
    $read = 0
    while ($read -lt $buffer.Length) {
        $count = $stream.Read($buffer, $read, $buffer.Length - $read)
        if ($count -le 0) { throw 'The server closed its output mid-message.' }
        $read += $count
    }
    return $utf8.GetString($buffer) | ConvertFrom-Json
}

function Start-Tool([string] $exe, [string] $arguments) {
    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $exe
    $startInfo.Arguments = $arguments
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    # Windows PowerShell writes the console input encoding's byte-order mark to a redirected stdin; avoid it.
    $previous = $null
    try { $previous = [Console]::InputEncoding; [Console]::InputEncoding = $utf8 } catch { }
    try { return [System.Diagnostics.Process]::Start($startInfo) }
    finally { if ($previous) { try { [Console]::InputEncoding = $previous } catch { } } }
}

# ---- 2-4. Analysis over the server ----

Write-Step "2. Start the language server: $RedeLang server --stdio"
$server = Start-Tool $RedeLang 'server --stdio'
$serverLog = $server.StandardError.ReadToEndAsync()
$in = $server.StandardInput.BaseStream
$out = $server.StandardOutput.BaseStream
$analysis = $null
try {
    Send $in (@{ jsonrpc = '2.0'; id = 1; method = 'initialize'; params = @{ protocolVersions = @(1); clientName = 'reder-standin' } } | ConvertTo-Json -Depth 5 -Compress)
    $init = Receive $out
    if (-not $init.PSObject.Properties['result']) { throw "initialize failed: $($init.error.message)" }
    Write-Detail "initialize: protocol $($init.result.protocolVersion), rede-lang $($init.result.tool.toolVersion), IR version $($init.result.tool.irVersion)"

    Write-Step '3. Analyze (rede/analyze, documents sent inline)'
    $analyzeParams = [ordered]@{ documents = $documents; capabilities = $capabilities; languageVersion = $manifest.languageVersion; includeIr = $true }
    Send $in (@{ jsonrpc = '2.0'; id = 2; method = 'rede/analyze'; params = $analyzeParams } | ConvertTo-Json -Depth 20 -Compress)
    $response = Receive $out
    if (-not $response.PSObject.Properties['result']) { throw "rede/analyze failed: $($response.error.message)" }
    $analysis = $response.result
    foreach ($d in @($analysis.diagnostics)) {
        $where = if ($d.PSObject.Properties['location'] -and $d.location) { "$($d.location.path)($($d.location.startLine),$($d.location.startColumn)): " } else { '' }
        $color = if ($d.severity -eq 'error') { 'Red' } else { 'Yellow' }
        Write-Host "   $where$($d.severity) $($d.code): $($d.message)" -ForegroundColor $color
    }
    $errorCount = @($analysis.diagnostics | Where-Object { $_.severity -eq 'error' }).Count
    Write-Detail "$errorCount error(s), $(@($analysis.diagnostics).Count - $errorCount) warning(s); IR complete: $($analysis.ir.isComplete)"
    foreach ($o in @($analysis.ir.operations)) {
        $external = if ($o.isExternal) { ' (external)' } else { '' }
        Write-Detail "operation $($o.id)$external, $(@($o.body).Count) statement(s)"
    }

    Write-Step '4. Shut the server down'
    Send $in (@{ jsonrpc = '2.0'; id = 3; method = 'shutdown' } | ConvertTo-Json -Compress)
    $null = Receive $out
    Send $in (@{ jsonrpc = '2.0'; method = 'exit' } | ConvertTo-Json -Compress)
    if (-not $server.WaitForExit(10000)) { throw 'The server did not exit within 10 seconds.' }
    Write-Detail "server exited with code $($server.ExitCode)"
}
finally {
    if (-not $server.HasExited) { $server.Kill() }
    $log = $serverLog.Result
    if ($log -and $VerbosePreference -ne 'SilentlyContinue') { Write-Verbose "Server log:`n$log" }
}

# The IR as Reder would hold it in memory.
$irJson = $analysis.ir | ConvertTo-Json -Depth 100 -Compress
if ($ShowIr) { Write-Host ''; $analysis.ir | ConvertTo-Json -Depth 100 }

# ---- 5. Build ----

Write-Step '5. Build: IR from memory -> redec compile - (stdin)'
if (-not $analysis.ir.isComplete) {
    Write-Host '   Build refused: the program has errors (the IR is incomplete). Fix them and run again.' -ForegroundColor Red
    exit 1
}
New-Item -ItemType Directory -Force -Path (Split-Path $Output -Parent) | Out-Null
if ($KeepIr) {
    $irPath = [System.IO.Path]::ChangeExtension($Output, '.ir.json')
    [System.IO.File]::WriteAllText($irPath, $irJson, $utf8)
    Write-Detail "IR saved to $irPath"
}

$compiler = Start-Tool $Redec "compile - -o `"$Output`" --format json"
$compilerErrors = $compiler.StandardError.ReadToEndAsync()
$irBytes = $utf8.GetBytes($irJson)
$compiler.StandardInput.BaseStream.Write($irBytes, 0, $irBytes.Length)
$compiler.StandardInput.Close()
$compiler.WaitForExit()
$diagnosticsJson = $compilerErrors.Result.Trim()
if ($diagnosticsJson) {
    # Not @(...): Windows PowerShell returns a JSON array as one object, which @() would wrap again.
    $compilerDiagnostics = ConvertFrom-Json $diagnosticsJson
    foreach ($d in $compilerDiagnostics) {
        $where = if ($d.PSObject.Properties['location'] -and $d.location) { "$($d.location.path)($($d.location.startLine),$($d.location.startColumn)): " } else { '' }
        Write-Host "   $where$($d.severity) $($d.code): $($d.message)" -ForegroundColor Red
    }
}
if ($compiler.ExitCode -ne 0) {
    Write-Host "   Build failed (redec exit code $($compiler.ExitCode))." -ForegroundColor Red
    exit 1
}
Write-Detail "wrote $Output ($((Get-Item $Output).Length) bytes)"

# ---- 6. Inspect ----

Write-Step "6. Inspect: redec dump"
& $Redec dump $Output
if ($LASTEXITCODE -ne 0) { exit 1 }
Write-Host ''
Write-Host 'Built.' -ForegroundColor Green
