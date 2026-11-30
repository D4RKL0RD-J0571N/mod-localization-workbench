<#
.SYNOPSIS
    Builds the single-file, self-contained Windows release of Mod Localization Workbench.

.DESCRIPTION
    1. Builds the React UI into Host.Desktop/wwwroot (embedded into ModLocalizationWorkbench.exe).
    2. Runs the xUnit suite (unless -SkipTests).
    3. Publishes ONE unified single-file executable (ModLocalizationWorkbench.exe) containing the
       WPF/WebView2 GUI, embedded React UI, CLI/MCP engine, .NET 9 runtime, and native SQLite/WebView2 libs.
    4. Populates clean external community folders (locales/, dictionaries/, configs/, rules/, workspace/, docs/).
    5. Produces BOTH:
       - <OutDir>/ModLocalizationWorkbench-v<version>-<rid>-portable.zip (+ .sha256)
       - <OutDir>/ModLocalizationWorkbench-v<version>-<rid>-standalone.exe (+ .sha256)

    The version comes from Directory.Build.props, the single source of truth.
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

function Publish-SingleFileApp {
    param([string]$Stage)
    $publishArgs = @(
        '-c', 'Release',
        '-r', $Runtime,
        '--self-contained', 'true',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        '-p:AllowedReferenceRelatedFileExtensions=none',
        '-p:DebugType=none',
        '-p:DebugSymbols=false',
        '-p:SatelliteResourceLanguages=en',
        '-o', $Stage
    )
    dotnet publish 'src/ModTranslator.Host.Desktop/ModTranslator.Host.Desktop.csproj' @publishArgs
    if ($LASTEXITCODE -ne 0) { throw 'Single-file publish failed' }

    # Ensure zero stray metadata/doc files or loose wwwroot leak into the clean single-file root
    foreach ($pattern in '*.pdb', '*.xml', '*.runtimeconfig.json', '*.deps.json') {
        Get-ChildItem -Path $Stage -Filter $pattern -ErrorAction SilentlyContinue | Remove-Item -Force
    }
    $looseWww = Join-Path $Stage 'wwwroot'
    if (Test-Path $looseWww) { Remove-Item $looseWww -Recurse -Force }
}

function Export-LocaleTemplate {
    param([string]$OutJsonPath)
    $enTsPath = Join-Path $repoRoot 'src/ui-workbench/src/i18n/en.ts'
    if (-not (Test-Path $enTsPath)) { return }
    $strings = [ordered]@{}
    foreach ($line in Get-Content $enTsPath -Encoding UTF8) {
        if ($line -match "^\s*'([^']+)'\s*:\s*'((?:\\'|[^'])*)'\s*,?\s*$") {
            $key = $Matches[1]
            $val = $Matches[2] -replace "\\'", "'"
            $strings[$key] = $val
        }
    }
    $bundle = [ordered]@{
        _meta = [ordered]@{
            code = 'xx'
            name = 'Your Language (English Name)'
            nativeName = 'Native Name'
            author = 'Community Translator'
            version = (Get-ReleaseVersion)
            instructions = 'Copy this file to <code>.json (e.g. fr.json, de.json, pt-BR.json, ja.json), set _meta fields, translate values under strings, and keep {placeholders} intact.'
        }
        strings = $strings
    }
    $bundle | ConvertTo-Json -Depth 4 | Set-Content -Path $OutJsonPath -Encoding UTF8
}

function Add-PortableExtras {
    param([string]$Stage, [string]$Version)
    Set-Content -Path (Join-Path $Stage 'portable.txt') -Encoding UTF8 -Value @(
        'Presence of this file enables portable mode:',
        'WebView2 profile data and user settings are stored in the "data" folder next to the executable',
        'instead of %LOCALAPPDATA%, and the newest .locproj in "workspace" opens on launch.',
        'Delete this file to use per-user storage instead.')

    New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'workspace') | Out-Null
    Set-Content -Path (Join-Path $Stage 'workspace/README.txt') -Encoding UTF8 -Value @(
        'Put or create your .locproj project files here. The newest one opens automatically on launch.')

    New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'locales') | Out-Null
    Export-LocaleTemplate -OutJsonPath (Join-Path $Stage 'locales/en.template.json')
    Set-Content -Path (Join-Path $Stage 'locales/README.txt') -Encoding UTF8 -Value @(
        'Drop community UI translation bundles (e.g. fr.json, de.json, pt-BR.json, ja.json) here.',
        'Copy en.template.json, translate the strings block, and select your language in Settings -> General.')

    New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'dictionaries') | Out-Null
    Set-Content -Path (Join-Path $Stage 'dictionaries/README.txt') -Encoding UTF8 -Value @(
        'Drop community or base-game .locdict SQLite dictionaries here.',
        'You can also harvest your Skyrim Data/ folder in 1 click inside the Dictionary Manager dock panel.')

    New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'configs') | Out-Null
    Set-Content -Path (Join-Path $Stage 'configs/README.txt') -Encoding UTF8 -Value @(
        'Declarative record/subrecord and Papyrus PEX safety definitions.',
        'Edit or add new game profiles here without recompiling. Built-in defaults remain embedded inside the .exe.')

    New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'rules') | Out-Null
    Set-Content -Path (Join-Path $Stage 'rules/README.txt') -Encoding UTF8 -Value @(
        'Store shareable Replacement Matrix and style rule presets (*.json) here.')

    $starterRule = [ordered]@{
        presetId = 'typography-cleanup'
        displayName = 'Typography & Spacing Cleanup'
        description = 'Normalizes repeated spaces and trailing whitespace while preserving Bethesda tags.'
        author = 'Built-in'
        rules = @(
            [ordered]@{
                name = 'Collapse repeated spaces'
                enabled = $true
                pattern = '  +'
                replacement = ' '
                isRegex = $true
                caseSensitive = $false
                domainFilter = 'ALL'
            },
            [ordered]@{
                name = 'Normalize ellipsis'
                enabled = $false
                pattern = '...'
                replacement = '…'
                isRegex = $false
                caseSensitive = $false
                domainFilter = 'ALL'
            }
        )
    }
    $starterRule | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $Stage 'rules/typography-cleanup.json') -Encoding UTF8

    Copy-Item 'README.md' (Join-Path $Stage 'README.md')
    Copy-Item 'docs' (Join-Path $Stage 'docs') -Recurse

    Set-Content -Path (Join-Path $Stage 'README-PORTABLE.txt') -Encoding UTF8 -Value @(
        "Mod Localization Workbench v$Version (Single-File Portable, $Runtime)",
        '',
        'Run GUI:    ModLocalizationWorkbench.exe   (or drag & drop a .esp / .esm / .esl / .bsa / .locproj onto the window)',
        'CLI / MCP:  ModLocalizationWorkbench.exe <version|inspect|bootstrap|export-package|mcp-serve|...>',
        '',
        'Clean Community Folders:',
        '  locales\       — Community UI translations (start from en.template.json)',
        '  dictionaries\  — Shareable .locdict SQLite FTS5 dictionaries (Base Game + Community + Personal)',
        '  configs\       — Declarative Bethesda subrecord & PEX allowlist registries',
        '  rules\         — Shareable Replacement Matrix JSON presets',
        '  workspace\     — Your .locproj SQLite translation workspaces',
        '',
        'Requirements: Windows 10/11 x64 and the Microsoft Edge WebView2 Runtime (preinstalled on',
        'current Windows 10/11; otherwise https://developer.microsoft.com/microsoft-edge/webview2/).',
        'No .NET installation is needed — everything is bundled inside ModLocalizationWorkbench.exe.')
}

function Write-Sha256File {
    param([string]$FilePath)
    $hash = (Get-FileHash $FilePath -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -Path "$FilePath.sha256" -Encoding ASCII -Value "$hash  $(Split-Path -Leaf $FilePath)"
    return $hash
}

function New-ReleaseArchive {
    param([string]$Stage, [string]$Zip)
    if (Test-Path $Zip) { Remove-Item $Zip -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($Stage, $Zip, [System.IO.Compression.CompressionLevel]::Optimal, $true)
    return Write-Sha256File -FilePath $Zip
}

$version = Get-ReleaseVersion
$folderName = "ModLocalizationWorkbench-v$version-$Runtime-portable"
$outRoot = Join-Path $repoRoot $OutDir
$stage = Join-Path $outRoot $folderName
$zip = Join-Path $outRoot "$folderName.zip"
$standaloneExe = Join-Path $outRoot "ModLocalizationWorkbench-v$version-$Runtime-standalone.exe"

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

if (-not $SkipUiBuild) { Invoke-Step 'Build React UI' { Build-Ui } }
if (-not $SkipTests) { Invoke-Step 'Run xUnit suite' { dotnet test 'ModTranslator.sln' -c Release } }
Invoke-Step "Publish single-file executable ($Runtime)" { Publish-SingleFileApp -Stage $stage }
Add-PortableExtras -Stage $stage -Version $version

$mainExe = Join-Path $stage 'ModLocalizationWorkbench.exe'
foreach ($required in 'ModLocalizationWorkbench.exe', 'configs/skyrimse.subrecords.json', 'configs/skyrimse.pex-allowlist.json', 'locales/en.template.json', 'rules/typography-cleanup.json') {
    if (-not (Test-Path (Join-Path $stage $required))) { throw "Staged package is missing $required" }
}

$looseDlls = @(Get-ChildItem -Path $stage -Filter '*.dll' -ErrorAction SilentlyContinue)
if ($looseDlls.Count -gt 0) {
    throw "Single-file staging folder contains unexpected loose DLLs: $($looseDlls.Name -join ', ')"
}

Write-Host '==> Create portable ZIP and standalone EXE' -ForegroundColor Cyan
Copy-Item $mainExe $standaloneExe -Force
$exeHash = Write-Sha256File -FilePath $standaloneExe
$zipHash = New-ReleaseArchive -Stage $stage -Zip $zip

$exeSizeMb = [math]::Round((Get-Item $standaloneExe).Length / 1MB, 1)
$zipSizeMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Created $zip ($zipSizeMb MB) | SHA256 $zipHash" -ForegroundColor Green
Write-Host "Created $standaloneExe ($exeSizeMb MB) | SHA256 $exeHash" -ForegroundColor Green
