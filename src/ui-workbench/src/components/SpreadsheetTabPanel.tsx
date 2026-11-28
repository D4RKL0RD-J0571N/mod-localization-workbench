import { useState } from 'react';
import { callRpc } from '../rpc/bridge';
import type {
  BatchScopeKind,
  DataOperationResult,
  PropagateSameSourceResult,
  SpreadsheetPasteMode,
  UnitQueryFilter
} from '../types/workbench';

/** Shared preview list for dry-run and applied batch data operations. */
export function PreviewResultList({ result }: { result: DataOperationResult | null }) {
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

/** Excel-compatible TSV/CSV clipboard paste, cross-page export, and identical-source propagation panel. */
export function SpreadsheetTabPanel(props: {
  branchSlug: string;
  scope: BatchScopeKind;
  selectedIds: number[];
  activeFilter: UnitQueryFilter;
  initialPasteText?: string;
  onApplied: (res: DataOperationResult) => Promise<void>;
  onStatusMsg: (msg: string) => Promise<void>;
}) {
  const [rawText, setRawText] = useState(props.initialPasteText ?? '');
  const [mode, setMode] = useState<SpreadsheetPasteMode>('autoDetect');
  const [approveApplied, setApproveApplied] = useState(false);
  const [allowApprovedEdit, setAllowApprovedEdit] = useState(false);
  const [preview, setPreview] = useState<DataOperationResult | null>(null);
  const [busy, setBusy] = useState(false);

  const runPaste = async (dryRun: boolean) => {
    setBusy(true);
    try {
      const res = await callRpc<DataOperationResult>('spreadsheet.paste', {
        branchSlug: props.branchSlug, mode, rawText, targetUnitIds: props.selectedIds,
        approveApplied, allowApprovedEdit, enforcePlaceholderParity: true, dryRun
      });
      setPreview(res);
      if (!dryRun) await props.onApplied(res);
    } finally { setBusy(false); }
  };

  const copyFilteredTable = async (format: 'tsv' | 'csv') => {
    const r = await callRpc<{ text: string; count: number }>('spreadsheet.exportText', {
      branchSlug: props.branchSlug, scope: props.scope, unitIds: props.selectedIds, filter: props.activeFilter, format
    });
    await navigator.clipboard.writeText(r.text);
    await props.onStatusMsg(`Copied ${r.count} rows as ${format.toUpperCase()} to clipboard.`);
  };

  const runPropagate = async (acrossAllBranches: boolean) => {
    const r = await callRpc<PropagateSameSourceResult>('spreadsheet.propagateSameSource', {
      branchSlug: props.branchSlug, acrossAllBranches, approvePropagated: approveApplied
    });
    await props.onStatusMsg(`Auto-filled ${r.filledCount} identical untranslated unit(s) across ${r.branchesTouched} branch(es).`);
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
        <button type="button" className="btn btn-sm" onClick={() => void copyFilteredTable('tsv')}>Copy Scope as TSV (Excel)</button>
        <button type="button" className="btn btn-sm" onClick={() => void copyFilteredTable('csv')}>Copy Scope as CSV</button>
        <button type="button" className="btn btn-sm" onClick={() => void runPropagate(false)}>Fill Identical Sources (Branch)</button>
        <button type="button" className="btn btn-sm" onClick={() => void runPropagate(true)}>Fill Identical Sources (All Branches)</button>
      </div>
      <textarea
        className="textarea mono"
        style={{ minHeight: 110, fontSize: 11 }}
        placeholder="Paste Excel TSV/CSV rows here (with StableUnitKey/FormKey/UnitId header or positional target lines)..."
        value={rawText}
        onChange={(e) => setRawText(e.target.value)}
      />
      <div style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap', fontSize: 12 }}>
        <select className="select" value={mode} onChange={(e) => setMode(e.target.value as SpreadsheetPasteMode)}>
          <option value="autoDetect">Match Mode: Auto-Detect</option>
          <option value="keyedRows">Keyed Rows (Col 1 = Key/FormKey/ID)</option>
          <option value="positionalTargets">Positional onto Checked Rows ({props.selectedIds.length})</option>
        </select>
        <label><input type="checkbox" checked={approveApplied} onChange={(e) => setApproveApplied(e.target.checked)} /> Approve QA-Clean</label>
        <label><input type="checkbox" checked={allowApprovedEdit} onChange={(e) => setAllowApprovedEdit(e.target.checked)} /> Allow Approved Edits</label>
        <button type="button" className="btn" disabled={busy || !rawText.trim()} onClick={() => void runPaste(true)}>Preview Paste</button>
        <button type="button" className="btn btn-primary" disabled={busy || !rawText.trim()} onClick={() => void runPaste(false)}>Apply Paste</button>
      </div>
      <PreviewResultList result={preview} />
    </div>
  );
}
