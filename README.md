# Mod Localization Workbench

<p align="center"><img src="assets/icon/app-256.png" alt="Mod Localization Workbench icon" width="128" height="128"></p>

A local-first, Human-in-the-Loop (HITL) localization workbench for **Skyrim Special Edition / Anniversary Edition** mods, built on a clean-room **.NET 9** binary engine, a portable **SQLite WAL + FTS5** project store (`.locproj`), and a high-density **React + TypeScript + CodeMirror 6** desktop UI hosted in **WebView2**.

---

## Key Engineering Pillars

1. **100% Clean-Room `.NET 9` Binary Engine:** Implements `ESP`/`ESM`/`ESL` TLV container parsing, `ZLib` compressed record handling, `XXXX` >64 KB subrecords, `VMAD` v4/v5 property strings, `.STRINGS`/`.DLSTRINGS`/`.ILSTRINGS` tables, `.BSA` v104/v105 (clean-room `LZ4` Frame decoder), `.FUZ` RIFF/xWMA duration inspection, and compiled Papyrus `.PEX` string-table patching directly from public binary specifications.
2. **Surgical Zero-Edit Passthrough:** Untouched plugin records are copied bit-for-bit verbatim during `.ESP` export—verified by a zero-edit `SHA-256` round-trip invariant across both uncompressed and `ZLib`-compressed records.
3. **DSD-First Zero-ESP-Overwrite Output:** Exports **Dynamic String Distributor (DSD)** JSON files by canonical `FormKey` (`PluginName:LocalHex6`) as the default Skyrim SE output, keeping upstream `.ESP`/`.ESM` flags, master load orders, quests, and save-game bindings completely untouched across upstream mod updates.
4. **3-Tier Call-Site Allowlist `.PEX` Safety:** Analyzes compiled Papyrus bytecode dataflow to unlock safe UI display strings (such as `SKI_ConfigBase` MCM options and `Debug.Notification` calls) while locking state identifiers (`*ST` state args, `GotoState`), comparisons (`0x0F..0x13`), and asset paths, stamped with an upstream `SHA-256` build guard.
5. **Relational Context Graph & 6-State HITL Workflow:** Resolves speaker `NPC_` (gender, race, voice), owning `QUST`, `DIAL` topic conversation threads, and `.FUZ` / silent subtitle pacing inside a single `.locproj` file with immutable `revision_log` and storage-level `HITL_GUARD` triggers.
6. **100% Offline-Capable + Dynamic AI / CLI / MCP Gateway:** Works completely offline with exact/trigram fuzzy Translation Memory, batch Find/Replace & text normalization, and deterministic QA. Optionally auto-detects running **LM Studio**, **Ollama**, and OpenAI-compatible ports, executes installed local AI **CLIs** (`ollama`, `gemini`, `claude`, `codex`, `llm`), connects to external **MCP `stdio` servers**, and exposes a built-in **MCP server (`ModTranslator.Cli mcp-serve`)** so external agents can propose QA-checked candidates safely into `ai_candidates`.

---

## System Topology

```mermaid
flowchart TB
    UI["ui-workbench (React 18 + TS + TanStack Virtual + CodeMirror 6)"]
    Host["ModTranslator.Host.Desktop (.NET 9 WPF + WebView2 JSON-RPC 2.0)"]
    Domain["ModTranslator.Domain (FormKey, HITL State Machine, 4-Way Diff, QA Linter)"]
    Bin["ModTranslator.Binary.Bethesda (TLV ESP, VMAD, STRINGS, PEX, BSA/LZ4, FUZ)"]
    Exch["ModTranslator.Formats.Exchange (DSD JSON, SkyUI TXT, TMX, FOMOD, Pair Harvester)"]
    DB["ModTranslator.Persistence.Sqlite (.locproj WAL, FTS5, Trigram TM, Revision Log)"]
    AI["ModTranslator.AiGateway (LM Studio, Ollama, Gemini, OpenAI + JsonSchemaExporter)"]

    UI <-->|"In-Process JSON-RPC 2.0"| Host
    Host --> Domain
    Host --> Bin
    Host --> Exch
    Host --> DB
    Host --> AI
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
| [ModTranslator.sln](ModTranslator.sln) | `.NET 9` solution containing 6 core/host projects, CLI, and xUnit test suite |
| [configs/skyrimse.subrecords.json](configs/skyrimse.subrecords.json) | Data-driven registry for translatable subrecords, non-null guards, and context pointers |
| [configs/skyrimse.pex-allowlist.json](configs/skyrimse.pex-allowlist.json) | Parameter-aware 3-tier Papyrus call-site allowlist and structural lock rules |
| [src/ModTranslator.Domain](src/ModTranslator.Domain) | Canonical `FormKey`, 6-state HITL rules, 4-way diff classifier, deterministic QA linter |
| [src/ModTranslator.Binary.Bethesda](src/ModTranslator.Binary.Bethesda) | Clean-room TLV plugin, `VMAD`, `.STRINGS`, `.BSA`/LZ4, `.FUZ`, and `.PEX` engine |
| [src/ModTranslator.Formats.Exchange](src/ModTranslator.Formats.Exchange) | DSD JSON exporter, Plugin-Pair Harvester, `.TMX`/`.locbundle.json`, SkyUI TXT, FOMOD builder |
| [src/ModTranslator.Persistence.Sqlite](src/ModTranslator.Persistence.Sqlite) | `.locproj` SQLite WAL + FTS5 + trigram TM + immutable `revision_log` + `HITL_GUARD` triggers |
| [src/ModTranslator.AiGateway](src/ModTranslator.AiGateway) | Dynamic endpoint/CLI/MCP auto-detector, CLI subprocess runner, MCP `stdio` client, and batch coordinator |
| [src/ModTranslator.Cli](src/ModTranslator.Cli) | CLI tool (`inspect`, `bootstrap`, `export-package`, `mcp-serve`) |
| [src/ModTranslator.Host.Desktop](src/ModTranslator.Host.Desktop) | Windows desktop shell hosting the React UI in WebView2 with `--smoke-check` |
| [src/ui-workbench](src/ui-workbench) | Matte dark/paper React frontend with `@tanstack/react-virtual` and CodeMirror 6 tag chips |
| [tests/ModTranslator.Tests](tests/ModTranslator.Tests) | Deterministic xUnit suite with in-memory synthetic binary fixtures and local plugin verification |

---

## Quickstart

### Download (single-file portable, no install)

Download from the [Releases](../../releases) page:
- **`ModLocalizationWorkbench-v<version>-win-x64-portable.zip`** *(Recommended)* — Clean portable folder containing a single `ModLocalizationWorkbench.exe` (GUI + CLI + MCP + embedded React UI + .NET 9 runtime) alongside clean community folders (`locales/`, `dictionaries/`, `configs/`, `rules/`, `workspace/`, `docs/`).
- **`ModLocalizationWorkbench-v<version>-win-x64-standalone.exe`** — Pure single-file executable requiring zero extra files to run.

Windows 10/11 x64 with the Microsoft Edge WebView2 Runtime (preinstalled on current Windows) is all you need. See [Packaging & Releasing](docs/releasing.md) and [Suite v2 Architecture](docs/architecture-suite-v2.md).

### Build from source

### Prerequisites
- **.NET 9 SDK** (`9.0+`, including Windows Desktop Runtime for `ModTranslator.Host.Desktop`)
- **Node.js 20+** and **npm** (for building `src/ui-workbench`)
- **Microsoft Edge WebView2 Runtime** (pre-installed on Windows 10/11)

### Build, Test, & Launch

```powershell
# 1. Build the React + CodeMirror 6 frontend into Host.Desktop/wwwroot
cd src/ui-workbench
npm install
npm run build

# 2. Build and run the full .NET 9 xUnit test suite
cd ../..
dotnet test ModTranslator.sln -c Release

# 3. Bootstrap a new dual-branch .locproj workspace from English plugins + legacy translation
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

* **[Architecture & HITL Workflow](docs/architecture.md)** — Solution topology, UI design tokens, 6-state HITL machine, 4-way upstream diffing, AI Gateway safety, and QA rules.
* **[Binary Formats & JSON-RPC Contracts](docs/binary-formats-and-contracts.md)** — Clean-room TLV plugin, `FormKey`, `VMAD`, `.STRINGS`, `.BSA`/LZ4, `.FUZ`, and `.PEX` specs plus Host ↔ UI RPC contracts.
* **[Packaging & Releasing](docs/releasing.md)** — Portable self-contained build, portable-mode behavior, versioning, and the tag-driven GitHub release workflow.
* **[Translating the App UI (Community i18n)](docs/translating-the-app.md)** — How to export `en.template.json` and add new application interface languages via `locales/*.json` with zero recompilation.
* **[Planned: In-App Image & Texture Localization Studio](docs/planned-texture-translation.md)** — Roadmap architecture for zero-Photoshop `.dds` decoding/encoding, hybrid AI style-preserving image edits, non-destructive vector typography layers, and direct FOMOD texture export.
* **[`.locproj` SQLite Database Schema](docs/database-schema.md)** — Complete DDL, FTS5/trigram indexing, storage-enforced `HITL_GUARD`/`AUDIT_IMMUTABLE` triggers, and hot-path queries.
* **[User, CLI, & AI Provider Guide](docs/user-and-cli-guide.md)** — Desktop editor workflows, CodeMirror 6 tag chips, subtitle pacing, CLI commands, and local/cloud AI setup.
* **[Multi-Branch Migration Playbook](docs/multi-branch-migration-guide.md)** — Step-by-step guide for modernizing legacy ESP-replacer translations into DSD + FOMOD dual-branch releases.
