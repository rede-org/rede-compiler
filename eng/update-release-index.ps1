<#
.SYNOPSIS
    Adds a release to the release index (release-index.json) that installers use to find and install redec versions.

.DESCRIPTION
    Reads the tool's self-description (output of `redec version --json`), hashes every package in
    -PackagesDirectory named redec-<version>-<rid>.(zip|tar.gz), and writes an index containing the new release
    followed by every release from -ExistingIndexPath (an entry with the same version is replaced). The README
    documents the shape, which matches rede-lang's index except for the compiler's own facts (irVersions and
    bytecodeVersion). The index is UTF-8 without a byte-order mark.

    Works in Windows PowerShell 5.1 and PowerShell 7. Mirrors Rede.Language's eng/update-release-index.ps1.

.EXAMPLE
    ./eng/update-release-index.ps1 -ToolInfoPath artifacts/tool-info.json -PackagesDirectory artifacts/packages `
        -BaseUrl https://github.com/rede-org/rede-compiler/releases/download/v0.1.0 `
        -ExistingIndexPath artifacts/previous/release-index.json -OutputPath artifacts/release-index.json
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $ToolInfoPath,
    [Parameter(Mandatory = $true)] [string] $PackagesDirectory,
    [Parameter(Mandatory = $true)] [string] $BaseUrl,
    [Parameter(Mandatory = $true)] [string] $OutputPath,
    [string] $ExistingIndexPath = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$indexSchemaVersion = 1 # the same shape and version as rede-lang's index

$info = Get-Content $ToolInfoPath -Raw | ConvertFrom-Json
$version = $info.toolVersion

# The RID is matched exactly, so packages of 0.2.0-beta.1 are never taken for packages of 0.2.0.
$packagePattern = '^redec-' + [regex]::Escape($version) + '-(?<rid>[a-z]+(-musl)?-(x64|x86|arm64|arm))\.(?<format>zip|tar\.gz)$'

$assets = [ordered]@{}
foreach ($file in Get-ChildItem $PackagesDirectory -File | Sort-Object Name) {
    if ($file.Name -cnotmatch $packagePattern) { continue }
    $rid = $Matches['rid']
    $format = $Matches['format']
    $assets[$rid] = [ordered]@{
        url    = "$($BaseUrl.TrimEnd('/'))/$($file.Name)"
        sha256 = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        format = $format
    }
}

if ($assets.Count -eq 0) { throw "No packages for version $version found in $PackagesDirectory." }

$release = [ordered]@{
    version         = $version
    irVersions      = @($info.irVersions)
    bytecodeVersion = $info.bytecodeVersion
    assets          = $assets
}

$releases = @($release)
if ($ExistingIndexPath -and (Test-Path $ExistingIndexPath)) {
    $existing = Get-Content $ExistingIndexPath -Raw | ConvertFrom-Json
    $releases += @($existing.releases | Where-Object { $_.version -ne $version })
}

$index = [ordered]@{
    schemaVersion = $indexSchemaVersion
    releases      = $releases
}

# Set-Content -Encoding utf8 adds a byte-order mark in Windows PowerShell, so write the file directly.
$fullOutputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $fullOutputPath) | Out-Null
$json = ($index | ConvertTo-Json -Depth 10) + "`n"
[System.IO.File]::WriteAllText($fullOutputPath, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Wrote $fullOutputPath with $($releases.Count) release(s)."
