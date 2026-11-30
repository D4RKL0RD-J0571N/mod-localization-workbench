# Mod Localization Workbench — Suite v2 Technical Architecture Specification

> **Status:** Shipped in **`v0.4.0`** — Phases 0–3 (`.locdict` `N1`–`N6`, Multi-Mod & Consistency, Extended Formats, Dockview Perspectives & Pop-Out, Single-File `ModLocalizationWorkbench.exe`), Phase 4B Multimedia (`Book Preview` & Media Foundation `.FUZ/.XWM/.WAV` Voice Player), and Live Inbound MCP Selection & Persistent SQLite Queue (`get_active_selection`, `queued_for_mcp`, WAL hot-reload)  
> **Navigation:** [Project README](../README.md) · [Core Architecture](architecture.md) · [SQLite `.locproj` Schema](database-schema.md) · [Binary Formats & Contracts](binary-formats-and-contracts.md) · [User & CLI Guide](user-and-cli-guide.md) · [Translating the App](translating-the-app.md)

---

## 1. Executive Vision & Design Pillars

Suite v2 evolves **Mod Localization Workbench** from a single-project localization editor into a modular, community-extensible, IDE-grade localization suite combining **deterministic game-canon intelligence** with **human-in-the-loop (HITL) LLM/MCP orchestration**.

The existing clean-room `.NET 9` foundation already provides working binary codecs for `.BSA` (v104 ZLib / v105 LZ4), `.STRINGS`/`.DLSTRINGS`/`.ILSTRINGS`, `.ESP`/`.ESM`/`.ESL`, surgical `.PEX`, SQLite WAL + FTS5, and an in-process MCP server. Suite v2 builds cleanly on top of those primitives across six decoupled pillars:

| Pillar | Scope | Delivery Phase |
| :--- | :--- | :--- |
| **Pillar 1** | Clean external community folders (`locales/`, `dictionaries/`, `configs/`, `rules/`, `workspace/`) + deferred `PublishSingleFile` single-`.exe` packaging | Folders: Phase 1 · Single-`.exe`: **Phase 3** |
| **Pillar 2** | Portable `.locdict` community dictionary engine, 1-click base-game/DLC harvester, semantic domains, 6-level matching cascade (`N1`–`N6`), calibrated confidence/rigor, and automatic LLM/MCP term injection | **Phase 1** |
| **Pillar 3** | Multi-mod unified & per-file workflows, Cross-Mod Consistency Auditor, shareable Replacement Matrix (`rules/*.json`), and streaming batched ingestion for 100k+ unit plugins | **Phase 2** |
| **Pillar 4** | Extended format plugins (`.BSA` browser, FOMOD `ModuleConfig.xml`, Description Framework, MCM Helper JSON, configurable JSON/XML, DSD `.json` import) & side-by-side Rereading column | **Phase 2** |
| **Pillar 5** | Game-agnostic format & archive plugin contracts (`IGameFormatPlugin`, `IArchivePlugin`, `configs/<game>.profile.json`) | Contracts: **Phase 0/1** · Extra games: Phase 2+ |
| **Pillar 6** | IDE-grade dockable workspace (`dockview`), saved Perspectives, multi-tab workflows, pop-out windows, and strict separation of `.locproj` data vs. `workspace.state.json` UI session state | Core Dock + Session: **Phase 1** · Perspectives & Pop-out: **Phase 2** |

---

## 2. Pillar 1 — External Community Directory Topology & Deferred Single-File Packaging

### 2.1 Specialized External Folder Contract

User-facing and community-shareable assets remain transparent on disk (resolved under `AppPaths.DataRoot` in installed mode, or beside the executable when `portable.txt` is present):

```text
<AppRoot or %LOCALAPPDATA%\ModLocalizationWorkbench>/
├── locales/         # Community UI interface translations (en.template.json, es.json, fr.json...)
├── dictionaries/    # Shareable community & base-game .locdict SQLite databases
├── configs/         # Game profiles & subrecord rules (disk overrides embedded defaults)
├── rules/           # Exportable Replacement Matrices & QA/style rule packs (*.json)
├── workspace/       # User .locproj translation databases
└── data/            # Runtime settings.json, recent-projects.json, workspace.state.json, WebView2 cache
```

### 2.2 Packaging Deferral Decision

Monolithic `PublishSingleFile` packaging (bundling `.NET 9` runtime, native SQLite/WebView2 libraries, embedded `wwwroot/`, and unified CLI/MCP dispatch into a single `ModLocalizationWorkbench.exe`) is intentionally deferred to **Phase 3** after Pillar 2 and Pillar 6 stabilize. During Phases 1–2, standard self-contained or framework builds keep debugging fast, avoid antivirus false-positive churn, and allow rapid frontend hot-reload.

---

## 3. Pillar 2 — `.locdict` Dictionary Engine, 6-Level Cascade (`N1`–`N6`), & LLM/MCP Synergy

### 3.1 Semantic Domain Taxonomy (6 Canonical Domains)

Every harvested or imported dictionary entry is tagged with a deterministic `SemanticDomain` derived from `(RecordSig, SubrecordSig)` via the active game profile (`configs/<game>.profile.json`). This eliminates false matches where identical English words carry different meanings across nouns, proper names, and dialogue:

| Domain Enum | Typical Bethesda Record / Subrecord Signatures | Examples |
| :--- | :--- | :--- |
| `ITEMS` | `WEAP`, `ARMO`, `ALCH`, `INGR`, `MISC`, `AMMO`, `KEYM`, `SLGM`, `LIGH`, `SCRL`, `BOOK:FULL`, `CONT:FULL`, `FURN:FULL` | Iron Sword, Potion of Minor Healing |
| `NAMES_ACTORS` | `NPC_`, `CREA`, `RACE`, `FACT`, `CLAS`, `CLFM` | Balgruuf the Greater, Companions |
| `PLACES` | `CELL`, `WRLD`, `LCTN`, `REFR:FULL`, `REGN` | Whiterun, Bleak Falls Barrow |
| `MAGIC_PERKS` | `SPEL`, `MGEF`, `ENCH`, `PERK`, `SHOU`, `WOOP`, `AVIF` | Flames, Fortify One-Handed |
| `DIALOGUE_QUESTS` | `QUST`, `DIAL`, `INFO`, `BOOK:DESC`, `NOTE`, `LSCR` | Quest objectives, NPC speech, books |
| `UI_SCRIPTS` | `GMST`, `MESG`, `ACTI`, `DOOR`, `PEX_`, `SKYUI_TXT`, `MCM_JSON`, `FOMOD` | Activate, Enable Notifications ({0}%) |

Fallback for unclassified records: `GENERAL`.

### 3.2 Portable `.locdict` SQLite FTS5 Schema

Each `.locdict` file is a standalone, shareable, read-optimized SQLite database (`WAL` during build, `DELETE` journal + `VACUUM` on export for compact single-file distribution):

```sql
PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS dict_meta (
    dict_id             TEXT PRIMARY KEY,              -- e.g. 'skyrimse-en-es-official'
    display_name        TEXT NOT NULL,                 -- e.g. 'Skyrim SE + DLCs (EN -> ES)'
    game_id             TEXT NOT NULL DEFAULT 'skyrimse',
    source_locale       TEXT NOT NULL DEFAULT 'en',
    target_locale       TEXT NOT NULL DEFAULT 'es',
    tier_kind           TEXT NOT NULL DEFAULT 'COMMUNITY'
                        CHECK (tier_kind IN ('PERSONAL', 'COMMUNITY', 'OFFICIAL_BASE', 'WORKSPACE_HISTORY')),
    version             TEXT NOT NULL DEFAULT '1.0.0',
    author              TEXT NOT NULL DEFAULT '',
    description         TEXT NOT NULL DEFAULT '',
    schema_version      INTEGER NOT NULL DEFAULT 1,
    created_at_utc      TEXT NOT NULL,
    updated_at_utc      TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS dict_sources (
    source_id           INTEGER PRIMARY KEY AUTOINCREMENT,
    container_name      TEXT NOT NULL,                 -- e.g. 'Skyrim.esm', 'Dawnguard.esm'
    source_kind         TEXT NOT NULL
                        CHECK (source_kind IN ('BASE_GAME_BSA', 'PLUGIN_PAIR', 'LOCPROJ_APPROVED', 'JSON_IMPORT', 'TSV_IMPORT', 'TMX_IMPORT')),
    source_sha256       TEXT NOT NULL DEFAULT '',
    entry_count         INTEGER NOT NULL DEFAULT 0,
    harvested_at_utc    TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS dict_entries (
    entry_id            INTEGER PRIMARY KEY AUTOINCREMENT,
    source_id           INTEGER REFERENCES dict_sources(source_id) ON DELETE SET NULL,
    form_key            TEXT NOT NULL DEFAULT '',      -- Canonical 'Skyrim.esm:00012EB7' (blank if text-only)
    record_sig          TEXT NOT NULL DEFAULT '',      -- e.g. 'WEAP'
    subrecord_sig       TEXT NOT NULL DEFAULT '',      -- e.g. 'FULL'
    semantic_domain     TEXT NOT NULL DEFAULT 'GENERAL'
                        CHECK (semantic_domain IN ('ITEMS', 'NAMES_ACTORS', 'PLACES', 'MAGIC_PERKS', 'DIALOGUE_QUESTS', 'UI_SCRIPTS', 'GENERAL')),
    source_text         TEXT NOT NULL,
    source_norm         TEXT NOT NULL,                 -- Lowercased, whitespace-collapsed source text
    source_norm_hash    TEXT NOT NULL,                 -- SHA-256 of source_norm for O(1) N2/N3 lookup
    structural_skeleton TEXT NOT NULL DEFAULT '',      -- Preserves signs & engine tags; indexed numeric slots: '+{N0}% fire resistance'
    structural_hash     TEXT NOT NULL DEFAULT '',      -- SHA-256 of structural_skeleton for O(1) N4 lookup
    target_text         TEXT NOT NULL,
    occurrence_count    INTEGER NOT NULL DEFAULT 1,
    quality_weight      REAL NOT NULL DEFAULT 1.0,     -- 1.0 official/human approved, 0.85 community, etc.
    UNIQUE (form_key, record_sig, subrecord_sig, source_norm_hash, target_text)
);

CREATE INDEX IF NOT EXISTS idx_de_identity      ON dict_entries (form_key, record_sig, subrecord_sig, source_norm_hash);
CREATE INDEX IF NOT EXISTS idx_de_domain_hash   ON dict_entries (semantic_domain, source_norm_hash);
CREATE INDEX IF NOT EXISTS idx_de_global_hash   ON dict_entries (source_norm_hash);
CREATE INDEX IF NOT EXISTS idx_de_struct_hash   ON dict_entries (semantic_domain, structural_hash);
CREATE INDEX IF NOT EXISTS idx_de_struct_global ON dict_entries (structural_hash);

-- Word/token full-text search for interactive dictionary lookup and term inspection
CREATE VIRTUAL TABLE IF NOT EXISTS dict_entries_fts USING fts5(
    source_text,
    target_text,
    content='dict_entries',
    content_rowid='entry_id',
    tokenize='unicode61 remove_diacritics 1'
);

-- Trigram index strictly bounded to short strings (<= 256 chars, excluding BOOK:DESC)
-- to keep shareable community .locdict databases compact and fast.
CREATE VIRTUAL TABLE IF NOT EXISTS dict_entries_trigram_fts USING fts5(
    source_text,
    tokenize='trigram'
);

-- Pre-aggregated N-gram & single-term stability index powering fast N5 word/phrase decomposition.
-- Built ONLY from short high-signal terminological entries (ITEMS, NAMES_ACTORS, PLACES, MAGIC_PERKS,
-- and UI_SCRIPTS <= 6 words), excluding prose (DIALOGUE_QUESTS, BOOK:DESC) and filtering isolated stopwords.
CREATE TABLE IF NOT EXISTS dict_term_stats (
    term_stat_id        INTEGER PRIMARY KEY AUTOINCREMENT,
    semantic_domain     TEXT NOT NULL,
    ngram_len           INTEGER NOT NULL CHECK (ngram_len BETWEEN 1 AND 5),
    source_term_norm    TEXT NOT NULL,                 -- Normalized 1..5 word phrase (e.g. 'whiterun', 'soul gem')
    source_term_display TEXT NOT NULL,
    target_term         TEXT NOT NULL,
    support_count       INTEGER NOT NULL,              -- How many entries support this exact target_term
    total_domain_count  INTEGER NOT NULL,              -- Total occurrences of source_term_norm in this domain
    stability_ratio     REAL NOT NULL,                 -- support_count / total_domain_count in [0.0, 1.0]
    shannon_entropy     REAL NOT NULL DEFAULT 0.0,     -- H = -sum(p_i * log2(p_i)); 0.0 = unambiguous canon
    UNIQUE (semantic_domain, source_term_norm, target_term)
);

CREATE INDEX IF NOT EXISTS idx_dts_lookup ON dict_term_stats (source_term_norm, semantic_domain, stability_ratio DESC);
```

> **Indexing & Size Guardrails:** `dict_entries_fts` stays synced with `dict_entries` via triggers (or bulk `rebuild` after harvesting). `dict_entries_trigram_fts` is a standalone FTS5 table indexed by `entry_id` ONLY for entries where `length(source_text) <= 256 AND NOT (record_sig = 'BOOK' AND subrecord_sig IN ('DESC', 'CNAM'))`. `dict_term_stats` is rebuilt exclusively from `ITEMS`, `NAMES_ACTORS`, `PLACES`, `MAGIC_PERKS`, and short `UI_SCRIPTS` (≤ 6 words), skipping prose (`DIALOGUE_QUESTS`, `BOOK:DESC`/`CNAM`) and discarding common English stopwords (`the`, `of`, `a`, `an`, `to`, `in`, `and`, `for`, `with`, `on`, `at`, `by`, `from`, `or`, `as`, `is`, `be`, `this`, `that`, `it`, `my`, `your`) as isolated 1-grams.

### 3.3 1-Click Base Game, DLC, & Workspace Harvester

1. **Base Game & DLC Auto-Discovery (`Data/` folder):**
   - Scans `Skyrim.esm`, `Update.esm`, `Dawnguard.esm`, `HearthFires.esm`, `Dragonborn.esm`, plus optional `cc*.esl`/`.esm` and community patch plugins.
   - **Canonical Master `FormKey` Resolution (Mandatory):** Every record's 32-bit `FormID` is ALWAYS resolved against the plugin's `TES4:MAST` table (`FormKey.FromRawFormId(rawFormId, doc.Masters, doc.FileName)`). An override in `Dawnguard.esm`, `Update.esm`, or an unofficial patch therefore emits its true origin master key (`Skyrim.esm:00012EB7`), guaranteeing exact N1 hits across overrides and patches.
   - Reads localized string pairs directly from loose `Strings/<Plugin>_<Lang>.*` OR inside `.BSA` archives (`Skyrim - Interface.bsa`, `Skyrim - Patch.bsa`, etc.) using the existing `BsaArchiveReader` + `StringsTableCodec` — zero manual archive unpacking required.
   - Aligns `(FormKey, RecordSig, SubrecordSig, SubrecordIndex)` across `sourceLocale` (e.g. `english`) and `targetLocale` (e.g. `spanish`), tags each entry with its `SemanticDomain`, and builds bounded `dict_term_stats` automatically.
2. **Additional Harvest Sources:**
   - **Approved `.locproj` History:** Harvests only `hitl_state IN ('APPROVED', 'LOCKED')` units (never unverified MT drafts).
   - **Plugin Pairs:** Reuses `PluginPairHarvester` (`Source.esp` + `Translated.esp`).
   - **Interchange Import / Export:** Lossless import/export to `.locdict` (SQLite), `.locdict.json`, UTF-8 BOM `.tsv`, and W3C `.tmx` so dictionaries can be versioned and shared freely.

### 3.4 Stacked Dictionary Priority & Resolution

Users configure an ordered stack of active `.locdict` files (persisted in `workspace.state.json` / `settings.json`):

1. `PERSONAL` (priority bonus `+0.03`)
2. `COMMUNITY` (priority bonus `+0.015`)
3. `OFFICIAL_BASE` (priority bonus `+0.01`)
4. `WORKSPACE_HISTORY` (priority bonus `0.00`)

When multiple dictionaries match at the same cascade level, the highest effective score wins; ties break deterministically by stack order, then `occurrence_count`, then `stability_ratio`.

### 3.5 Formalized 6-Level Matching Cascade (`N1`–`N6`)

<p align="center">
  <img src="assets/workbench-dictionary-nordic.png" alt="Nordic Theme Dictionary Manager showing Stacked .locdict Priority, Rigor Slider, and N5 Chips" width="100%">
</p>

```mermaid
flowchart TD
    In["Source Unit (FormKey, Rec:Sub, SemanticDomain, SourceText)"] --> N1{"N1: Exact Identity\nFormKey + Rec:Sub + Hash?"}
    N1 -->|"99-100%"| Fill["Stage / Fill MT_SUGGESTED\n(Respects Threshold & HITL_GUARD)"]
    N1 -->|"No"| N2{"N2: Exact Text + Same Domain?"}
    N2 -->|"92-97%"| Fill
    N2 -->|"No"| N3{"N3: Exact Text Global?"}
    N3 -->|"82-90%"| Fill
    N3 -->|"No"| N4{"N4: Structural Skeleton\nSigned Tokens + Slot Parity?"}
    N4 -->|"Strict 1:1 Parity"| Fill
    N4 -->|"Ambiguous Multi-Number"| N5["N5: Greedy 5->1 Gram Decomposition\n(dict_term_stats, High-Signal Domains)"]
    N4 -->|"No"| N5
    N5 --> Chips["Inspector Term Chips\n(Grammatical-Agreement Guard: No Overwrite)"]
    Chips --> N6["N6: AI / MCP Prompt Grounding\nInject CANONICAL GAME TERMINOLOGY"]
    N6 --> Cand["Stage into ai_candidates\n(PENDING_REVIEW)"]
```

Every candidate produced by the dictionary engine carries an explainable `DictionaryMatchResult` (`level`, `confidencePct`, `stabilityRatio`, `entropy`, `sourceDictId`, `semanticDomain`, `subSegmentHints[]`):

| Level | Matching Rule | Base Confidence Range | Can Auto-Fill Target? | Role & Guardrails |
| :--- | :--- | :---: | :---: | :--- |
| **N1** | **Exact Identity** (`FormKey + Rec:Sub + source_norm_hash`) | `99% – 100%` | Yes (at `>= 95%` or lower) | Restores exact vanilla/master translations untouched by gameplay or lighting mods. |
| **N2** | **Exact Text + Same Domain** (`semantic_domain + source_norm_hash`) | `92% – 97%` | Yes (subject to threshold) | Scaled by consensus stability: `92 + 5 * stability_ratio`. |
| **N3** | **Exact Text Global** (`source_norm_hash`, different domain) | `82% – 90%` | Yes (Balanced / Exploratory) | Soft domain-shift penalty (`-8%` vs N2), scaled by stability. |
| **N4** | **Structural / Parametric** (`structural_hash` preserving signs `+`/`-` & Bethesda engine tags literally, indexing numeric magnitudes as `{N0}`, `{N1}`, ...) | `75% – 88%` | Yes as `MT_SUGGESTED` only (strict slot parity) | Preserves `+`/`-` signs and tags (`<mag>`, `<dur>`, `%s`, `{0}`) verbatim. Auto-fill is **blocked** (degraded to review-only) unless slot count, sign parity, tag parity, and unambiguous positional correspondence in multi-number targets match 1:1. |
| **N5** | **Sub-Segment / Word-by-Word N-Gram Decomposition** (`dict_term_stats`, greedy longest-match 5→1 grams on high-signal domains only) | `45% – 75%` | **NO (Never overwrites target)** | Computes term coverage, `stability_ratio`, and Shannon entropy `H`. **Grammatical-Agreement Guard:** Because inflected languages (Spanish, French, German, Russian, Polish, etc.) require gender/number/case agreement, N5 **never writes final target text directly** — it surfaces interactive clickable term chips in the Inspector and feeds canonical terms into **N6**. |
| **N6** | **LLM / MCP Context-Injected Translation** | Model-assisted + deterministic QA | Stages to `ai_candidates` only | Injects top N5 canonical terms + active project glossary into `AiBatchCoordinator` prompts and MCP tool responses. `HITL_GUARD` remains absolute. |

#### In-Memory Batch Snapshot Performance Architecture

During batch operations (`applyCascade` or AI batch pre-processing over `100,000+` units), `StackedDictionaryMatcher` NEVER issues per-row SQLite queries. Instead, it materializes a compact, read-only in-memory `StackedDictionarySnapshot` (`<40 MB` RAM for full Skyrim + DLCs) containing:
- `Dictionary<(FormKey, RecSig, SubSig, SourceNormHash), DictCandidate>` (N1)
- `Dictionary<(SemanticDomain, SourceNormHash), DictCandidate>` (N2)
- `Dictionary<SourceNormHash, DictCandidate>` (N3)
- `Dictionary<(SemanticDomain, StructuralHash), DictCandidate>` + global N4 index (N4)
- `Dictionary<string, IReadOnlyList<TermStatEntry>>` indexed by normalized 1..5-gram phrase (N5)

This keeps full 100k-unit cascade runs strictly sub-second in memory.

#### Calibrated Confidence & Rigor ("Temperature") Formula

For levels N2–N5, statistical consensus penalizes ambiguous translations automatically:

$$\text{effectiveConfidence} = \text{clamp}\!\left(\text{baseScore} \times \left(0.65 + 0.35 \cdot \text{stability\_ratio}\right) - 4 \cdot \text{shannon\_entropy},\; 0,\; 100\right)$$

Configurable **Rigor Profiles** (user-adjustable slider + presets):

- **Conservative (`threshold >= 95%`):** Auto-fills only N1/high-consensus N2 matches into `MT_SUGGESTED` (optional explicit user action to batch-approve N1 vanilla restores). Never touches `APPROVED` or `LOCKED`.
- **Balanced (`threshold >= 80%`, Default):** Auto-fills N1–N4 matches into `MT_SUGGESTED` (strictly skipping `HUMAN_EDITED`, `APPROVED`, and `LOCKED`). Surfaces N5 chips & feeds N6.
- **Exploratory (`threshold >= 50%`):** Surfaces lower-confidence N4 fuzzy/structural proposals and full N5 word-by-word decomposition hints in the Inspector for human review or LLM grounding.

### 3.6 N6 Synergy with `AiBatchCoordinator` & `LocProjMcpServer`

1. **In-App AI Batching (`AiBatchCoordinator`):**
   - Before calling Ollama, LM Studio, Gemini, OpenAI-compatible, or CLI agents, the coordinator runs N5 longest-match lookup over the batch's source strings against the active stacked `.locdict` files.
   - Terms meeting `stability_ratio >= 0.75` and `support_count >= 2` (or exact `OFFICIAL_BASE` canon hits) are merged (deduplicated, project `glossary_terms` taking precedence) into a structured `CANONICAL GAME TERMINOLOGY` block in the system prompt, tagged by semantic domain (e.g. `[PLACES] Whiterun => Carrera Blanca (canon 99%)`).
   - Deterministic N1–N3 matches can optionally be resolved **prior to AI pre-flight**, cutting token usage to zero for repeated or vanilla strings.
2. **External MCP Agents (`LocProjMcpServer`):**
   - Exposes `get_active_selection` (reading live `selectedUnitId` and `checkedUnitIds` from `workspace.state.json`), `dictionary_list_active`, `dictionary_lookup_terms`, and `onlyQueuedForMcp` / `unitIds` / `formKeys` filtering on `search_units` and `get_untranslated_batch`, enriching unit payloads with `canonicalTerms[]` discovered by N5 from active `.locdict` files.
   - Preserves `HITL_GUARD`: MCP agents stage candidates exclusively into `ai_candidates` (`clearQueueFlag = true` auto-clears `queued_for_mcp` on staged rows, and the desktop UI hot-reloads via WAL watermark polling).

---

## 4. Pillar 3 — Multi-Mod Workflows, Cross-Mod Consistency, & Massive Scale

1. **Unified "All Mods" + Per-Container Navigation:**
   - A `.locproj` branch already stores multiple `source_containers`. Suite v2 elevates container filtering into fast workspace tabs/pills (**All Mods** + individual `.esp`/`.esm`/`.esl`/`.pex`/`.txt`/`.xml`/`.json` scopes) and supports **per-container OR unified multi-mod DSD/FOMOD export**.
2. **Cross-Mod Consistency Auditor (`ConsistencyAuditService`):**
   - Scans across all containers in a branch (and optionally compares against active `OFFICIAL_BASE` `.locdict` entries) to surface two conflict classes:
     - **FormKey Divergence:** Two plugins modify the same `FormKey:Rec:Sub` with different translations (or revert an official translation back to source English).
     - **Source-Text Divergence:** Identical `source_norm_hash` within the same `SemanticDomain` has conflicting translations across containers.
   - Provides 1-click **Unify to Chosen Variant** (respecting `LOCKED` guards and logging every change atomically to `revision_log`).
3. **Exportable Replacement Matrix (`rules/*.json`):**
   - Ordered pipeline of `{ enabled, name, pattern, replacement, isRegex, caseSensitive, domainFilter, scope }` rules stored as shareable JSON files in `rules/` (e.g. `es-ES-to-es-419.json`, `typography-cleanup.json`).
   - Always executes via **Dry-Run Diff Preview → Atomic Batch Apply → Full Undo via `revision_log`**.
4. **Streaming Ingestion & Scale (`100k–500k` Units):**
   - Background `Task.Run` container ingestion with chunked SQLite transactions (`5,000` rows/tx), deferred FTS5 rebuild, and throttled `host.progress` JSON-RPC notifications (`{ jobId, phase, current, total, message }`) so the WebView2 UI stays responsive at 60fps.

---

## 5. Pillar 4 — Extended Formats & Side-by-Side Review

Prioritized order of implementation (Phase 2):

1. **Integrated `.BSA` Browser & Extractor:** Browse virtual tree inside `.bsa` archives (`BsaArchiveReader`), filter by `.STRINGS`, `.pex`, MCM `.txt`, `.dds`, and import selected entries directly into the active project branch.
2. **Modern Skyrim & Modding Formats:**
   - **FOMOD Installer (`ModuleConfig.xml`):** Extracts and surgically writes translatable `<moduleName>`, `<installStep name>`, `<group name>`, `<plugin name>`, and `<description>` nodes while preserving XML structure and `<files>` conditions verbatim.
   - **Skyrim Description Framework & MCM Helper JSON:** Schema-aware JSON key extractor/writer preserving non-translatable keys and formatting.
   - **Configurable Generic JSON / XML:** Path-expression rules (`$.items[*].name`, `//string[@translatable='true']`) defined in `configs/` for broad RPG/mod compatibility.
   - **DSD `.json` Importer:** Imports existing Dynamic String Distributor JSON files directly into a branch (either as editable target strings or into the Rereading comparison column).
3. **Side-by-Side Rereading / Review Column:**
   - Load a second `.esp`, `.locproj`, `.tsv`, or DSD `.json` into a non-destructive `reference_target_text` overlay column for peer review, proofreading, or choosing between two translations (`Adopt Reference` in 1 click).
4. **Lower-Priority Media Utilities (Deferred Post-Core Phase 2):** Rich `<font>`/`[pagebreak]` book preview renderer and `.FUZ`/`.WAV` audio playback remain cleanly modularized as optional Dockview panels after formats and rereading ship.

---

## 6. Pillar 5 — Extensible Game & Archive Plugin Architecture (`configs/`)

### 6.1 Core C# Abstractions (in `ModTranslator.Domain.Plugins`)

All binary parsers and format codecs sit behind clean, game-agnostic interfaces so `ModTranslator.Persistence.Sqlite`, `ModTranslator.AiGateway`, and `ui-workbench` never hardcode Skyrim-only file assumptions:

```csharp
namespace ModTranslator.Domain.Plugins;

/// <summary>Identifies a supported game profile loaded from configs/&lt;gameId&gt;.profile.json.</summary>
public sealed record GameProfileDescriptor(
    string GameId,                         // e.g. 'skyrimse', 'fallout4', 'starfield', 'generic-json'
    string DisplayName,
    IReadOnlyList<string> PluginExtensions,
    IReadOnlyList<string> ArchiveExtensions,
    string DefaultPrimaryEncoding,
    string DefaultFallbackEncoding,
    IReadOnlyDictionary<string, SemanticDomain> RecordDomainMap);

/// <summary>Streaming extraction result produced by any format plugin.</summary>
public sealed record FormatExtractionResult(
    string ContainerRelativePath,
    ContainerKind ContainerKind,
    IReadOnlyList<ExtractedUnitDraft> Units,
    IReadOnlyList<ContextEntityDraft> ContextEntities,
    IReadOnlyList<ContextEdgeDraft> ContextEdges,
    IReadOnlyList<string> Masters,
    uint? HeaderFlags = null);

/// <summary>Pluggable format codec supporting extraction and non-destructive surgical writing.</summary>
public interface IGameFormatPlugin
{
    string PluginId { get; }
    IReadOnlyList<string> SupportedGameIds { get; }
    IReadOnlyList<string> SupportedExtensions { get; }
    bool SupportsSurgicalWrite { get; }

    bool CanHandle(string filePath, ReadOnlySpan<byte> headerBytes);

    Task<FormatExtractionResult> ExtractAsync(
        string filePath,
        FormatReadOptions options,
        IProgress<IngestionProgress>? progress,
        CancellationToken ct);

    Task<FormatWriteResult> WritePatchedCopyAsync(
        string originalFilePath,
        string outputFilePath,
        IReadOnlyDictionary<string, string> translationsByStableKey,
        FormatWriteOptions options,
        CancellationToken ct);
}

/// <summary>Pluggable read-only archive browser/extractor (.BSA, future .BA2 / .PAK).</summary>
public interface IArchivePlugin
{
    string PluginId { get; }
    IReadOnlyList<string> SupportedExtensions { get; }

    bool CanOpen(string archivePath, ReadOnlySpan<byte> magicBytes);
    IArchiveSession OpenSession(string archivePath);
}

public interface IArchiveSession : IDisposable
{
    string ArchivePath { get; }
    IReadOnlyList<ArchiveEntryInfo> ListEntries();
    byte[] ReadEntryBytes(string virtualPath);
}
```

### 6.2 Plugin Registry & Config Override Order

- `FormatPluginRegistry` registers built-in codecs (`BethesdaEspPlugin`, `PapyrusPexPlugin`, `SkyUiTxtPlugin`, and in Phase 2 `FomodXmlPlugin`, `DsdJsonPlugin`, `GenericJsonXmlPlugin`) plus `ArchivePluginRegistry` (`BsaArchivePlugin`).
- Game profiles live in `configs/<gameId>.profile.json` (extending `configs/skyrimse.subrecords.json` with `recordDomainMap`, `defaultBaseMasters`, and `bsaStringsPatterns`). Resolution checks disk (`configs/`) first and falls back to embedded assembly resources.

---

## 7. Pillar 6 — IDE Ergonomics, Dockable Workspace, & Session Persistence

### 7.1 Docking Library Decision: `dockview` vs. `flexlayout-react`

| Criterion | **`dockview` (`dockview` v4 — Recommended)** | `flexlayout-react` |
| :--- | :--- | :--- |
| **Dependencies & Footprint** | Zero runtime dependencies, native TypeScript + React 18 bindings | Lightweight, slightly older styling model |
| **IDE Ergonomics** | VS Code-grade split panes, tab groups, drag-to-split, maximize/collapse, floating groups, and native pop-out window API (`addPopoutGroup`) | Strong tabs/splits; pop-out windows require more custom plumbing |
| **Layout Persistence** | Built-in `api.toJSON()` / `api.fromJSON(layout)` returning clean serializable JSON | Built-in JSON model |
| **Theme Integration** | Pure CSS custom properties (`--dv-*`) that bind directly to our existing 5 themes (`dark`, `paper`, `nordic`, `obsidian`, `parchment`) + custom `--accent` | Custom CSS overrides needed |

**Decision:** Adopt **`dockview`** in `src/ui-workbench` and map `--dv-*` tokens directly to `tokens.css` variables so all 5 themes and custom accent colors style dock tabs, splitters, and drop targets natively.

### 7.2 Modular Dockable Panels & Saved Perspectives

Core registered Dockview panels (each isolated, lazy-aware, and independently toggleable):

1. `filters-rail` — Container tree, HITL states, Target status (including `Queued for MCP`), Diff/QA facets, Record Types, PEX tiers.
2. `unit-grid` — Virtualized spreadsheet grid (`@tanstack/react-virtual`) with multi-mod container tabs, Rereading column, and MCP Queue badges/actions.
3. `tag-editor` — CodeMirror 6 protected-tag dual editor + N5 interactive word-chip suggestions bar + Rereading adopt banner.
4. `context-inspector` — Relational Speaker/Quest/Dialogue thread, `.FUZ`/`.XWM`/`.WAV` `DialogueAudioPlayer`, TM/AI Candidates, Audit log.
5. `dictionary-panel` — Live stacked `.locdict` explorer, N1–N5 breakdown inspector, and 1-click harvest/apply controls.
6. `consistency-panel` — Cross-mod conflict auditor (`FormKey` & `Same-Domain Source` divergences).
7. `book-preview` — Skyrim `BOOK:DESC` / `NOTE` parchment preview renderer with `<font>`, `<p align>`, `<img>`, and `[pagebreak]` pagination.

**Built-in Perspectives (1-click switchable in Top Command Bar + automatic per-project persistence):**
- **Fast Translation (`fast-translation`):** Filters (left) + Grid (center-top) + Editor (center-bottom) + Context/Dictionary/Consistency/Book tabs (right).
- **Review & QA (`review-qa`):** Full-width Grid with Rereading column + taller Editor + QA/Audit Inspector.
- **Multi-Mod & Dictionary (`multi-mod`):** Multi-mod container tabs + expanded Dictionary Manager active on the right dock.
- **Consistency & Rules (`consistency-rules`):** Multi-mod Grid + expanded Cross-Mod Consistency Auditor active on the right dock.

### 7.3 Pop-Out Multi-Window Synchronization (Phase 2)

Detached panels opened via `dockview`'s `addPopoutGroup` run in lightweight child windows that communicate **exclusively with the primary workbench window over `BroadcastChannel('mod-workbench-sync')`**. The application intentionally maintains **a single active C# `JsonRpcDispatcher` bridge** in the primary WPF/WebView2 window — never instantiating duplicate C# RPC bridges per pop-out window — preventing memory leaks, duplicated event subscriptions, and state drift across monitors.

### 7.4 Strict Persistence Split: `.locproj` vs. `workspace.state.json`

| Concern | Storage File | Guarantee |
| :--- | :--- | :--- |
| **Project Translation Data** (`translation_units`, HITL states `UNTRANSLATED`/`MT_SUGGESTED`/`NEEDS_REVIEW`/`HUMAN_EDITED`/`APPROVED`/`LOCKED`, `ai_candidates`, `glossary_terms`, `revision_log`, `source_containers`) | `<project>.locproj` (SQLite WAL) | Transactional auto-save on every edit/batch; crash-safe; portable single file; protected by `HITL_GUARD` triggers. |
| **User Preferences** (UI language, theme, accent, fonts, row density, `showTutorialOnStartup`, default locales) | `data/settings.json` | Portable-aware global app settings. |
| **Workspace UI Session State** (dock layout, `layoutVersion`, active perspective, open project/container tabs, per-tab filters, sort, column widths, scroll offset, active unit ID, active stacked `.locdict` IDs & rigor profile) | `data/workspace.state.json` (keyed primarily by `.locproj` `project_id` UUID, with `lastKnownPath` fallback) | Portable across folder moves and USB drives; debounced auto-save (`400ms`) + flush on close; resets layout gracefully when `layoutVersion` mismatches without ever touching `.locproj` data. |

#### `workspace.state.json` Schema (v1)

```json
{
  "schemaVersion": 1,
  "layoutVersion": 1,
  "lastActiveProjectId": "8f2a9c40-6b1e-4d5a-9c71-2a0e1b93f410",
  "lastActiveProjectPath": "workspace/sample-mod.locproj",
  "activeDictionaries": [
    { "dictId": "personal-es", "path": "dictionaries/personal-es.locdict", "enabled": true, "priority": 1 },
    { "dictId": "skyrimse-en-es-official", "path": "dictionaries/skyrimse-en-es-official.locdict", "enabled": true, "priority": 2 }
  ],
  "dictionaryRigor": {
    "preset": "balanced",
    "minAutoFillConfidence": 80,
    "allowN4AutoFill": true,
    "injectN5IntoLlm": true
  },
  "projects": {
    "8f2a9c40-6b1e-4d5a-9c71-2a0e1b93f410": {
      "lastKnownPath": "workspace/sample-mod.locproj",
      "layoutVersion": 1,
      "activePerspective": "fast-translation",
      "dockviewLayout": { },
      "openTabs": [
        {
          "tabId": "tab-all",
          "branchSlug": "v1.0",
          "containerFilter": "",
          "searchQuery": "",
          "searchMode": "smart",
          "searchScope": "all",
          "hitlState": "all",
          "sortField": "unitId",
          "sortDirection": "ASC",
          "pageOffset": 0,
          "selectedUnitId": 101,
          "checkedUnitIds": [101, 102, 105],
          "scrollTopPx": 320
        }
      ],
      "activeTabId": "tab-all",
      "columnWidths": [32, 48, 86, 66, 150, 92, 200, 210, 56],
      "updatedAtUtc": "2026-11-29T22:00:00Z"
    }
  }
}
```

---

## 8. Execution Roadmap & Proposed Initial File Structure

### Phase Breakdown

1. **Phase 0 (Current):** Approve this specification (`docs/architecture-suite-v2.md`) and initial module topology.
2. **Phase 1 — Pillar 2 (`.locdict` Engine + N1–N6 + LLM/MCP) + Pillar 5 Base Contracts + Pillar 6 Dockable Core & Session State:**
   - Implement `IGameFormatPlugin`, `IArchivePlugin`, `SemanticDomainMapper`, and `configs/skyrimse.subrecords.json` domain metadata.
   - Implement `ModTranslator.Dictionary` (or `ModTranslator.Persistence.Sqlite.Dictionaries` + `ModTranslator.Domain.Dictionaries`): `.locdict` SQLite FTS5 store, Base-Game/DLC `Data/` + `.BSA` harvester, N1–N5 matcher with calibrated confidence & Shannon entropy, JSON/TSV/TMX export/import, and N5→N6 injection into `AiBatchCoordinator` and `LocProjMcpServer`.
   - Implement `WorkspaceSessionStore` (`workspace.state.json`) + `dockview` shell with modular panels (`Filters`, `Grid`, `Editor`, `Context Inspector`, `Dictionary Panel`, `Guide & Tips`), auto-restoring layout, filters, and active unit on restart.
   - Verify with xUnit unit tests (N1–N5 scoring, entropy, N5 non-overwrite guard, BSA harvest, `.locdict` round-trip) + Playwright E2E dock & dictionary suite.
3. **Phase 2 — Pillars 3 & 4 + Pillar 6 Advanced:**
   - Multi-mod tabs ("All Mods" + per-file), `ConsistencyAuditService`, `ReplacementMatrixEngine` (`rules/*.json`), streaming progress RPC (`host.progress`).
   - `.BSA` browser UI, `FomodXmlPlugin`, `DsdJsonPlugin`, `GenericJsonXmlPlugin`, and Side-by-Side Rereading column.
   - Saved `Perspectives` switcher and WPF/WebView2 Pop-Out Multi-Window sync.
4. **Phase 3 — Pillar 1 Packaging:**
   - Embed `wwwroot/` via WebView2 `WebResourceRequested` in-memory stream + embedded fallback for `configs/`.
   - Unify CLI/MCP dispatch inside `ModLocalizationWorkbench.exe`.
   - `PublishSingleFile=true` + `IncludeNativeLibrariesForSelfExtract=true` + clean external community folders (`locales/`, `dictionaries/`, `configs/`, `rules/`, `workspace/`).

### Proposed Initial File Structure for Phase 1

```text
configs/
└── skyrimse.subrecords.json                 # Extended with semanticDomainMap & baseMasterNames

src/ModTranslator.Domain/
├── Plugins/
│   ├── IGameFormatPlugin.cs                 # Format extraction & surgical write contract
│   ├── IArchivePlugin.cs                    # Archive browsing/extraction contract (.BSA / future .BA2)
│   └── GameProfileDescriptor.cs             # Game profile & domain-mapping metadata
└── Dictionaries/
    ├── SemanticDomain.cs                    # 6 canonical domains + RecordSig mapper
    ├── DictionaryModels.cs                  # .locdict metadata, entry, stacked config, rigor profiles
    └── CascadeMatchModels.cs                # N1–N6 match result, N5 sub-segment chip, confidence stats

src/ModTranslator.Binary.Bethesda/
└── Plugins/
    ├── BethesdaEspFormatPlugin.cs           # Wraps EspUnitExtractor + EspSurgicalWriter
    ├── PapyrusPexFormatPlugin.cs            # Wraps PexReader + PexSurgicalPatcher
    ├── BsaArchivePlugin.cs                  # Wraps BsaArchiveReader
    └── BaseGameStringsHarvester.cs          # 1-click Data/ + .BSA/.STRINGS/.ESM pair harvester

src/ModTranslator.Persistence.Sqlite/
└── Dictionaries/
    ├── LocDictSchemaInitializer.cs          # .locdict SQLite WAL + FTS5 + trigram + dict_term_stats
    ├── LocDictStore.cs                      # Harvest/upsert, rebuild FTS, compute entropy/stability, export
    ├── StackedDictionaryMatcher.cs          # N1–N5 deterministic cascade + confidence/rigor evaluation
    └── DictionaryInterchangeCodec.cs        # .locdict <-> JSON / TSV / TMX community share codecs

src/ModTranslator.AiGateway/
└── AiBatchCoordinator.cs                    # Extended with N5->N6 canonical term injection

src/ModTranslator.Cli/Mcp/
└── LocProjMcpServer.Tools.cs                # Extended with dictionary_list_active & dictionary_lookup_terms

src/ModTranslator.Host.Desktop/
├── WorkspaceSessionStore.cs                 # Reads/writes data/workspace.state.json safely
├── DictionaryRegistryStore.cs               # Discovers & ranks dictionaries/*.locdict
└── Rpc/
    ├── JsonRpcDispatcher.Dictionaries.cs    # dictionary.list, harvestBaseGame, harvestLocProj, applyCascade, lookupUnit, export/import
    └── JsonRpcDispatcher.Session.cs         # session.getState, session.saveState, session.resetLayout

src/ui-workbench/src/
├── hooks/
│   └── useWorkspaceSession.ts               # Debounced workspace.state.json sync + dock layout persistence
├── components/
│   ├── dock/
│   │   ├── WorkbenchDockHost.tsx            # dockview host bound to active theme CSS tokens
│   │   └── DockPanelRegistry.tsx            # Registers Grid, Editor, Filters, Inspector, Dictionary panels
│   └── dictionaries/
│       ├── DictionaryManagerPanel.tsx       # Stacked .locdict list, 1-click Data/ harvest, rigor slider, apply
│       └── SubSegmentHintBar.tsx            # N5 interactive word-by-word chips + confidence/entropy badges

tests/ModTranslator.Tests/
├── DictionaryCascadeTests.cs                # N1–N5 accuracy, stability/entropy math, N5 non-overwrite guard
└── BaseGameHarvesterTests.cs                # Synthetic .STRINGS/.BSA & .locdict JSON/TSV/TMX round-trips
```
