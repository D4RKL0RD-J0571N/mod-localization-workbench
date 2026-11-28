# Packaging & Releasing

> **Navigation:** [Project README](../README.md) · [User & CLI Guide](user-and-cli-guide.md)

The workbench ships as a **portable, self-contained Windows x64 zip**: the .NET 9 runtime is bundled, so end users need nothing except the Microsoft Edge **WebView2 Runtime** (preinstalled on current Windows 10/11).

## What is in the archive

| Item | Purpose |
| :--- | :--- |
| `ModTranslator.Host.Desktop.exe` | Desktop workbench (WPF + WebView2 + React UI in `wwwroot/`) |
| `ModTranslator.Cli.exe` | CLI and built-in MCP server (`mcp-serve`); sits next to the GUI so the in-app MCP snippet resolves it |
| `configs/` | Data-driven subrecord and Papyrus allowlist registries |
| `portable.txt` | Enables portable mode (see below) |
| `workspace/` | Default folder for `.locproj` files |
| `README.md`, `docs/`, `README-PORTABLE.txt` | Documentation |

### Portable mode

When `portable.txt` is present beside the executable:

* WebView2 profile data is stored in `./data` instead of `%LOCALAPPDATA%\ModLocalizationWorkbench`.
* On launch with no project argument, only `./workspace` is scanned for the newest `.locproj` (no parent-folder search).

Delete `portable.txt` to fall back to per-user storage.

## Building locally

```powershell
# Full pipeline: UI build -> xUnit -> self-contained publish -> zip + SHA-256
./scripts/package-release.ps1

# Faster iterations
./scripts/package-release.ps1 -SkipTests -SkipUiBuild
```

Output (git-ignored): `dist/ModLocalizationWorkbench-v<version>-win-x64-portable.zip` and a matching `.sha256` file.

## Versioning

The version lives in one place: [`Directory.Build.props`](../Directory.Build.props). It stamps every assembly (`ModTranslator.Cli version` prints it) and names the archive.

## Cutting a release

1. Bump `<Version>` in `Directory.Build.props` and commit.
2. Tag and push: `git tag vX.Y.Z && git push origin vX.Y.Z`.
3. The [Release workflow](../.github/workflows/release.yml) verifies that the tag matches `Directory.Build.props`, builds, tests, packages, and attaches the zip + checksum to a GitHub Release with generated notes. Tags containing a `-` (for example `v0.2.0-beta.1`) are published as pre-releases.

The workflow can also be run manually (**Actions → Release → Run workflow**) to produce the archive as a build artifact without publishing.

## Verifying a download

```powershell
(Get-FileHash .\ModLocalizationWorkbench-v0.1.0-win-x64-portable.zip -Algorithm SHA256).Hash.ToLower()
# compare with the contents of the .sha256 file
```

> [!NOTE]
> The executables are not code-signed, so Windows SmartScreen may show an "unknown publisher" prompt on first launch.
