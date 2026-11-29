import { useEffect, useState } from 'react';
import { Download, ExternalLink, Globe, Palette, RefreshCw, RotateCcw, Sliders, Type, Upload, X } from 'lucide-react';
import { callRpc } from '../rpc/bridge';
import { COMMON_LANGUAGES } from '../constants/languages';
import { useI18n } from '../i18n/I18nContext';
import type { AppThemeId, AppUserSettings, MonoFontId, UiFontId } from '../types/workbench';

interface SettingsModalProps {
  settings: AppUserSettings;
  onUpdate: (patch: Partial<AppUserSettings>) => Promise<void>;
  onReset: () => Promise<void>;
  onNotify: (kind: 'info' | 'success' | 'warn' | 'error', msg: string) => void;
  onClose: () => void;
}

const THEME_PRESETS: Array<{ id: AppThemeId; label: string; bg: string; panel: string; text: string }> = [
  { id: 'dark', label: 'Matte Dark', bg: '#16181d', panel: '#1e2026', text: '#e6e8ee' },
  { id: 'paper', label: 'Warm Paper', bg: '#f5f5f2', panel: '#fcfcfa', text: '#1a1d24' },
  { id: 'nordic', label: 'Nordic Slate', bg: '#131b24', panel: '#1a2531', text: '#e5eef7' },
  { id: 'obsidian', label: 'Obsidian High-Contrast', bg: '#0b0d11', panel: '#14171f', text: '#f4f6fa' },
  { id: 'parchment', label: 'Parchment Sepia', bg: '#f3ebd8', panel: '#faf4e6', text: '#2a2218' }
];

const ACCENT_SWATCHES = ['#3b82f6', '#10b981', '#d97706', '#e11d48', '#8b5cf6', '#0d9488'];

function GeneralTab({ settings, onUpdate }: { settings: AppUserSettings; onUpdate: (p: Partial<AppUserSettings>) => Promise<void> }) {
  const { t, availableLocales } = useI18n();
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
      <div className="field-group">
        <label className="field-label">{t('settings.uiLanguage')}</label>
        <select className="select" value={settings.uiLanguage} onChange={(e) => void onUpdate({ uiLanguage: e.target.value })}>
          {availableLocales.map((loc) => <option key={loc.code} value={loc.code}>{loc.label}</option>)}
        </select>
        <span className="field-hint">{t('settings.uiLanguageHint')}</span>
      </div>

      <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <label className="check-row">
          <input type="checkbox" checked={settings.showTutorialOnStartup} onChange={(e) => void onUpdate({ showTutorialOnStartup: e.target.checked })} />
          <span><strong>{t('settings.showTutorial')}</strong><div className="field-hint">{t('settings.showTutorialHint')}</div></span>
        </label>
        <label className="check-row">
          <input type="checkbox" checked={settings.defaultAutoPropagate} onChange={(e) => void onUpdate({ defaultAutoPropagate: e.target.checked })} />
          <span>{t('settings.defaultAutoPropagate')}</span>
        </label>
        <label className="check-row">
          <input type="checkbox" checked={settings.defaultShowQuickFilters} onChange={(e) => void onUpdate({ defaultShowQuickFilters: e.target.checked })} />
          <span>{t('settings.defaultQuickFilters')}</span>
        </label>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: 10 }}>
        <div className="field-group">
          <label className="field-label">{t('setup.sourceLang')}</label>
          <select className="select" value={settings.defaultSourceLocale} onChange={(e) => void onUpdate({ defaultSourceLocale: e.target.value })}>
            {COMMON_LANGUAGES.map((l) => <option key={l.code} value={l.code}>{l.label}</option>)}
          </select>
        </div>
        <div className="field-group">
          <label className="field-label">{t('setup.targetLang')}</label>
          <select className="select" value={settings.defaultTargetLocale} onChange={(e) => void onUpdate({ defaultTargetLocale: e.target.value })}>
            {COMMON_LANGUAGES.map((l) => <option key={l.code} value={l.code}>{l.label}</option>)}
          </select>
        </div>
        <div className="field-group">
          <label className="field-label">{t('settings.defaultPageSize')}</label>
          <select className="select" value={settings.defaultPageSize} onChange={(e) => void onUpdate({ defaultPageSize: Number(e.target.value) })}>
            <option value={100}>100</option>
            <option value={200}>200</option>
            <option value={500}>500</option>
          </select>
        </div>
      </div>
    </div>
  );
}

function AppearanceTab({ settings, onUpdate }: { settings: AppUserSettings; onUpdate: (p: Partial<AppUserSettings>) => Promise<void> }) {
  const { t } = useI18n();
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
      <div className="field-group">
        <label className="field-label">{t('settings.themePreset')}</label>
        <div className="theme-swatch-grid">
          {THEME_PRESETS.map((th) => (
            <button key={th.id} type="button" className={`theme-swatch-card ${settings.theme === th.id ? 'active' : ''}`} onClick={() => void onUpdate({ theme: th.id })}>
              <div className="theme-swatch-preview" style={{ background: th.bg }}>
                <span style={{ background: th.panel, color: th.text }}>Aa</span>
                <span className="theme-swatch-dot" style={{ background: settings.accentColor }} />
              </div>
              <span style={{ fontSize: 12, fontWeight: 600 }}>{th.label}</span>
            </button>
          ))}
        </div>
      </div>

      <div className="field-group">
        <label className="field-label">{t('settings.accentColor')}</label>
        <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
          {ACCENT_SWATCHES.map((hex) => (
            <button
              key={hex} type="button" aria-label={`Accent ${hex}`}
              className={`accent-dot ${settings.accentColor.toLowerCase() === hex ? 'active' : ''}`}
              style={{ background: hex }}
              onClick={() => void onUpdate({ accentColor: hex })}
            />
          ))}
          <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, marginLeft: 8, fontSize: 12 }}>
            {t('settings.customAccent')}:
            <input type="color" value={settings.accentColor} onChange={(e) => void onUpdate({ accentColor: e.target.value })} style={{ width: 32, height: 26, border: 'none', background: 'transparent', cursor: 'pointer' }} />
            <span className="mono" style={{ fontSize: 11 }}>{settings.accentColor}</span>
          </label>
        </div>
      </div>
    </div>
  );
}

function TypographyTab({ settings, onUpdate }: { settings: AppUserSettings; onUpdate: (p: Partial<AppUserSettings>) => Promise<void> }) {
  const { t } = useI18n();
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 10 }}>
        <div className="field-group">
          <label className="field-label">{t('settings.uiFont')}</label>
          <select className="select" value={settings.uiFontFamily} onChange={(e) => void onUpdate({ uiFontFamily: e.target.value as UiFontId })}>
            <option value="system">Windows System (Segoe UI Variable)</option>
            <option value="inter">Inter / Clean Sans</option>
            <option value="readable">High-Legibility (Verdana / Tahoma)</option>
            <option value="serif">Editorial Serif (Georgia / Cambria)</option>
          </select>
        </div>
        <div className="field-group">
          <label className="field-label">{t('settings.monoFont')}</label>
          <select className="select" value={settings.monoFontFamily} onChange={(e) => void onUpdate({ monoFontFamily: e.target.value as MonoFontId })}>
            <option value="cascadia">Cascadia Mono</option>
            <option value="jetbrains">JetBrains Mono</option>
            <option value="consolas">Consolas</option>
            <option value="fira">Fira Code</option>
          </select>
        </div>
      </div>

      <div className="card" style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 14 }}>
        <div className="field-group">
          <label className="field-label">{t('settings.uiFontSize', { px: settings.uiFontSizePx })}</label>
          <input type="range" min={11} max={16} step={1} value={settings.uiFontSizePx} onChange={(e) => void onUpdate({ uiFontSizePx: Number(e.target.value) })} />
        </div>
        <div className="field-group">
          <label className="field-label">{t('settings.editorFontSize', { px: settings.editorFontSizePx })}</label>
          <input type="range" min={12} max={18} step={1} value={settings.editorFontSizePx} onChange={(e) => void onUpdate({ editorFontSizePx: Number(e.target.value) })} />
        </div>
      </div>

      <div className="field-group">
        <label className="field-label">{t('settings.rowDensity', { px: settings.gridRowHeightPx })}</label>
        <div style={{ display: 'flex', gap: 8 }}>
          {[
            { px: 28, label: t('settings.densityCompact') },
            { px: 32, label: t('settings.densityComfortable') },
            { px: 38, label: t('settings.densitySpacious') }
          ].map((opt) => (
            <button key={opt.px} type="button" className={`btn ${settings.gridRowHeightPx === opt.px ? 'btn-primary' : ''}`} onClick={() => void onUpdate({ gridRowHeightPx: opt.px })}>
              {opt.label}
            </button>
          ))}
        </div>
      </div>
    </div>
  );
}

function TranslateAppTab({ onUpdate, onNotify }: { onUpdate: (p: Partial<AppUserSettings>) => Promise<void>; onNotify: SettingsModalProps['onNotify'] }) {
  const { t, coverage, localesDir, exportTemplate, importLocaleFile, reloadExternalLocales } = useI18n();
  const [busy, setBusy] = useState(false);

  const runAction = async (fn: () => Promise<void>) => {
    setBusy(true);
    try { await fn(); }
    catch (e) { onNotify('error', e instanceof Error ? e.message : String(e)); }
    finally { setBusy(false); }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
      <div className="card" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <span style={{ fontSize: 12 }}>{t('settings.i18nCoverage', coverage)}</span>
        <span className="pill pill-approved mono">{coverage.pct}%</span>
      </div>
      <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 6, fontSize: 12, color: 'var(--text-secondary)' }}>
        <div style={{ color: 'var(--text-primary)', fontWeight: 600 }}>{t('settings.i18nIntro')}</div>
        <div>{t('settings.i18nStep1')}</div>
        <div>{t('settings.i18nStep2')}</div>
        <div>{t('settings.i18nStep3')}</div>
        <div className="mono" style={{ fontSize: 11, marginTop: 4, color: 'var(--text-muted)' }}>{localesDir}</div>
      </div>
      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
        <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void runAction(async () => {
          const r = await exportTemplate();
          onNotify('success', `Exported template: ${r.path}`);
        })}><Download size={13} /> {t('settings.exportTemplate')}</button>
        <button type="button" className="btn" disabled={busy} onClick={() => void runAction(async () => {
          const r = await importLocaleFile();
          if (!r.cancelled && r.installed) {
            await onUpdate({ uiLanguage: r.installed.code });
            onNotify('success', `Installed & activated UI language: ${r.installed.nativeName} (${r.installed.code})`);
          }
        })}><Upload size={13} /> {t('settings.importLocale')}</button>
        <button type="button" className="btn" disabled={busy} onClick={() => void runAction(async () => {
          await callRpc('system.openFolder', { path: localesDir });
        })}><ExternalLink size={13} /> {t('settings.openLocalesDir')}</button>
        <button type="button" className="btn" disabled={busy} onClick={() => void runAction(async () => {
          await reloadExternalLocales();
          onNotify('info', 'Reloaded external UI locales.');
        })}><RefreshCw size={13} /> {t('settings.reloadLocales')}</button>
      </div>
    </div>
  );
}

/** Full workbench personalization modal covering UI language, 5 themes, custom accent colors, fonts, density, and community i18n. */
export function SettingsModal({ settings, onUpdate, onReset, onNotify, onClose }: SettingsModalProps) {
  const { t } = useI18n();
  const [tab, setTab] = useState<'general' | 'appearance' | 'typography' | 'i18n'>('general');

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  return (
    <div className="modal-backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div className="modal-box modal-box-wide">
        <div className="modal-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <Sliders size={16} color="var(--accent)" />
            <h3 style={{ margin: 0 }}>{t('settings.title')}</h3>
          </div>
          <button type="button" className="btn btn-sm" onClick={onClose}><X size={13} /></button>
        </div>

        <div className="tabs-bar">
          <button type="button" className={`tab-btn ${tab === 'general' ? 'active' : ''}`} onClick={() => setTab('general')}><Sliders size={12} /> {t('settings.tabGeneral')}</button>
          <button type="button" className={`tab-btn ${tab === 'appearance' ? 'active' : ''}`} onClick={() => setTab('appearance')}><Palette size={12} /> {t('settings.tabAppearance')}</button>
          <button type="button" className={`tab-btn ${tab === 'typography' ? 'active' : ''}`} onClick={() => setTab('typography')}><Type size={12} /> {t('settings.tabTypography')}</button>
          <button type="button" className={`tab-btn ${tab === 'i18n' ? 'active' : ''}`} onClick={() => setTab('i18n')}><Globe size={12} /> {t('settings.tabTranslateApp')}</button>
        </div>

        {tab === 'general' && <GeneralTab settings={settings} onUpdate={onUpdate} />}
        {tab === 'appearance' && <AppearanceTab settings={settings} onUpdate={onUpdate} />}
        {tab === 'typography' && <TypographyTab settings={settings} onUpdate={onUpdate} />}
        {tab === 'i18n' && <TranslateAppTab onUpdate={onUpdate} onNotify={onNotify} />}

        <div className="modal-footer" style={{ justifyContent: 'space-between' }}>
          <button type="button" className="btn" onClick={() => { void onReset(); onNotify('info', 'Settings reset to defaults.'); }}>
            <RotateCcw size={12} /> {t('settings.resetDefaults')}
          </button>
          <button type="button" className="btn btn-primary" onClick={onClose}>{t('settings.close')}</button>
        </div>
      </div>
    </div>
  );
}
