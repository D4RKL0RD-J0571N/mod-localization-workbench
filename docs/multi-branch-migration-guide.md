# Multi-Branch Migration Playbook: Modernizing Legacy ESP Replacers to DSD + FOMOD

> **Navigation:** [Project README](../README.md) · [Suite v2 Architecture](architecture-suite-v2.md) · [Core Architecture & HITL](architecture.md) · [Binary Formats & Contracts](binary-formats-and-contracts.md) · [User & CLI Guide](user-and-cli-guide.md)

This playbook documents the recommended workflow when upgrading a legacy Skyrim SE translation distributed as a monolithic `.ESP` replacer across a major upstream mod rewrite (for example, a stable `v1.x` legacy branch alongside an expanded `v2.x` remake).

---

## 1. Why Legacy `.ESP` Replacers Break Across Major Mod Updates

When an upstream mod evolves from `v1.x` to `v2.x`:
1. **Header Flag & Master Shifts:** Upstream plugins often switch to `ESM`-flagged (`0x00000001`) or add new `TES4:MAST` dependencies. Installing an older translated `.ESP` overwrites those flags and shifts local `FormID` indices (`04xxxxxx` → `05xxxxxx`), breaking quests, references, and save games.
2. **MCM & Script Rewrites:** If an upstream mod replaces or expands its MCM script (`SKI_ConfigBase`) without SkyUI `Interface/Translations/*_LANG.txt` `$` keys, shipping an older `.ESP` disconnects quest properties (`VMAD`) and causes the MCM menu to disappear entirely for players.
3. **Mixed Voiced vs. Silent Dialogue:** Older branches may rely on *Fuz Ro D-oh* silent subtitle timers while newer remakes introduce thousands of `.FUZ` voice files.
4. **Redundant FOMOD Texture Payloads:** Older FOMOD manifests frequently duplicate unmodified base `.DDS` textures or use `SelectAny` groups instead of mutually exclusive `SelectExactlyOne` choices.

---

## 2. Five-Step Modernization Pipeline

```mermaid
flowchart LR
    S1["1. Inspect\nESP + PEX + Masters"] --> S2["2. Bootstrap\nDual-Branch .locproj + .locdict"]
    S2 --> S3["3. Resolve QA\nTags, Books, & .FUZ Audio"]
    S3 --> S4["4. Patch .PEX\nTier 1 UI Labels Only"]
    S4 --> S5["5. Export Release\nDSD JSON + SelectExactlyOne FOMOD"]
```

### Step 1 — Audit All Branches with `inspect`
Inspect the legacy translation `.ESP`, the `v1.x` upstream `.ESP`/`.PEX`, and the `v2.x` upstream `.ESP`/`.PEX` to record master lists, record counts, and `.PEX` `Tier1UiSafe` MCM literal counts.

### Step 2 — Bootstrap a Dual-Branch `.locproj`
Import both `v1.x` and `v2.x` into one `.locproj` project using `ModLocalizationWorkbench.exe bootstrap --legacy-esp ...` (or **Data Ops → Project & Files** in the desktop GUI):
* Canonical origin-master `FormKey` (`PluginName:LocalHex6`) matches existing legacy translations across master ordinal shifts (`04xxxxxx` → `05xxxxxx`) automatically.
* Harvest your Skyrim `Data/` folder into an official `.locdict` dictionary to auto-fill any untouched vanilla records (`N1`) and surface `N5` canonical terminology chips.
* Shared unchanged records translate once and propagate across branches via **Sync Branches** (`PropagateMatchingTranslations`).
* Records whose English source changed between `v1.x` and `v2.x` automatically surface under `NEEDS_REVIEW` with inline `previous_source_text` diffs (and optional Side-by-Side **Rereading** comparison).

### Step 3 — Resolve Deterministic QA Findings & Verify Audio/Book Layout
Filter the grid by **QA Errors** and **QA Warnings** to fix legacy translation regressions before building:
* Restore dropped or accidentally translated engine tags (`<mag>`, `<dur>`, `<Alias=...>`, `[pagebreak]`).
* Inspect `BOOK:DESC` pagination in the **Book Preview** dock panel and listen to voiced `v2.x` `.FUZ`/`.XWM` lines directly in the **Context Inspector** while reviewing `QA_SUBTITLE_PACING` warnings against silent `v1.x` `Fuz Ro D-oh` timing.

### Step 4 — Translate Hardcoded `.PEX` MCM Strings Safely
Filter by the `scripts\*.pex` container (`TIER_1_UI_SAFE` only):
* Translate `Add*Option*`, `Add*OptionST` display labels, `SetInfoText` tooltips, and `Pages[]` tab titles.
* `TIER_3_STRUCTURAL_LOCKED` state identifiers (e.g., `OPT_TOGGLE_ST`) remain permanently protected so MCM state callbacks never break at runtime.

### Step 5 — Export a Clean DSD + Branch-Isolated FOMOD Package

Target release archive structure:

```text
ModTranslation_DSD_FOMOD/
├── fomod/
│   ├── info.xml
│   └── ModuleConfig.xml
├── 01_v1_stable/
│   ├── SKSE/Plugins/DynamicStringDistributor/CompanionQuestMod.esp/CompanionQuestMod_es.json
│   └── scripts/CQ_McmConfigScript.pex
└── 02_v2_remake/
    ├── SKSE/Plugins/DynamicStringDistributor/CompanionQuestMod.esp/CompanionQuestMod_es.json
    └── scripts/CQ_McmConfigScript.pex
```

Valid FOMOD `ModuleConfig.xml` pattern using mutually exclusive `SelectExactlyOne` groups (zero redundant base-texture duplication):

```xml
<config xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
        xsi:noNamespaceSchemaLocation="http://qconsulting.ca/fo3/ModConfig5.0.xsd">
  <moduleName>Companion Quest Mod — Localization (DSD)</moduleName>
  <moduleDependencies operator="And">
    <fileDependency file="CompanionQuestMod.esp" state="Active" />
  </moduleDependencies>
  <installSteps order="Explicit">
    <installStep name="1. Installed Base Version">
      <optionalFileGroups order="Explicit">
        <group name="Select installed mod version" type="SelectExactlyOne">
          <plugins order="Explicit">
            <plugin name="v1.5 Stable">
              <description>Installs DSD strings and the SHA-256-matched MCM script for v1.5.</description>
              <files>
                <folder source="01_v1_stable" destination="" priority="0" />
              </files>
              <typeDescriptor>
                <type name="Optional" />
              </typeDescriptor>
            </plugin>
            <plugin name="v2.0 Remake">
              <description>Installs DSD strings and the SHA-256-matched MCM script for v2.0.</description>
              <files>
                <folder source="02_v2_remake" destination="" priority="0" />
              </files>
              <typeDescriptor>
                <type name="Recommended" />
              </typeDescriptor>
            </plugin>
          </plugins>
        </group>
      </optionalFileGroups>
    </installStep>
  </installSteps>
</config>
```
