<#
.SYNOPSIS
  Builds the AnWa NetBoxPorter MSI.

.DESCRIPTION
  1. Publishes the WPF application (net11.0-windows) self-contained for win-x64 into dist\publish\gui.
  2. Publishes the CLI (net10.0) self-contained for win-x64 into dist\publish\cli.
  3. Runs the CLI from the publish output (--version) as a smoke test.
  4. Builds the WiX 5 installer into dist\installer\AnWaNetBoxPorter-Setup-<version>.msi.
  5. Writes the SHA-256 of the MSI next to it.

  The version comes from Directory.Build.props. Run from any folder:

    pwsh tools/Build-Installer.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    # Replace an existing MSI of the same version in dist\installer (normally a version is built once).
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$props = [xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw)
$version = $props.SelectSingleNode('/Project/PropertyGroup/Version')?.InnerText
if ($version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Invalid or missing <Version> in Directory.Build.props: '$version'"
}

$publishDir = Join-Path $root 'dist\publish'
$guiDir = Join-Path $publishDir 'gui'
$cliDir = Join-Path $publishDir 'cli'
$installerDir = Join-Path $root 'dist\installer'
$guiProject = Join-Path $root 'src\AnWa.NetBoxPorter.Gui\AnWa.NetBoxPorter.Gui.csproj'
$cliProject = Join-Path $root 'src\AnWa.NetBoxPorter.Cli\AnWa.NetBoxPorter.Cli.csproj'
$wixProject = Join-Path $root 'installer\AnWa.NetBoxPorter.Installer\AnWa.NetBoxPorter.Installer.wixproj'
$msiName = "AnWaNetBoxPorter-Setup-$version.msi"
$msiPath = Join-Path $installerDir $msiName

Write-Host "AnWa NetBoxPorter $version" -ForegroundColor Cyan

# Never overwrite a built MSI by accident: a release MSI is recorded with its SHA-256 in docs\DEPLOYMENT.md.
if ((Test-Path -LiteralPath $msiPath) -and -not $Force) {
    throw "$msiPath already exists. Raise <Version> in Directory.Build.props for a new build, or use -Force to replace it."
}

if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}

Write-Host 'Publishing application (self-contained, win-x64)...'
dotnet publish $guiProject -c $Configuration -r win-x64 --self-contained true -p:DebugType=none -o $guiDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish of the application failed ($LASTEXITCODE)." }

Write-Host 'Publishing CLI (self-contained, win-x64)...'
dotnet publish $cliProject -c $Configuration -r win-x64 --self-contained true -p:DebugType=none -o $cliDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish of the CLI failed ($LASTEXITCODE)." }

foreach ($required in (Join-Path $guiDir 'NetBoxPorter.exe'), (Join-Path $cliDir 'netbox-porter.exe')) {
    if (-not (Test-Path -LiteralPath $required)) {
        throw "The publish output is missing $required."
    }
}

# Smoke test: the published CLI starts and reports the version of Directory.Build.props.
$cliVersion = (& (Join-Path $cliDir 'netbox-porter.exe') --version | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $cliVersion -ne $version) {
    throw "The published CLI reports '$cliVersion' (exit code $LASTEXITCODE), expected '$version'."
}

Write-Host 'Building MSI (WiX 5)...'
$wixOut = Join-Path $root 'dist\wix'
dotnet build $wixProject -c $Configuration "-p:GuiDir=$guiDir\" "-p:CliDir=$cliDir\" "-p:Version=$version" -o $wixOut
if ($LASTEXITCODE -ne 0) { throw "WiX build failed ($LASTEXITCODE)." }

New-Item -ItemType Directory -Force -Path $installerDir | Out-Null
# The project builds one culture (de-DE); WiX puts the MSI into a culture subfolder.
$builtMsi = Join-Path $wixOut "de-DE\$msiName"
Copy-Item -LiteralPath $builtMsi -Destination $msiPath -Force
$sha256 = (Get-FileHash -LiteralPath $msiPath -Algorithm SHA256).Hash
Set-Content -LiteralPath "$msiPath.sha256" -Value "$sha256  $msiName" -Encoding ascii

Write-Host "MSI:     $msiPath"
Write-Host "SHA-256: $sha256"
