# Packaging & Releasing

> **Navigation:** [Project README](../README.md) · [Suite v2 Architecture](architecture-suite-v2.md) · [User & CLI Guide](user-and-cli-guide.md)

The workbench ships as **one unified single-file Windows x64 executable** (`ModLocalizationWorkbench.exe`) containing the WPF/WebView2 desktop host, embedded React UI (`wwwroot/`), CLI & built-in MCP server, `.NET 9` runtime, and native SQLite/WebView2 libraries — paired with clean external community folders.

## Release Artifacts

| Artifact | Purpose |
| :--- | :--- |
| `ModLocalizationWorkbench-v<version>-win-x64-portable.zip` | Recommended portable bundle containing `ModLocalizationWorkbench.exe` + clean external community folders |
| `ModLocalizationWorkbench-v<version>-win-x64-standalone.exe` | Pure standalone single-file `.exe` (auto-creates folders and falls back to embedded default configs) |
| `*.sha256` | SHA-256 verification checksums for every download |

## What is inside the portable archive

| Item | Purpose |
| :--- | :--- |
| `ModLocalizationWorkbench.exe` | Unified GUI + CLI + MCP server (`ModLocalizationWorkbench.exe mcp-serve --proj ...`) with zero loose `.dll` or `wwwroot/` files |
| `locales/` | Community UI translations (`en.template.json` + drop-in `fr.json`, `de.json`, `pt-BR.json`, etc.) |
| `dictionaries/` | Shareable `.locdict` SQLite FTS5 dictionaries (Base Game, Community, Personal) |
| `configs/` | Data-driven subrecord and Papyrus allowlist registries (editable without recompiling) |
| `rules/` | Shareable Replacement Matrix JSON presets (`typography-cleanup.json`, etc.) |
| `workspace/` | Default folder for `.locproj` files and session state |
| `portable.txt` | Enables portable mode (see below) |
| `README.md`, `docs/`, `README-PORTABLE.txt` | Documentation |

### Portable mode

When `portable.txt` is present beside the executable:

* WebView2 profile data and user settings are stored in `./data` instead of `%LOCALAPPDATA%\ModLocalizationWorkbench`.
* On launch with no project argument, only `./workspace` is scanned for the newest `.locproj` (no parent-folder search).

Delete `portable.txt` to fall back to per-user storage.

## Building locally

```powershell
# Full pipeline: UI build -> xUnit -> single-file publish -> portable ZIP + standalone EXE + SHA-256
./scripts/package-release.ps1

# Faster iterations
./scripts/package-release.ps1 -SkipTests -SkipUiBuild
```

Output (git-ignored):
- `dist/ModLocalizationWorkbench-v<version>-win-x64-portable.zip` (+ `.sha256`)
- `dist/ModLocalizationWorkbench-v<version>-win-x64-standalone.exe` (+ `.sha256`)

## Versioning

The version lives in one place: [`Directory.Build.props`](../Directory.Build.props). It stamps every assembly (`ModLocalizationWorkbench.exe version` prints it) and names the release artifacts.

## Cutting a release

1. Bump `<Version>` in `Directory.Build.props` and commit.
2. Tag and push: `git tag -a vX.Y.Z -m "Release vX.Y.Z" && git push origin vX.Y.Z`.
3. The [Release workflow](../.github/workflows/release.yml) verifies that the tag matches `Directory.Build.props`, builds, tests, packages, smoke-checks `ModLocalizationWorkbench.exe version`, and attaches both the portable `.zip`, standalone `.exe`, and `.sha256` checksums to the GitHub Release.

## Verifying a download

```powershell
(Get-FileHash .\ModLocalizationWorkbench-v0.2.0-win-x64-portable.zip -Algorithm SHA256).Hash.ToLower()
# compare with the contents of the .sha256 file
```

> [!NOTE]
> The executables are not code-signed, so Windows SmartScreen may show an "unknown publisher" prompt on first launch.
