# Translating Mod Localization Workbench (App UI i18n)

> **Navigation:** [Project README](../README.md) · [User & CLI Guide](user-and-cli-guide.md) · [Packaging & Releasing](releasing.md)

Skyrim Special Edition / Anniversary Edition is played in many languages worldwide. **Mod Localization Workbench** supports external JSON UI translation packs so anyone can localize the application interface without modifying source code or recompiling.

---

## Built-In Languages

- **English (`en`)** — Canonical source dictionary (`src/ui-workbench/src/i18n/en.ts`)
- **Spanish (`es`)** — Built-in translation (`src/ui-workbench/src/i18n/es.ts`)

---

## Adding a Community Language (No Build Required)

```mermaid
flowchart LR
    Export["Settings -> Export en.template.json"] --> Copy["Copy to locales/code.json"]
    Copy --> Edit["Translate strings + Keep {placeholders}"]
    Edit --> Reload["Click Reload Locales or Import Locale"]
    Reload --> Share["Share on GitHub PR or Community Pack!"]
```

> [!TIP]
> You never need `.NET` or `Node.js` to localize the interface — partial translations automatically fall back to English per missing key so you can iterate live while translating mods!

1. Open **Settings (`⚙`) → Translate the App** inside the workbench.
2. Click **Export `en.template.json`** — this writes a clean starter JSON file into your `locales/` directory (`./locales/` in portable mode, or `%LOCALAPPDATA%\ModLocalizationWorkbench\locales\` otherwise).
3. Duplicate `en.template.json` to `<code>.json` (for example `fr.json`, `de.json`, `it.json`, `pt-BR.json`, `ru.json`, `pl.json`, `ja.json`, `zh-CN.json`, or `ko.json`).
4. Update `_meta` and translate the values under `"strings"`:

```json
{
  "_meta": {
    "code": "fr",
    "name": "French",
    "nativeName": "Français",
    "author": "Community Translator"
  },
  "strings": {
    "top.openPlugin": "Ouvrir un plugin",
    "top.export": "Exporter",
    "filter.reset": "Réinitialiser les filtres ({count})"
  }
}
```

5. Preserve `{placeholders}` such as `{count}`, `{code}`, `{chars}`, `{branch}`, and `{px}` verbatim.
6. Any key left untranslated automatically falls back to English so partial translations work safely immediately.
7. Click **Reload Locales** (or **Import Locale (`.json`)**) inside **Settings → Translate the App** and switch to your language under **General & Language**.
