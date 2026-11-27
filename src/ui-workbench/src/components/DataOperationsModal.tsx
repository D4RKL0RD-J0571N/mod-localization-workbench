import { useState } from 'react';
import { Trash2 } from 'lucide-react';
import { callRpc } from '../rpc/bridge';
import type {
  BatchScopeKind,
  BulkTransitionAction,
  DataOperationResult,
  GlossaryTermDto,
  ProjectSummaryDto,
  ReplaceTargetField,
  UnitQueryFilter
} from '../types/workbench';

interface DataOpsModalProps {
  branchSlug: string;
  project?: ProjectSummaryDto;
  glossary: GlossaryTermDto[];
  selectedIds: number[];
  activeFilter: UnitQueryFilter;
  onClose: () => void;
  onDataChanged: (message: string, projectChanged?: boolean, openedNewProject?: boolean) => Promise<void>;
  onGlossaryUpdated: (glossary: GlossaryTermDto[]) => void;
}

function PreviewResultList({ result }: { result: DataOperationResult | null }) {
  if (!result) return null;
  return (
    <div className="card">
      <div className="mono" style={{ fontSize: 11, marginBottom: 6 }}>
        {result.dryRun ? 'DRY RUN PREVIEW' : 'APPLIED'} · Evaluated: {result.totalEvaluated} | Modified: {result.modifiedCount} | Protected Skipped: {result.skippedProtectedCount} | QA Guarded: {result.skippedQaGuardCount}
      </div>
      <div className="preview-list">
        {result.previews.map((p, idx) => (
          <div key={`${p.unitId}-${idx}`} className="card" style={{ padding: 6, fontSize: 11 }}>
            <div className="mono" style={{ color: 'var(--text-secondary)' }}>
              #{p.unitId} ({p.edid || p.formKey}) · {p.prevState} → {p.nextState} {p.skippedReason ? `· SKIPPED: ${p.skippedReason}` : ''}
            </div>
            {!p.skippedReason && (
              <>
                <div style={{ background: 'var(--diff-del-bg)', padding: '2px 4px', marginTop: 3 }}>- {p.beforeText || '(empty)'}</div>
                <div style={{ background: 'var(--diff-add-bg)', padding: '2px 4px', marginTop: 2 }}>+ {p.afterText || '(empty)'}</div>
              </>
            )}
          </div>
        ))}
      </div>
    </div>
  );
}

function FindReplacePanel({ branchSlug, scope, selectedIds, activeFilter, onApplied }: {
  branchSlug: string; scope: BatchScopeKind; selectedIds: number[]; activeFilter: UnitQueryFilter;
  onApplied: (res: DataOperationResult) => Promise<void>;
}) {
  const [findPattern, setFindPattern] = useState('');
  const [replaceWith, setReplaceWith] = useState('');
  const [targetField, setTargetField] = useState<ReplaceTargetField>('targetText');
  const [useRegex, setUseRegex] = useState(false);
  const [caseSensitive, setCaseSensitive] = useState(false);
  const [allowApprovedEdit, setAllowApprovedEdit] = useState(false);
  const [enforcePlaceholderParity, setEnforcePlaceholderParity] = useState(true);
  const [preview, setPreview] = useState<DataOperationResult | null>(null);
  const [busy, setBusy] = useState(false);

  const run = async (dryRun: boolean) => {
    setBusy(true);
    try {
      const res = await callRpc<DataOperationResult>('data.findReplace', {
        branchSlug, scope, unitIds: selectedIds, filter: activeFilter, targetField,
        findPattern, replaceWith, useRegex, caseSensitive, allowApprovedEdit, enforcePlaceholderParity, dryRun
      });
      setPreview(res);
      if (!dryRun) await onApplied(res);
    } finally { setBusy(false); }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 160px', gap: 8 }}>
        <input className="input" placeholder="Find pattern..." value={findPattern} onChange={(e) => setFindPattern(e.target.value)} />
        <input className="input" placeholder="Replace with..." value={replaceWith} onChange={(e) => setReplaceWith(e.target.value)} />
        <select className="select" value={targetField} onChange={(e) => setTargetField(e.target.value as ReplaceTargetField)}>
          <option value="targetText">Target Text</option>
          <option value="reviewerComment">Reviewer Comment</option>
        </select>
      </div>
      <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', fontSize: 12 }}>
        <label><input type="checkbox" checked={useRegex} onChange={(e) => setUseRegex(e.target.checked)} /> Regex</label>
        <label><input type="checkbox" checked={caseSensitive} onChange={(e) => setCaseSensitive(e.target.checked)} /> Case Sensitive</label>
        <label><input type="checkbox" checked={enforcePlaceholderParity} onChange={(e) => setEnforcePlaceholderParity(e.target.checked)} /> Guard Engine Tags</label>
        <label><input type="checkbox" checked={allowApprovedEdit} onChange={(e) => setAllowApprovedEdit(e.target.checked)} /> Allow Approved Edits</label>
      </div>
      <div style={{ display: 'flex', gap: 8 }}>
        <button className="btn" disabled={busy || !findPattern} onClick={() => void run(true)}>Preview Replace</button>
        <button className="btn btn-primary" disabled={busy || !findPattern} onClick={() => void run(false)}>Apply Replace</button>
      </div>
      <PreviewResultList result={preview} />
    </div>
  );
}

function CleanAndStatePanel({ branchSlug, scope, selectedIds, activeFilter, onApplied }: {
  branchSlug: string; scope: BatchScopeKind; selectedIds: number[]; activeFilter: UnitQueryFilter;
  onApplied: (res: DataOperationResult) => Promise<void>;
}) {
  const [opts, setOpts] = useState({
    trimWhitespace: true, collapseSpaces: true, normalizeLineEndings: true,
    normalizeTypography: false, stripControlChars: true, clearIdenticalToSource: false, copySourceIfEmpty: false
  });
  const [allowApprovedEdit, setAllowApprovedEdit] = useState(false);
  const [preview, setPreview] = useState<DataOperationResult | null>(null);
  const [busy, setBusy] = useState(false);

  const runClean = async (dryRun: boolean) => {
    setBusy(true);
    try {
      const res = await callRpc<DataOperationResult>('data.batchClean', {
        branchSlug, scope, unitIds: selectedIds, filter: activeFilter, options: opts, allowApprovedEdit, dryRun
      });
      setPreview(res);
      if (!dryRun) await onApplied(res);
    } finally { setBusy(false); }
  };

  const runBulk = async (action: BulkTransitionAction) => {
    setBusy(true);
    try {
      const res = await callRpc<DataOperationResult>('data.bulkTransition', {
        branchSlug, scope, unitIds: selectedIds, filter: activeFilter, action, dryRun: false
      });
      setPreview(res);
      await onApplied(res);
    } finally { setBusy(false); }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
      <div className="card" style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 6, fontSize: 12 }}>
        <label><input type="checkbox" checked={opts.trimWhitespace} onChange={(e) => setOpts({ ...opts, trimWhitespace: e.target.checked })} /> Trim leading/trailing spaces</label>
        <label><input type="checkbox" checked={opts.collapseSpaces} onChange={(e) => setOpts({ ...opts, collapseSpaces: e.target.checked })} /> Collapse repeated spaces (tag-safe)</label>
        <label><input type="checkbox" checked={opts.normalizeLineEndings} onChange={(e) => setOpts({ ...opts, normalizeLineEndings: e.target.checked })} /> Normalize CRLF → LF</label>
        <label><input type="checkbox" checked={opts.normalizeTypography} onChange={(e) => setOpts({ ...opts, normalizeTypography: e.target.checked })} /> Straight quotes &amp; ellipsis (...)</label>
        <label><input type="checkbox" checked={opts.stripControlChars} onChange={(e) => setOpts({ ...opts, stripControlChars: e.target.checked })} /> Strip invisible control chars</label>
        <label><input type="checkbox" checked={opts.clearIdenticalToSource} onChange={(e) => setOpts({ ...opts, clearIdenticalToSource: e.target.checked })} /> Clear Target == Source</label>
        <label><input type="checkbox" checked={opts.copySourceIfEmpty} onChange={(e) => setOpts({ ...opts, copySourceIfEmpty: e.target.checked })} /> Copy Source into empty Targets</label>
        <label><input type="checkbox" checked={allowApprovedEdit} onChange={(e) => setAllowApprovedEdit(e.target.checked)} /> Allow Approved Edits</label>
      </div>
      <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
        <button className="btn" disabled={busy} onClick={() => void runClean(true)}>Preview Clean</button>
        <button className="btn btn-primary" disabled={busy} onClick={() => void runClean(false)}>Apply Clean</button>
        <button className="btn" disabled={busy} onClick={() => void runBulk('approveQaClean')}>Approve QA-Clean</button>
        <button className="btn" disabled={busy} onClick={() => void runBulk('acceptCleanAiCandidates')}>Accept QA-Clean AI</button>
        <button className="btn" disabled={busy} onClick={() => void runBulk('markNeedsReview')}>Mark Review</button>
        <button className="btn" disabled={busy} onClick={() => void runBulk('lock')}>Lock</button>
        <button className="btn" disabled={busy} onClick={() => void runBulk('unlock')}>Unlock</button>
        <button className="btn btn-danger" disabled={busy} onClick={() => void runBulk('resetUntranslated')}>Reset Untranslated</button>
      </div>
      <PreviewResultList result={preview} />
    </div>
  );
}

function WorkspaceManagePanel({ branchSlug, project, onDataChanged }: {
  branchSlug: string; project?: ProjectSummaryDto;
  onDataChanged: (msg: string, projChanged?: boolean, openedNew?: boolean) => Promise<void>;
}) {
  const [newProjName, setNewProjName] = useState('My Skyrim Mod Translation');
  const [newBranchSlug, setNewBranchSlug] = useState('');
  const [busy, setBusy] = useState(false);
  const activeBranch = project?.branches.find((b) => b.branchSlug === branchSlug);

  const invoke = async (fn: () => Promise<void>) => {
    setBusy(true);
    try { await fn(); } finally { setBusy(false); }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
      <div className="card" style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
        <input className="input" style={{ flex: 1 }} value={newProjName} onChange={(e) => setNewProjName(e.target.value)} placeholder="New project name..." />
        <button className="btn btn-primary" disabled={busy} onClick={() => void invoke(async () => {
          await callRpc('project.createAndOpen', { name: newProjName, sourceLocale: 'en', targetLocale: 'es' });
          await onDataChanged(`Created new project '${newProjName}'.`, true, true);
        })}>New .locproj</button>
      </div>

      <div className="card" style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
        <input className="input" style={{ width: 170 }} value={newBranchSlug} onChange={(e) => setNewBranchSlug(e.target.value)} placeholder="New branch slug (e.g. 2.1)" />
        <button className="btn" disabled={busy || !newBranchSlug.trim()} onClick={() => void invoke(async () => {
          await callRpc('project.createBranch', { branchSlug: newBranchSlug, displayName: newBranchSlug, upstreamVersion: newBranchSlug });
          setNewBranchSlug('');
          await onDataChanged(`Created branch '${newBranchSlug}'.`, true);
        })}>Add Branch</button>
        <button className="btn btn-primary" disabled={busy} onClick={() => void invoke(async () => {
          const r = await callRpc<{ cancelled?: boolean; fileName?: string; added?: number; modified?: number }>('project.pickAndImportContainer', { branchSlug });
          if (!r.cancelled) await onDataChanged(`Imported ${r.fileName} (${r.added} added, ${r.modified} modified).`, true);
        })}>Import ESP/ESM/PEX/TXT</button>
        <button className="btn" disabled={busy} onClick={() => void invoke(async () => {
          const r = await callRpc<{ cancelled?: boolean; hydrated?: number }>('project.pickAndHydrateLegacy', { branchSlug });
          if (!r.cancelled) await onDataChanged(`Hydrated ${r.hydrated} translations from legacy plugin.`, true);
        })}>Hydrate Legacy ESP</button>
        <button className="btn" disabled={busy} onClick={() => void invoke(async () => {
          const r = await callRpc<{ databaseBytes: number }>('project.optimizeDatabase');
          await onDataChanged(`Rebuilt FTS5 & vacuumed SQLite (${(r.databaseBytes / 1024).toFixed(0)} KB).`, false);
        })}>Vacuum DB</button>
      </div>

      <div className="card">
        <div className="section-label">Containers in {branchSlug || '(none)'}</div>
        {(activeBranch?.containers ?? []).map((c) => (
          <div key={c} style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', padding: '4px 0', borderBottom: '1px solid var(--border)' }}>
            <span className="mono">{c}</span>
            <button className="btn btn-sm btn-danger" disabled={busy} onClick={() => void invoke(async () => {
              await callRpc('project.removeContainer', { branchSlug, relativePath: c });
              await onDataChanged(`Removed container ${c}.`, true);
            })}><Trash2 size={12} /> Remove</button>
          </div>
        ))}
      </div>
    </div>
  );
}

function GlossaryPanel({ glossary, onGlossaryUpdated }: {
  glossary: GlossaryTermDto[]; onGlossaryUpdated: (terms: GlossaryTermDto[]) => void;
}) {
  const [sourceTerm, setSourceTerm] = useState('');
  const [targetTerm, setTargetTerm] = useState('');
  const [termKind, setTermKind] = useState<'preferred' | 'doNotTranslate' | 'forbidden'>('preferred');
  const [bulkTsv, setBulkTsv] = useState('');

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 150px 80px', gap: 6 }}>
        <input className="input" placeholder="Source term..." value={sourceTerm} onChange={(e) => setSourceTerm(e.target.value)} />
        <input className="input" placeholder="Target term..." value={targetTerm} onChange={(e) => setTargetTerm(e.target.value)} />
        <select className="select" value={termKind} onChange={(e) => setTermKind(e.target.value as 'preferred' | 'doNotTranslate' | 'forbidden')}>
          <option value="preferred">Preferred</option>
          <option value="doNotTranslate">Do Not Translate</option>
          <option value="forbidden">Forbidden</option>
        </select>
        <button className="btn btn-primary" disabled={!sourceTerm.trim()} onClick={async () => {
          const list = await callRpc<GlossaryTermDto[]>('glossary.upsert', { sourceTerm, targetTerm, termKind, genderHint: 'ANY', notes: '' });
          onGlossaryUpdated(list);
          setSourceTerm('');
          setTargetTerm('');
        }}>Upsert</button>
      </div>

      <div className="preview-list">
        {glossary.map((g) => (
          <div key={g.termId} className="card" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', padding: '5px 8px' }}>
            <span><strong>{g.sourceTerm}</strong> → {g.targetTerm} <span className="pill pill-humanedited">{g.termKind}</span></span>
            <button className="btn btn-sm btn-danger" onClick={async () => {
              const list = await callRpc<GlossaryTermDto[]>('glossary.delete', { termId: g.termId });
              onGlossaryUpdated(list);
            }}><Trash2 size={11} /></button>
          </div>
        ))}
      </div>

      <div style={{ display: 'flex', gap: 8, alignItems: 'flex-start' }}>
        <textarea className="textarea" style={{ flex: 1, minHeight: 54 }} placeholder="Bulk paste TSV/CSV (source<TAB>target<TAB>preferred)" value={bulkTsv} onChange={(e) => setBulkTsv(e.target.value)} />
        <button className="btn" disabled={!bulkTsv.trim()} onClick={async () => {
          const r = await callRpc<{ glossary: GlossaryTermDto[] }>('glossary.importBulk', { rawText: bulkTsv });
          onGlossaryUpdated(r.glossary);
          setBulkTsv('');
        }}>Import TSV</button>
      </div>
    </div>
  );
}

/** Unified Data Operations modal covering Find/Replace, Clean, Bulk HITL transitions, Containers, and Glossary. */
export function DataOperationsModal(props: DataOpsModalProps) {
  const [tab, setTab] = useState<'replace' | 'clean' | 'workspace' | 'glossary'>('replace');
  const [scope, setScope] = useState<BatchScopeKind>(props.selectedIds.length > 0 ? 'selectedIds' : 'currentFilter');
  const [error, setError] = useState('');

  const handleBatchDone = async (res: DataOperationResult) => {
    setError('');
    await props.onDataChanged(`Data operation modified ${res.modifiedCount} of ${res.totalEvaluated} units (${res.skippedProtectedCount} protected).`);
  };

  return (
    <div className="modal-backdrop">
      <div className="modal-box modal-box-wide">
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <h3 style={{ margin: 0 }}>Data Operations &amp; Workspace Manager ({props.branchSlug})</h3>
          <button className="btn btn-sm" onClick={props.onClose}>Close</button>
        </div>

        <div className="tabs-bar">
          <button className={`tab-btn ${tab === 'replace' ? 'active' : ''}`} onClick={() => setTab('replace')}>Find &amp; Replace</button>
          <button className={`tab-btn ${tab === 'clean' ? 'active' : ''}`} onClick={() => setTab('clean')}>Clean &amp; Bulk State</button>
          <button className={`tab-btn ${tab === 'workspace' ? 'active' : ''}`} onClick={() => setTab('workspace')}>Project &amp; Files</button>
          <button className={`tab-btn ${tab === 'glossary' ? 'active' : ''}`} onClick={() => setTab('glossary')}>Glossary ({props.glossary.length})</button>
        </div>

        {(tab === 'replace' || tab === 'clean') && (
          <div style={{ display: 'flex', gap: 12, fontSize: 12, alignItems: 'center' }}>
            <strong>Scope:</strong>
            <label>
              <input type="radio" checked={scope === 'selectedIds'} disabled={props.selectedIds.length === 0} onChange={() => setScope('selectedIds')} />
              {' '}Checked Rows ({props.selectedIds.length})
            </label>
            <label>
              <input type="radio" checked={scope === 'currentFilter'} onChange={() => setScope('currentFilter')} />
              {' '}All Units Matching Current Filter
            </label>
          </div>
        )}

        {error && <div className="card pill-qa-error">{error}</div>}
        {tab === 'replace' && <FindReplacePanel branchSlug={props.branchSlug} scope={scope} selectedIds={props.selectedIds} activeFilter={props.activeFilter} onApplied={handleBatchDone} />}
        {tab === 'clean' && <CleanAndStatePanel branchSlug={props.branchSlug} scope={scope} selectedIds={props.selectedIds} activeFilter={props.activeFilter} onApplied={handleBatchDone} />}
        {tab === 'workspace' && <WorkspaceManagePanel branchSlug={props.branchSlug} project={props.project} onDataChanged={props.onDataChanged} />}
        {tab === 'glossary' && <GlossaryPanel glossary={props.glossary} onGlossaryUpdated={props.onGlossaryUpdated} />}
      </div>
    </div>
  );
}
