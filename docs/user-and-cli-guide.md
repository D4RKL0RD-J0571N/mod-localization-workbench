# User, CLI, & AI / MCP Provider Guide

> **Navigation:** [Project README](../README.md) · [Architecture & HITL](architecture.md) · [Binary Formats & Contracts](binary-formats-and-contracts.md) · [SQLite Schema](database-schema.md)

---

## 1. Desktop Workbench Workflow

### Launching & Managing Projects
1. Build the React frontend once (`cd src/ui-workbench && npm install && npm run build`).
2. Run `launch-workbench.cmd` (or `dotnet run --project src/ModTranslator.Host.Desktop -c Release -- path/to/project.locproj`).
3. Inside **Data Ops → Project & Files**, you can create a new `.locproj`, add branches, import `.esp`/`.esm`/`.esl`/`.pex`/`.txt` files, hydrate legacy translated plugins, remove containers, or run `FTS5 rebuild + VACUUM`.

### Search, Rich Filtering, & Data Operations
* **Multi-Mode Search (`Enter` to run, `Esc` to clear):**
  * **Modes:** `Smart` (token-all substring matching across Unicode text), `Substring`, `Exact`, `Regex` (250 ms safe timeout), and `FTS5` (automatically sanitized so punctuation and `<Alias=...>` tags never throw query errors).
  * **Scopes:** `All`, `Source`, `Target`, `FormKey / EDID` (searches FormKey hex, `EDID`, `StableUnitKey`, and `Rec:Sub`), or `Notes`.
* **Dynamic Filters:** Filter by container, HITL state, target status (`Empty`, `Has Target Text`, `Same as Source`, `Contains Engine Tags`, `Has AI Candidates`), upstream diff, QA severity, PEX safety tier, and dynamically counted record types (`INFO`, `DIAL`, `QUST`, `BOOK`, etc.).
* **Batch & Single Data Operations (`Data Ops`):**
  * **Find & Replace:** Plain or regex replacement over checked rows or current filter with tag-parity protection and dry-run diff preview.
  * **Clean & Bulk State:** Tag-safe whitespace trimming/collapsing, `CRLF → LF`, typography normalization, clearing `Target == Source`, approving QA-clean rows, accepting QA-clean AI candidates, locking/unlocking, and resetting to untranslated.
  * **Glossary CRUD:** Add, edit, delete, or bulk-import TSV/CSV terminology rules directly in the UI.
* **Protected Tag Editor (`Ctrl+S` Save, `Ctrl+Enter` Approve & Next):** Lock/Unlock toggle, Copy Source, Clean, Clear, and Needs Review actions with atomic Bethesda tag pills.

---

## 2. `ModTranslator.Cli` Command Reference

### `inspect` — Audit an `.ESP`/`.ESM`/`.ESL` or `.PEX` Binary
```powershell
dotnet run --project src/ModTranslator.Cli -c Release -- inspect path/to/Plugin.esp
dotnet run --project src/ModTranslator.Cli -c Release -- inspect path/to/McmConfigScript.pex
```

### `bootstrap` — Create a Multi-Branch `.locproj` Workspace
```powershell
dotnet run --project src/ModTranslator.Cli -c Release -- bootstrap `
  --out workspace/companion-quest.locproj `
  --id companion-quest-es `
  --name "Companion Quest Mod - Spanish" `
  --locale es `
  --legacy-esp path/to/v1_translated/CompanionQuestMod.esp `
  --branch "v1.5|v1.5 Stable|path/to/v1.5/CompanionQuestMod.esp|path/to/v1.5/CQ_McmConfigScript.pex" `
  --branch "v2.0|v2.0 Remake|path/to/v2.0/CompanionQuestMod.esp|path/to/v2.0/CQ_McmConfigScript.pex"
```

### `export-package` — Build a DSD + `.PEX` + FOMOD Release Package
```powershell
dotnet run --project src/ModTranslator.Cli -c Release -- export-package `
  --proj workspace/companion-quest.locproj `
  --out workspace/release-build `
  --name "Companion Quest Mod - Spanish (DSD)" `
  --author "Translator" `
  --version "2.0.0" `
  --pex-v1.5 path/to/v1.5/CQ_McmConfigScript.pex `
  --pex-v2.0 path/to/v2.0/CQ_McmConfigScript.pex
```

### `mcp-serve` — Built-in MCP `stdio` Server for External AI Agents
Exposes `get_project_summary`, `search_units`, `get_unit_context`, `list_glossary`, `validate_translation_qa`, and guarded `submit_translation_candidates` over JSON-RPC 2.0 `stdio`:

```powershell
dotnet run --project src/ModTranslator.Cli -c Release -- mcp-serve --proj workspace/companion-quest.locproj
```

---

## 3. Dynamic AI, CLI, & MCP Connection Setup

AI is **100% optional** and disabled by default. Opening **AI / MCP** automatically scans local ports, `PATH` executables, environment API keys (`GEMINI_API_KEY`, `OPENAI_API_KEY`), and `.mcp.json`:

| Connection Mode | Target / Discovery | Behavior |
| :--- | :--- | :--- |
| **HTTP / Local Server** | `localhost:1234` (LM Studio), `localhost:11434` (Ollama), `:8080`, Gemini, OpenAI | Auto-populates live loaded models and uses structured JSON Schema outputs. |
| **CLI Agent Subprocess** | `ollama`, `gemini`, `claude`, `codex`, `llm`, or custom command | Pipes context + glossary prompt cleanly over UTF-8 `stdin`/`stdout` with JSON extraction. |
| **MCP Client (`stdio`)** | Any external MCP command (`node`, `python`, `uvx`, `.mcp.json`) | Probes tools live via `initialize` + `tools/list` and executes selected translation tool. |
| **Expose MCP Server** | Built-in `ModTranslator.Cli mcp-serve` | Generates a ready-to-paste MCP JSON config pointing external coding/AI assistants at your `.locproj` while `HITL_GUARD` prevents mutating `APPROVED` or `LOCKED` rows. |
