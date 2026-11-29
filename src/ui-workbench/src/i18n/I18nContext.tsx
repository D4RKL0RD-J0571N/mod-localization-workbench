import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import type { ReactNode } from 'react';
import { callRpc } from '../rpc/bridge';
import type { ExternalLocaleInfo } from '../types/workbench';
import { EN_STRINGS, type TranslationKey } from './en';
import { ES_STRINGS } from './es';

export interface LocaleOptionItem {
  code: string;
  label: string;
  builtIn: boolean;
  author?: string;
}

interface I18nContextValue {
  locale: string;
  availableLocales: LocaleOptionItem[];
  localesDir: string;
  coverage: { translated: number; total: number; pct: number };
  t: (key: TranslationKey, vars?: Record<string, string | number>) => string;
  reloadExternalLocales: () => Promise<void>;
  exportTemplate: () => Promise<{ path: string; localesDir: string }>;
  importLocaleFile: () => Promise<{ cancelled?: boolean; installed?: ExternalLocaleInfo }>;
}

const BUILTIN_MAPS: Record<string, Record<string, string>> = {
  en: EN_STRINGS,
  es: ES_STRINGS
};

const BUILTIN_OPTIONS: LocaleOptionItem[] = [
  { code: 'en', label: 'English (en)', builtIn: true },
  { code: 'es', label: 'Español (es)', builtIn: true }
];

const I18nContext = createContext<I18nContextValue | null>(null);

function interpolate(template: string, vars?: Record<string, string | number>): string {
  if (!vars) return template;
  return template.replace(/\{(\w+)\}/g, (_, k: string) => (vars[k] !== undefined ? String(vars[k]) : `{${k}}`));
}

/** Provides typed UI localization with built-in EN/ES and live external community JSON locale bundles. */
export function I18nProvider({
  locale,
  initialExternalLocales,
  initialLocalesDir,
  children
}: {
  locale: string;
  initialExternalLocales?: ExternalLocaleInfo[];
  initialLocalesDir?: string;
  children: ReactNode;
}) {
  const [externalLocales, setExternalLocales] = useState<ExternalLocaleInfo[]>(initialExternalLocales ?? []);
  const [localesDir, setLocalesDir] = useState(initialLocalesDir ?? 'locales');
  const [externalStrings, setExternalStrings] = useState<Record<string, string> | null>(null);

  useEffect(() => {
    if (initialExternalLocales) setExternalLocales(initialExternalLocales);
    if (initialLocalesDir) setLocalesDir(initialLocalesDir);
  }, [initialExternalLocales, initialLocalesDir]);

  useEffect(() => {
    if (BUILTIN_MAPS[locale]) {
      setExternalStrings(null);
      return;
    }
    void callRpc<{ found: boolean; strings?: Record<string, string> }>('i18n.loadExternalLocale', { code: locale })
      .then((r) => setExternalStrings(r.found && r.strings ? r.strings : null))
      .catch(() => setExternalStrings(null));
  }, [locale]);

  const reloadExternalLocales = useCallback(async () => {
    const r = await callRpc<{ localesDir: string; locales: ExternalLocaleInfo[] }>('i18n.listExternalLocales');
    setLocalesDir(r.localesDir);
    setExternalLocales(r.locales);
    if (!BUILTIN_MAPS[locale]) {
      const loaded = await callRpc<{ found: boolean; strings?: Record<string, string> }>('i18n.loadExternalLocale', { code: locale });
      setExternalStrings(loaded.found && loaded.strings ? loaded.strings : null);
    }
  }, [locale]);

  const exportTemplate = useCallback(async () => {
    return callRpc<{ path: string; localesDir: string }>('i18n.exportTemplate', { strings: EN_STRINGS });
  }, []);

  const importLocaleFile = useCallback(async () => {
    const r = await callRpc<{ cancelled?: boolean; installed?: ExternalLocaleInfo; localesDir?: string; locales?: ExternalLocaleInfo[] }>('i18n.importLocaleFile');
    if (!r.cancelled && r.locales) {
      setExternalLocales(r.locales);
      if (r.localesDir) setLocalesDir(r.localesDir);
    }
    return r;
  }, []);

  const activeMap = BUILTIN_MAPS[locale] ?? externalStrings ?? EN_STRINGS;

  const t = useCallback((key: TranslationKey, vars?: Record<string, string | number>): string => {
    const raw = activeMap[key] || EN_STRINGS[key] || key;
    return interpolate(raw, vars);
  }, [activeMap]);

  const availableLocales = useMemo<LocaleOptionItem[]>(() => {
    const map = new Map<string, LocaleOptionItem>(BUILTIN_OPTIONS.map((o) => [o.code, o]));
    for (const ext of externalLocales) {
      map.set(ext.code, {
        code: ext.code,
        label: ext.nativeName !== ext.name ? `${ext.nativeName} — ${ext.name} (${ext.code})` : `${ext.nativeName} (${ext.code})`,
        builtIn: false,
        author: ext.author
      });
    }
    return Array.from(map.values());
  }, [externalLocales]);

  const coverage = useMemo(() => {
    const keys = Object.keys(EN_STRINGS) as TranslationKey[];
    const translated = keys.filter((k) => Boolean(activeMap[k]?.trim())).length;
    return { translated, total: keys.length, pct: Math.round((translated / keys.length) * 100) };
  }, [activeMap]);

  const value = useMemo(
    () => ({ locale, availableLocales, localesDir, coverage, t, reloadExternalLocales, exportTemplate, importLocaleFile }),
    [locale, availableLocales, localesDir, coverage, t, reloadExternalLocales, exportTemplate, importLocaleFile]
  );

  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>;
}

/** Hook returning the current app UI translator `t`, locale list, and community i18n tools. */
export function useI18n(): I18nContextValue {
  const ctx = useContext(I18nContext);
  if (!ctx) throw new Error('useI18n must be used within I18nProvider.');
  return ctx;
}
