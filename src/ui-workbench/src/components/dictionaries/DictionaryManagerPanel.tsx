import { useCallback, useEffect, useState } from 'react';
import {
  ArrowDown, ArrowUp, BookMarked, Database, Download, ExternalLink,
  FolderOpen, Play, RefreshCw, Search, Sparkles, Upload
} from 'lucide-react';
import { callRpc } from '../../rpc/bridge';
import { COMMON_LANGUAGES } from '../../constants/languages';
import { useI18n } from '../../i18n/I18nContext';
import type {
  ActiveDictionaryRef, CascadeApplySummary, DictionaryRigorConfig,
  DictionaryStateResponse, PortableDictionaryEntry, RegisteredDictionaryItem
} from '../../types/workbench';

interface DictionaryManagerPanelProps {
  branchSlug: string;
  hasProject: boolean;
  sourceLocale: string;
  targetLocale: string;
  onNotify: (kind: 'info' | 'success' | 'warn' | 'error', msg: string) => void;
  onProjectRefreshed: () => Promise<void>;
  onDictionariesChanged: () => void;
}

const RIGOR_PRESETS: Record<'conservative' | 'balanced' | 'exploratory', DictionaryRigorConfig> = {
  conservative: { preset: 'conservative', minAutoFillConfidence: 95, allowN4AutoFill: false, injectN5IntoLlm: true },
  balanced: { preset: 'balanced', minAutoFillConfidence: 80, allowN4AutoFill: true, injectN5IntoLlm: true },
  exploratory: { preset: 'exploratory', minAutoFillConfidence: 50, allowN4AutoFill: true, injectN5IntoLlm: true }
};

function toActiveRefs(items: RegisteredDictionaryItem[]): ActiveDictionaryRef[] {
  return items.map((item, idx) => ({
    dictId: item.metadata.dictId,
    filePath: item.metadata.filePath,
    enabled: item.enabled,
    priority: idx + 1,
    tierKind: item.metadata.tierKind
  }));
}

/** Stacked .locdict manager with 1-click Data/ harvester, rigor controls, N1–N4 cascade apply, and FTS5 term lookup. */
export function DictionaryManagerPanel(props: DictionaryManagerPanelProps) {
  const { t } = useI18n();
  const [state, setState] = useState<DictionaryStateResponse>({
    dictionariesDir: 'dictionaries',
    dictionaries: [],
    rigor: RIGOR_PRESETS.balanced
  });
  const [busy, setBusy] = useState(false);
  const [showHarvestForm, setShowHarvestForm] = useState(false);
  const [dataDir, setDataDir] = useState('');
  const [targetStringsDir, setTargetStringsDir] = useState('');
  const [harvestSrc, setHarvestSrc] = useState(props.sourceLocale || 'en');
  const [harvestDst, setHarvestDst] = useState(props.targetLocale || 'es');
  const [lastSummary, setLastSummary] = useState<{ dryRun: boolean; summary: CascadeApplySummary } | null>(null);
  const [selectedDictPath, setSelectedDictPath] = useState('');
  const [lookupQuery, setLookupQuery] = useState('');
  const [lookupResults, setLookupResults] = useState<PortableDictionaryEntry[]>([]);

  const loadState = useCallback(async () => {
    try {
      const res = await callRpc<DictionaryStateResponse>('dictionary.list');
      setState(res);
      if (!selectedDictPath && res.dictionaries.length > 0)
        setSelectedDictPath(res.dictionaries[0].metadata.filePath);
    } catch (e) {
      props.onNotify('error', e instanceof Error ? e.message : String(e));
    }
  }, [props, selectedDictPath]);

  useEffect(() => { void loadState(); }, []);

  useEffect(() => {
    if (!selectedDictPath) { setLookupResults([]); return; }
    const timer = window.setTimeout(() => {
      void callRpc<{ entries: PortableDictionaryEntry[] }>('dictionary.search', { filePath: selectedDictPath, query: lookupQuery, limit: 30 })
        .then((r) => setLookupResults(r.entries ?? []))
        .catch(() => setLookupResults([]));
    }, 180);
    return () => window.clearTimeout(timer);
  }, [selectedDictPath, lookupQuery]);

  const persistStack = async (nextItems: RegisteredDictionaryItem[], nextRigor: DictionaryRigorConfig) => {
    setState((prev) => ({ ...prev, dictionaries: nextItems, rigor: nextRigor }));
    try {
      const res = await callRpc<DictionaryStateResponse>('dictionary.updateStack', {
        activeDictionaries: toActiveRefs(nextItems),
        rigor: nextRigor
      });
      setState(res);
      props.onDictionariesChanged();
    } catch (e) {
      props.onNotify('error', e instanceof Error ? e.message : String(e));
    }
  };

  const toggleItem = (idx: number) => {
    const next = state.dictionaries.map((d, i) => (i === idx ? { ...d, enabled: !d.enabled } : d));
    void persistStack(next, state.rigor);
  };

  const moveItem = (idx: number, delta: -1 | 1) => {
    const target = idx + delta;
    if (target < 0 || target >= state.dictionaries.length) return;
    const next = [...state.dictionaries];
    [next[idx], next[target]] = [next[target], next[idx]];
    void persistStack(next.map((d, i) => ({ ...d, priority: i + 1 })), state.rigor);
  };

  const runAction = async (fn: () => Promise<void>) => {
    setBusy(true);
    try { await fn(); }
    catch (e) { props.onNotify('error', e instanceof Error ? e.message : String(e)); }
    finally { setBusy(false); }
  };

  const browseFolder = async (setter: (val: string) => void) => {
    try {
      const r = await callRpc<{ cancelled?: boolean; path?: string }>('system.pickFolder', {});
      if (!r.cancelled && r.path) setter(r.path);
    } catch (e) { props.onNotify('error', e instanceof Error ? e.message : String(e)); }
  };

  return (
    <div className="dict-panel">
      <div className="dict-toolbar">
        <div style={{ display: 'flex', alignItems: 'center', gap: 6, fontWeight: 600, fontSize: 12 }}>
          <BookMarked size={14} color="var(--accent)" /> {t('dict.title')}
        </div>
        <div style={{ display: 'flex', gap: 4 }}>
          <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void loadState()} title="Reload"><RefreshCw size={11} /></button>
          <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void runAction(async () => {
            await callRpc('system.openFolder', { path: state.dictionariesDir });
          })}><ExternalLink size={11} /> {t('dict.openFolder')}</button>
        </div>
      </div>

      <div className="dict-action-bar">
        <button type="button" className={`btn btn-sm ${showHarvestForm ? 'btn-primary' : ''}`} disabled={busy} onClick={() => setShowHarvestForm((v) => !v)}>
          <Database size={11} /> {t('dict.harvestData')}
        </button>
        {props.hasProject && (
          <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void runAction(async () => {
            const r = await callRpc<{ entriesHarvested: number; state: DictionaryStateResponse }>('dictionary.harvestFromLocProj', { branchSlug: props.branchSlug });
            setState(r.state);
            props.onDictionariesChanged();
            props.onNotify('success', `Harvested ${r.entriesHarvested} approved units into personal .locdict.`);
          })}><Sparkles size={11} /> {t('dict.harvestLocProj')}</button>
        )}
        <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void runAction(async () => {
          const r = await callRpc<{ cancelled?: boolean; state?: DictionaryStateResponse }>('dictionary.import');
          if (!r.cancelled && r.state) {
            setState(r.state);
            props.onDictionariesChanged();
            props.onNotify('success', 'Imported community dictionary.');
          }
        })}><Upload size={11} /> {t('dict.import')}</button>
      </div>

      {showHarvestForm && (
        <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 7 }}>
          <div className="field-group">
            <label className="field-label">Skyrim Data/ Folder (.esm + .bsa / Strings)</label>
            <div style={{ display: 'flex', gap: 4 }}>
              <input className="input mono" style={{ flex: 1, height: 24 }} value={dataDir} onChange={(e) => setDataDir(e.target.value)} placeholder=".../Skyrim Special Edition/Data" />
              <button type="button" className="btn btn-sm" onClick={() => void browseFolder(setDataDir)}><FolderOpen size={11} /></button>
            </div>
          </div>
          <div className="field-group">
            <label className="field-label">Target Language Strings Folder (Optional override)</label>
            <div style={{ display: 'flex', gap: 4 }}>
              <input className="input mono" style={{ flex: 1, height: 24 }} value={targetStringsDir} onChange={(e) => setTargetStringsDir(e.target.value)} placeholder="Leave blank if both languages are in Data/" />
              <button type="button" className="btn btn-sm" onClick={() => void browseFolder(setTargetStringsDir)}><FolderOpen size={11} /></button>
            </div>
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 6 }}>
            <select className="select" style={{ height: 24 }} value={harvestSrc} onChange={(e) => setHarvestSrc(e.target.value)}>
              {COMMON_LANGUAGES.map((l) => <option key={l.code} value={l.code}>{l.label}</option>)}
            </select>
            <select className="select" style={{ height: 24 }} value={harvestDst} onChange={(e) => setHarvestDst(e.target.value)}>
              {COMMON_LANGUAGES.map((l) => <option key={l.code} value={l.code}>{l.label}</option>)}
            </select>
          </div>
          <button
            type="button" className="btn btn-sm btn-primary" disabled={busy || !dataDir.trim()}
            onClick={() => void runAction(async () => {
              const r = await callRpc<{ pluginsHarvested: number; entriesIngested: number; state: DictionaryStateResponse }>('dictionary.harvestBaseGame', {
                dataDirectory: dataDir, targetStringsDirectory: targetStringsDir, sourceLocale: harvestSrc, targetLocale: harvestDst, includeCreationClub: true
              });
              setState(r.state);
              setShowHarvestForm(false);
              props.onDictionariesChanged();
              props.onNotify('success', `Harvested ${r.entriesIngested.toLocaleString()} entries across ${r.pluginsHarvested} base plugins.`);
            })}
          >
            <Database size={11} /> Build Base-Game .locdict
          </button>
        </div>
      )}

      <div className="dict-stack-list">
        {state.dictionaries.length === 0 ? (
          <div className="card" style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{t('dict.empty')}</div>
        ) : (
          state.dictionaries.map((item, idx) => (
            <div
              key={item.metadata.filePath}
              className={`dict-stack-item ${selectedDictPath === item.metadata.filePath ? 'active' : ''}`}
              onClick={() => setSelectedDictPath(item.metadata.filePath)}
            >
              <input type="checkbox" checked={item.enabled} onChange={() => toggleItem(idx)} onClick={(e) => e.stopPropagation()} />
              <div style={{ flex: 1, minWidth: 0 }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
                  <strong className="truncate" style={{ fontSize: 12 }}>{item.metadata.displayName}</strong>
                  <span className="pill pill-humanedited mono">{item.metadata.tierKind.toUpperCase()}</span>
                </div>
                <div className="mono" style={{ fontSize: 10.5, color: 'var(--text-muted)' }}>
                  {item.metadata.sourceLocale}→{item.metadata.targetLocale} · {item.metadata.entryCount.toLocaleString()} entries · {item.metadata.termStatCount.toLocaleString()} N5 terms
                </div>
              </div>
              <div style={{ display: 'flex', gap: 2 }} onClick={(e) => e.stopPropagation()}>
                <button type="button" className="copy-chip-btn" disabled={idx === 0} onClick={() => moveItem(idx, -1)} title="Move up"><ArrowUp size={12} /></button>
                <button type="button" className="copy-chip-btn" disabled={idx === state.dictionaries.length - 1} onClick={() => moveItem(idx, 1)} title="Move down"><ArrowDown size={12} /></button>
                <button type="button" className="copy-chip-btn" onClick={() => void runAction(async () => {
                  const r = await callRpc<{ cancelled?: boolean; path?: string; exportedCount?: number }>('dictionary.export', { filePath: item.metadata.filePath, format: 'json' });
                  if (!r.cancelled && r.path) props.onNotify('success', `Exported ${r.exportedCount} entries to ${r.path}`);
                })} title="Export JSON"><Download size={12} /></button>
              </div>
            </div>
          ))
        )}
      </div>

      <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 7 }}>
        <div className="section-label" style={{ marginBottom: 0 }}>
          <span>{t('dict.rigorLabel')}</span>
          <span className="mono">{state.rigor.minAutoFillConfidence}%</span>
        </div>
        <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap' }}>
          {(['conservative', 'balanced', 'exploratory'] as const).map((preset) => (
            <button
              key={preset} type="button"
              className={`btn btn-sm ${state.rigor.preset === preset ? 'btn-primary' : ''}`}
              onClick={() => void persistStack(state.dictionaries, RIGOR_PRESETS[preset])}
            >
              {t(preset === 'conservative' ? 'dict.conservative' : preset === 'balanced' ? 'dict.balanced' : 'dict.exploratory')}
            </button>
          ))}
        </div>
        <input
          type="range" min={50} max={100} step={1} value={state.rigor.minAutoFillConfidence}
          onChange={(e) => void persistStack(state.dictionaries, { ...state.rigor, preset: 'custom', minAutoFillConfidence: Number(e.target.value) })}
        />
        <label className="check-row" style={{ fontSize: 11.5 }}>
          <input type="checkbox" checked={state.rigor.allowN4AutoFill} onChange={(e) => void persistStack(state.dictionaries, { ...state.rigor, allowN4AutoFill: e.target.checked })} />
          <span>{t('dict.allowN4')}</span>
        </label>
        <label className="check-row" style={{ fontSize: 11.5 }}>
          <input type="checkbox" checked={state.rigor.injectN5IntoLlm} onChange={(e) => void persistStack(state.dictionaries, { ...state.rigor, injectN5IntoLlm: e.target.checked })} />
          <span>{t('dict.injectN5')}</span>
        </label>

        {props.hasProject && (
          <div style={{ display: 'flex', gap: 6, marginTop: 2 }}>
            <button type="button" className="btn btn-sm" style={{ flex: 1, justifyContent: 'center' }} disabled={busy || state.dictionaries.length === 0} onClick={() => void runAction(async () => {
              const r = await callRpc<{ dryRun: boolean; summary: CascadeApplySummary }>('dictionary.applyCascade', { branchSlug: props.branchSlug, rigor: state.rigor, dryRun: true });
              setLastSummary(r);
            })}><Play size={11} /> {t('dict.previewCascade')}</button>
            <button type="button" className="btn btn-sm btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={busy || state.dictionaries.length === 0} onClick={() => void runAction(async () => {
              const r = await callRpc<{ dryRun: boolean; summary: CascadeApplySummary }>('dictionary.applyCascade', { branchSlug: props.branchSlug, rigor: state.rigor, dryRun: false });
              setLastSummary(r);
              props.onNotify('success', `Applied ${r.summary.autoFilledCount} dictionary matches in ${r.summary.elapsedMilliseconds}ms.`);
              await props.onProjectRefreshed();
            })}><Sparkles size={11} /> {t('dict.applyCascade')}</button>
          </div>
        )}

        {lastSummary && (
          <div className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)', borderTop: '1px solid var(--border)', paddingTop: 6 }}>
            {lastSummary.dryRun ? '[DRY-RUN] ' : '[APPLIED] '}
            Fill: <strong>{lastSummary.summary.autoFilledCount}</strong> · N1:{lastSummary.summary.n1Count} N2:{lastSummary.summary.n2Count} N3:{lastSummary.summary.n3Count} N4:{lastSummary.summary.n4Count}
            {lastSummary.summary.n4DegradedAmbiguousCount > 0 ? ` (N4 guard: ${lastSummary.summary.n4DegradedAmbiguousCount})` : ''} · N5 hints:{lastSummary.summary.n5HintedUnitsCount} · Protected:{lastSummary.summary.skippedProtectedCount} ({lastSummary.summary.elapsedMilliseconds}ms)
          </div>
        )}
      </div>

      {selectedDictPath && (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 6, flex: 1, minHeight: 110 }}>
          <div style={{ position: 'relative', display: 'flex', alignItems: 'center' }}>
            <Search size={12} color="var(--text-muted)" style={{ position: 'absolute', left: 8 }} />
            <input
              className="input" style={{ width: '100%', paddingLeft: 24, height: 25 }}
              placeholder={t('dict.searchPlaceholder')}
              value={lookupQuery}
              onChange={(e) => setLookupQuery(e.target.value)}
            />
          </div>
          <div className="dict-lookup-list">
            {lookupResults.map((e, i) => (
              <div key={`${e.formKey}-${e.sourceText}-${i}`} className="dict-lookup-row">
                <span className="pill pill-untranslated mono" style={{ fontSize: 9.5 }}>{e.semanticDomain}</span>
                <span className="truncate" style={{ flex: 1 }}>{e.sourceText}</span>
                <strong className="truncate" style={{ flex: 1, color: 'var(--accent)' }}>{e.targetText}</strong>
              </div>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}
