# Mod Localization Workbench

<p align="center"><img src="assets/icon/app-256.png" alt="Mod Localization Workbench icon" width="128" height="128"></p>

A local-first, Human-in-the-Loop (HITL) IDE-grade localization suite for **Skyrim Special Edition / Anniversary Edition** mods, built on a clean-room **.NET 9** binary & multimedia engine, portable **SQLite WAL + FTS5** project (`.locproj`) and community dictionary (`.locdict`) stores, and a modular **React 18 + TypeScript + Dockview + CodeMirror 6** desktop workbench hosted in **WebView2** — shipped as one unified single-file executable (`ModLocalizationWorkbench.exe`).

---

## Key Engineering Pillars

1. **100% Clean-Room `.NET 9` Binary & Multimedia Engine:** Implements `ESP`/`ESM`/`ESL` TLV container parsing, `ZLib` compressed record handling, `XXXX` >64 KB subrecords, `VMAD` v4/v5 property strings, `.STRINGS`/`.DLSTRINGS`/`.ILSTRINGS` tables, `.BSA` v104/v105 (clean-room `LZ4` Frame decoder + interactive browser/extractor), native Windows Media Foundation `.FUZ`/`.XWM`/`.WAV` voice decoding (`XwmaToWavTranscoder` + `VoiceFileLocator`), and compiled Papyrus `.PEX` string-table patching directly from public format specifications.
2. **Surgical Zero-Edit Passthrough & Extended Mod Formats:** Untouched plugin records are copied bit-for-bit verbatim during `.ESP` export—verified by a zero-edit `SHA-256` round-trip invariant. Also supports non-destructive localization of SkyUI `*_LANG.txt` (UTF-16LE BOM), FOMOD `ModuleConfig.xml`, MCM Helper & Description Framework JSON, configurable path-based JSON/XML, and Dynamic String Distributor (DSD) `.json` import/export.
3. **DSD-First Zero-ESP-Overwrite Output:** Exports **Dynamic String Distributor (DSD)** JSON files by canonical `FormKey` (`PluginName:LocalHex6`) as the default Skyrim SE output, keeping upstream `.ESP`/`.ESM` flags, master load orders, quests, and save-game bindings untouched across upstream mod updates.
4. **3-Tier Call-Site Allowlist `.PEX` Safety:** Analyzes compiled Papyrus bytecode dataflow to unlock safe UI display strings (`SKI_ConfigBase` MCM options and `Debug.Notification` calls) while locking state identifiers (`*ST` state args, `GotoState`), comparisons (`0x0F..0x13`), and asset paths, stamped with an upstream `SHA-256` build guard.
5. **Portable `.locdict` Dictionary Engine (`N1`–`N6` Cascade):** One-click Base-Game + DLC `.BSA`/`.STRINGS` harvester resolving canonical origin-master `FormKey`s (`TES4:MAST`), stacked personal/community/official dictionaries, Shannon-entropy calibrated confidence, non-destructive `N5` sub-segment terminology chips, and automatic `N6` canonical term injection into AI/MCP prompts.
6. **Dockview IDE Shell, Relational Context, & Multimedia Inspection:** 7 dockable panels (`Filters`, `Virtualized Grid`, `Protected Tag Editor`, `Context Inspector`, `Dictionary Manager`, `Consistency Auditor`, and Skyrim `BOOK:DESC` Parchment Preview), saved Perspectives, `BroadcastChannel`-synced Pop-Out windows, Side-by-Side Rereading (`rereading_text`), and in-app `.FUZ`/`.XWM`/`.WAV` waveform voice playback.
7. **100% Offline-Capable + Bidirectional Outbound AI & Inbound MCP Server:** Works completely offline with trigram fuzzy TM, shareable Replacement Matrices (`rules/*.json`), Cross-Mod Consistency Auditing, and deterministic QA. Optionally connects **outbound** to **LM Studio**, **Ollama**, **Gemini**, **OpenAI**, local AI **CLIs** (`ollama`, `gemini`, `claude`, `codex`, `llm`), or external MCP servers, and exposes a built-in **14-tool MCP `stdio` server** (`ModLocalizationWorkbench.exe mcp-serve --proj ...`) with live UI selection (`get_active_selection`), persistent SQLite MCP queueing (`queued_for_mcp`), and live WAL hot-reload for **Antigravity**, **Claude Desktop**, and **Cursor** — all enforced by SQLite `HITL_GUARD` triggers.

---

## System Topology

```mermaid
flowchart TB
    UI["ui-workbench (React 18 + TS + Dockview + TanStack Virtual + CodeMirror 6)"]
    Host["ModTranslator.Host.Desktop (.NET 9 Single-File GUI + EntryPoint CLI/MCP Router)"]
    CLI["ModTranslator.Cli (Headless CLI + 14-Tool LocProjMcpServer stdio)"]
    Domain["ModTranslator.Domain (FormKey, HITL State Machine, N1-N6 Cascade Models, QA Linter)"]
    Bin["ModTranslator.Binary.Bethesda (TLV ESP, VMAD, STRINGS, PEX, BSA/LZ4, FUZ/XWM Audio, Harvester)"]
    Exch["ModTranslator.Formats.Exchange (DSD JSON, SkyUI TXT, FOMOD XML, MCM/Generic JSON/XML, TMX)"]
    DB["ModTranslator.Persistence.Sqlite (.locproj WAL/FTS5, .locdict FTS5, Consistency, Matrix, MCP Queue)"]
    AI["ModTranslator.AiGateway (Outbound HTTP/CLI/MCP Providers + N5->N6 Term Injection)"]

    UI <-->|"In-Process JSON-RPC 2.0 + WAL Live Notifications"| Host
    Host --> CLI
    Host --> Domain
    Host --> Bin
    Host --> Exch
    Host --> DB
    Host --> AI
    CLI --> Domain
    CLI --> Bin
    CLI --> Exch
    CLI --> DB
    CLI --> AI
    Bin --> Domain
    Exch --> Domain
    Exch --> Bin
    DB --> Domain
    AI --> Domain
```

---

## Repository Layout

| Path | Description |
| :--- | :--- |
| [ModTranslator.sln](ModTranslator.sln) | `.NET 9` solution containing 7 library/CLI/desktop projects and the 40-test xUnit suite |
| [Directory.Build.props](Directory.Build.props) | Single source of truth for release versioning (`0.4.0`) across assemblies and packaging scripts |
| [configs/skyrimse.subrecords.json](configs/skyrimse.subrecords.json) | Declarative registry for translatable subrecords, semantic domains, non-null guards, and context pointers (with embedded fallback) |
| [configs/skyrimse.pex-allowlist.json](configs/skyrimse.pex-allowlist.json) | Parameter-aware 3-tier Papyrus call-site allowlist and structural lock rules (with embedded fallback) |
| [src/ModTranslator.Domain](src/ModTranslator.Domain) | Canonical `FormKey`, 6-state HITL rules, 4-way diff classifier, `.locdict` `N1`–`N6` models, plugin contracts, and deterministic QA linter |
| [src/ModTranslator.Binary.Bethesda](src/ModTranslator.Binary.Bethesda) | Clean-room TLV plugin, `VMAD`, `.STRINGS`, `.BSA`/LZ4, `.PEX` analyzer/patcher, `BaseGameStringsHarvester`, `VoiceFileLocator`, and Media Foundation `XwmaToWavTranscoder` |
| [src/ModTranslator.Formats.Exchange](src/ModTranslator.Formats.Exchange) | DSD JSON importer/exporter, `PluginPairHarvester`, `.TMX`/`.locbundle.json`, SkyUI TXT, `FomodXmlFormatPlugin`, `StructuredJsonXmlFormatPlugin`, and `ReleasePackageExporter` |
| [src/ModTranslator.Persistence.Sqlite](src/ModTranslator.Persistence.Sqlite) | `.locproj` SQLite WAL + FTS5 + `HITL_GUARD` + MCP Queue, portable `.locdict` store & `StackedDictionaryMatcher`, `ConsistencyAuditService`, `ReplacementMatrixEngine`, and `AppDataPaths` |
| [src/ModTranslator.AiGateway](src/ModTranslator.AiGateway) | Outbound HTTP/CLI/MCP auto-detector, subprocess runner, MCP `stdio` client, and `N5`→`N6` terminology-grounded `AiBatchCoordinator` |
| [src/ModTranslator.Cli](src/ModTranslator.Cli) | Headless CLI (`version`, `inspect`, `bootstrap`, `import`, `status`, `review-ops`, `export-package`, `mcp-call`, `mcp-serve`) and 14-tool `LocProjMcpServer` |
| [src/ModTranslator.Host.Desktop](src/ModTranslator.Host.Desktop) | Unified `ModLocalizationWorkbench.exe` shell (`EntryPoint` pre-WPF CLI/MCP router, embedded `wwwroot/`, `JsonRpcDispatcher`, WAL candidate poller, `--smoke-check`) |
| [src/ui-workbench](src/ui-workbench) | 5-theme React 18 + TypeScript + `dockview-react` IDE frontend with `@tanstack/react-virtual`, CodeMirror 6 tag pills, Parchment Book Preview, and Dialogue Audio Player |
| [scripts/package-release.ps1](scripts/package-release.ps1) | Single-file self-contained release packager producing portable `.zip`, standalone `.exe`, and `.sha256` checksums |
| [tests/ModTranslator.Tests](tests/ModTranslator.Tests) | 40 deterministic xUnit tests covering binary codecs, `.PEX` safety, `.locdict` `N1`–`N5` cascade, extended formats, `.FUZ`/`.XWM` audio transcoding, MCP `stdio`, and live selection/queueing |

---

## Quickstart

### Download (Single-File Portable, No Install)

Download from the [Releases](../../releases) page:
- **`ModLocalizationWorkbench-v0.4.0-win-x64-portable.zip`** *(Recommended)* — Clean portable folder containing a single `ModLocalizationWorkbench.exe` (GUI + CLI + 14-tool MCP server + embedded React UI + `.NET 9` runtime) alongside external community folders (`locales/`, `dictionaries/`, `configs/`, `rules/`, `workspace/`, `docs/`).
- **`ModLocalizationWorkbench-v0.4.0-win-x64-standalone.exe`** — Pure single-file executable requiring zero extra files to run.

Windows 10/11 x64 with the Microsoft Edge WebView2 Runtime (preinstalled on current Windows) is all you need. See [Packaging & Releasing](docs/releasing.md) and [Suite v2 Architecture](docs/architecture-suite-v2.md).

```powershell
# Launch the desktop GUI (or drag & drop a .esp / .esm / .esl / .bsa / .locproj onto the window)
.\ModLocalizationWorkbench.exe

# Run CLI or Inbound MCP stdio server directly from the same single executable
.\ModLocalizationWorkbench.exe version
.\ModLocalizationWorkbench.exe status --proj workspace\project.locproj
.\ModLocalizationWorkbench.exe mcp-call --list-tools
.\ModLocalizationWorkbench.exe mcp-serve --proj workspace\project.locproj
```

### Build from Source

#### Prerequisites
- **.NET 9 SDK** (`9.0+`, including Windows Desktop Runtime for `ModTranslator.Host.Desktop`)
- **Node.js 20+** and **npm** (for building `src/ui-workbench`)
- **Microsoft Edge WebView2 Runtime** (preinstalled on Windows 10/11)

#### Build, Test, & Launch

```powershell
# 1. Build the React + Dockview + CodeMirror 6 frontend into Host.Desktop/wwwroot
cd src/ui-workbench
npm install
npm run build

# 2. Build and run the 40-test .NET 9 xUnit suite
cd ../..
dotnet test ModTranslator.sln -c Release

# 3. Bootstrap a dual-branch .locproj workspace from English plugins + legacy translation
dotnet run --project src/ModTranslator.Cli -c Release -- bootstrap `
  --out workspace/project.locproj `
  --name "Companion Quest Mod - Spanish" `
  --legacy-esp path/to/legacy_translated/Plugin.esp `
  --branch "v1.5|v1.5 Stable|path/to/v15/Plugin.esp|path/to/v15/McmScript.pex" `
  --branch "v2.0|v2.0 Remake|path/to/v20/Plugin.esp|path/to/v20/McmScript.pex"

# 4. Launch the desktop workbench (or run launch-workbench.cmd)
dotnet run --project src/ModTranslator.Host.Desktop -c Release -- workspace/project.locproj
```

---

## Documentation Suite

* **[Suite v2 Technical Architecture](docs/architecture-suite-v2.md)** — Complete specification of `.locdict` `N1`–`N6` dictionary cascade, multi-mod auditing, Replacement Matrix, extended formats, Dockview perspectives/pop-outs, and single-file packaging.
* **[Core Architecture, UI/UX, HITL Workflow, & QA](docs/architecture.md)** — Module topology, 5 themes & personalization tokens, 7-panel Dockview IDE layout, 6-state HITL machine, 4-way upstream diffing, and deterministic QA rules.
* **[Binary Formats, JSON-RPC 2.0, & MCP Contracts](docs/binary-formats-and-contracts.md)** — Clean-room TLV plugin, `FormKey`, `VMAD`, `.STRINGS`, `.BSA`/LZ4, `.FUZ`/`.XWM` Media Foundation audio, `.PEX`, extended XML/JSON codecs, Host ↔ UI JSON-RPC catalog, and all 14 MCP `stdio` tools.
* **[`.locproj` SQLite Database Schema](docs/database-schema.md)** — Complete `.locproj` DDL, `session_actor_context` `HITL_GUARD` triggers, `rereading_text`, persistent MCP queue (`queued_for_mcp`), FTS5/trigram indexing, and hot-path queries.
* **[User, CLI, & Inbound/Outbound AI Guide](docs/user-and-cli-guide.md)** — Desktop workflows, `.locdict` harvesting, `.BSA` browser, Rereading, Book Preview, Voice Player, full CLI command reference, and Inbound MCP setup for Antigravity / Claude Desktop / Cursor.
* **[Multi-Branch Migration Playbook](docs/multi-branch-migration-guide.md)** — Step-by-step guide for modernizing legacy `.ESP`-replacer translations into DSD + `.PEX` + FOMOD dual-branch releases.
* **[Translating the App UI (Community i18n)](docs/translating-the-app.md)** — How to export `en.template.json` and add new application interface languages via `locales/*.json` with zero recompilation.
* **[Packaging & Releasing](docs/releasing.md)** — Single-file self-contained build pipeline, portable-mode behavior, versioning, and the tag-driven GitHub release workflow.
* **[Planned: In-App Image & Texture Localization Studio](docs/planned-texture-translation.md)** — Roadmap architecture for native `.dds` decoding/encoding, hybrid AI style-preserving image edits, non-destructive vector typography layers, and direct FOMOD texture export.
