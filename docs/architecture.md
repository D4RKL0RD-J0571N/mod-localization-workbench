# Core Architecture, UI/UX, HITL Workflow, & QA Specification

> **Navigation:** [Project README](../README.md) · [Suite v2 Architecture](architecture-suite-v2.md) · [Binary Formats & Contracts](binary-formats-and-contracts.md) · [SQLite Schema](database-schema.md) · [User & CLI Guide](user-and-cli-guide.md)

---

## 1. Architectural Decisions & Design Principles

| # | Domain | Decision | Engineering Rationale |
| :--- | :--- | :--- | :--- |
| **D1** | **Game Scope** | **Skyrim SE/AE (`skyrimse`) first**, behind pluggable `IGameFormatPlugin`, `IArchivePlugin`, `game_id`, & canonical `FormKey` contracts | Delivers deep Skyrim SE relational context (`NPC_`, `VTYP`, `DIAL`, `QUST`, `MGEF`, `.FUZ`/`.XWM`, `BOOK`) while keeping persistence, dictionary, and exchange layers extensible via `configs/*.json`. |
| **D2** | **Unified Single-File Host** | **Single `.NET 9` (`net9.0-windows`) Executable (`ModLocalizationWorkbench.exe`)** with custom `EntryPoint.Main` pre-WPF CLI/MCP router + embedded `wwwroot/` WebView2 UI | Eliminates loose DLL/`wwwroot/` clutter, runs headless CLI & `mcp-serve` over unbuffered UTF-8 `stdio` without instantiating WPF `Application`/`Dispatcher`, and drives the desktop IDE in-process. |
| **D3** | **Binary & Audio Engine** | **100% Clean-Room `.NET 9` Binary & Media Foundation Engine** | Implemented strictly from public format specifications with zero third-party Bethesda parser libraries. Untouched records use **Surgical Byte Passthrough** (`0-edit write == identical SHA-256`), and `.FUZ`/`.XWM` voice files decode natively via Windows `IMFTransform`. |
| **D4** | **Knowledge & Interop** | **Portable `.locdict` (`N1`–`N6` Cascade)** + **Plugin-Pair Harvester** + **`.locbundle.json`** + **W3C `.TMX`** | Combines 1-click vanilla/DLC `.BSA` harvesting and community dictionaries with non-destructive `N5` terminology chips and `N6` LLM/MCP prompt grounding. |
| **D5** | **Export Strategy** | **DSD-First Hybrid Profile** (DSD JSON + SHA-256-guarded `.PEX` patch + `Interface/Translations` + FOMOD/JSON/XML) + **Secondary Surgical `.ESP`/`.STRINGS`** | Prevents plugin overwrites so upstream `ESM` flags, master lists, quest properties, and save-game FormIDs stay intact while localizing `.PEX` MCM scripts and structured mod files safely. |
| **D6** | **UI Aesthetic & Ergonomics** | **"Grounded Studio Workbench"** (5 matte themes, `dockview-react` IDE workspace, `BroadcastChannel` pop-out sync, community JSON i18n) | Engineered for multi-hour editorial focus with tabular numerals, customizable density/fonts/accent colors, saved layout perspectives, and multi-monitor support without duplicate C# RPC bridges. |

---

## 2. Clean-Architecture `.NET 9` Module Topology

Dependencies flow strictly inward toward `ModTranslator.Domain`:

| Assembly | Responsibilities | Key Dependencies |
| :--- | :--- | :--- |
| **`ModTranslator.Domain`** | Canonical `FormKey`, 6-state HITL transition validator, 4-way diff classifier, `.locdict` `SemanticDomain` & `N1`–`N6` cascade models, `IGameFormatPlugin` / `IArchivePlugin` contracts, deterministic QA linter | `System.Text.Encoding.CodePages` |
| **`ModTranslator.Binary.Bethesda`** | Clean-room `ESP`/`ESM`/`ESL` TLV walker & surgical writer; `configs/*.json` registries (disk override + embedded resource fallback); `VMAD` v4/v5; `.STRINGS`/`.DLSTRINGS`/`.ILSTRINGS`; `ContextGraphBuilder`; 3-tier `PexCallSiteAnalyzer` & `PexSurgicalPatcher`; `.BSA` v104/v105 (`Lz4FrameDecoder` + `BsaArchivePlugin`); `BaseGameStringsHarvester`; `.FUZ`/`.XWM`/`.WAV` `FuzAudioReader`, `XwmaToWavTranscoder` (Windows Media Foundation), & `VoiceFileLocator` | `ModTranslator.Domain` |
| **`ModTranslator.Formats.Exchange`** | `DsdJsonExporter` & `DsdJsonImporter`, `PluginPairHarvester`, SkyUI `*_LANG.txt` (UTF-16LE BOM), `FomodXmlFormatPlugin` & `FomodManifestBuilder`, `StructuredJsonXmlFormatPlugin` (MCM Helper, Description Framework, generic JSON/XML), W3C `.TMX`, `.locbundle.json`, `ReleasePackageExporter` | `Domain`, `Binary.Bethesda` |
| **`ModTranslator.Persistence.Sqlite`** | `.locproj` WAL `SchemaInitializer` & `LocProjStore`, FTS5 full-text & trigram fuzzy TM, `HITL_GUARD` & `AUDIT_IMMUTABLE` triggers, persistent MCP queue (`queued_for_mcp`), `rereading_text`, `.locdict` `LocDictStore` & `StackedDictionaryMatcher`, `ConsistencyAuditService`, `ReplacementMatrixEngine`, shared `AppDataPaths` | `Microsoft.Data.Sqlite`, `Domain` |
| **`ModTranslator.AiGateway`** | Outbound provider auto-detection & adapters (`LM Studio`, `Ollama`, `Gemini`, `OpenAI-compatible`, CLI agents, external MCP `stdio` servers), `DIAL`/`QUST` context batching, `N5`→`N6` canonical term injection, `JsonSchemaExporter` structured schemas, pre-flight estimation | `ModTranslator.Domain` |
| **`ModTranslator.Cli`** | Headless CLI (`version`, `inspect`, `bootstrap`, `import`, `status`, `review-ops`, `export-package`, `mcp-call`, `mcp-serve`) and 14-tool `LocProjMcpServer` (`stdio` JSON-RPC 2.0 + `Content-Length` / newline framing) | `Domain`, `Binary.Bethesda`, `Formats.Exchange`, `Persistence.Sqlite`, `AiGateway` |
| **`ModTranslator.Host.Desktop`** | Unified `ModLocalizationWorkbench.exe` (`EntryPoint.Main` pre-WPF CLI/MCP router, WPF/WebView2 shell, `EmbeddedWebAssetProvider` serving `https://workbench.local/`, `JsonRpcDispatcher`, `WorkspaceSessionStore`, `AppSettingsStore`, `AppLocaleRegistry`, 1.5s WAL `ai_candidates` watermark poller, `--smoke-check`) | `Microsoft.Web.WebView2`, `ModTranslator.Cli`, all core libraries |

---

## 3. UI/UX Specification: "Grounded Studio Workbench"

### 3.1 Themes, Personalization, & Community i18n

| Theme ID (`data-theme`) | Palette Character | Primary Surfaces | Default Accent |
| :--- | :--- | :--- | :--- |
| **`dark`** *(Default)* | Matte slate studio dark | `#16181D` canvas · `#1E2026` panel · `#2D313B` border | `#3B82F6` |
| **`paper`** | High-contrast warm editorial paper | `#F6F6F4` canvas · `#FFFFFF` panel · `#DCDCD6` border | `#2563EB` |
| **`nordic`** | Cool polar slate inspired by northern skies | `#1B2028` canvas · `#232A34` panel · `#333D4B` border | `#5E9EF2` |
| **`obsidian`** | Deep high-contrast OLED charcoal | `#0E1014` canvas · `#15181F` panel · `#252A35` border | `#60A5FA` |
| **`parchment`** | Soft sepia manuscript tones for long book/dialogue review | `#F2ECE1` canvas · `#FAF6EE` panel · `#D8CEBE` border | `#8B5E34` |

* **Live Personalization (`data/settings.json`):** Custom accent hex override (`--accent`), configurable UI & monospace font stacks (`Inter` / `Segoe UI Variable` + `JetBrains Mono` with `font-variant-numeric: tabular-nums`), adjustable grid row height (`26px`–`42px`), and UI scale.
* **Community UI Localization (`locales/*.json`):** Built-in English (`en`) and Spanish (`es`), plus runtime JSON locale packs managed via `AppLocaleRegistry` without recompiling (see [Translating the App UI](translating-the-app.md)).

### 3.2 Modular `dockview-react` IDE Workspace

<p align="center">
  <img src="assets/workbench-dark-ide.png" alt="Dark Dockview IDE Workspace with Voice Audio Player and Protected Tag Editor" width="100%">
</p>

The workspace is hosted inside `WorkbenchDockHost` with 7 dockable, tabbable, and pop-out-capable panels:

1. **`filters-rail` (Left Filter Rail):** Branch & Multi-Mod container scope, HITL state facets, Target Presence (`Empty`, `Translated`, `Same as Source`, `Has Tags`, `Has Pending AI`, `Queued for MCP`), Upstream Diff buckets, QA Severity counters, PEX safety tiers, and dynamic Record Signature pills.
2. **`unit-grid` (Center Virtualized Grid):** `@tanstack/react-virtual` spreadsheet supporting `100,000+` units, multi-mod container tabs (`All Mods` + per-file tabs), optional Side-by-Side **Rereading** comparison column (`rereading_text`), checkbox multi-select, right-click context menu (`Approve`, `Queue for MCP Agent`, `Copy MCP Unit Reference`, `Propagate`, `Lock`), and keyboard navigation.
3. **`tag-editor` (Protected Tag Editor):** Dual source/target CodeMirror 6 editor rendering `<Alias=...>`, `<Global=...>`, `<mag>`, `<dur>`, `<bur>`, `<font...>`, `[pagebreak]`, `%s`/`%d`/`%.1f`, and `\n` as atomic pills (`EditorView.atomicRanges`), paired with the **`N5` `SubSegmentHintBar`** (clickable canonical term chips with confidence/entropy badges), Rereading diff/adopt banner, and `Queue MCP` / `Copy MCP Ref` actions.
4. **`context-inspector` (Context, Audio, TM/AI, & Audit Inspector):**
   * **Context & Voice Audio:** Speaker `NPC_` profile (`displayName`, `gender`, `race`, `voiceType`), owning `QUST` & `DIAL` conversation thread, `.PEX` call-site proof, subtitle CPS pacing, and **`DialogueAudioPlayer`** (auto-resolving loose/`BSA` `.FUZ`/`.XWM`/`.WAV` voice lines into an interactive waveform player).
   * **TM & AI Candidates:** Pending `ai_candidates` (with live `host.projectExternallyUpdated` refresh when external MCP agents submit candidates) and offline trigram fuzzy TM hits.
   * **QA & Revision History:** Deterministic QA diagnostics and immutable `revision_log` timeline.
5. **`dictionary-panel` (Dictionary Manager):** Stacked `.locdict` priority ordering, 1-click Skyrim `Data/` + `.BSA` harvester, `.locproj` approved-history harvester, rigor presets (`Conservative`, `Balanced`, `Exploratory`), batch `N1`–`N4` cascade apply, FTS5 search, and `.locdict`/`.json`/`.tsv`/`.tmx` import/export.
6. **`consistency-panel` (Cross-Mod Consistency Auditor):** Detects `FormKey` and `Same-Domain Source Text` translation divergences across multiple plugins in a branch with 1-click `Unify` actions.
7. **`book-preview` (Skyrim Book & Note Preview):** XSS-safe parchment renderer for `BOOK:DESC`, `CNAM`, and `NOTE` units supporting `<font face/size/color>`, `<p align>`, `<b>`/`<i>`/`<u>`, `<img src='img://Textures/...'>` placeholders, and paginated `[pagebreak]` navigation with Source vs. Target toggle.

* **Saved Perspectives & Multi-Window Pop-Out:** 1-click layout presets (`Fast Translation`, `Review & QA`, `Multi-Mod & Dictionary`, `Consistency & Rules`) persisted per project UUID in `data/workspace.state.json` (alongside `selectedUnitId` and `checkedUnitIds`). Detached pop-out windows synchronize exclusively via `BroadcastChannel('mod-workbench-sync')` through the single primary C# `JsonRpcDispatcher`.

<p align="center">
  <img src="assets/workbench-book-parchment.png" alt="Parchment Theme with Live Skyrim Book Preview Dock Panel and Side-by-Side Rereading" width="100%">
</p>

### 3.3 Clean-Room Audio & Book Preview Dataflow

```mermaid
flowchart LR
    Unit["Selected INFO or BOOK Unit"] --> Route{"Record Signature?"}
    Route -->|"INFO Dialogue"| VLoc["VoiceFileLocator (Loose + .BSA Index)"]
    VLoc -->|".FUZ / .XWM / .WAV"| Fuz["FuzAudioReader (Strip LIP + RIFF)"]
    Fuz -->|"xWMA 0x0161 / 0x0162"| Mft["XwmaToWavTranscoder (Windows Media Foundation)"]
    Mft -->|"16-bit PCM WAV + Peaks"| AudioUI["DialogueAudioPlayer + CPS Pacing"]
    Route -->|"BOOK / NOTE"| Markup["skyrimBookMarkup.ts (XSS-Safe Parser)"]
    Markup -->|"<font> + <p align> + [pagebreak]"| BookUI["Parchment BookPreviewPanel"]
```

---

## 4. HITL 6-State Machine, 4-Way Diff, & QA Linter

### 4.1 Workflow States & Storage-Enforced Immutability

```mermaid
stateDiagram-v2
    [*] --> UNTRANSLATED : "Import Source Unit"
    UNTRANSLATED --> MT_SUGGESTED : "Dictionary N1-N4 Cascade / Apply Suggestion"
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

* **Storage-Level `HITL_GUARD`:** Both outbound `AiBatchCoordinator` jobs and inbound `LocProjMcpServer` (`submit_translation_candidates`) stage proposals exclusively into `ai_candidates` (`status = 'PENDING_REVIEW'`) without mutating `translation_units.target_text`. SQLite `BEFORE UPDATE` triggers (`trg_tu_protect_approved_locked`) abort any attempt to overwrite `APPROVED` or `LOCKED` rows when `session_actor_context.actor_kind = 'AI_GATEWAY'` or `allow_protected_edit = 0`.

### 4.2 4-Way Upstream Update Diff

| Status | Condition | Target & State Transition |
| :--- | :--- | :--- |
| **`UNCHANGED`** | `new_source_hash == old_source_hash` | Keeps `target_text`, `hitl_state`, `rereading_text`, and `reviewer_comment` intact. |
| **`SOURCE_MODIFIED`** | `new_source_hash != old_source_hash` | Stores old source in `previous_source_text`, preserves `target_text`, transitions `APPROVED`/`LOCKED`/`HUMAN_EDITED` → `NEEDS_REVIEW`. |
| **`ADDED`** | New `stable_unit_key` | Inserted as `UNTRANSLATED` ready for `.locdict` cascade, TM, or cross-branch sync. |
| **`REMOVED`** | Missing from new upstream file | Soft-marked `REMOVED` without deleting `translation_memory` history. |

### 4.3 Deterministic QA Rules (`DeterministicQaLinter`)

| Rule Code | Severity | Scope | Deterministic Check |
| :--- | :--- | :--- | :--- |
| **`QA_TAG_PARITY`** | `ERROR` | All | Multiset of `<Alias=...>`, `<Global=...>`, `<mag>`, `<dur>`, `<bur>`, `<font...>`, `[pagebreak]`, `%s`/`%d`/`%.1f`, `{0}`, and `\n` must match between source and target. |
| **`QA_NON_NULL_GUARD`** | `ERROR` | `INFO:NAM1`, `INFO:RNAM` | Non-empty source dialogue/prompt strings cannot export as empty zero-byte strings. |
| **`QA_BYTE_CAP_ESP`** | `WARN` | `ESP` / `STRINGS` | Flags payloads exceeding `65,520` bytes requiring `XXXX` subrecord framing or DSD JSON. |
| **`QA_BYTE_CAP_PEX`** | `ERROR` | `PEX` | Enforces `<= 36,863` (`0x8FFF`) UTF-8 bytes per compiled Papyrus string-table slot. |
| **`QA_ENCODING_COMPAT`** | `INFO` | Non-PEX | Flags characters outside `Windows-1252` when targeting legacy non-UTF-8 plugin builds. |
| **`QA_PEX_TIER_GUARD`** | `ERROR` | `PEX` | Blocks any modification to `TIER_3_STRUCTURAL_LOCKED` Papyrus literals. |
| **`QA_GLOSSARY_DNT`** | `WARN` | All | Verifies `DO_NOT_TRANSLATE` terms remain present and `FORBIDDEN` terms do not appear. |
| **`QA_SUBTITLE_PACING`** | `WARN` | `INFO:NAM1` | Checks reading speed (`> 22 CPS` warning) against `.FUZ`/`.XWM`/`.WAV` duration or `max(2.0s, en_chars / 15)` silent timing. |
