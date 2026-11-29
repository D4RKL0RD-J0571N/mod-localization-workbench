import { useCallback, useEffect, useRef, useState } from 'react';
import { callRpc } from '../rpc/bridge';
import type { AppUserSettings, MonoFontId, UiFontId } from '../types/workbench';

const STORAGE_KEY = 'mt_app_settings_v1';

export const DEFAULT_APP_SETTINGS: AppUserSettings = {
  uiLanguage: 'en',
  theme: 'dark',
  accentColor: '#3b82f6',
  uiFontFamily: 'system',
  monoFontFamily: 'cascadia',
  uiFontSizePx: 13,
  editorFontSizePx: 13,
  gridRowHeightPx: 32,
  defaultSourceLocale: 'en',
  defaultTargetLocale: 'es',
  defaultPageSize: 200,
  defaultAutoPropagate: false,
  defaultShowQuickFilters: false,
  showTutorialOnStartup: true
};

const UI_FONT_STACKS: Record<UiFontId, string> = {
  system: "'Segoe UI Variable', 'Segoe UI', system-ui, -apple-system, sans-serif",
  inter: "'Inter', 'Segoe UI Variable', system-ui, sans-serif",
  serif: "'Georgia', 'Cambria', 'Times New Roman', serif",
  readable: "'Verdana', 'Tahoma', 'Segoe UI', sans-serif"
};

const MONO_FONT_STACKS: Record<MonoFontId, string> = {
  cascadia: "'Cascadia Mono', 'JetBrains Mono', Consolas, monospace",
  jetbrains: "'JetBrains Mono', 'Cascadia Mono', Consolas, monospace",
  consolas: "Consolas, 'Courier New', monospace",
  fira: "'Fira Code', 'Cascadia Mono', Consolas, monospace"
};

function loadCachedSettings(): AppUserSettings {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) return DEFAULT_APP_SETTINGS;
    return { ...DEFAULT_APP_SETTINGS, ...(JSON.parse(raw) as Partial<AppUserSettings>) };
  } catch {
    return DEFAULT_APP_SETTINGS;
  }
}

function applyAppearanceVars(s: AppUserSettings): void {
  const root = document.documentElement;
  root.setAttribute('data-theme', s.theme);
  root.style.setProperty('--accent', s.accentColor);
  root.style.setProperty('--accent-hover', `color-mix(in srgb, ${s.accentColor} 84%, black)`);
  root.style.setProperty('--ui-font', UI_FONT_STACKS[s.uiFontFamily] ?? UI_FONT_STACKS.system);
  root.style.setProperty('--mono-font', MONO_FONT_STACKS[s.monoFontFamily] ?? MONO_FONT_STACKS.cascadia);
  root.style.setProperty('--ui-font-size', `${s.uiFontSizePx}px`);
  root.style.setProperty('--editor-font-size', `${s.editorFontSizePx}px`);
}

/** Manages user settings persisted in both host settings.json and localStorage with live CSS token sync. */
export function useAppSettings() {
  const [settings, setSettings] = useState<AppUserSettings>(loadCachedSettings);
  const settingsRef = useRef<AppUserSettings>(settings);
  settingsRef.current = settings;

  useEffect(() => {
    applyAppearanceVars(settings);
    try { localStorage.setItem(STORAGE_KEY, JSON.stringify(settings)); } catch { /* ignore */ }
  }, [settings]);

  const hydrateFromHost = useCallback((hostSettings?: AppUserSettings) => {
    if (!hostSettings) return;
    setSettings((prev) => {
      const next = { ...prev, ...hostSettings };
      settingsRef.current = next;
      return next;
    });
  }, []);

  const updateSettings = useCallback(async (patch: Partial<AppUserSettings>) => {
    const merged: AppUserSettings = { ...settingsRef.current, ...patch };
    settingsRef.current = merged;
    setSettings(merged);
    try {
      const saved = await callRpc<AppUserSettings>('settings.save', merged as unknown as Record<string, unknown>);
      if (saved && saved.uiLanguage) {
        settingsRef.current = saved;
        setSettings(saved);
      }
    } catch {
      // Keep localStorage copy active if host RPC is mocked/offline.
    }
  }, []);

  const resetSettings = useCallback(async () => {
    settingsRef.current = DEFAULT_APP_SETTINGS;
    setSettings(DEFAULT_APP_SETTINGS);
    try {
      const saved = await callRpc<AppUserSettings>('settings.reset');
      if (saved && saved.uiLanguage) {
        settingsRef.current = saved;
        setSettings(saved);
      }
    } catch { /* ignore */ }
  }, []);

  return { settings, hydrateFromHost, updateSettings, resetSettings };
}
