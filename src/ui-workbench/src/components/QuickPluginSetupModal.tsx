import { useEffect, useState } from 'react';
import { ChevronDown, ChevronRight, FileCode2, FolderOpen, Plus, X } from 'lucide-react';
import { callRpc } from '../rpc/bridge';
import { COMMON_LANGUAGES } from '../constants/languages';
import { useI18n } from '../i18n/I18nContext';
import type { InitialStateResult } from '../types/workbench';

interface QuickPluginSetupModalProps {
  initialPluginPath?: string;
  initialSuggestedLocProjPath?: string;
  defaultSourceLocale?: string;
  defaultTargetLocale?: string;
  onClose: () => void;
  onCreated: (state: InitialStateResult, summaryMsg: string) => void;
}

interface PickFileResponse {
  cancelled?: boolean;
  path?: string;
  fileName?: string;
  suggestedLocProjPath?: string;
}

function deriveProjectName(filePath: string): string {
  const base = filePath.split(/[\\/]/).pop() ?? '';
  return base.replace(/\.[^.]+$/, '') || 'Mod Translation';
}

/** Friendly 1-step wizard creating a .locproj workspace directly from a Bethesda plugin (.esp/.esm/.esl). */
export function QuickPluginSetupModal(props: QuickPluginSetupModalProps) {
  const { t } = useI18n();
  const [pluginPath, setPluginPath] = useState(props.initialPluginPath ?? '');
  const [projectName, setProjectName] = useState(props.initialPluginPath ? deriveProjectName(props.initialPluginPath) : '');
  const [locProjPath, setLocProjPath] = useState(props.initialSuggestedLocProjPath ?? '');
  const [sourceLocale, setSourceLocale] = useState(() => props.defaultSourceLocale || localStorage.getItem('mt_last_src_locale') || 'en');
  const [targetLocale, setTargetLocale] = useState(() => props.defaultTargetLocale || localStorage.getItem('mt_last_dst_locale') || 'es');
  const [showOptional, setShowOptional] = useState(false);
  const [extraPaths, setExtraPaths] = useState<string[]>([]);
  const [legacyEspPath, setLegacyEspPath] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !busy) props.onClose(); };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [busy, props]);

  useEffect(() => {
    if (pluginPath && !locProjPath) {
      void callRpc<{ suggestedLocProjPath?: string }>('project.suggestLocProjPath', { pluginPath })
        .then((r) => { if (r.suggestedLocProjPath) setLocProjPath(r.suggestedLocProjPath); })
        .catch(() => {});
    }
  }, [pluginPath, locProjPath]);

  const pickPlugin = async () => {
    setError('');
    try {
      const r = await callRpc<PickFileResponse>('project.pickFile', { kind: 'plugin' });
      if (r.cancelled || !r.path) return;
      setPluginPath(r.path);
      setProjectName(deriveProjectName(r.path));
      if (r.suggestedLocProjPath) setLocProjPath(r.suggestedLocProjPath);
    } catch (e) { setError(e instanceof Error ? e.message : String(e)); }
  };

  const pickSaveLocProj = async () => {
    try {
      const r = await callRpc<{ cancelled?: boolean; path?: string }>('project.pickSaveLocProj', { defaultFileName: `${projectName || 'mod'}.locproj` });
      if (!r.cancelled && r.path) setLocProjPath(r.path);
    } catch (e) { setError(e instanceof Error ? e.message : String(e)); }
  };

  const addExtraScript = async () => {
    try {
      const r = await callRpc<PickFileResponse>('project.pickFile', { kind: 'pex' });
      if (!r.cancelled && r.path && !extraPaths.includes(r.path)) setExtraPaths((prev) => [...prev, r.path!]);
    } catch (e) { setError(e instanceof Error ? e.message : String(e)); }
  };

  const pickLegacyEsp = async () => {
    try {
      const r = await callRpc<PickFileResponse>('project.pickFile', { kind: 'legacyEsp' });
      if (!r.cancelled && r.path) setLegacyEspPath(r.path);
    } catch (e) { setError(e instanceof Error ? e.message : String(e)); }
  };

  const startWorkspace = async () => {
    if (!pluginPath.trim()) { setError(t('setup.pluginPlaceholder')); return; }
    setBusy(true);
    setError('');
    try {
      localStorage.setItem('mt_last_src_locale', sourceLocale);
      localStorage.setItem('mt_last_dst_locale', targetLocale);
      const res = await callRpc<{ state: InitialStateResult; added: number; hydrated: number; errors: number }>('project.quickStartFromPlugin', {
        pluginPath, projectName, sourceLocale, targetLocale, locProjPath, extraPaths, legacyEspPath
      });
      const note = res.hydrated > 0
        ? `${deriveProjectName(pluginPath)}: ${res.added} (+${res.hydrated} legacy)`
        : `${deriveProjectName(pluginPath)}: ${res.added} strings`;
      props.onCreated(res.state, note);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally { setBusy(false); }
  };

  return (
    <div className="modal-backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget && !busy) props.onClose(); }}>
      <div className="modal-box">
        <div className="modal-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <FileCode2 size={16} color="var(--accent)" />
            <h3 style={{ margin: 0 }}>{t('setup.title')}</h3>
          </div>
          <button type="button" className="btn btn-sm" disabled={busy} onClick={props.onClose}><X size={13} /></button>
        </div>

        <div className="field-group">
          <label className="field-label">{t('setup.pluginLabel')}</label>
          <div style={{ display: 'flex', gap: 6 }}>
            <input className="input mono" style={{ flex: 1 }} value={pluginPath} onChange={(e) => setPluginPath(e.target.value)} placeholder={t('setup.pluginPlaceholder')} />
            <button type="button" className="btn" disabled={busy} onClick={() => void pickPlugin()}><FolderOpen size={13} /> {t('setup.browse')}</button>
          </div>
        </div>

        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 10 }}>
          <div className="field-group">
            <label className="field-label">{t('setup.sourceLang')}</label>
            <select className="select" value={sourceLocale} onChange={(e) => setSourceLocale(e.target.value)}>
              {COMMON_LANGUAGES.map((l) => <option key={l.code} value={l.code}>{l.label}</option>)}
            </select>
          </div>
          <div className="field-group">
            <label className="field-label">{t('setup.targetLang')}</label>
            <select className="select" value={targetLocale} onChange={(e) => setTargetLocale(e.target.value)}>
              {COMMON_LANGUAGES.map((l) => <option key={l.code} value={l.code}>{l.label}</option>)}
            </select>
          </div>
        </div>

        <div className="field-group">
          <label className="field-label">{t('setup.projectName')}</label>
          <input className="input" value={projectName} onChange={(e) => setProjectName(e.target.value)} placeholder={t('setup.projectPlaceholder')} />
        </div>

        <div className="field-group">
          <label className="field-label">{t('setup.workspaceLabel')}</label>
          <div style={{ display: 'flex', gap: 6 }}>
            <input className="input mono" style={{ flex: 1, fontSize: 11 }} value={locProjPath} onChange={(e) => setLocProjPath(e.target.value)} placeholder={t('setup.workspacePlaceholder')} />
            <button type="button" className="btn btn-sm" style={{ height: 28 }} disabled={busy} onClick={() => void pickSaveLocProj()}>{t('setup.change')}</button>
          </div>
        </div>

        <button type="button" className="btn btn-sm" style={{ alignSelf: 'flex-start' }} onClick={() => setShowOptional((v) => !v)}>
          {showOptional ? <ChevronDown size={13} /> : <ChevronRight size={13} />} {t('setup.optionalToggle')}
        </button>

        {showOptional && (
          <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
              <span style={{ fontSize: 12 }}>{t('setup.extraScripts', { count: extraPaths.length })}</span>
              <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void addExtraScript()}><Plus size={12} /> {t('setup.addExtra')}</button>
            </div>
            {extraPaths.map((ep) => (
              <div key={ep} className="mono" style={{ fontSize: 11, display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <span className="truncate">{ep}</span>
                <button type="button" className="copy-chip-btn" onClick={() => setExtraPaths((prev) => prev.filter((x) => x !== ep))}><X size={12} /></button>
              </div>
            ))}
            <div className="field-group">
              <label className="field-label">{t('setup.legacyLabel')}</label>
              <div style={{ display: 'flex', gap: 6 }}>
                <input className="input mono" style={{ flex: 1, fontSize: 11 }} value={legacyEspPath} onChange={(e) => setLegacyEspPath(e.target.value)} placeholder={t('setup.legacyPlaceholder')} />
                <button type="button" className="btn btn-sm" style={{ height: 28 }} disabled={busy} onClick={() => void pickLegacyEsp()}>{t('setup.browse')}</button>
              </div>
            </div>
          </div>
        )}

        {error && <div className="inline-error">{error}</div>}

        <div className="modal-footer">
          <button type="button" className="btn" disabled={busy} onClick={props.onClose}>{t('setup.cancel')}</button>
          <button type="button" className="btn btn-primary" disabled={busy || !pluginPath.trim()} onClick={() => void startWorkspace()}>
            {busy ? t('setup.busy') : t('setup.submit')}
          </button>
        </div>
      </div>
    </div>
  );
}
