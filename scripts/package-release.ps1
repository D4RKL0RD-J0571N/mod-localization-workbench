<#
.SYNOPSIS
    Builds the portable, self-contained Windows release of the Mod Localization Workbench.

.DESCRIPTION
    1. Builds the React UI into Host.Desktop/wwwroot.
    2. Runs the xUnit suite (unless -SkipTests).
    3. Publishes Host.Desktop and Cli self-contained into ONE staging folder (shared runtime, CLI next to the GUI
       so the built-in MCP snippet resolves ModTranslator.Cli.exe).
    4. Adds the portable marker, a short readme, docs, and an empty workspace folder.
    5. Produces <OutDir>/ModLocalizationWorkbench-v<version>-<rid>-portable.zip plus a .sha256 file.

    The version comes from Directory.Build.props, the single source of truth.

.PARAMETER Runtime
    .NET runtime identifier (default win-x64).
.PARAMETER OutDir
    Output folder for the staging directory and archive (default dist, which is git-ignored).
.PARAMETER SkipTests
    Skip `dotnet test`.
.PARAMETER SkipUiBuild
    Reuse an existing wwwroot instead of running npm.
#>
[CmdletBinding()]
param(
    [string]$Runtime = 'win-x64',
    [string]$OutDir = 'dist',
    [switch]$SkipTests,
    [switch]$SkipUiBuild
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

function Invoke-Step {
    param([string]$Title, [scriptblock]$Action)
    Write-Host "==> $Title" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) { throw "Step failed ($Title), exit code $LASTEXITCODE" }
}

function Get-ReleaseVersion {
    [xml]$props = Get-Content (Join-Path $repoRoot 'Directory.Build.props')
    $version = $props.Project.PropertyGroup.Version
    if ([string]::IsNullOrWhiteSpace($version)) { throw 'Version not found in Directory.Build.props' }
    return $version.Trim()
}

function Build-Ui {
    Push-Location (Join-Path $repoRoot 'src/ui-workbench')
    try {
        if (Test-Path 'package-lock.json') { npm ci } else { npm install }
        if ($LASTEXITCODE -ne 0) { throw 'npm install failed' }
        npm run build
    } finally { Pop-Location }
}

function Publish-Projects {
    param([string]$Stage)
    $common = @('-c', 'Release', '-r', $Runtime, '--self-contained', 'true',
                '-p:DebugType=none', '-p:DebugSymbols=false', '-p:SatelliteResourceLanguages=en', '-o', $Stage)
    dotnet publish 'src/ModTranslator.Host.Desktop/ModTranslator.Host.Desktop.csproj' @common
    if ($LASTEXITCODE -ne 0) { throw 'Host.Desktop publish failed' }
    dotnet publish 'src/ModTranslator.Cli/ModTranslator.Cli.csproj' @common
}

function Add-PortableExtras {
    param([string]$Stage, [string]$Version)
    Set-Content -Path (Join-Path $Stage 'portable.txt') -Encoding UTF8 -Value @(
        'Presence of this file enables portable mode:',
        'WebView2 profile data is stored in the "data" folder next to the executable',
        'instead of %LOCALAPPDATA%, and the newest .locproj in "workspace" opens on launch.',
        'Delete this file to use per-user storage instead.')

    New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'workspace') | Out-Null
    Set-Content -Path (Join-Path $Stage 'workspace/README.txt') -Encoding UTF8 -Value @(
        'Put or create your .locproj project files here. The newest one opens automatically on launch.')

    New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'locales') | Out-Null
    Set-Content -Path (Join-Path $Stage 'locales/README.txt') -Encoding UTF8 -Value @(
        'Drop community UI translation bundles (e.g. fr.json, de.json, pt-BR.json, ja.json) here.',
        'Generate en.template.json from Settings -> Translate the App inside Mod Localization Workbench.')

    New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'dictionaries') | Out-Null
    Set-Content -Path (Join-Path $Stage 'dictionaries/README.txt') -Encoding UTF8 -Value @(
        'Drop community or base-game .locdict SQLite dictionaries here.',
        'You can also build one directly from your Skyrim Data/ folder inside the Dictionary Manager panel.')

    New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'rules') | Out-Null
    Set-Content -Path (Join-Path $Stage 'rules/README.txt') -Encoding UTF8 -Value @(
        'Store shareable Replacement Matrix and style rule presets (*.json) here.')

    Copy-Item 'README.md' (Join-Path $Stage 'README.md')
    Copy-Item 'docs' (Join-Path $Stage 'docs') -Recurse

    Set-Content -Path (Join-Path $Stage 'README-PORTABLE.txt') -Encoding UTF8 -Value @(
        "Mod Localization Workbench v$Version (portable, $Runtime)",
        '',
        'Run:        ModTranslator.Host.Desktop.exe   (optionally pass a path to a .locproj file)',
        'CLI / MCP:  ModTranslator.Cli.exe            (inspect, bootstrap, export-package, mcp-serve, ...)',
        '',
        'Requirements: Windows 10/11 x64 and the Microsoft Edge WebView2 Runtime (preinstalled on',
        'current Windows 10/11; otherwise https://developer.microsoft.com/microsoft-edge/webview2/).',
        'No .NET installation is needed - the runtime is bundled.',
        '',
        'Portable mode: this folder is self-contained. User data lives in .\data and projects in .\workspace.',
        'Docs: see README.md and the docs folder.')
}

function New-ReleaseArchive {
    param([string]$Stage, [string]$Zip)
    if (Test-Path $Zip) { Remove-Item $Zip -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($Stage, $Zip, [System.IO.Compression.CompressionLevel]::Optimal, $true)
    $hash = (Get-FileHash $Zip -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -Path "$Zip.sha256" -Encoding ASCII -Value "$hash  $(Split-Path -Leaf $Zip)"
    return $hash
}

$version = Get-ReleaseVersion
$folderName = "ModLocalizationWorkbench-v$version-$Runtime-portable"
$outRoot = Join-Path $repoRoot $OutDir
$stage = Join-Path $outRoot $folderName
$zip = Join-Path $outRoot "$folderName.zip"

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

if (-not $SkipUiBuild) { Invoke-Step 'Build React UI' { Build-Ui } }
if (-not $SkipTests) { Invoke-Step 'Run xUnit suite' { dotnet test 'ModTranslator.sln' -c Release } }
Invoke-Step "Publish self-contained ($Runtime)" { Publish-Projects -Stage $stage }
Add-PortableExtras -Stage $stage -Version $version

foreach ($required in 'ModTranslator.Host.Desktop.exe', 'ModTranslator.Cli.exe', 'wwwroot/index.html', 'configs/skyrimse.subrecords.json') {
    if (-not (Test-Path (Join-Path $stage $required))) { throw "Staged package is missing $required" }
}

Write-Host '==> Create archive' -ForegroundColor Cyan
$hash = New-ReleaseArchive -Stage $stage -Zip $zip
$sizeMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Created $zip ($sizeMb MB)`nSHA256 $hash" -ForegroundColor Green
