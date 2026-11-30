<div align="center">

<img src="docs/assets/hero-banner.png" alt="Mod Localization Workbench — Skyrim SE/AE Localization IDE Banner" width="100%">

<br/>

<img src="assets/icon/app-256.png" alt="Mod Localization Workbench Icon" width="76" height="76">

# Mod Localization Workbench

**The local-first, community-driven IDE for Skyrim SE / AE mod localization.**  
*Zero-ESP-overwrite DSD exports · Safe 3-tier `.PEX` patching · Portable `.locdict` `N1`–`N6` canon · Native `.FUZ` voice & book inspection · Optional AI & 14-tool MCP server.*

<p>
  <a href="../../releases"><img src="https://img.shields.io/badge/Release-v0.4.0%20Portable-3B82F6?style=for-the-badge&logo=github" alt="Release v0.4.0"></a>
  <img src="https://img.shields.io/badge/.NET-9.0%20Clean--Room-512BD4?style=for-the-badge&logo=dotnet" alt=".NET 9">
  <img src="https://img.shields.io/badge/UI-React%2018%20%2B%20Dockview-61DAFB?style=for-the-badge&logo=react&logoColor=000" alt="React 18 + Dockview">
  <img src="https://img.shields.io/badge/Storage-SQLite%20WAL%20%2B%20FTS5-003B57?style=for-the-badge&logo=sqlite" alt="SQLite WAL + FTS5">
  <img src="https://img.shields.io/badge/MCP%20Server-14%20Tools%20(stdio)-8B5CF6?style=for-the-badge" alt="14 MCP Tools">
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4?style=for-the-badge&logo=windows" alt="Windows x64">
</p>

**[Download Release](../../releases)** · **[Visual Tour](#-visual-tour)** · **[User & MCP Guide](docs/user-and-cli-guide.md)** · **[Architecture](docs/architecture.md)** · **[Community Contributions](CONTRIBUTING.md)**

</div>

---

## Why Skyrim Translators Use Mod Localization Workbench

Traditional plugin translators treat mod localization like isolated spreadsheet rows inside monolithic `.ESP` copies that break whenever a mod author updates masters, scripts, or FOMODs. **Mod Localization Workbench** approaches modding as software engineering:

> [!TIP]
> **Built for real Skyrim load orders:** Ship **Dynamic String Distributor (DSD)** JSON packs by default so players never risk dirty `.ESP` overwrites, missing quests, or broken save-game FormIDs — while still surgically patching safe `.PEX` MCM labels, SkyUI `.txt`, FOMOD installers, and vanilla `.BSAs`.

### Key Engineering Pillars

1. **100% Clean-Room `.NET 9` Binary & Audio Engine:** Zero external parser dependencies. Reads/writes `ESP`/`ESM`/`ESL` TLV containers, `ZLib` records, `XXXX` >64 KB subrecords, `VMAD` v4/v5 scripts, `.STRINGS`/`.DLSTRINGS`/`.ILSTRINGS`, `.BSA` v104/v105 (clean-room `LZ4` Frame + interactive Browser), native Windows Media Foundation `.FUZ`/`.XWM`/`.WAV` voice audio (`XwmaToWavTranscoder` + `VoiceFileLocator`), and compiled Papyrus `.PEX` string tables.
2. **Surgical Zero-Edit Passthrough & Modern Mod Formats:** Untouched `.ESP` records copy bit-for-bit verbatim (`0-edit write == identical SHA-256`). Also parses & writes **SkyUI `*_LANG.txt`**, **FOMOD `ModuleConfig.xml`**, **MCM Helper & Description Framework JSON**, configurable **Generic JSON/XML**, and **DSD `.json`** bundles.
3. **3-Tier Call-Site Allowlist `.PEX` Safety:** Analyzes compiled Papyrus bytecode to unlock safe UI display strings (`SKI_ConfigBase`, `Debug.Notification`) while locking state IDs (`*ST`, `GotoState`), comparisons, and asset paths under an upstream `SHA-256` build guard.
4. **Portable `.locdict` Canon Engine (`N1`–`N6` Cascade):** One-click Base-Game + DLC `.BSA`/`.STRINGS` harvester resolving canonical origin-master `FormKey`s (`TES4:MAST`), stacked community/personal dictionaries, Shannon-entropy calibrated confidence, non-destructive `N5` terminology chips, and `N6` AI/MCP grounding.
5. **7-Panel Dockview IDE, Perspectives, & Pop-Outs:** Customize your workspace across **5 studio themes** (`Dark`, `Paper`, `Nordic`, `Obsidian`, `Parchment`), multi-mod container tabs, Side-by-Side **Rereading**, **Cross-Mod Consistency Auditor**, **Parchment Book Preview**, and **multi-monitor Pop-Out windows** synced via `BroadcastChannel`.
6. **100% Offline-Capable + Bidirectional AI & 14-Tool MCP Server:** Works completely offline with trigram fuzzy TM, shareable **Replacement Matrices** (`rules/*.json`), and deterministic QA. Optionally connects **outbound** to **LM Studio**, **Ollama**, **Gemini**, **OpenAI**, or local CLI agents — and exposes an **inbound MCP `stdio` server** (`ModLocalizationWorkbench.exe mcp-serve`) with live UI selection (`get_active_selection`), persistent SQLite queuing (`queued_for_mcp`), live WAL hot-reload, and unbypassable SQLite `HITL_GUARD` triggers.

---

## Visual Tour

<table>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/assets/workbench-dark-ide.png"><img src="docs/assets/workbench-dark-ide.png" alt="Dark IDE Workspace with Voice Waveform Player and N5 Term Chips" width="100%"></a>
      <p align="center"><b>1. Dockview Studio IDE & Dialogue Voice Player (Dark)</b><br/><sub>Multi-mod container tabs, inline <code>.FUZ</code>/<code>.XWM</code> waveform audio, Speaker NPC card, CodeMirror 6 tag pills, and N5 canonical hints.</sub></p>
    </td>
    <td width="50%" valign="top">
      <a href="docs/assets/workbench-book-parchment.png"><img src="docs/assets/workbench-book-parchment.png" alt="Parchment Theme with Live Skyrim Book Preview and Side-by-Side Rereading" width="100%"></a>
      <p align="center"><b>2. Live Skyrim Book Preview & Rereading (Parchment)</b><br/><sub>XSS-safe <code>BOOK:DESC</code> parchment renderer (<code>&lt;font&gt;</code>, <code>&lt;p align&gt;</code>, <code>[pagebreak]</code>) paired with side-by-side reference comparison.</sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/assets/workbench-dictionary-nordic.png"><img src="docs/assets/workbench-dictionary-nordic.png" alt="Nordic Theme with Stacked .locdict Dictionary Manager and N1-N4 Rigor Controls" width="100%"></a>
      <p align="center"><b>3. Portable <code>.locdict</code> Cascade Manager (Nordic)</b><br/><sub>1-click Skyrim <code>Data/</code> + <code>.BSA</code> harvester, stacked priority order, confidence/entropy rigor presets, and instant sub-second <code>N1</code>–<code>N4</code> matching.</sub></p>
    </td>
    <td width="50%" valign="top">
      <a href="docs/assets/workbench-inbound-mcp.png"><img src="docs/assets/workbench-inbound-mcp.png" alt="Inbound MCP Server Configuration and Live Queue Sync for IDE Agents" width="100%"></a>
      <p align="center"><b>4. Bidirectional AI & Inbound MCP Server</b><br/><sub>1-click Antigravity / Claude / Cursor MCP config, persistent <code>Queue MCP</code> workflow, and SQLite <code>HITL_GUARD</code> candidate staging.</sub></p>
    </td>
  </tr>
</table>

---

## End-to-End Localization Pipeline & System Topology

```mermaid
flowchart LR
    subgraph Inputs["Mod & Canon Sources"]
        ESP["ESP / ESM / ESL / .STRINGS"]
        BSA[".BSA v104/v105 & .FUZ/.XWM"]
        PEX["Compiled Papyrus .PEX"]
        MODS["FOMOD XML / MCM JSON / SkyUI TXT"]
    end

    subgraph Engine["ModLocalizationWorkbench.exe (.NET 9 + SQLite WAL)"]
        HARV["Base Game .locdict Harvester (N1-N6)"]
        PROJ[".locproj Workspace (HITL_GUARD + FTS5)"]
        UI["React + Dockview IDE + CodeMirror 6"]
        MCP["14-Tool MCP Server & AI Gateway"]
    end

    subgraph Release["Safe Community Release"]
        DSD["DSD JSON (Zero-ESP Overwrite)"]
        PEXOUT["SHA-256 Guarded .PEX"]
        FOMOD["FOMOD Multi-Branch Package"]
    end

    ESP & BSA & PEX & MODS --> PROJ
    BSA --> HARV --> PROJ
    PROJ <--> UI
    PROJ <--> MCP
    PROJ --> DSD & PEXOUT & FOMOD
```

<details>
<summary><b>Click to inspect Clean-Architecture .NET 9 Solution Topology</b></summary>

```mermaid
flowchart TB
    UI["ui-workbench (React 18 + TS + Dockview + TanStack Virtual + CodeMirror 6)"]
    Host["ModTranslator.Host.Desktop (.NET 9 Single-File GUI + EntryPoint CLI/MCP Router)"]
    CLI["ModTranslator.Cli (Headless CLI + 14-Tool LocProjMcpServer stdio)"]
    Domain["ModTranslator.Domain (FormKey, HITL State Machine, N1-N6 Models, QA Linter)"]
    Bin["ModTranslator.Binary.Bethesda (TLV ESP, VMAD, STRINGS, PEX, BSA/LZ4, FUZ/XWM Audio)"]
    Exch["ModTranslator.Formats.Exchange (DSD JSON, SkyUI TXT, FOMOD XML, MCM JSON, TMX)"]
    DB["ModTranslator.Persistence.Sqlite (.locproj WAL/FTS5, .locdict FTS5, Consistency, Matrix)"]
    AI["ModTranslator.AiGateway (Outbound HTTP/CLI/MCP Providers + N5->N6 Injection)"]

    UI <-->|"JSON-RPC 2.0 + WAL Live Notifications"| Host
    Host --> CLI & Domain & Bin & Exch & DB & AI
    CLI --> Domain & Bin & Exch & DB & AI
    Bin --> Domain
    Exch --> Domain & Bin
    DB --> Domain
    AI --> Domain
```

</details>

---

## Community Ecosystem & How to Contribute

This project thrives on shared **Skyrim SE / AE community knowledge**. Even if you never write C# or TypeScript, you can directly contribute shareable packs that ship cleanly alongside `ModLocalizationWorkbench.exe`:

| Contribution Folder | What You Can Share | Guide |
| :--- | :--- | :--- |
| **`locales/*.json`** | Community UI interface translations (`fr.json`, `de.json`, `pt-BR.json`, `ru.json`, `ja.json`, `zh-CN.json`, `pl.json`, `ko.json`) with zero compiling | [Translating the App](docs/translating-the-app.md) |
| **`dictionaries/*.locdict`** | Base-game, DLC, CC, or lore-themed community `.locdict` / `.tmx` / `.tsv` glossaries | [Suite v2 `.locdict` Spec](docs/architecture-suite-v2.md) |
| **`rules/*.json`** | Regional dialect normalization & typography Replacement Matrix presets (`es-ES` → `es-419`, punctuation, quotes) | [User & CLI Guide](docs/user-and-cli-guide.md) |
| **`configs/*.json`** | Subrecord extraction rules, semantic domain maps, and `.PEX` allowlists for additional mods & games | [Binary & Config Contracts](docs/binary-formats-and-contracts.md) |

Read **[CONTRIBUTING.md](CONTRIBUTING.md)** for pull-request standards, zero-overhead `.locdict`/locale contribution steps, and test commands.

---

## Quickstart

### Option A — Download Single-File Portable Release *(Recommended)*

Grab the latest Windows 10/11 x64 build from **[Releases](../../releases)**:
- **`ModLocalizationWorkbench-v0.4.0-win-x64-portable.zip`** — Self-contained `ModLocalizationWorkbench.exe` (GUI + CLI + 14-tool MCP + embedded React UI + `.NET 9` runtime) alongside transparent `locales/`, `dictionaries/`, `configs/`, `rules/`, `workspace/`, and `docs/` folders.
- **`ModLocalizationWorkbench-v0.4.0-win-x64-standalone.exe`** — Zero-install single executable (auto-creates folders and falls back to embedded defaults).

> [!NOTE]
> Only Windows 10/11 x64 and the preinstalled Microsoft Edge WebView2 Runtime are required — **no `.NET` SDK install needed**.

```powershell
# Launch the desktop workbench (or drag & drop any .esp / .esm / .esl / .bsa / .locproj onto the window)
.\ModLocalizationWorkbench.exe

# Run headless CLI checks or launch the 14-tool MCP stdio server directly from the same .exe
.\ModLocalizationWorkbench.exe version
.\ModLocalizationWorkbench.exe status --proj workspace\project.locproj
.\ModLocalizationWorkbench.exe mcp-call --list-tools
.\ModLocalizationWorkbench.exe mcp-serve --proj workspace\project.locproj
```

### Option B — Build from Source (`.NET 9 SDK` + `Node.js 20+`)

```powershell
# 1. Build the React + Dockview + CodeMirror 6 frontend into Host.Desktop/wwwroot
cd src/ui-workbench
npm install
npm run build

# 2. Build and run all 40 deterministic xUnit tests
cd ../..
dotnet test ModTranslator.sln -c Release

# 3. Bootstrap a multi-branch .locproj workspace from English plugins + legacy translation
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

## Repository Layout

<details>
<summary><b>Click to inspect solution modules, configs, & test projects</b></summary>

| Path | Description |
| :--- | :--- |
| [ModTranslator.sln](ModTranslator.sln) | `.NET 9` solution containing 7 projects and the 40-test xUnit suite |
| [Directory.Build.props](Directory.Build.props) | Single source of truth for release versioning (`0.4.0`) across assemblies and CI |
| [configs/skyrimse.subrecords.json](configs/skyrimse.subrecords.json) | Declarative registry for translatable subrecords, semantic domains, non-null guards, and context pointers |
| [configs/skyrimse.pex-allowlist.json](configs/skyrimse.pex-allowlist.json) | Parameter-aware 3-tier Papyrus call-site allowlist and structural lock rules |
| [src/ModTranslator.Domain](src/ModTranslator.Domain) | Canonical `FormKey`, 6-state HITL rules, 4-way diff, `.locdict` `N1`–`N6` models, plugin contracts, deterministic QA linter |
| [src/ModTranslator.Binary.Bethesda](src/ModTranslator.Binary.Bethesda) | Clean-room TLV plugin, `VMAD`, `.STRINGS`, `.BSA`/LZ4, `.PEX`, `BaseGameStringsHarvester`, `VoiceFileLocator`, Media Foundation `XwmaToWavTranscoder` |
| [src/ModTranslator.Formats.Exchange](src/ModTranslator.Formats.Exchange) | DSD JSON importer/exporter, `PluginPairHarvester`, `.TMX`/`.locbundle.json`, SkyUI TXT, `FomodXmlFormatPlugin`, `StructuredJsonXmlFormatPlugin`, `ReleasePackageExporter` |
| [src/ModTranslator.Persistence.Sqlite](src/ModTranslator.Persistence.Sqlite) | `.locproj` SQLite WAL + FTS5 + `HITL_GUARD` + MCP Queue, `.locdict` store & `StackedDictionaryMatcher`, `ConsistencyAuditService`, `ReplacementMatrixEngine` |
| [src/ModTranslator.AiGateway](src/ModTranslator.AiGateway) | Outbound HTTP/CLI/MCP auto-detector, subprocess runner, MCP `stdio` client, `N5`→`N6` terminology-grounded `AiBatchCoordinator` |
| [src/ModTranslator.Cli](src/ModTranslator.Cli) | Headless CLI (`version`, `inspect`, `bootstrap`, `import`, `status`, `review-ops`, `export-package`, `mcp-call`, `mcp-serve`) & 14-tool `LocProjMcpServer` |
| [src/ModTranslator.Host.Desktop](src/ModTranslator.Host.Desktop) | Unified `ModLocalizationWorkbench.exe` (`EntryPoint` pre-WPF CLI/MCP router, embedded `wwwroot/`, `JsonRpcDispatcher`, WAL candidate poller, `--smoke-check`) |
| [src/ui-workbench](src/ui-workbench) | 5-theme React 18 + TypeScript + `dockview-react` IDE frontend with CodeMirror 6 tag pills, Parchment Book Preview, and Dialogue Audio Player |
| [scripts/package-release.ps1](scripts/package-release.ps1) | Single-file self-contained release packager producing portable `.zip`, standalone `.exe`, and `.sha256` checksums |
| [tests/ModTranslator.Tests](tests/ModTranslator.Tests) | 40 deterministic xUnit tests covering binary codecs, `.PEX` safety, `.locdict` cascade, extended formats, `.FUZ`/`.XWM` audio, MCP `stdio`, & live queue |

</details>

---

## Documentation Suite

| Guide | Audience | Highlights |
| :--- | :--- | :--- |
| **[User, CLI, & AI / MCP Guide](docs/user-and-cli-guide.md)** | Translators & AI Users | Visual walkthrough, `.locdict` harvesting, `.BSA` browser, Book Preview, Voice Player, CLI reference, Antigravity / Claude / Cursor MCP setup |
| **[Multi-Branch Migration Playbook](docs/multi-branch-migration-guide.md)** | Mod Translators | Modernize legacy `.ESP` replacers into zero-overwrite DSD + `.PEX` + `SelectExactlyOne` FOMOD packages |
| **[Translating the App UI (i18n)](docs/translating-the-app.md)** | Community Contributors | Export `en.template.json` and localize the entire workbench interface with zero code changes |
| **[Suite v2 Technical Architecture](docs/architecture-suite-v2.md)** | Engineers & Architects | `.locdict` SQLite schema, `N1`–`N6` scoring/entropy formula, multi-mod auditor, Replacement Matrix, `workspace.state.json` |
| **[Core Architecture & HITL Spec](docs/architecture.md)** | Engineers | Clean-Architecture modules, 5 studio themes, 7 Dockview panels, 6-state HITL machine, deterministic QA rules |
| **[Binary Formats, RPC, & MCP Contracts](docs/binary-formats-and-contracts.md)** | Contributors & Tool Authors | Clean-room TLV `.ESP`, `FormKey`, `VMAD`, `.STRINGS`, `.BSA`/LZ4, `.FUZ`/`.XWM` Media Foundation, 3-tier `.PEX`, JSON-RPC 2.0, 14 MCP tools |
| **[`.locproj` SQLite Database Schema](docs/database-schema.md)** | Contributors | Complete SQLite DDL, triggers (`HITL_GUARD`, `AUDIT_IMMUTABLE`), `rereading_text`, `queued_for_mcp`, FTS5/trigram queries |
| **[Packaging & Releasing](docs/releasing.md)** | Maintainers | Single-file Windows x64 build script, portable mode, versioning (`Directory.Build.props`), GitHub Actions releases |
| **[Planned: Texture Localization Studio](docs/planned-texture-translation.md)** | Roadmap | Upcoming native `.dds` decode/re-encode, AI mask edits, vector typography, and FOMOD poster export |
