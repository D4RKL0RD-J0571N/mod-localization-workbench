import { useCallback, useEffect, useState } from 'react';
import { AlertTriangle, CheckCircle2, Download, Play, Plus, Save, ShieldAlert, Sparkles, Trash2, Upload } from 'lucide-react';
import { callRpc } from '../../rpc/bridge';
import { useI18n } from '../../i18n/I18nContext';
import type {
  ConsistencyAuditReport, ReplacementMatrixPreset, ReplacementMatrixResult, ReplacementMatrixRule
} from '../../types/workbench';

interface ConsistencyAndMatrixPanelProps {
  branchSlug: string;
  hasProject: boolean;
  onNotify: (kind: 'info' | 'success' | 'warn' | 'error', msg: string) => void;
  onDataChanged: () => Promise<void>;
}

const EMPTY_PRESET: ReplacementMatrixPreset = {
  presetId: 'custom-matrix',
  displayName: 'Custom Matrix',
  description: '',
  author: 'User',
  rules: [{ name: 'Rule 1', enabled: true, pattern: '', replacement: '', isRegex: false, caseSensitive: false, domainFilter: 'ALL' }]
};

/** Dockable panel hosting the Cross-Mod Consistency Auditor and Exportable Replacement Matrix (rules/*.json). */
export function ConsistencyAndMatrixPanel({ branchSlug, hasProject, onNotify, onDataChanged }: ConsistencyAndMatrixPanelProps) {
  const { t } = useI18n();
  const [tab, setTab] = useState<'consistency' | 'matrix'>('consistency');
  const [busy, setBusy] = useState(false);

  // Consistency Auditor state
  const [includeBaseDict, setIncludeBaseDict] = useState(true);
  const [report, setReport] = useState<ConsistencyAuditReport | null>(null);

  // Replacement Matrix state
  const [presets, setPresets] = useState<ReplacementMatrixPreset[]>([]);
  const [activePreset, setActivePreset] = useState<ReplacementMatrixPreset>(EMPTY_PRESET);
  const [matrixResult, setMatrixResult] = useState<ReplacementMatrixResult | null>(null);

  const loadPresets = useCallback(async () => {
    try {
      const r = await callRpc<{ presets: ReplacementMatrixPreset[] }>('matrix.listPresets');
      setPresets(r.presets ?? []);
      if (r.presets?.length) setActivePreset(r.presets[0]);
    } catch { /* ignore when mocked */ }
  }, []);

  useEffect(() => { void loadPresets(); }, [loadPresets]);

  const runAction = async (fn: () => Promise<void>) => {
    setBusy(true);
    try { await fn(); }
    catch (e) { onNotify('error', e instanceof Error ? e.message : String(e)); }
    finally { setBusy(false); }
  };

  const updateRule = (idx: number, patch: Partial<ReplacementMatrixRule>) => {
    setActivePreset((prev) => ({
      ...prev,
      rules: prev.rules.map((r, i) => (i === idx ? { ...r, ...patch } : r))
    }));
  };

  return (
    <div className="dict-panel">
      <div className="tabs-bar" style={{ margin: '-10px -10px 4px -10px' }}>
        <button type="button" className={`tab-btn ${tab === 'consistency' ? 'active' : ''}`} onClick={() => setTab('consistency')}>
          <ShieldAlert size={12} /> {t('audit.tabConsistency')}
        </button>
        <button type="button" className={`tab-btn ${tab === 'matrix' ? 'active' : ''}`} onClick={() => setTab('matrix')}>
          <Sparkles size={12} /> {t('audit.tabMatrix')}
        </button>
      </div>

      {tab === 'consistency' ? (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
          <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 6, flexWrap: 'wrap' }}>
            <label className="check-row" style={{ fontSize: 11.5 }}>
              <input type="checkbox" checked={includeBaseDict} onChange={(e) => setIncludeBaseDict(e.target.checked)} />
              <span>Compare vs Official Base .locdict</span>
            </label>
            <button
              type="button" className="btn btn-sm btn-primary" disabled={busy || !hasProject}
              onClick={() => void runAction(async () => {
                const r = await callRpc<ConsistencyAuditReport>('consistency.audit', { branchSlug, includeBaseDictionary: includeBaseDict });
                setReport(r);
              })}
            >
              <Play size={11} /> {t('audit.runAudit')}
            </button>
          </div>

          {report && (
            <>
              <div className="card mono" style={{ fontSize: 11, display: 'flex', gap: 10, flexWrap: 'wrap' }}>
                <span>Evaluated: <strong>{report.totalEvaluatedUnits}</strong></span>
                <span>FormKey: <strong>{report.formKeyConflictCount}</strong></span>
                <span>Text: <strong>{report.sourceTextConflictCount}</strong></span>
                <span>Base-Game: <strong>{report.officialDivergenceCount}</strong></span>
              </div>

              {report.conflicts.length === 0 ? (
                <div className="inline-success" style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                  <CheckCircle2 size={14} /> {t('audit.clean')}
                </div>
              ) : (
                <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                  {report.conflicts.map((c) => (
                    <div key={c.conflictKey} className="card" style={{ display: 'flex', flexDirection: 'column', gap: 5 }}>
                      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 6 }}>
                        <span className="pill pill-needsreview mono" style={{ fontSize: 10 }}>
                          <AlertTriangle size={10} /> {c.kind === 'officialDictionaryDivergence' ? 'BASE-GAME' : c.kind === 'formKeyDivergence' ? 'FORMKEY' : 'SOURCE'} · {c.domain.toUpperCase()}
                        </span>
                        <span className="mono truncate" style={{ fontSize: 10.5, color: 'var(--text-muted)' }}>{c.formKey}</span>
                      </div>
                      <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{c.sourceText}</div>
                      {c.variants.map((v, vi) => (
                        <div key={vi} style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 6, padding: '4px 6px', borderRadius: 4, background: 'var(--bg-elevated)', fontSize: 11.5 }}>
                          <div style={{ minWidth: 0, flex: 1 }}>
                            <div><strong>{v.targetText}</strong> {v.isOfficialBase && <span className="pill pill-approved mono">OFFICIAL</span>}</div>
                            <div className="mono truncate" style={{ fontSize: 10, color: 'var(--text-muted)' }}>{v.occurrenceCount}x · {v.containers.join(', ')}</div>
                          </div>
                          <button
                            type="button" className="btn btn-sm" disabled={busy}
                            onClick={() => void runAction(async () => {
                              const r = await callRpc<{ updatedCount: number; skippedLockedCount: number }>('consistency.unify', {
                                branchSlug, unitIds: c.allUnitIds, chosenTargetText: v.targetText, approve: false
                              });
                              onNotify('success', `Unified ${r.updatedCount} unit(s)${r.skippedLockedCount ? ` (${r.skippedLockedCount} locked skipped)` : ''}.`);
                              await onDataChanged();
                              setReport(await callRpc<ConsistencyAuditReport>('consistency.audit', { branchSlug, includeBaseDictionary: includeBaseDict }));
                            })}
                          >
                            {t('audit.unify')}
                          </button>
                        </div>
                      ))}
                    </div>
                  ))}
                </div>
              )}
            </>
          )}
        </div>
      ) : (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
          <div style={{ display: 'flex', gap: 4, alignItems: 'center' }}>
            <select
              className="select" style={{ flex: 1, height: 25 }}
              value={activePreset.presetId}
              onChange={(e) => {
                const found = presets.find((p) => p.presetId === e.target.value);
                if (found) { setActivePreset(found); setMatrixResult(null); }
              }}
            >
              {presets.map((p) => <option key={p.presetId} value={p.presetId}>{p.displayName}</option>)}
              {!presets.some((p) => p.presetId === activePreset.presetId) && (
                <option value={activePreset.presetId}>{activePreset.displayName}</option>
              )}
            </select>
            <button type="button" className="btn btn-sm" title="Save preset to rules/" onClick={() => void runAction(async () => {
              const r = await callRpc<{ state: { presets: ReplacementMatrixPreset[] } }>('matrix.savePreset', activePreset as unknown as Record<string, unknown>);
              setPresets(r.state.presets);
              onNotify('success', `Saved preset '${activePreset.displayName}' in rules/.`);
            })}><Save size={11} /></button>
            <button type="button" className="btn btn-sm" title="Import JSON" onClick={() => void runAction(async () => {
              const r = await callRpc<{ cancelled?: boolean; imported?: ReplacementMatrixPreset; state?: { presets: ReplacementMatrixPreset[] } }>('matrix.importPreset');
              if (!r.cancelled && r.imported && r.state) { setPresets(r.state.presets); setActivePreset(r.imported); onNotify('success', `Imported matrix '${r.imported.displayName}'.`); }
            })}><Upload size={11} /></button>
            <button type="button" className="btn btn-sm" title="Export JSON" onClick={() => void runAction(async () => {
              const r = await callRpc<{ cancelled?: boolean; path?: string }>('matrix.exportPreset', activePreset as unknown as Record<string, unknown>);
              if (!r.cancelled && r.path) onNotify('success', `Exported matrix to ${r.path}`);
            })}><Download size={11} /></button>
          </div>

          <div style={{ display: 'flex', flexDirection: 'column', gap: 5 }}>
            {activePreset.rules.map((rule, idx) => (
              <div key={idx} className="card" style={{ display: 'flex', flexDirection: 'column', gap: 4, padding: 7 }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
                  <input type="checkbox" checked={rule.enabled} onChange={(e) => updateRule(idx, { enabled: e.target.checked })} />
                  <input className="input" style={{ flex: 1, height: 22 }} value={rule.name} onChange={(e) => updateRule(idx, { name: e.target.value })} placeholder="Rule label" />
                  <label style={{ fontSize: 10.5, display: 'inline-flex', alignItems: 'center', gap: 2 }}>
                    <input type="checkbox" checked={rule.isRegex} onChange={(e) => updateRule(idx, { isRegex: e.target.checked })} /> Regex
                  </label>
                  <button type="button" className="copy-chip-btn" onClick={() => setActivePreset((p) => ({ ...p, rules: p.rules.filter((_, i) => i !== idx) }))}><Trash2 size={11} /></button>
                </div>
                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 4 }}>
                  <input className="input mono" style={{ height: 22 }} value={rule.pattern} onChange={(e) => updateRule(idx, { pattern: e.target.value })} placeholder="Find..." />
                  <input className="input mono" style={{ height: 22 }} value={rule.replacement} onChange={(e) => updateRule(idx, { replacement: e.target.value })} placeholder="Replace with..." />
                </div>
              </div>
            ))}
            <button
              type="button" className="btn btn-sm" style={{ alignSelf: 'flex-start' }}
              onClick={() => setActivePreset((p) => ({ ...p, rules: [...p.rules, { name: `Rule ${p.rules.length + 1}`, enabled: true, pattern: '', replacement: '', isRegex: false, caseSensitive: false, domainFilter: 'ALL' }] }))}
            >
              <Plus size={11} /> {t('matrix.addRule')}
            </button>
          </div>

          {hasProject && (
            <div style={{ display: 'flex', gap: 6 }}>
              <button type="button" className="btn btn-sm" style={{ flex: 1, justifyContent: 'center' }} disabled={busy} onClick={() => void runAction(async () => {
                const r = await callRpc<{ result: ReplacementMatrixResult }>('matrix.apply', { branchSlug, preset: activePreset, dryRun: true });
                setMatrixResult(r.result);
              })}><Play size={11} /> {t('matrix.preview')}</button>
              <button type="button" className="btn btn-sm btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={busy} onClick={() => void runAction(async () => {
                const r = await callRpc<{ result: ReplacementMatrixResult }>('matrix.apply', { branchSlug, preset: activePreset, dryRun: false });
                setMatrixResult(r.result);
                onNotify('success', `Matrix updated ${r.result.modifiedCount} unit(s) (Undo with Ctrl+Z).`);
                await onDataChanged();
              })}><Sparkles size={11} /> {t('matrix.apply')}</button>
            </div>
          )}

          {matrixResult && (
            <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 5 }}>
              <div className="mono" style={{ fontSize: 11 }}>
                {matrixResult.dryRun ? '[PREVIEW] ' : '[APPLIED] '}
                Modified: <strong>{matrixResult.modifiedCount}</strong> · Protected skipped: {matrixResult.skippedProtectedCount}
              </div>
              {matrixResult.previews.slice(0, 8).map((p) => (
                <div key={p.unitId} style={{ fontSize: 11, borderTop: '1px solid var(--border)', paddingTop: 4 }}>
                  <div style={{ color: 'var(--text-muted)', textDecoration: 'line-through' }}>{p.beforeText}</div>
                  <div style={{ color: 'var(--pill-app-fg)' }}>{p.afterText}</div>
                </div>
              ))}
            </div>
          )}
        </div>
      )}
    </div>
  );
}
