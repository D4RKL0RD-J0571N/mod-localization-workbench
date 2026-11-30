# User, CLI, & Inbound / Outbound AI Guide

> **Navigation:** [Project README](../README.md) · [Suite v2 Architecture](architecture-suite-v2.md) · [Core Architecture & HITL](architecture.md) · [Binary Formats & Contracts](binary-formats-and-contracts.md) · [SQLite Schema](database-schema.md)

---

## 1. Desktop Workbench Workflow

### Launching & Managing Projects
1. **Portable / Standalone Release:** Launch `ModLocalizationWorkbench.exe` directly, or drag & drop a `.esp`, `.esm`, `.esl`, `.bsa`, or `.locproj` file onto the window to open or quick-bootstrap a workspace.
2. **Source Checkout:** Build the React frontend once (`cd src/ui-workbench && npm install && npm run build`) and run `launch-workbench.cmd` (or `dotnet run --project src/ModTranslator.Host.Desktop -c Release -- workspace/project.locproj`).
3. **Data Ops → Project & Files:** Create a `.locproj`, add branches, import `.esp`/`.esm`/`.esl`/`.pex`/SkyUI `.txt`/FOMOD `ModuleConfig.xml`/MCM & generic `.json`/`.xml`/DSD `.json` files, browse and extract directly from **`.BSA` archives**, hydrate legacy translated plugins, remove containers, or run `FTS5 rebuild + VACUUM`.

### Dockview Perspectives, Multi-Mod Tabs, & Rereading

<p align="center">
  <img src="assets/workbench-dark-ide.png" alt="Desktop Workbench Overview with Multi-Mod Tabs, Voice Player, and N5 Hints" width="100%">
</p>

* **Saved Perspectives (Top Bar):** Switch in 1 click between `Fast Translation`, `Review & QA`, `Multi-Mod & Dictionary`, and `Consistency & Rules`, or drag any tab out into a multi-monitor **Pop-Out Window** (synced via `BroadcastChannel`).
* **Multi-Mod Container Tabs:** Scope the virtualized grid to **All Mods** or any individual plugin/script/config container in the active branch.
* **Side-by-Side Rereading (`Data Ops → Rereading`):** Load a reference `.esp`, `.locproj`, `.tsv`, or DSD `.json` into the non-destructive `Rereading` overlay column to compare two translations and click **Adopt Reference** row-by-row.
* **Cross-Mod Consistency & Replacement Matrix:** Audit `FormKey` and same-domain source text divergences in the **Consistency** dock panel, or run ordered regex/literal **Replacement Matrix** presets (`rules/*.json`) with dry-run diff previews and full `Ctrl+Z` undo.

### `.locdict` Base-Game Harvester & Multimedia Inspection
* **Dictionary Manager Dock Panel:** Point the **1-Click Base Game & DLC Harvester** at your Skyrim `Data/` directory to extract canonical `(source, target)` pairs directly from `Skyrim.esm`, `Update.esm`, `Dawnguard.esm`, `HearthFires.esm`, `Dragonborn.esm`, and `.BSA`/`.STRINGS` archives into a portable `.locdict`. Apply `N1`–`N4` cascade auto-fills at your chosen rigor (`Conservative`, `Balanced`, `Exploratory`), click `N5` sub-segment terminology chips above the editor, or import/export `.locdict`, `.json`, `.tsv`, and `.tmx` files.
* **Skyrim Book & Note Preview (`Book` Dock Panel):** Renders `BOOK:DESC`, `CNAM`, and `NOTE` HTML-subset markup (`<font>`, `<p align>`, `<b>`/`<i>`/`<u>`, `<img>`, `[pagebreak]`) on paginated parchment with instant Source/Target switching.

<p align="center">
  <img src="assets/workbench-book-parchment.png" alt="Skyrim Book Preview on Parchment Theme alongside Protected Tag Editor" width="100%">
</p>

* **Dialogue Voice Audio Player (`Inspector → Context`):** Automatically locates loose `sound/voice/` or `.BSA`-packed `.FUZ`, `.XWM`, and `.WAV` dialogue lines via `VoiceFileLocator`, transcodes xWMA in-memory via Windows Media Foundation, and renders an interactive waveform player alongside CPS subtitle pacing.

### Search, Filtering, & Protected Tag Editing
* **Multi-Mode Search (`Enter` to run, `Esc` to clear):** `Smart`, `Substring`, `Exact`, `Regex` (`250 ms` timeout), and sanitized `FTS5` across `All`, `Source`, `Target`, `FormKey / EDID`, or `Notes`.
* **Dynamic Facets:** Filter by container, HITL state, target presence (`Empty`, `Translated`, `Same as Source`, `Contains Engine Tags`, `Has AI Candidates`, **`Queued for MCP`**), upstream diff, QA severity, PEX safety tier, and record signatures (`INFO`, `DIAL`, `QUST`, `BOOK`, etc.).
* **Protected Tag Editor (`Ctrl+S` Save, `Ctrl+Enter` Approve & Next):** Atomic CodeMirror 6 pills for Bethesda engine tags (`<Alias=...>`, `<mag>`, `<dur>`, `[pagebreak]`, `%s`) plus 1-click `Lock/Unlock`, `Copy Source`, `Clean`, **`Queue MCP`**, and **`Copy MCP Ref`**.

---

## 2. Unified CLI Command Reference (`ModLocalizationWorkbench.exe`)

Every headless CLI and MCP command runs directly from `ModLocalizationWorkbench.exe` (via `EntryPoint.Main` before WPF initializes, so `stdio` streams flush cleanly and exit deterministically). When developing from source, you can also run `dotnet run --project src/ModTranslator.Cli -c Release -- <command>`.

### `version` & `--help`
```powershell
.\ModLocalizationWorkbench.exe version
.\ModLocalizationWorkbench.exe --help
```

### `inspect` — Audit an `.ESP`/`.ESM`/`.ESL` or `.PEX` Binary
```powershell
.\ModLocalizationWorkbench.exe inspect path\to\Plugin.esp
.\ModLocalizationWorkbench.exe inspect path\to\McmConfigScript.pex
```

### `bootstrap` — Create a Multi-Branch `.locproj` Workspace
```powershell
.\ModLocalizationWorkbench.exe bootstrap `
  --out workspace\companion-quest.locproj `
  --id companion-quest-es `
  --name "Companion Quest Mod - Spanish" `
  --locale es `
  --legacy-esp path\to\v1_translated\CompanionQuestMod.esp `
  --branch "v1.5|v1.5 Stable|path\to\v1.5\CompanionQuestMod.esp|path\to\v1.5\CQ_McmConfigScript.pex" `
  --branch "v2.0|v2.0 Remake|path\to\v2.0\CompanionQuestMod.esp|path\to\v2.0\CQ_McmConfigScript.pex"
```

### `import` — Import or Refresh a Container with 4-Way Diffing
```powershell
.\ModLocalizationWorkbench.exe import `
  --proj workspace\companion-quest.locproj `
  --branch v2.0 `
  --file path\to\v2.1\CompanionQuestMod.esp
```

### `status` — Print JSON Branch Progress, State Facets, & QA Counts
```powershell
.\ModLocalizationWorkbench.exe status --proj workspace\companion-quest.locproj
```

### `review-ops` — Authorized Batch Review, Propagation, & QA
Supported `--action` values: `run-qa`, `propagate-same-source` (`--across-branches`, `--approve-propagated`), `accept-clean-ai`, `approve-qa-clean`, `copy-source-approve`, `mark-needs-review` (with optional `--dry-run`, `--allow-approved`, `--record-sigs`, `--states`, `--qa-severities`, `--search`, `--search-mode`):
```powershell
.\ModLocalizationWorkbench.exe review-ops `
  --proj workspace\companion-quest.locproj `
  --branch v2.0 `
  --action accept-clean-ai
```

### `export-package` — Build a DSD + `.PEX` + FOMOD Release Package
```powershell
.\ModLocalizationWorkbench.exe export-package `
  --proj workspace\companion-quest.locproj `
  --out workspace\release-build `
  --name "Companion Quest Mod - Spanish (DSD)" `
  --author "Translator" `
  --version "2.0.0" `
  --pex-v1.5 path\to\v1.5\CQ_McmConfigScript.pex `
  --pex-v2.0 path\to\v2.0\CQ_McmConfigScript.pex
```

### `mcp-call` — Inspect or Invoke Built-In MCP Tools One-Shot from CLI
```powershell
.\ModLocalizationWorkbench.exe mcp-call --list-tools

.\ModLocalizationWorkbench.exe mcp-call `
  --proj workspace\companion-quest.locproj `
  --tool get_active_selection

.\ModLocalizationWorkbench.exe mcp-call `
  --proj workspace\companion-quest.locproj `
  --tool get_untranslated_batch `
  --args "{\"onlyQueuedForMcp\":true,\"limit\":25}"
```
*(You can also pass `--args-file payload.json` to avoid shell quoting issues, and `--workspace-state <path>` to override `workspace.state.json` resolution.)*

### `mcp-serve` — Built-In 14-Tool MCP `stdio` Server
```powershell
.\ModLocalizationWorkbench.exe mcp-serve --proj workspace\companion-quest.locproj
```

---

## 3. Outbound AI Runtimes vs. Inbound MCP Agents

AI is **100% optional** and disabled by default. Opening **AI / MCP** in the top bar separates the two connection directions clearly:

### 3.1 Tab 1: Outbound AI Runtimes *(Workbench Calls Model)*

| Connection Mode | Target / Discovery | Behavior |
| :--- | :--- | :--- |
| **HTTP / Local Server** | `localhost:1234` (LM Studio), `localhost:11434` (Ollama), `:8080`, `GEMINI_API_KEY`, `OPENAI_API_KEY` | Auto-discovers loaded models, injects active glossary + `N5` `.locdict` `canonicalTerms`, and enforces structured JSON Schema outputs. |
| **CLI Agent Subprocess** | `ollama`, `gemini`, `claude`, `codex`, `llm`, or custom command | Pipes context + glossary prompt over UTF-8 `stdin`/`stdout` and stages QA-checked proposals into `ai_candidates`. |
| **Outbound MCP Client (`stdio`)** | External MCP tool server (`node`, `python`, `uvx`, `.mcp.json`) | Probes tools via `initialize` + `tools/list` and invokes the selected external translation tool. |

### 3.2 Tab 2: Inbound MCP Server *(Antigravity / Claude Desktop / Cursor Calls Workbench)*

<p align="center">
  <img src="assets/workbench-inbound-mcp.png" alt="Inbound MCP Server Configuration Modal showing Antigravity/Claude/Cursor Snippets and Queued Units" width="100%">
</p>

```mermaid
sequenceDiagram
    actor User as "Mod Translator (Desktop UI)"
    participant UI as "Workbench (workspace.state.json + WAL)"
    participant MCP as "ModLocalizationWorkbench.exe mcp-serve"
    participant Agent as "IDE Agent (Antigravity / Claude / Cursor)"

    User->>UI: "Select row or click Queue MCP / Copy MCP Ref"
    Agent->>MCP: "get_active_selection / get_untranslated_batch(onlyQueuedForMcp=true)"
    MCP-->>Agent: "Context + Speaker/Quest + N5 canonicalTerms + Glossary"
    Agent->>MCP: "validate_translation_qa(unitId, candidateText)"
    Agent->>MCP: "submit_translation_candidates(items, clearQueueFlag=true)"
    MCP->>UI: "Stages PENDING_REVIEW into ai_candidates (HITL_GUARD safe)"
    UI-->>User: "Hot-reloads candidate badge in Inspector for 1-click Accept"
```

External IDE agents spawn `ModLocalizationWorkbench.exe mcp-serve --proj <path.locproj>` while you keep the `.locproj` open in the desktop GUI:

1. Open **AI / MCP → Connect External Agent (Inbound MCP)**.
2. Choose **Antigravity**, **Claude Desktop**, or **Cursor** to copy a ready-to-paste `mcpServers` JSON block — or click **Write Antigravity MCP Config** to register the active `.locproj` directly into Antigravity's `mcp_config.json`.
3. **Interactive Live Selection & Queue Workflow:**
   * Select any row (or check multiple rows) in the grid and ask your IDE agent: *"Call `get_active_selection` and translate the string I'm looking at."*
   * Or mark specific rows via **Queue MCP** (in the grid toolbar, right-click menu, or editor bar) and ask your agent: *"Fetch `get_untranslated_batch` with `onlyQueuedForMcp: true`, validate with `validate_translation_qa`, and stage via `submit_translation_candidates`."*
   * Or click **Copy MCP Ref** to paste a self-contained context prompt (`unitId`, `formKey`, speaker, source text, and MCP tool instructions) into any chat window.
4. As soon as the agent calls `submit_translation_candidates`, `queued_for_mcp` clears automatically and the desktop Workbench hot-reloads the new `PENDING_REVIEW` badges via SQLite WAL polling — while `HITL_GUARD` guarantees `APPROVED` and `LOCKED` translations are never overwritten.
