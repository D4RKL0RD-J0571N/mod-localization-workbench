# Clean-Room Binary Formats, JSON-RPC 2.0, & MCP Contracts

> **Navigation:** [Project README](../README.md) · [Suite v2 Architecture](architecture-suite-v2.md) · [Core Architecture & HITL](architecture.md) · [SQLite Schema](database-schema.md) · [User & CLI Guide](user-and-cli-guide.md)

All binary readers, writers, and audio decoders in `ModTranslator.Binary.Bethesda` and `ModTranslator.Formats.Exchange` are written from scratch in `.NET 9` against public format specifications without any third-party Bethesda parser libraries.

---

## 1. Plugin Container (`ESP` / `ESM` / `ESL`)

### 1.1 TLV Binary Layout

| Structure | Offset | Size | Field | Handling Rule |
| :--- | :--- | :--- | :--- | :--- |
| **Record Header (`24` B)** | `0x00` | `4` | `Signature` | ASCII FourCC (`TES4`, `QUST`, `DIAL`, `INFO`, `BOOK`, etc.) |
| | `0x04` | `4` | `DataSize` (`u32`) | Payload byte length after the 24-byte header |
| | `0x08` | `4` | `Flags` (`u32`) | `0x01` ESM, `0x80` Localized, `0x200` ESL, `0x40000` ZLib Compressed |
| | `0x0C` | `4` | `FormID` (`u32`) | High byte = master ordinal (`00`..`FE`); low 24 bits = local ID |
| | `0x10` | `4` | `VersionControl` | Preserved verbatim on write |
| | `0x14` | `2` | `FormVersion` (`u16`) | Skyrim SE = `44` (`0x2C`) |
| | `0x16` | `2` | `Unknown` (`u16`) | Preserved verbatim on write |
| **`GRUP` Header (`24` B)** | `0x00` | `4` | `Signature` | `'GRUP'` |
| | `0x04` | `4` | `GroupSize` (`u32`) | Total bytes **including** this 24-byte header; recomputed bottom-up on write |
| | `0x08` | `4` | `Label` | FourCC (`GroupType=0`) or parent `FormID` (`GroupType=7` TopicChildren) |
| | `0x0C` | `4` | `GroupType` (`i32`) | `0..10` |
| | `0x10` | `8` | `Stamp / Unknown` | Preserved verbatim on write |
| **Subrecord (`6+N` B)** | `0x00` | `4` | `SubSig` | ASCII FourCC |
| | `0x04` | `2` | `SubSize` (`u16`) | If preceded by `XXXX` (`SubSize=4`), read `u32` size from `XXXX` and treat `u16` as `0` |
| **Compressed Payload** | `0x00` | `4` | `DecompressedSize` (`u32`) | Followed by RFC 1950 zlib stream decoded/encoded with `.NET` `ZLibStream` |

### 1.2 Surgical Byte-Preserving Write Invariant

```mermaid
flowchart LR
    Raw["Input .ESP / .ESM / .ESL"] --> Tlv["EspTlvReader (TES4:MAST + GRUP + ZLib)"]
    Tlv --> Form["FormKey Normalization\n(OriginMaster:LocalHex6)"]
    Form --> Split{"Record Modified\nin Translation Map?"}
    Split -->|"No Edits"| Verbatim["Copy Raw Header + Payload Verbatim"]
    Split -->|"Edited"| Patch["Decompress -> Rewrite Subrecords + XXXX/SpacePad -> Recompress"]
    Verbatim & Patch --> Grup["Recompute GRUP Sizes Bottom-Up"]
    Grup --> Out["Output Plugin (0-Edit = Identical SHA-256)"]
```

When `EspSurgicalWriter` exports a `.esp` file:
1. Records with **zero** matching edits in the translation map write their exact original 24-byte header and `RawPayload` verbatim—without decompressing or re-serializing non-text subrecords.
2. Edited records decompress if `0x00040000` is set, rewrite only matched subrecord payloads (emitting `XXXX` prefixes if `> 65,535` bytes and `" "` padding where `requireNonNullSpacePad` applies), and recompress if `0x00040000` was originally set.
3. Parent `GRUP.GroupSize` fields are updated bottom-up.
4. **Zero-edit invariant:** `BuildPluginBytes(doc, registry, emptyMap)` always produces the exact `SHA-256` hash of the input plugin.

---

## 2. Canonical `FormKey` Normalization & `VMAD` Codec

* **Canonical Origin-Master `FormKey`:** Raw `FormID` high bytes shift whenever an upstream mod inserts or reorders `TES4:MAST` masters (for example, inserting an optional master at ordinal `04` shifts self-owned records from `04xxxxxx` to `05xxxxxx`), and override patches inherit the origin master's `MAST` index. Every `FormID` is normalized on read against `TES4:MAST` to:
  * `FormKey = "{OriginMasterOrPluginName}:{LocalId24:X6}"` (e.g. `Skyrim.esm:00012EB7` or `CompanionQuestMod.esp:000803`)
  * `StableUnitKey = "{FormKey}|{RecordSig}|{SubrecordSig}|{SubrecordIndex}"`
* **`VMAD` v4/v5 Script Properties:** `VmadCodec` walks attached Papyrus scripts (`scriptName`, `status`, `propCount`) and extracts/patches `propType == 2` (`wstr`) and `propType == 12` (`string[]`) properties while copying all object pointers and trailing quest/topic fragment bytecode verbatim.

---

## 3. Data-Driven Configuration Registries (`configs/`)

External files in `configs/` override the embedded assembly defaults inside `ModLocalizationWorkbench.exe` without recompiling:

### 3.1 `configs/skyrimse.subrecords.json`

```json
{
  "gameId": "skyrimse",
  "pluginDefaults": {
    "primaryEncoding": "utf-8",
    "fallbackEncoding": "windows-1252",
    "maxStandardSubrecordBytes": 65520,
    "maxTes4AuthorBytes": 512,
    "allowOversizedViaXxxx": ["BOOK:CNAM", "DESC"]
  },
  "textSubrecords": [
    { "recordSig": "MGEF", "subrecordSig": "DNAM", "stringTable": "STRINGS", "requireNonNullSpacePad": false },
    { "recordSig": "INFO", "subrecordSig": "NAM1", "stringTable": "ILSTRINGS", "requireNonNullSpacePad": true },
    { "recordSig": "*", "subrecordSig": "FULL", "stringTable": "STRINGS", "requireNonNullSpacePad": false },
    { "recordSig": "*", "subrecordSig": "DESC", "stringTable": "DLSTRINGS", "requireNonNullSpacePad": false }
  ],
  "conditionalExtractors": [
    { "recordSig": "GMST", "subrecordSig": "DATA", "condition": "EDID_STARTS_WITH_LOWERCASE_S", "stringTable": "STRINGS" },
    { "recordSig": "PERK", "subrecordSig": "EPFD", "condition": "PRIOR_SUBRECORD_EPFT_EQUALS_7", "stringTable": "STRINGS" }
  ],
  "contextPointers": [
    { "recordSig": "DIAL", "subrecordSig": "QNAM", "edgeKind": "OWNING_QUEST" },
    { "recordSig": "INFO", "subrecordSig": "ANAM", "edgeKind": "SPEAKER" },
    { "recordSig": "NPC_", "subrecordSig": "VTCK", "edgeKind": "VOICE_TYPE" }
  ]
}
```

### 3.2 `configs/skyrimse.pex-allowlist.json`

```json
{
  "gameId": "skyrimse",
  "maxUtf8Bytes": 36863,
  "tier1Calls": [
    { "methodName": "AddToggleOption", "uiArgs": [0], "lockedArgs": [] },
    { "methodName": "AddToggleOptionST", "uiArgs": [1], "lockedArgs": [0] },
    { "methodName": "SetInfoText", "uiArgs": [0], "lockedArgs": [] }
  ],
  "tier1ArrayTargets": ["Pages", "::Pages_var"],
  "tier3StructuralCalls": ["GotoState", "GetFormFromFile", "SendAnimationEvent"]
}
```

---

## 4. `.STRINGS`, `.BSA` (LZ4), `.FUZ`/`.XWM` Voice Audio, `.PEX`, & Extended Mod Formats

* **External String Tables (`StringsTableCodec`):** Reads and writes `.STRINGS` (null-terminated) and `.DLSTRINGS`/`.ILSTRINGS` (`u32 length` + null-terminated text) indexed by `Count (u32)`, `DataSize (u32)`, and `(StringId, RelativeOffset)` directory pairs.
* **`.BSA` Archives (`BsaArchiveReader` + `Lz4FrameDecoder` + `BsaArchivePlugin`):** Reads v104 (`ZLibStream`) and v105 (`0x184D2204` LZ4 Frame decoded in pure `Span<byte>` C# from the public LZ4 Frame specification). Powers both the 1-click `.locdict` Base-Game Harvester and the interactive **`.BSA` Browser & Extractor**.
* **`.FUZ` / `.XWM` / `.WAV` Voice Inspection & Native Decoding (`FuzAudioReader` + `XwmaToWavTranscoder` + `VoiceFileLocator`):**
  * Strips the `"FUZE"` header (`version`, `lipDataSize`, embedded `.LIP` payload) to extract the inner `RIFF/XWMA` or `RIFF/WAVE` stream (`fmt `, `dpds`, `data`).
  * Synthesizes canonical `WMAUDIO2WAVEFORMAT` (`0x0161`, 28 bytes) or `WMAUDIO3WAVEFORMAT` (`0x0162`, 36 bytes) headers when xWMA omits extra codec bytes (`cbSize = 0`) and decodes compressed packets in-memory into standard 16-bit PCM `RIFF/WAVE` + 48-bar normalized waveform peaks natively via Windows Media Foundation (`CLSID_CWMADecMediaObject` / `IMFTransform`, with optional `ffmpeg` CLI fallback).
  * `VoiceFileLocator` indexes loose `sound/voice/<Plugin>/<VoiceType>/*_<FormHex6>_<Idx>.(fuz|xwm|wav)` files and `.BSA` archives in `O(1)` regardless of Creation Kit topic-prefix truncation.
* **Compiled Papyrus `.PEX` (`PexReader` + `PexCallSiteAnalyzer` + `PexSurgicalPatcher`):**
  * Auto-detects **Big-Endian** (`0xFA57C0DE`, Skyrim LE/SE) vs **Little-Endian** (`0xDEC057FA`, Fallout 4+).
  * Splices **only** the string table between `StringTableOffset` and `PostStringTableOffset` so bytecode jump offsets remain invariant.
  * Enforces **3-tier call-site allowlist classification**:
    * `TIER_1_UI_SAFE`: UI display literals inside `SKI_ConfigBase` (`Add*Option*`, `SetInfoText`, `Pages[]` via `0x21 ArraySetElement`, and `uiArgs` of `*ST` methods) or `Debug.Notification`/`MessageBox`.
    * `TIER_2_REVIEW_GATED`: Pure string literals (`ident == 2`) not used in any structural slot, comparison, or allowlisted UI sink.
    * `TIER_3_STRUCTURAL_LOCKED`: Any index referenced by debug info, objects, states, variables, properties, `ident == 1` identifiers, `*ST` state-ID args (`lockedArgs`), comparisons (`0x0F..0x13`), `tier3StructuralCalls`, or asset paths. Hard-blocked from editing and patching, with upstream `SHA-256` hash verification before writing.
* **Extended Text & Mod Formats (`ModTranslator.Formats.Exchange`):**
  * **SkyUI `Interface/Translations/*_LANG.txt`:** UTF-16LE with BOM `$Key\tValue` parser/writer.
  * **FOMOD `ModuleConfig.xml` (`FomodXmlFormatPlugin`):** Extracts and surgically writes `<moduleName>`, `<installStep name>`, `<group name>`, `<plugin name>`, and `<description>` while preserving XML hierarchy, conditions, and `<files>` mappings verbatim.
  * **MCM Helper, Description Framework, & Generic JSON/XML (`StructuredJsonXmlFormatPlugin`):** Schema- and path-aware JSON/XML codecs preserving structural keys and formatting.
  * **Dynamic String Distributor (`DsdJsonExporter` / `DsdJsonImporter`):** Lossless import/export of `SKSE/Plugins/DynamicStringDistributor/<Plugin>/*.json` arrays (`form_id`, `type`, `index`, `original`, `string`).

---

## 5. Host ↔ WebView2 UI JSON-RPC 2.0 Contracts

```mermaid
sequenceDiagram
    participant Popout as "Pop-Out Window (Monitor 2)"
    participant MainUI as "Primary Dockview UI (Monitor 1)"
    participant Host as "JsonRpcDispatcher (WPF/WebView2)"
    participant DB as ".locproj SQLite (WAL)"
    participant MCP as "External IDE Agent (mcp-serve)"

    Popout->>MainUI: "BroadcastChannel('mod-workbench-sync')"
    MainUI->>Host: "window.chrome.webview.postMessage (JSON-RPC)"
    Host->>DB: "Read/Write Transaction (HITL_GUARD active)"
    MCP->>DB: "submit_translation_candidates -> ai_candidates (WAL)"
    Host-->>Host: "1.5s Watermark Poller detects new candidate_id"
    Host->>MainUI: "host.projectExternallyUpdated notification"
    MainUI->>Popout: "Sync refreshed candidate badges"
```

All WebView2 UI calls serialize over `window.chrome.webview.postMessage` using JSON-RPC 2.0 envelopes (`camelCase`) routed through `JsonRpcDispatcher`:

| Namespace | Registered Methods |
| :--- | :--- |
| **`app` / `settings` / `i18n` / `session`** | `app.getInitialState`, `settings.get`, `settings.save`, `settings.reset`, `i18n.listExternalLocales`, `i18n.loadExternalLocale`, `i18n.exportTemplate`, `i18n.importLocaleFile`, `session.getState`, `session.saveProjectState`, `session.resetProjectLayout`, `session.getLiveMcpSummary` |
| **`project` / `bsa` / `system`** | `project.pickAndOpen`, `project.openPath`, `project.listRecent`, `project.removeRecent`, `project.pickFile`, `project.pickSaveLocProj`, `project.suggestLocProjPath`, `project.quickStartFromPlugin`, `project.importFilesByPath`, `project.createAndOpen`, `project.createBranch`, `project.pickAndImportContainer`, `project.pickAndHydrateLegacy`, `project.removeContainer`, `project.optimizeDatabase`, `project.propagateBranches`, `bsa.pickAndList`, `bsa.listEntries`, `bsa.importEntries`, `system.pickFolder`, `system.openFolder` |
| **`units` / `rereading` / `audio`** | `units.queryPage`, `units.getContextInspector`, `units.saveEdit`, `units.setHitlState`, `units.undo`, `units.setMcpQueue`, `units.clearMcpQueue`, `rereading.loadFile`, `rereading.clear`, `rereading.adopt`, `audio.resolveUnitVoice`, `audio.pickVoiceRoot`, `audio.loadFile`, `audio.getVoiceRoots` |
| **`dictionary` / `consistency` / `matrix`** | `dictionary.list`, `dictionary.updateStack`, `dictionary.harvestBaseGame`, `dictionary.harvestFromLocProj`, `dictionary.applyCascade`, `dictionary.evaluateUnit`, `dictionary.search`, `dictionary.export`, `dictionary.import`, `consistency.audit`, `consistency.unify`, `matrix.listPresets`, `matrix.savePreset`, `matrix.exportPreset`, `matrix.importPreset`, `matrix.apply` |
| **`data` / `spreadsheet` / `glossary` / `qa` / `assets` / `export`** | `data.findReplace`, `data.batchClean`, `data.bulkTransition`, `spreadsheet.propagateSameSource`, `spreadsheet.fillDown`, `spreadsheet.paste`, `spreadsheet.exportText`, `glossary.list`, `glossary.upsert`, `glossary.delete`, `glossary.importBulk`, `qa.runBranchCheck`, `assets.list`, `assets.create`, `assets.update`, `export.buildPackage` |
| **`ai` (Outbound & Inbound MCP)** | `ai.detectConnections`, `ai.testConnection`, `ai.probeMcpTools`, `ai.getMcpServerSnippet`, `ai.writeAntigravityMcpConfig`, `ai.preflightEstimate`, `ai.startBatch`, `ai.resolveCandidate` |
| **Host → UI Push Notifications** | `host.progress` (`{ jobId, phase, current, total, message }`), `ai.jobProgress`, `host.projectExternallyUpdated` (`{ maxCandidateId, totalCandidates, latestJobId }` emitted on external SQLite WAL candidate writes) |

### Example: `export.buildPackage` & DSD JSON Output

```json
{
  "jsonrpc": "2.0",
  "id": "401",
  "method": "export.buildPackage",
  "params": {
    "branchSlug": "v2.0",
    "profile": "DSD_HYBRID_FOMOD",
    "outputDir": "release-build"
  }
}
```

Generated DSD file (`SKSE/Plugins/DynamicStringDistributor/CompanionQuestMod.esp/CompanionQuestMod_es.json`):

```json
[
  {
    "form_id": "0x000800|CompanionQuestMod.esp",
    "type": "QUST FULL",
    "index": 0,
    "original": "A Companion's Trial",
    "string": "La Prueba del Compañero"
  },
  {
    "form_id": "0x000803|CompanionQuestMod.esp",
    "type": "INFO NAM1",
    "index": 0,
    "original": "Follow me to Whiterun, <Alias=Player>.",
    "string": "Sígueme a Carrera Blanca, <Alias=Player>."
  }
]
```

---

## 6. Built-In MCP `stdio` Server (`LocProjMcpServer` `v1.3.0`)

Invoked via `ModLocalizationWorkbench.exe mcp-serve --proj <path.locproj> [--workspace-state <path>]` (protocol `2024-11-05`, accepting both newline-delimited JSON-RPC 2.0 and `Content-Length` framed messages over unbuffered UTF-8 `stdio`, and accepting both `camelCase` and `snake_case` argument keys; `branchSlug` defaults automatically to the project's primary branch when omitted):

| # | MCP Tool Name | Access | Purpose & Key Arguments |
| :--- | :--- | :--- | :--- |
| `1` | `get_project_summary` | Read | Returns project metadata, branches, imported containers, and translation/approval counts. |
| `2` | `get_active_selection` | Read | Reads live `selectedUnitId`, `checkedUnitIds`, active tab filters, and `queuedMcpCount` from `workspace.state.json`, optionally embedding full `get_unit_context` + `includeNeighborUnits` (`0..10`). |
| `3` | `search_units` | Read | Queries units by `searchQuery`, `searchMode` (`smart`/`substring`/`exact`/`regex`/`fts5`), `searchScope`, `hitlStates`, `qaSeverities`, `recordSigs`, `pexSafetyTiers`, `targetPresence`, `onlyQueuedForMcp`, `unitIds`, `formKeys`, `limit`, `offset`. |
| `4` | `get_unit_context` | Read | Returns full speaker `NPC_`, owning `QUST`, `DIAL` topic conversation thread, fuzzy TM, glossary hits, and QA report for `unitId`. |
| `5` | `get_untranslated_batch` | Read | Fetches context-enriched untranslated (or `includeNeedsReview`) units with speaker, quest, thread, glossary hits, and `N5` `canonicalTerms` (supports `onlyQueuedForMcp`, `onlyWithoutPendingCandidates`, `unitIds`, `formKeys`, `questFormKey`, `recordSigs`, `excludeRecordSigs`). |
| `6` | `get_batch_for_translation` | Read | Alias of `get_untranslated_batch` for agent compatibility. |
| `7` | `list_glossary` | Read | Lists all project terminology rules (`PREFERRED`, `DO_NOT_TRANSLATE`, `FORBIDDEN`). |
| `8` | `validate_translation_qa` | Read | Runs `DeterministicQaLinter` on `{ unitId, candidateText }` without mutating the database. |
| `9` | `submit_translation_candidates` | Staged Write | Runs QA and stages `{ items: [{ unitId, candidateText, rationaleNote }] }` into `ai_candidates` (`status: PENDING_REVIEW`, `providerKind: MCP_SERVER`). Never overwrites `target_text`, `APPROVED`, or `LOCKED` rows; auto-clears `queued_for_mcp` when `clearQueueFlag` is `true` (default). |
| `10` | `list_asset_tasks` | Read | Lists rasterized `.DDS`/`.PNG` localization tasks for a branch. |
| `11` | `update_asset_task` | Write | Updates `transcribedSourceText`, `approvedTargetText`, `qaStatus`, and `notes` for `assetTaskId`. |
| `12` | `run_branch_qa` | Write (QA) | Re-evaluates deterministic QA across all units in a branch and returns summary counts. |
| `13` | `dictionary_list_active` | Read | Lists active stacked `.locdict` dictionaries auto-discovered from `dictionaries/`. |
| `14` | `dictionary_lookup_terms` | Read | Evaluates `N1`–`N5` dictionary cascade and returns `N5` canonical term chips with confidence/entropy for `{ sourceText, recordSig?, subrecordSig?, formKey? }`. |
