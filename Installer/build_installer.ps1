<#
.SYNOPSIS
    Builds OpenSkyPlus + GSPro4OSP and produces the x64 Windows installer.

.DESCRIPTION
    This script:
      1. Builds OpenSkyPlus (Release) with the .NET SDK.
      2. Publishes GSPro4OSP (Release). `dotnet publish` (not build) is required
         so that the NetBeauty MSBuild targets relocate GSPro4OSP's dependency
         assemblies into a "libraries" subfolder, matching the official package
         layout that BepInEx's assembly resolver (which scans BepInEx\plugins
         recursively) expects.
      3. Downloads the BepInEx 5.4.22 (x64) runtime (cached under Installer\.cache).
      4. Assembles Installer\payload to match the official OpenSkyPlus package
         layout (BepInEx runtime + OpenSkyPlus.dll + GSPro4OSP under the
         framework's plugin path).
      5. Compiles Installer\OpenSkyPlus.iss with Inno Setup 6 (ISCC.exe).

    The resulting installer is written to Installer\Output.

.PARAMETER Configuration
    Build configuration (default: Release).

.NOTES
    Requires: .NET SDK, Inno Setup 6 (https://jrsoftware.org/isinfo.php).
    The BepInEx version is pinned to match the known-good release.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$InstallerDir = $PSScriptRoot
$RepoRoot = Split-Path -Parent $InstallerDir
$CacheDir = Join-Path $InstallerDir '.cache'
$PayloadDir = Join-Path $InstallerDir 'payload'

$BepInExUrl = 'https://github.com/BepInEx/BepInEx/releases/download/v5.4.22/BepInEx_x64_5.4.22.0.zip'

function Write-Step([string]$Message) {
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Get-CachedZip([string]$Url, [string]$FileName, [string]$ExtractDir) {
    New-Item -ItemType Directory -Force -Path $CacheDir | Out-Null
    $zip = Join-Path $CacheDir $FileName
    if (-not (Test-Path $zip)) {
        Write-Step "Downloading $FileName"
        Invoke-WebRequest -Uri $Url -OutFile $zip -UseBasicParsing
    }
    if (Test-Path $ExtractDir) { Remove-Item $ExtractDir -Recurse -Force }
    Expand-Archive -Path $zip -DestinationPath $ExtractDir -Force
    return $ExtractDir
}

# --- 1. Build the framework plugin -------------------------------------------
Write-Step "Building OpenSkyPlus ($Configuration)"
& dotnet build (Join-Path $RepoRoot 'OpenSkyPlus.csproj') -c $Configuration -v q --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed (exit $LASTEXITCODE)." }

$builtDll = Join-Path $RepoRoot "bin\$Configuration\netstandard2.0\OpenSkyPlus.dll"
if (-not (Test-Path $builtDll)) { throw "Expected build output not found: $builtDll" }

# --- 2. Publish the GSPro4OSP plugin -----------------------------------------
Write-Step "Publishing GSPro4OSP ($Configuration)"
$gspPublishDir = Join-Path $CacheDir 'gspro4osp-publish'
if (Test-Path $gspPublishDir) { Remove-Item $gspPublishDir -Recurse -Force }
& dotnet publish (Join-Path $RepoRoot 'GSPro4OSP\GSPro4OSP.csproj') -c $Configuration -o $gspPublishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish (GSPro4OSP) failed (exit $LASTEXITCODE)." }

# --- 3. Fetch the BepInEx runtime --------------------------------------------
$bepinex = Get-CachedZip $BepInExUrl 'BepInEx_x64_5.4.22.0.zip' (Join-Path $CacheDir 'bepinex')

# --- 4. Assemble the payload -------------------------------------------------
Write-Step "Assembling payload"
if (Test-Path $PayloadDir) { Remove-Item $PayloadDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $PayloadDir | Out-Null

# BepInEx runtime (Unity Doorstop + core), excluding its changelog
Copy-Item (Join-Path $bepinex 'winhttp.dll') $PayloadDir -Force
Copy-Item (Join-Path $bepinex 'doorstop_config.ini') $PayloadDir -Force
if (Test-Path (Join-Path $bepinex '.doorstop_version')) {
    Copy-Item (Join-Path $bepinex '.doorstop_version') $PayloadDir -Force
}
New-Item -ItemType Directory -Force -Path (Join-Path $PayloadDir 'BepInEx') | Out-Null
Copy-Item (Join-Path $bepinex 'BepInEx\core') (Join-Path $PayloadDir 'BepInEx\core') -Recurse -Force

# Our framework build
$ospDir = Join-Path $PayloadDir 'BepInEx\plugins\OpenSkyPlus'
New-Item -ItemType Directory -Force -Path $ospDir | Out-Null
Copy-Item $builtDll $ospDir -Force

# GSPro4OSP under the framework's configured plugin path (includes libraries\)
$gspDir = Join-Path $ospDir 'plugins\GSPro4OSP'
New-Item -ItemType Directory -Force -Path $gspDir | Out-Null
Copy-Item (Join-Path $gspPublishDir '*') $gspDir -Recurse -Force

# --- 5. Compile the installer ------------------------------------------------
Write-Step "Locating Inno Setup compiler (ISCC.exe)"
$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
)
$iscc = $isccCandidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    throw "ISCC.exe (Inno Setup 6) was not found. Install it from https://jrsoftware.org/isinfo.php and re-run."
}

Write-Step "Compiling installer"
& $iscc (Join-Path $InstallerDir 'OpenSkyPlus.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC failed (exit $LASTEXITCODE)." }

Write-Host ""
Write-Host "Done. Installer written to:" -ForegroundColor Green
Get-ChildItem (Join-Path $InstallerDir 'Output') -Filter '*.exe' |
    ForEach-Object { Write-Host ("  " + $_.FullName) -ForegroundColor Green }
