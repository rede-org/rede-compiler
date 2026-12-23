<#
.SYNOPSIS
    Publishes redec for one runtime identifier and packages it for release.

.DESCRIPTION
    Produces artifacts/packages/redec-<version>-<rid>.zip (Windows) or .tar.gz (others), containing only the redec
    executable at the archive root. Native AOT cannot cross-compile between operating systems, so run this on the
    OS matching the RID.

    -NoAot publishes a self-contained single-file executable instead. It needs no C++ toolchain (Native AOT on
    Windows needs Visual Studio's "Desktop development with C++" workload), starts more slowly and is larger,
    but behaves identically. Use it for local installs and testing; releases use Native AOT.

    Works in Windows PowerShell 5.1 and PowerShell 7. Mirrors Rede.Language's eng/publish.ps1.

.EXAMPLE
    ./eng/publish.ps1 -Rid win-x64
    ./eng/publish.ps1 -Rid linux-x64 -Version 0.2.0
    ./eng/publish.ps1 -Rid win-x64 -NoAot
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Rid,

    # Tool version; defaults to <Version> from Directory.Build.props.
    [string] $Version = '',

    [string] $Configuration = 'Release',

    [string] $OutputRoot = '',

    # Publish a self-contained single-file executable instead of Native AOT.
    [switch] $NoAot
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $OutputRoot) { $OutputRoot = Join-Path $repoRoot 'artifacts' }
$project = Join-Path $repoRoot 'src/Rede.Compiler.Cli/Rede.Compiler.Cli.csproj'

if (-not $Version) {
    $Version = (& dotnet msbuild $project -getProperty:Version).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $Version) { throw 'Could not determine the tool version.' }
}

$publishDir = Join-Path $OutputRoot "publish/$Rid"
$packagesDir = Join-Path $OutputRoot 'packages'
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $packagesDir | Out-Null

$mode = if ($NoAot) { 'self-contained single file' } else { 'Native AOT' }
Write-Host "Publishing redec $Version for $Rid ($mode)..."
$publishArgs = @('publish', $project, '-c', $Configuration, '-r', $Rid, '-o', $publishDir, "-p:Version=$Version")
if ($NoAot) {
    $publishArgs += @('-p:PublishAot=false', '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true')
}
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

$exeName = if ($Rid -like 'win-*') { 'redec.exe' } else { 'redec' }
$exePath = Join-Path $publishDir $exeName
if (-not (Test-Path $exePath)) { throw "Expected executable not found: $exePath" }

# Package only the executable (debug symbols such as .pdb/.dbg stay in the publish directory).
$stagingDir = Join-Path $OutputRoot "staging/$Rid"
if (Test-Path $stagingDir) { Remove-Item $stagingDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stagingDir | Out-Null
Copy-Item $exePath $stagingDir

$baseName = "redec-$Version-$Rid"
if ($Rid -like 'win-*') {
    $archive = Join-Path $packagesDir "$baseName.zip"
    if (Test-Path $archive) { Remove-Item $archive -Force }
    Compress-Archive -Path (Join-Path $stagingDir '*') -DestinationPath $archive
}
else {
    $archive = Join-Path $packagesDir "$baseName.tar.gz"
    if (Test-Path $archive) { Remove-Item $archive -Force }
    & tar -czf $archive -C $stagingDir $exeName
    if ($LASTEXITCODE -ne 0) { throw 'tar failed.' }
}

Write-Host "Packaged $archive"
