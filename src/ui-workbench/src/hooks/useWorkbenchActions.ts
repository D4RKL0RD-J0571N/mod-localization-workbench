import { useState } from 'react';
import { callRpc } from '../rpc/bridge';
import type {
  DataOperationResult,
  HitlState,
  PropagateSameSourceResult,
  TranslationUnitRowDto,
  UndoOperationResult,
  UnitContextInspectorDto
} from '../types/workbench';

interface ActionDeps {
  branchSlug: string;
  selectedIds: Set<number>;
  rows: TranslationUnitRowDto[];
  setInspector: (v?: UnitContextInspectorDto) => void;
  setStatusBanner: (msg: string) => void;
  refreshAll: () => Promise<void>;
  openPasteModal: (rawText: string) => void;
}

/** Encapsulates unit editorial, spreadsheet clipboard, propagation, and undo RPC actions. */
export function useWorkbenchActions(deps: ActionDeps) {
  const [busy, setBusy] = useState(false);

  const reloadInspector = async (unitId: number) => {
    deps.setInspector(await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug: deps.branchSlug, unitId }));
  };

  const saveUnit = async (unitId: number, targetText: string, reviewerComment: string, approve: boolean, advanceNext = false, propagateSameSource = false) => {
    try {
      const res = await callRpc<{ filledCount?: number }>('units.saveEdit', { branchSlug: deps.branchSlug, unitId, targetText, reviewerComment, approve, propagateSameSource });
      if (res.filledCount && res.filledCount > 0) deps.setStatusBanner(`Saved & auto-filled ${res.filledCount} identical unit(s).`);
      await deps.refreshAll();
      if (advanceNext) {
        const idx = deps.rows.findIndex((r) => r.unitId === unitId);
        const nextRow = idx >= 0 && idx + 1 < deps.rows.length ? deps.rows[idx + 1] : undefined;
        if (nextRow) { await reloadInspector(nextRow.unitId); return; }
      }
      await reloadInspector(unitId);
    } catch (err) { deps.setStatusBanner(err instanceof Error ? err.message : String(err)); }
  };

  const setHitlState = async (unitId: number, hitlState: HitlState) => {
    try {
      await callRpc('units.setHitlState', { branchSlug: deps.branchSlug, unitId, hitlState });
      await Promise.all([deps.refreshAll(), reloadInspector(unitId)]);
    } catch (err) { deps.setStatusBanner(err instanceof Error ? err.message : String(err)); }
  };

  const copySourceApproveUnits = async (units: TranslationUnitRowDto[]) => {
    if (units.length === 0) return;
    const res = await callRpc<DataOperationResult>('data.bulkTransition', {
      branchSlug: deps.branchSlug, scope: 'selectedIds', unitIds: units.map((u) => u.unitId), action: 'copySourceAndApprove', dryRun: false
    });
    deps.setStatusBanner(`Keep Original (= Source ✓): ${res.modifiedCount} approved (${res.skippedProtectedCount} protected).`);
    await deps.refreshAll();
    if (units.length === 1) await reloadInspector(units[0].unitId);
  };

  const propagateSameSource = async (seedUnitId?: number) => {
    const res = await callRpc<PropagateSameSourceResult>('spreadsheet.propagateSameSource', {
      branchSlug: deps.branchSlug, seedUnitId: seedUnitId ?? null, acrossAllBranches: false, approvePropagated: false
    });
    deps.setStatusBanner(`Filled ${res.filledCount} identical untranslated row(s) in ${deps.branchSlug}.`);
    await deps.refreshAll();
  };

  const fillDown = async () => {
    const ordered = deps.rows.filter((r) => deps.selectedIds.has(r.unitId)).map((r) => r.unitId);
    if (ordered.length < 2) return;
    const res = await callRpc<DataOperationResult>('spreadsheet.fillDown', { branchSlug: deps.branchSlug, orderedUnitIds: ordered, approveApplied: false, dryRun: false });
    deps.setStatusBanner(`Fill Down updated ${res.modifiedCount} row(s).`);
    await deps.refreshAll();
  };

  const copyRowsTsv = async (fallbackUnit?: TranslationUnitRowDto) => {
    const targetIds = deps.selectedIds.size > 0 ? Array.from(deps.selectedIds) : (fallbackUnit ? [fallbackUnit.unitId] : []);
    if (targetIds.length === 0) return;
    const r = await callRpc<{ text: string; count: number }>('spreadsheet.exportText', {
      branchSlug: deps.branchSlug, scope: 'selectedIds', unitIds: targetIds, format: 'tsv'
    });
    await navigator.clipboard.writeText(r.text);
    deps.setStatusBanner(`Copied ${r.count} row(s) as Excel TSV.`);
  };

  const pasteFromClipboard = async () => {
    try { deps.openPasteModal(await navigator.clipboard.readText()); }
    catch { deps.openPasteModal(''); }
  };

  const undoLast = async () => {
    setBusy(true);
    try {
      const r = await callRpc<UndoOperationResult>('units.undo', { branchSlug: deps.branchSlug });
      deps.setStatusBanner(r.summary);
      await deps.refreshAll();
      if (r.focusUnitId) await reloadInspector(r.focusUnitId);
    } finally { setBusy(false); }
  };

  return { busy, reloadInspector, saveUnit, setHitlState, copySourceApproveUnits, propagateSameSource, fillDown, copyRowsTsv, pasteFromClipboard, undoLast };
}
