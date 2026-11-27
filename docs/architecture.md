# Architecture, UI/UX, HITL Workflow, & QA Specification

> **Navigation:** [Project README](../README.md) · [Binary Formats & Contracts](binary-formats-and-contracts.md) · [SQLite Schema](database-schema.md) · [User & CLI Guide](user-and-cli-guide.md)

---

## 1. Architectural Decisions & Design Principles

| # | Domain | Decision | Engineering Rationale |
| :--- | :--- | :--- | :--- |
| **D1** | **Game Scope** | **Skyrim SE/AE (`skyrimse`) in v1**, behind game-agnostic `game_id` & canonical `FormKey` interfaces | Delivers deep Skyrim SE relational context (`NPC_`, `VTYP`, `DIAL`, `QUST`, `MGEF`, `.FUZ`) immediately while keeping persistence and exchange layers extensible to other Bethesda titles. |
| **D2** | **Host & UI Stack** | **Unified `.NET 9` (`net9.0-windows`) Desktop Host** (`WPF` + `WebView2`) + **TypeScript / React 18 / TanStack Virtual / CodeMirror 6** | Eliminates cross-process IPC serialization overhead for live relational context queries and leverages `.NET 9` `JsonSchemaExporter`, `SearchValues<string>`, and `Task.WhenEach`. |
| **D3** | **Binary Engine** | **100% Clean-Room `.NET 9` Binary Engine** | Implemented strictly from public format specifications with zero external game-parser dependencies. Untouched records use **Surgical Byte Passthrough** (`0-edit write == identical SHA-256`). |
| **D4** | **TM & Interop** | **Plugin-Pair (`EN.esp` + `ES.esp`) Harvester** + **`.locbundle.json`** + **W3C `.TMX`** | Recovers existing Nexus translations directly from paired `.esp` files by `(FormKey, RecordSig, SubrecordSig, Index)` without coupling project state to opaque third-party cache binaries. |
| **D5** | **Export Strategy** | **DSD-First Hybrid Profile** (DSD JSON + SHA-256-guarded `.PEX` patch + `Interface/Translations` + FOMOD) + **Secondary Surgical `.ESP`/`.STRINGS`** | Prevents plugin overwrites so upstream `ESM` flags, master lists, quest properties, and save-game FormIDs stay intact while still localizing hardcoded `.PEX` MCM scripts safely. |
| **D6** | **UI Aesthetic** | **"Grounded Studio Workbench"** (matte dark & warm-paper themes, `1px` borders, tabular numerals) | Engineered for multi-hour editorial focus with crisp typography and muted semantic pills; zero decorative neon or glassmorphism. |

---

## 2. Clean-Architecture `.NET 9` Module Topology

Dependencies flow strictly inward toward `ModTranslator.Domain`:

| Assembly | Responsibilities | Key Dependencies |
| :--- | :--- | :--- |
| **`ModTranslator.Domain`** | Canonical `FormKey`, HITL transition validator, 4-way diff classifier, deterministic QA linter, domain DTOs | `System.Text.Encoding.CodePages` |
| **`ModTranslator.Binary.Bethesda`** | Clean-room `ESP`/`ESM`/`ESL` TLV walker & surgical writer; `configs/*.json` registries; `VMAD` v4/v5; `.STRINGS`/`.DLSTRINGS`/`.ILSTRINGS`; `ContextGraphBuilder`; 3-tier `PexCallSiteAnalyzer`; `.BSA` v104/v105 (LZ4); `.FUZ` duration reader | `ModTranslator.Domain` |
| **`ModTranslator.Formats.Exchange`** | `DsdJsonExporter`, `PluginPairHarvester`, SkyUI `*_LANG.txt` (UTF-16LE BOM), W3C `.TMX`, `.locbundle.json`, `FomodManifestBuilder`, `ReleasePackageExporter` | `Domain`, `Binary.Bethesda` |
| **`ModTranslator.Persistence.Sqlite`** | `.locproj` WAL connection/schema initializer, FTS5 full-text search, trigram fuzzy TM, immutable `revision_log`, `HITL_GUARD` triggers, glossary & asset task stores | `Microsoft.Data.Sqlite`, `Domain` |
| **`ModTranslator.AiGateway`** | Optional provider adapters (`LM Studio`, `Ollama`, `Gemini`, `OpenAI-compatible`), ` dials/qust` context batching, `SearchValues<string>` active glossary slicing, `JsonSchemaExporter` schemas, pre-flight estimation | `ModTranslator.Domain` |
| **`ModTranslator.Host.Desktop`** | WPF/WebView2 desktop host, DWM dark titlebar, `JsonRpcDispatcher`, background AI progress notifications, headless `--smoke-check` mode | `Microsoft.Web.WebView2`, all core libraries |
| **`ModTranslator.Cli`** | Standalone CLI (`inspect`, `bootstrap`, `export-package`) | All core libraries |

---

## 3. UI/UX Specification: "Grounded Studio Workbench"

### 3.1 Color & Typography Tokens

| Token Role | Dark Theme (`[data-theme="dark"]`, Default) | Paper Theme (`[data-theme="paper"]`) |
| :--- | :--- | :--- |
| **Canvas / Shell** | `#16181D` | `#F6F6F4` |
| **Panel / Surface** | `#1E2026` / `#23262E` | `#FFFFFF` / `#F0F0EC` |
| **Hairline Borders** | `#2D313B` / `#3B414E` (`1px solid`) | `#DCDCD6` / `#C7C7BF` (`1px solid`) |
| **Primary / Muted Ink** | `#E6E8EE` / `#9AA1B2` | `#1B1D22` / `#5D6472` |
| **Primary Focus Accent** | `#3B82F6` | `#2563EB` |
| **Engine Tag Token Chip** | `#273244` bg / `#3B5275` border / `#93C5FD` ink | `#E7EEFB` bg / `#B6CDF7` border / `#1D4ED8` ink |

* **Typography:** `Inter` / `Segoe UI Variable` for prose; `JetBrains Mono` with `font-variant-numeric: tabular-nums` for `FormKey`s, byte budgets, and CPS timing metrics.

### 3.2 Four-Pane Workspace Layout

1. **Top Command Strip:** Project open button, Branch switcher (`v1.5`, `v2.0`) with live completion percentage, `Sync Branches`, `Run QA`, `AI Batch`, `Export Build`, `Texture Assets` view switcher, and `Dark / Paper` theme toggle.
2. **Left Filter Rail:** Dynamic list of imported `Source Containers`, HITL workflow state counts, Upstream Diff buckets (`Source Modified`, `Added`, `Unchanged`), QA Severity counters (`Errors`, `Warnings`), and Record Signature quick-filters (`INFO`, `DIAL`, `QUST`, `BOOK`, `ARMO`, `SPEL`, `MGEF`, `NPC_`, `MESG`, `PEX_`).
3. **Center Virtualized Grid + Dual CodeMirror 6 Editor:**
   * `@tanstack/react-virtual` row virtualization handles `100,000+` units smoothly with FTS5 search.
   * **CodeMirror 6 `ProtectedTagEditor`** renders `<Alias=...>`, `<Global=...>`, `<mag>`, `<dur>`, `<bur>`, `[pagebreak]`, `%s`, `%d`, `%.1f`, and `\n` as atomic, non-breakable inline pills (`EditorView.atomicRanges`) with one-click insertion buttons.
   * When `upstream_diff_status = SOURCE_MODIFIED`, the source pane highlights `previous_source_text` vs current `source_text` inline.
4. **Right Context, TM/AI, & Audit Inspector:**
   * **Context Tab:** Speaker `NPC_` profile (`displayName`, `gender`, `edid`), owning `QUST` & `DIAL` topic title, surrounding dialogue conversation thread, `.PEX` call-site proof, and subtitle CPS pacing (`chars/sec` against `.FUZ` duration or `Fuz Ro D-oh` silent formula).
   * **TM & AI Tab:** Pending `ai_candidates` with QA pass/fail status and explicit `Accept & Approve` / `Reject` buttons, plus offline trigram TM matches.
   * **QA & Audit Tab:** Per-unit deterministic QA issues and chronological `revision_log` entries.

---

## 4. HITL 6-State Machine, 4-Way Diff, & QA Linter

### 4.1 Workflow States & Immutability Rules

```mermaid
stateDiagram-v2
    [*] --> UNTRANSLATED : "Import Source Unit"
    UNTRANSLATED --> MT_SUGGESTED : "Human Applies AI Suggestion"
    UNTRANSLATED --> HUMAN_EDITED : "Human Saves Translation"
    UNTRANSLATED --> APPROVED : "Exact Trusted Match / Direct Approve"
    MT_SUGGESTED --> HUMAN_EDITED : "Human Edits Text"
    MT_SUGGESTED --> APPROVED : "Human Approves (QA != ERROR)"
    NEEDS_REVIEW --> HUMAN_EDITED : "Human Resolves Source Change"
    NEEDS_REVIEW --> APPROVED : "Human Confirms Existing Target"
    HUMAN_EDITED --> APPROVED : "Human Approves (QA != ERROR)"
    APPROVED --> LOCKED : "Maintainer Locks Unit"
    APPROVED --> NEEDS_REVIEW : "Upstream Source Modified"
    APPROVED --> HUMAN_EDITED : "Human Reopens Unit"
    LOCKED --> APPROVED : "Human Unlocks Unit"
    LOCKED --> NEEDS_REVIEW : "Upstream Source Modified (Target Preserved)"
```

* **Storage-Level Protection:** `AiBatchCoordinator` writes exclusively to `ai_candidates` using `ActorKind.AiGateway` (`allow_protected_edit = 0`). SQLite `BEFORE UPDATE` triggers abort any attempt to mutate `APPROVED` or `LOCKED` rows from non-human actors.

### 4.2 4-Way Upstream Update Diff

| Status | Condition | Target & State Transition |
| :--- | :--- | :--- |
| **`UNCHANGED`** | `new_source_hash == old_source_hash` | Keeps `target_text`, `hitl_state`, and `reviewer_comment` intact. |
| **`SOURCE_MODIFIED`** | `new_source_hash != old_source_hash` | Stores old source in `previous_source_text`, preserves `target_text`, transitions `APPROVED`/`LOCKED`/`HUMAN_EDITED` → `NEEDS_REVIEW`. |
| **`ADDED`** | New `stable_unit_key` | Inserted as `UNTRANSLATED` ready for TM or cross-branch sync. |
| **`REMOVED`** | Missing from new upstream file | Soft-marked `REMOVED` without deleting `translation_memory` history. |

### 4.3 Deterministic QA Rules (`DeterministicQaLinter`)

| Rule Code | Severity | Scope | Deterministic Check |
| :--- | :--- | :--- | :--- |
| **`QA_TAG_PARITY`** | `ERROR` | All | Multiset of `<Alias=...>`, `<Global=...>`, `<mag>`, `<dur>`, `<bur>`, `<font...>`, `[pagebreak]`, `%s`/`%d`/`%.1f`, and `\n` must match between source and target. |
| **`QA_NON_NULL_GUARD`** | `ERROR` | `INFO:NAM1`, `INFO:RNAM` | Non-empty source dialogue/prompt strings cannot export as empty zero-byte strings. |
| **`QA_BYTE_CAP_ESP`** | `WARN` | `ESP` / `STRINGS` | Flags payloads exceeding `65,520` bytes requiring `XXXX` subrecord framing or DSD JSON. |
| **`QA_BYTE_CAP_PEX`** | `ERROR` | `PEX` | Enforces `<= 36,863` (`0x8FFF`) UTF-8 bytes per compiled Papyrus string-table slot. |
| **`QA_ENCODING_COMPAT`** | `INFO` | Non-PEX | Flags characters outside `Windows-1252` when targeting legacy non-UTF-8 plugin builds. |
| **`QA_PEX_TIER_GUARD`** | `ERROR` | `PEX` | Blocks any modification to `TIER_3_STRUCTURAL_LOCKED` Papyrus literals. |
| **`QA_GLOSSARY_DNT`** | `WARN` | All | Verifies `DO_NOT_TRANSLATE` terms remain present and `FORBIDDEN` terms do not appear. |
| **`QA_SUBTITLE_PACING`** | `WARN` | `INFO:NAM1` | Checks reading speed (`> 22 CPS` warning) against `.FUZ` duration or `max(2.0s, en_chars / 15)` silent timing. |
