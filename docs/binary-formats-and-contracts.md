# Clean-Room Binary Formats & JSON-RPC 2.0 Contracts

> **Navigation:** [Project README](../README.md) · [Architecture & HITL](architecture.md) · [SQLite Schema](database-schema.md) · [User & CLI Guide](user-and-cli-guide.md)

All binary readers and writers in `ModTranslator.Binary.Bethesda` are written from scratch in `.NET 9` against public format specifications without any third-party Bethesda parser libraries.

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

When `EspSurgicalWriter` exports a `.esp` file:
1. Records with **zero** matching edits in the translation map write their exact original 24-byte header and `RawPayload` verbatim—without decompressing or re-serializing non-text subrecords.
2. Edited records decompress if `0x00040000` is set, rewrite only matched subrecord payloads (emitting `XXXX` prefixes if `> 65,535` bytes and `" "` padding where `requireNonNullSpacePad` applies), and recompress if `0x00040000` was originally set.
3. Parent `GRUP.GroupSize` fields are updated bottom-up.
4. **Zero-edit invariant:** `BuildPluginBytes(doc, registry, emptyMap)` always produces the exact `SHA-256` hash of the input plugin.

---

## 2. Canonical `FormKey` Normalization & `VMAD` Codec

* **Canonical `FormKey`:** Raw `FormID` high bytes shift whenever an upstream mod inserts or reorders `TES4:MAST` masters (for example, inserting an optional master at ordinal `04` shifts self-owned records from `04xxxxxx` to `05xxxxxx`). Every FormID is normalized on read to:
  * `FormKey = "{OwnerPluginName}:{LocalId24:X6}"` (e.g. `CompanionQuestMod.esp:000803`)
  * `StableUnitKey = "{FormKey}|{RecordSig}|{SubrecordSig}|{SubrecordIndex}"`
* **`VMAD` v4/v5 Script Properties:** `VmadCodec` walks attached Papyrus scripts (`scriptName`, `status`, `propCount`) and extracts/patches `propType == 2` (`wstr`) and `propType == 12` (`string[]`) properties while copying all object pointers and trailing quest/topic fragment bytecode verbatim.

---

## 3. Data-Driven Configuration Registries (`configs/`)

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

## 4. `.STRINGS`, `.BSA` (LZ4), `.FUZ`, & 3-Tier `.PEX` Engine

* **External String Tables (`StringsTableCodec`):** Reads and writes `.STRINGS` (null-terminated) and `.DLSTRINGS`/`.ILSTRINGS` (`u32 length` + null-terminated text) indexed by `Count (u32)`, `DataSize (u32)`, and `(StringId, RelativeOffset)` directory pairs.
* **`.BSA` Archives (`BsaArchiveReader` + `Lz4FrameDecoder`):** Reads v104 (`ZLibStream`) and v105 (`0x184D2204` LZ4 Frame decoded in pure `Span<byte>` C# from the public LZ4 Frame specification).
* **`.FUZ` Audio Duration (`FuzAudioReader`):** Skips the `12`-byte `"FUZE"` header + embedded LIP payload and reads `fmt.avgBytesPerSec` and `data.chunkSize` from the embedded `RIFF`/xWMA stream to compute `durationMs = round(dataSize * 1000 / avgBytesPerSec)`.
* **Compiled Papyrus `.PEX` (`PexReader` + `PexCallSiteAnalyzer` + `PexSurgicalPatcher`):**
  * Auto-detects **Big-Endian** (`0xFA57C0DE`, Skyrim LE/SE) vs **Little-Endian** (`0xDEC057FA`, Fallout 4+).
  * Splices **only** the string table between `StringTableOffset` and `PostStringTableOffset` (instruction bytecode references string table indices, so bytecode jump offsets remain invariant).
  * Enforces **3-tier call-site allowlist classification**:
    * `TIER_1_UI_SAFE`: UI display literals inside `SKI_ConfigBase` (`Add*Option*`, `SetInfoText`, `Pages[]` via `0x21 ArraySetElement`, and `uiArgs` of `*ST` methods) or `Debug.Notification`/`MessageBox`.
    * `TIER_2_REVIEW_GATED`: Pure string literals (`ident == 2`) not used in any structural slot, comparison, or allowlisted UI sink.
    * `TIER_3_STRUCTURAL_LOCKED`: Any index referenced by debug info, objects, states, variables, properties, `ident == 1` identifiers, `*ST` state-ID args (`lockedArgs`), comparisons (`0x0F..0x13`), `tier3StructuralCalls`, or asset paths. Hard-blocked from editing and patching, with upstream `SHA-256` hash verification before writing.

---

## 5. Host ↔ UI JSON-RPC 2.0 Contracts

All WebView2 UI calls serialize over `window.chrome.webview.postMessage` using standard JSON-RPC 2.0 envelopes.

### `units.queryPage`

```json
{
  "jsonrpc": "2.0",
  "id": "204",
  "method": "units.queryPage",
  "params": {
    "branchSlug": "v2.0",
    "offset": 0,
    "limit": 100,
    "hitlStates": ["UNTRANSLATED", "NEEDS_REVIEW"],
    "recordSigs": ["INFO", "DIAL"],
    "searchQuery": "Whiterun"
  }
}
```

### `units.getContextInspector`

```json
{
  "jsonrpc": "2.0",
  "id": "205",
  "result": {
    "unit": {
      "unitId": 4,
      "stableUnitKey": "CompanionQuestMod.esp:000803|INFO|NAM1|0",
      "formKey": "CompanionQuestMod.esp:000803",
      "recordSig": "INFO",
      "edid": "CQ_Info01",
      "subrecordSig": "NAM1",
      "sourceText": "Follow me to Whiterun, <Alias=Player>.",
      "targetText": "",
      "hitlState": "untranslated"
    },
    "speaker": {
      "formKey": "CompanionQuestMod.esp:000801",
      "edid": "CQ_Elara",
      "displayName": "Elara",
      "gender": "FEMALE",
      "race": "NordRace",
      "voiceType": "Default"
    },
    "quest": {
      "formKey": "CompanionQuestMod.esp:000800",
      "edid": "CQ_Quest01",
      "displayName": "A Companion's Trial"
    }
  }
}
```

### `export.buildPackage` & DSD JSON Output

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
