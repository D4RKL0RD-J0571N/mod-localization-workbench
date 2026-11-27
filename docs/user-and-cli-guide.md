# User, CLI, & AI Provider Guide

> **Navigation:** [Project README](../README.md) · [Architecture & HITL](architecture.md) · [Binary Formats & Contracts](binary-formats-and-contracts.md) · [SQLite Schema](database-schema.md)

---

## 1. Desktop Workbench Workflow

### Launching the App
1. Build the React frontend once (`cd src/ui-workbench && npm install && npm run build`).
2. Run `launch-workbench.cmd` (or `dotnet run --project src/ModTranslator.Host.Desktop -c Release -- path/to/project.locproj`).
3. If no path argument is supplied, `ModTranslator.Host.Desktop` automatically opens the newest `*.locproj` file found under `workspace/`.

### Editing, Protected Tag Pills, & Review Controls
* **FTS5 Search:** Type into the grid search box to search across English source, translated target, `EDID`, and reviewer comments simultaneously.
* **Protected Token Pills:** CodeMirror 6 automatically locks `<Alias=...>`, `<Global=...>`, `<mag>`, `<dur>`, `<bur>`, `[pagebreak]`, `%s`, `%d`, `%.1f`, and `\n` into atomic chips so partial cursor edits cannot corrupt Bethesda tags. Click the `+ <Token>` buttons above the editor to insert any missing source tag at the cursor.
* **Save / Approve / Lock:**
  * **Save:** Persists target text and comment as `HUMAN_EDITED` and runs `DeterministicQaLinter`.
  * **Approve:** Transitions to `APPROVED` (blocked automatically if any `ERROR`-level QA finding exists) and updates `translation_memory`.
  * **Lock:** Transitions to `LOCKED` so future batch operations or imports never overwrite the phrasing.
* **Texture Assets View:** Click **Texture Assets** in the top bar to track transcription, translation, and spellcheck approval for rasterized `.DDS` or `.PNG` textures before re-rendering image files.

---

## 2. `ModTranslator.Cli` Command Reference

### `inspect` — Audit an `.ESP`/`.ESM`/`.ESL` or `.PEX` Binary
Displays record counts, `TES4` masters, `SHA-256` prefix, or `.PEX` 3-tier safety counts (`T1` UI-safe, `T2` review-gated, `T3` structural-locked):

```powershell
dotnet run --project src/ModTranslator.Cli -c Release -- inspect path/to/Plugin.esp
dotnet run --project src/ModTranslator.Cli -c Release -- inspect path/to/McmConfigScript.pex
```

### `bootstrap` — Create a Multi-Branch `.locproj` Workspace
Imports one or more upstream plugin/script branches (`slug|displayName|espPath[|pexPath]`), optionally hydrates legacy translations from an older translated `.esp` by canonical `FormKey`, and runs full deterministic QA across all branches:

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
Exports approved/edited strings into branch-isolated **Dynamic String Distributor (DSD)** JSON folders, patches allowlisted `.PEX` MCM scripts (only when Tier-1 strings were translated and upstream `SHA-256` matches), and generates valid UTF-8 `fomod/info.xml` and `fomod/ModuleConfig.xml`:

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

---

## 3. Optional AI Batch Provider Setup

AI is **100% optional** and disabled by default. When opened via **AI Batch**, every job requires a **Pre-Flight Estimate** review before dispatching requests, and outputs land strictly in `ai_candidates` for human review.

| Provider | Endpoint URL | Notes |
| :--- | :--- | :--- |
| **LM Studio (Local)** | `http://localhost:1234/v1` | Ideal for 4B–26B local instruct models (e.g., `qwen2.5-14b-instruct` on 12 GB VRAM). Enable OpenAI-compatible Local Server; JSON Schema structured output is enforced automatically. |
| **Ollama (Local)** | `http://localhost:11434/v1` | Uses Ollama's OpenAI-compatible `/v1/chat/completions` endpoint with structured JSON schema formatting. |
| **Google Gemini** | `https://generativelanguage.googleapis.com/v1beta` | Uses Gemini `generateContent` with `responseSchema` generated via `.NET 9` `JsonSchemaExporter`. Requires an API key. |
| **OpenAI-Compatible** | Custom HTTPS URL | Any API implementing `/v1/chat/completions` + `response_format: { type: "json_schema" }`. |
