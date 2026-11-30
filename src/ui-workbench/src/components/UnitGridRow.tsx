import type { MouseEvent as ReactMouseEvent } from 'react';
import { Lock } from 'lucide-react';
import type { TranslationUnitRowDto } from '../types/workbench';

interface UnitGridRowProps {
  row: TranslationUnitRowDto;
  rowIndex: number;
  rowNumber: number;
  sourceLocaleCode: string;
  top: number;
  size: number;
  gridTemplateColumns: string;
  isCurrent: boolean;
  isChecked: boolean;
  isEditing: boolean;
  editDraft: string;
  onChangeDraft: (v: string) => void;
  onCommitEdit: (approve: boolean, moveDelta: number, editNext?: boolean) => void;
  onCancelEdit: () => void;
  onStartEdit: (row: TranslationUnitRowDto) => void;
  onRowClick: (row: TranslationUnitRowDto, rowIndex: number, e: ReactMouseEvent) => void;
  onToggleCheck: (id: number) => void;
  onQuickCopySource: (row: TranslationUnitRowDto) => void;
  onContextMenu: (row: TranslationUnitRowDto, e: ReactMouseEvent) => void;
}

function stateLabel(state: string): { cls: string; text: string } {
  switch (state) {
    case 'mtSuggested': return { cls: 'pill-mtsuggested', text: 'MT' };
    case 'needsReview': return { cls: 'pill-needsreview', text: 'REVIEW' };
    case 'humanEdited': return { cls: 'pill-humanedited', text: 'EDITED' };
    case 'approved': return { cls: 'pill-approved', text: 'APPROVED' };
    case 'locked': return { cls: 'pill-locked', text: 'LOCKED' };
    default: return { cls: 'pill-untranslated', text: 'UNTRANS' };
  }
}

/** Virtualized spreadsheet grid row with text-selection safety, inline target editing, and 1-click Keep Original. */
export function UnitGridRow(props: UnitGridRowProps) {
  const { row } = props;
  const st = stateLabel(row.hitlState);
  const canEdit = row.pexSafetyTier !== 'tier3StructuralLocked' && row.hitlState !== 'locked';

  const handleRowClick = (e: ReactMouseEvent) => {
    const selLen = window.getSelection()?.toString().length ?? 0;
    if (selLen > 0 && !e.shiftKey && !e.ctrlKey && !e.metaKey) return;
    props.onRowClick(row, props.rowIndex, e);
  };

  return (
    <div
      className={`grid-row ${props.isCurrent ? 'selected' : ''} ${props.isChecked ? 'checked-row' : ''}`}
      style={{ position: 'absolute', top: 0, left: 0, width: '100%', height: props.size, transform: `translateY(${props.top}px)`, gridTemplateColumns: props.gridTemplateColumns }}
      onClick={handleRowClick}
      onContextMenu={(e) => props.onContextMenu(row, e)}
    >
      <div onClick={(e) => e.stopPropagation()}>
        <input type="checkbox" checked={props.isChecked} onChange={() => props.onToggleCheck(row.unitId)} aria-label={`Select ${row.stableUnitKey}`} />
      </div>
      <span className="mono" style={{ fontSize: 11, color: 'var(--text-muted)' }}>{props.rowNumber}</span>
      <div style={{ display: 'flex', alignItems: 'center', gap: 3 }}>
        <span className={`pill ${st.cls}`}>{row.hitlState === 'locked' && <Lock size={10} />}{st.text}</span>
        {row.queuedForMcp && <span className="pill pill-mcp-queue mono" title={row.mcpQueueNote || 'Queued for external MCP agent'}>MCP</span>}
      </div>
      <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>{row.diffStatus === 'sourceModified' ? 'MODIFIED' : row.diffStatus.toUpperCase()}</span>
      <span className="mono truncate grid-cell-selectable" title={`${row.formKey} (${row.edid})`}>{row.edid || row.formKey}</span>
      <span className="mono truncate grid-cell-selectable" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>{row.recordSig}:{row.subrecordSig}</span>
      <span className="truncate grid-cell-selectable" title={row.sourceText}>{row.sourceText}</span>

      <div className="target-cell-wrap" onDoubleClick={(e) => { e.stopPropagation(); if (canEdit) props.onStartEdit(row); }}>
        {props.isEditing ? (
          <input
            autoFocus
            className="inline-cell-input"
            value={props.editDraft}
            onClick={(e) => e.stopPropagation()}
            onChange={(e) => props.onChangeDraft(e.target.value)}
            onBlur={() => props.onCommitEdit(false, 0)}
            onKeyDown={(e) => {
              if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); props.onCancelEdit(); }
              else if (e.key === 'Enter') { e.preventDefault(); e.stopPropagation(); props.onCommitEdit(e.ctrlKey, e.shiftKey ? -1 : 1); }
              else if (e.key === 'Tab') { e.preventDefault(); e.stopPropagation(); props.onCommitEdit(false, 1, true); }
            }}
          />
        ) : (
          <>
            <span className="truncate grid-cell-selectable" style={{ flex: 1, color: row.targetText ? 'var(--text-primary)' : 'var(--text-muted)' }} title={row.targetText || 'Double-click or F2 to edit'}>
              {row.targetText || '—'}
            </span>
            {canEdit && (
              <button
                type="button"
                className="row-quick-copy-btn"
                title="Keep Original (= Source & Approve)"
                onClick={(e) => { e.stopPropagation(); props.onQuickCopySource(row); }}
              >
                ={props.sourceLocaleCode}✓
              </button>
            )}
          </>
        )}
      </div>

      <div><span className={`pill pill-qa-${row.qaSeverity}`}>{row.qaSeverity.toUpperCase()}</span></div>
    </div>
  );
}
