# Contributing to Mod Localization Workbench

> **Navigation:** [Project README](README.md) · [User & CLI Guide](docs/user-and-cli-guide.md) · [Translating the App UI](docs/translating-the-app.md) · [Core Architecture](docs/architecture.md)

We welcome contributions from **Skyrim SE / AE mod translators, linguists, `.NET 9` / TypeScript developers, and MCP / AI workflow builders**. Because this repository ships clean community extension folders alongside the single executable, you can contribute meaningfully both **with** and **without** writing code.

---

## Community Ways to Contribute (Zero Code Required)

```mermaid
flowchart LR
    C1["UI Translators"] -->|"Add locales/code.json"| PR["Pull Request or Community Pack"]
    C2["Glossary Curators"] -->|"Share .locdict / .tsv / .tmx"| PR
    C3["Style & Dialect Editors"] -->|"Author rules/preset.json"| PR
    C4["Modders & Engineers"] -->|"Extend configs/, C#, React UI"| PR
```

1. **Application Interface Translations (`locales/*.json`):**
   * Export `en.template.json` directly from **Settings (`⚙`) → Translate the App** (or grab it from the portable release `locales/` folder).
   * Translate the keys into your language while keeping `{placeholders}` intact, test locally with **Reload Locales**, and open a PR! See [Translating the App UI](docs/translating-the-app.md).
2. **Community `.locdict` Dictionaries & Terminologies:**
   * Share `.locdict`, `.locdict.json`, `.tsv`, or W3C `.tmx` glossaries for lore categories, spell schools, creation/mod packs, or regional Spanish/French/German/Portuguese/Polish/Japanese canons.
3. **Replacement Matrix Rule Presets (`rules/*.json`):**
   * Contribute curated typography cleanup, quotation normalization, or dialect-adaptation rules (`es-ES` → `es-419`, formal/informal conventions).
4. **Game & Subrecord Registry Profiles (`configs/*.json`):**
   * Help expand `configs/*.subrecords.json` or `.pex-allowlist.json` with verified safe MCM functions or additional Bethesda record signatures (`fallout4`, `starfield`, `skyrimle`).

---

## Code Contributions (`.NET 9` + `React 18 / TypeScript`)

### Core Invariants We Strictly Enforce

1. **Zero Proprietary / Third-Party Bethesda Parsers:** All binary codecs (`ESP`, `ESM`, `ESL`, `VMAD`, `STRINGS`, `BSA`, `PEX`, `FUZ`/`XWM`) must remain 100% clean-room implementations against public specifications.
2. **Zero-Edit Byte Passthrough & `HITL_GUARD`:**
   * Unedited `.ESP` records must preserve exact original bytes (`BuildPluginBytes(..., emptyMap)` SHA-256 invariant).
   * AI/MCP code paths must **never** bypass `session_actor_context` triggers (`trg_tu_protect_approved_locked`) or mutate `APPROVED` / `LOCKED` rows silently.
3. **Public-Repo Neutrality:** Never commit third-party copyrighted mod strings, proprietary test binaries, or local machine paths into `tests/` or `docs/` — always use deterministic synthetic in-memory fixtures.
4. **Single-Window RPC Bridge Rule:** `dockview` pop-out panels communicate strictly over `BroadcastChannel('mod-workbench-sync')` through the single primary `JsonRpcDispatcher`.

### Local Verification Before Opening a PR

```powershell
# 1. Build and type-check the React + Dockview UI
cd src/ui-workbench
npm ci
npx tsc --noEmit
npm run build

# 2. Run the full 40-test .NET 9 xUnit suite
cd ../..
dotnet test ModTranslator.sln -c Release

# 3. Optional: Verify single-file portable packaging & smoke checks
./scripts/package-release.ps1
```
