import { useEffect, useRef } from 'react';
import type { ContextMenuState, TranslationUnitRowDto } from '../types/workbench';

interface ContextMenuProps {
  menu: ContextMenuState | null;
  selectedCount: number;
  onClose: () => void;
  onSearchSelection: (text: string) => void;
  onCopySourceAsFinal: (unit: TranslationUnitRowDto) => void;
  onStartInlineEdit: (unit: TranslationUnitRowDto) => void;
  onPropagateFromUnit: (unit: TranslationUnitRowDto) => void;
  onFillDownSelected: () => void;
  onCopyRowsTsv: (unit?: TranslationUnitRowDto) => void;
  onPasteTsv: () => void;
  onToggleMcpQueue?: (unit: TranslationUnitRowDto) => void;
  onCopyMcpRef?: (unit: TranslationUnitRowDto) => void;
}

function copyText(value: string, onClose: () => void): void {
  if (value) void navigator.clipboard.writeText(value);
  onClose();
}

function MenuAction({ label, shortcut, disabled, onClick }: {
  label: string; shortcut?: string; disabled?: boolean; onClick: () => void;
}) {
  return (
    <button type="button" className="ctx-item" disabled={disabled} onClick={onClick}>
      <span>{label}</span>
      {shortcut && <span className="ctx-shortcut">{shortcut}</span>}
    </button>
  );
}

/** Universal right-click context menu supporting highlighted-text copy/search and spreadsheet row operations. */
export function WorkbenchContextMenu(props: ContextMenuProps) {
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!props.menu) return;
    const onDown = (ev: MouseEvent) => {
      if (ref.current && !ref.current.contains(ev.target as Node)) props.onClose();
    };
    const onKey = (ev: KeyboardEvent) => { if (ev.key === 'Escape') props.onClose(); };
    window.addEventListener('mousedown', onDown);
    window.addEventListener('keydown', onKey);
    return () => { window.removeEventListener('mousedown', onDown); window.removeEventListener('keydown', onKey); };
  }, [props.menu, props.onClose]);

  if (!props.menu) return null;
  const { x, y, selectedText, unit } = props.menu;
  const left = Math.min(x, window.innerWidth - 260);
  const top = Math.min(y, window.innerHeight - 310);

  return (
    <div ref={ref} className="ctx-menu" style={{ left, top }} onContextMenu={(e) => e.preventDefault()}>
      {selectedText && (
        <>
          <MenuAction label="Copy Highlighted Text" shortcut="Ctrl+C" onClick={() => copyText(selectedText, props.onClose)} />
          <MenuAction label="Search Grid for Selection" onClick={() => { props.onSearchSelection(selectedText); props.onClose(); }} />
          {unit && <div className="ctx-sep" />}
        </>
      )}
      {unit && (
        <>
          <MenuAction label="Copy Source Text" onClick={() => copyText(unit.sourceText, props.onClose)} />
          <MenuAction label="Copy Target Text" disabled={!unit.targetText} onClick={() => copyText(unit.targetText, props.onClose)} />
          <MenuAction label="Copy FormKey" onClick={() => copyText(unit.formKey, props.onClose)} />
          <MenuAction label="Copy EDID" disabled={!unit.edid} onClick={() => copyText(unit.edid, props.onClose)} />
          <div className="ctx-sep" />
          <MenuAction label="Keep Original (= Source & Approve)" shortcut="Alt+C" disabled={unit.pexSafetyTier === 'tier3StructuralLocked'} onClick={() => { props.onCopySourceAsFinal(unit); props.onClose(); }} />
          <MenuAction label="Edit Target Inline" shortcut="F2" disabled={unit.pexSafetyTier === 'tier3StructuralLocked' || unit.hitlState === 'locked'} onClick={() => { props.onStartInlineEdit(unit); props.onClose(); }} />
          <MenuAction label="Propagate to Identical Sources" disabled={!unit.targetText && !unit.sourceText} onClick={() => { props.onPropagateFromUnit(unit); props.onClose(); }} />
          {props.selectedCount >= 2 && <MenuAction label={`Fill Down (${props.selectedCount} checked)`} shortcut="Ctrl+D" onClick={() => { props.onFillDownSelected(); props.onClose(); }} />}
          {props.onToggleMcpQueue && (
            <MenuAction
              label={unit.queuedForMcp ? 'Remove from MCP Queue' : 'Queue for External AI (MCP)'}
              disabled={unit.pexSafetyTier === 'tier3StructuralLocked' || unit.hitlState === 'locked'}
              onClick={() => { props.onToggleMcpQueue?.(unit); props.onClose(); }}
            />
          )}
          {props.onCopyMcpRef && (
            <MenuAction label="Copy MCP Reference / Prompt" onClick={() => { props.onCopyMcpRef?.(unit); props.onClose(); }} />
          )}
          <div className="ctx-sep" />
        </>
      )}
      <MenuAction label="Copy Row(s) as Excel TSV" shortcut="Ctrl+C" disabled={!unit && props.selectedCount === 0} onClick={() => { props.onCopyRowsTsv(unit); props.onClose(); }} />
      <MenuAction label="Paste Excel TSV into Grid" shortcut="Ctrl+V" onClick={() => { props.onPasteTsv(); props.onClose(); }} />
    </div>
  );
}
