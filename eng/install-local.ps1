<#
.SYNOPSIS
    Builds redec and installs it locally the way a released version would be installed, for testing.

.DESCRIPTION
    1. Publishes and packages redec (eng/publish.ps1) into artifacts/packages.
    2. Installs it side by side with other versions in the Rede toolchain directory:
         Windows: %LOCALAPPDATA%\Rede\toolchains\redec\<version>\
         Others:  ~/.local/share/rede/toolchains/redec/<version>/
       Only a previous install of the same version is replaced.
    3. Runs the installed binary's `version --json` and checks it reports the expected version.
    4. Writes a local release index, artifacts/local-index/release-index.json, whose download URLs are file:
       URLs to the local packages (with SHA-256 hashes), so any installer that reads the index can be
       tested against it without a GitHub release. Repeated runs for new versions are merged into the same index.

    Works in Windows PowerShell 5.1 and PowerShell 7. Mirrors Rede.Language's eng/install-local.ps1.

.EXAMPLE
    ./eng/install-local.ps1 -NoAot                  # no C++ toolchain needed
    ./eng/install-local.ps1                         # Native AOT (needs the AOT prerequisites)
    ./eng/install-local.ps1 -NoAot -Version 0.1.1   # install another version alongside
#>
[CmdletBinding()]
param(
    # Runtime identifier; defaults to the current Windows architecture. Required on other operating systems.
    [string] $Rid = '',

    # Tool version; defaults to <Version> from Directory.Build.props.
    [string] $Version = '',

    # Publish a self-contained single-file executable instead of Native AOT (see eng/publish.ps1).
    [switch] $NoAot,

    # Where versions are installed; defaults to the toolchain directory described above.
    [string] $ToolchainRoot = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$artifacts = Join-Path $repoRoot 'artifacts'
$onWindows = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT

if (-not $Rid) {
    if (-not $onWindows) { throw 'Pass -Rid (e.g. linux-x64, osx-arm64) on this operating system.' }
    $Rid = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
}

if (-not $Version) {
    $project = Join-Path $repoRoot 'src/Rede.Compiler.Cli/Rede.Compiler.Cli.csproj'
    $Version = (& dotnet msbuild $project -getProperty:Version).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $Version) { throw 'Could not determine the tool version.' }
}

if (-not $ToolchainRoot) {
    $ToolchainRoot = if ($onWindows) {
        Join-Path $env:LOCALAPPDATA 'Rede\toolchains\redec'
    } else {
        Join-Path $HOME '.local/share/rede/toolchains/redec'
    }
}

# 1. Publish and package.
& (Join-Path $PSScriptRoot 'publish.ps1') -Rid $Rid -Version $Version -NoAot:$NoAot
$packagesDir = Join-Path $artifacts 'packages'
$archive = Get-ChildItem $packagesDir -File | Where-Object { $_.Name -in @("redec-$Version-$Rid.zip", "redec-$Version-$Rid.tar.gz") } | Select-Object -First 1
if (-not $archive) { throw "Package for $Version/$Rid not found in $packagesDir." }

# 2. Install into <toolchain root>/<version>/, replacing any previous install of the same version.
$installDir = Join-Path $ToolchainRoot $Version
if (Test-Path $installDir) { Remove-Item $installDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
if ($archive.Name.EndsWith('.zip')) {
    Expand-Archive -Path $archive.FullName -DestinationPath $installDir
} else {
    & tar -xzf $archive.FullName -C $installDir
    if ($LASTEXITCODE -ne 0) { throw 'tar failed.' }
}

$exe = Join-Path $installDir $(if ($Rid -like 'win-*') { 'redec.exe' } else { 'redec' })
if (-not (Test-Path $exe)) { throw "Installed executable not found: $exe" }

# 3. Confirm the installed binary describes itself as the expected version.
$toolInfoPath = Join-Path $artifacts "local-index/tool-info-$Version.json"
New-Item -ItemType Directory -Force -Path (Split-Path $toolInfoPath) | Out-Null
$toolInfoJson = (& $exe version --json) -join "`n"
if ($LASTEXITCODE -ne 0) { throw "The installed redec failed to run (exit code $LASTEXITCODE)." }
Set-Content -Path $toolInfoPath -Value $toolInfoJson -Encoding utf8
$toolInfo = $toolInfoJson | ConvertFrom-Json
if ($toolInfo.toolVersion -ne $Version) {
    throw "The installed binary reports version $($toolInfo.toolVersion), expected $Version."
}

# 4. Local release index with file: URLs.
$indexPath = Join-Path $artifacts 'local-index/release-index.json'
# The constructor, not a cast: a cast treats a Unix path as a relative URI, which has no AbsoluteUri.
$baseUrl = (New-Object System.Uri((Resolve-Path $packagesDir).Path)).AbsoluteUri
& (Join-Path $PSScriptRoot 'update-release-index.ps1') `
    -ToolInfoPath $toolInfoPath `
    -PackagesDirectory $packagesDir `
    -BaseUrl $baseUrl `
    -ExistingIndexPath $indexPath `
    -OutputPath $indexPath

Write-Host ''
Write-Host "Installed redec $Version ($Rid) to: $installDir"
Write-Host "Executable:                     $exe"
Write-Host "Local release index:            $indexPath"
Write-Host "IR versions accepted: $($toolInfo.irVersions -join ', ')   Bytecode version: $($toolInfo.bytecodeVersion)"
