import { useState } from 'react';
import type { KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent } from 'react';
import type { TranslationUnitRowDto } from '../types/workbench';

interface GridInteractionArgs {
  rows: TranslationUnitRowDto[];
  selectedUnitId?: number;
  selectedIds: Set<number>;
  scrollToIndex: (idx: number) => void;
  onSelectUnit: (u: TranslationUnitRowDto) => void;
  onToggleCheck: (id: number) => void;
  onSelectRange: (ids: number[], additive: boolean) => void;
  onInlineSave: (u: TranslationUnitRowDto, text: string, approve: boolean) => Promise<void>;
  onCopySourceApprove: (units: TranslationUnitRowDto[]) => Promise<void>;
  onFillDown: () => Promise<void>;
  onCopyRowsTsv: (unit?: TranslationUnitRowDto) => Promise<void>;
  onPasteTsv: () => Promise<void>;
  onUndo: () => Promise<void>;
}

/** Manages spreadsheet row focus, Shift/Ctrl range selection, inline editing, and Excel-style keyboard shortcuts. */
export function useSpreadsheetGridInteraction(args: GridInteractionArgs) {
  const [editingUnitId, setEditingUnitId] = useState<number | null>(null);
  const [editDraft, setEditDraft] = useState('');
  const [anchorIndex, setAnchorIndex] = useState(0);
  const activeIndex = args.rows.findIndex((r) => r.unitId === args.selectedUnitId);

  const getCheckedOrActive = (): TranslationUnitRowDto[] =>
    args.selectedIds.size > 0
      ? args.rows.filter((r) => args.selectedIds.has(r.unitId))
      : (activeIndex >= 0 ? [args.rows[activeIndex]] : []);

  const moveSelection = (delta: number, extendRange: boolean) => {
    if (args.rows.length === 0) return;
    const nextIdx = Math.max(0, Math.min(args.rows.length - 1, (activeIndex < 0 ? 0 : activeIndex) + delta));
    args.onSelectUnit(args.rows[nextIdx]);
    args.scrollToIndex(nextIdx);
    if (!extendRange) { setAnchorIndex(nextIdx); return; }
    const [lo, hi] = [Math.min(anchorIndex, nextIdx), Math.max(anchorIndex, nextIdx)];
    args.onSelectRange(args.rows.slice(lo, hi + 1).map((r) => r.unitId), true);
  };

  const startInlineEdit = (row: TranslationUnitRowDto) => {
    if (row.pexSafetyTier === 'tier3StructuralLocked' || row.hitlState === 'locked') return;
    setEditingUnitId(row.unitId);
    setEditDraft(row.targetText);
  };

  const commitInlineEdit = async (approve: boolean, moveDelta: number, editNext = false) => {
    const idx = args.rows.findIndex((r) => r.unitId === editingUnitId);
    const row = idx >= 0 ? args.rows[idx] : undefined;
    setEditingUnitId(null);
    if (row && (editDraft !== row.targetText || approve)) await args.onInlineSave(row, editDraft, approve);
    if (moveDelta !== 0 && idx >= 0) {
      const next = args.rows[Math.max(0, Math.min(args.rows.length - 1, idx + moveDelta))];
      args.onSelectUnit(next);
      if (editNext) startInlineEdit(next);
    }
  };

  const handleRowClick = (row: TranslationUnitRowDto, rowIndex: number, e: ReactMouseEvent) => {
    args.onSelectUnit(row);
    if (e.shiftKey) {
      const [lo, hi] = [Math.min(anchorIndex, rowIndex), Math.max(anchorIndex, rowIndex)];
      args.onSelectRange(args.rows.slice(lo, hi + 1).map((r) => r.unitId), e.ctrlKey || e.metaKey);
      return;
    }
    if (e.ctrlKey || e.metaKey) args.onToggleCheck(row.unitId);
    setAnchorIndex(rowIndex);
  };

  const handleKeyDown = (e: ReactKeyboardEvent<HTMLDivElement>) => {
    const tag = (e.target as HTMLElement)?.tagName;
    if (editingUnitId !== null || tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
    if (e.key === 'ArrowDown') { e.preventDefault(); moveSelection(1, e.shiftKey); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); moveSelection(-1, e.shiftKey); }
    else if (e.key === 'PageDown') { e.preventDefault(); moveSelection(12, e.shiftKey); }
    else if (e.key === 'PageUp') { e.preventDefault(); moveSelection(-12, e.shiftKey); }
    else if (e.key === 'F2' && activeIndex >= 0) { e.preventDefault(); startInlineEdit(args.rows[activeIndex]); }
    else if (e.altKey && e.key.toLowerCase() === 'c') { e.preventDefault(); void args.onCopySourceApprove(getCheckedOrActive()); }
    else if (e.ctrlKey && e.key.toLowerCase() === 'd' && args.selectedIds.size >= 2) { e.preventDefault(); void args.onFillDown(); }
    else if (e.ctrlKey && e.key.toLowerCase() === 'a') { e.preventDefault(); args.onSelectRange(args.rows.map((r) => r.unitId), false); }
    else if (e.ctrlKey && e.key.toLowerCase() === 'z') { e.preventDefault(); void args.onUndo(); }
    else if (e.ctrlKey && e.key.toLowerCase() === 'v') { e.preventDefault(); void args.onPasteTsv(); }
    else if (e.ctrlKey && e.key.toLowerCase() === 'c' && !(window.getSelection()?.toString())) { e.preventDefault(); void args.onCopyRowsTsv(activeIndex >= 0 ? args.rows[activeIndex] : undefined); }
  };

  return { editingUnitId, setEditingUnitId, editDraft, setEditDraft, getCheckedOrActive, startInlineEdit, commitInlineEdit, handleRowClick, handleKeyDown };
}
