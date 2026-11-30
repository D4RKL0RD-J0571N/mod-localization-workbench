# Planned Feature: In-App Image & Texture Localization Studio

> **Navigation:** [Project README](../README.md) · [Suite v2 Architecture](architecture-suite-v2.md) · [Core Architecture & HITL](architecture.md) · [SQLite Schema](database-schema.md)  
> **Status:** Planned Architecture (not yet implemented — `asset_localization_tasks` checklist tracking and MCP tools `list_asset_tasks` / `update_asset_task` are already live in `v0.4.0`)

Many mods ship in-world signage, posters, loading-card artwork, and UI textures as `.dds` files (inside `.bsa` archives or loose `textures/` folders) whose embedded text currently requires external image editors. The **In-App Image & Texture Localization Studio** is planned to bring end-to-end `.dds` localization directly into the workbench while preserving original art style, typography, and mod context.

---

## Architecture Overview

```mermaid
flowchart LR
    A["BSA / Loose .dds"] --> B["DdsTextureCodec\n(ModTranslator.Binary.Bethesda)"]
    B --> C["RGBA PNG Preview + DXGI Metadata\n(BC1/BC3/BC7, Mips, WxH)"]
    C --> D["Asset Studio Canvas\n(src/ui-workbench)"]
    D --> E{"Editing Mode"}
    E -->|"Mode A: Painted / Curved / Stylized"| F["ImageEditGateway\n(Gemini / Local Image-Edit HTTP)"]
    E -->|"Mode B: Crisp UI / Cards / Posters"| G["Region Mask + Inpaint + Vector Text Layer\n(SkiaSharp / HTML5 Canvas)"]
    F --> H["Layer & Provenance Store\n(asset_localization_tasks + layer JSON)"]
    G --> H
    H --> I["Before/After Split QA + DdsEncoder"]
    I --> J["FOMOD textures/.../*.dds\n(ReleasePackageExporter)"]
```

---

## Layer-by-Layer Design

### 1. Native `.dds` Codec (`ModTranslator.Binary.Bethesda`)
- **`DdsTextureCodec`:** Decode `.dds` textures (DXT1/BC1, DXT5/BC3, BC5, BC7, uncompressed RGBA, mipmaps) directly from disk or `BsaArchiveReader` streams into RGBA PNGs for live WebView2 preview.
- **Format-Preserving Re-Encode:** Capture original `DxgiFormat`, `Width`, `Height`, `MipMapCount`, and alpha metadata so edited textures re-encode into drop-in game-ready `.dds` files with matching mipmaps and block compression.

### 2. Non-Destructive Layer Schema (`ModTranslator.Domain` & `ModTranslator.Persistence.Sqlite`)
- Extend `asset_localization_tasks` with `source_dds_path`, `dxgi_format`, `width`, `height`, `layer_spec_json`, and `baked_dds_path`.
- Persist region bounding boxes (`[x, y, w, h, rotation]`), OCR source text, target translation, matched font family/size/weight, sampled fill/stroke/shadow colors, and edit mode (`AI_INPAINT_EDIT` vs `VECTOR_LAYER`) inside `.locproj` so wording fixes can be re-baked in one click without restarting.

### 3. Hybrid Multimodal Editing (`ModTranslator.AiGateway`)
- **Context & OCR Extraction:** Vision pass detects text regions and surface/typography attributes while pulling matching mod glossary terms and linked `BOOK`/`QUST` context from `.locproj`.
- **Mode A — AI Style-Preserving Image Edit:** For painted posters, weathered wood signs, banners, and curved/hand-lettered artwork. Sends the source PNG, masked text regions, approved `source -> target` text, and glossary context to an image-editing provider (such as Gemini image editing or a local ComfyUI/Flux/Qwen-Image-Edit HTTP endpoint) constrained strictly to the masked text.
- **Mode B — Inpaint + Vector Typography Layer:** For crisp UI cards, menus, and multi-line notices. Removes original text via patch/AI inpainting and renders localized text via `SkiaSharp` / HTML5 `<canvas>` with matched font family, sampled color, drop shadow/outline, and auto-fit sizing.

### 4. Interactive Studio & Direct FOMOD Export (`ModTranslator.Host.Desktop`, `src/ui-workbench`, `ModTranslator.Formats.Exchange`)
- Add JSON-RPC handlers (`assets.previewTexture`, `assets.detectRegions`, `assets.runAiImageEdit`, `assets.saveLayerSpec`, `assets.bakeDds`) and an interactive **Texture Studio** split-view with brush/box region selection, live typography controls, and a Before/After QA slider.
- Extend `ReleasePackageExporter` to emit approved, baked `.dds` textures directly into `<branchFolder>/textures/.../*.dds` inside FOMOD packages.
