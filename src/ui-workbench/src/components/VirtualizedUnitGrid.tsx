import { useEffect, useRef, useState } from 'react';
import type { MouseEvent as ReactMouseEvent } from 'react';
import { useVirtualizer } from '@tanstack/react-virtual';
import { useGridColumns } from '../hooks/useGridColumns';
import { useSpreadsheetGridInteraction } from '../hooks/useSpreadsheetGridInteraction';
import type { SearchMode, SearchScope, TranslationUnitRowDto } from '../types/workbench';
import { GridColumnHeaders, GridCommandToolbar, GridQuickFilterRow } from './GridHeaderAndFilters';
import { UnitGridRow } from './UnitGridRow';

interface VirtualizedUnitGridProps {
  rows: TranslationUnitRowDto[];
  totalMatched: number;
  selectedUnitId?: number;
  selectedIds: Set<number>;
  inlineEditTrigger?: { unitId: number; nonce: number } | null;
  searchQuery: string;
  searchMode: SearchMode;
  searchScope: SearchScope;
  caseSensitive: boolean;
  identityFilter: string;
  recordFilter: string;
  sourceFilter: string;
  targetFilter: string;
  sortField: string;
  sortDirection: 'ASC' | 'DESC';
  pageOffset: number;
  pageSize: number;
  onSearchChange: (q: string) => void;
  onExecuteSearch: () => void;
  onSearchModeChange: (m: SearchMode) => void;
  onSearchScopeChange: (s: SearchScope) => void;
  onToggleCaseSensitive: () => void;
  onColumnFilterChange: (field: 'identity' | 'record' | 'source' | 'target', value: string) => void;
  onToggleSort: (field: string) => void;
  onSelectUnit: (unit: TranslationUnitRowDto) => void;
  onToggleCheck: (unitId: number) => void;
  onSelectRange: (unitIds: number[], additive: boolean) => void;
  onToggleCheckPage: () => void;
  onClearSelection: () => void;
  onOpenDataOps: () => void;
  onInlineSave: (unit: TranslationUnitRowDto, targetText: string, approve: boolean) => Promise<void>;
  onCopySourceApprove: (units: TranslationUnitRowDto[]) => Promise<void>;
  onPropagateSameSource: () => Promise<void>;
  onFillDown: () => Promise<void>;
  onCopyRowsTsv: (unit?: TranslationUnitRowDto) => Promise<void>;
  onPasteTsv: () => Promise<void>;
  onUndo: () => Promise<void>;
  onRowContextMenu: (unit: TranslationUnitRowDto, e: ReactMouseEvent) => void;
  onPageChange: (offset: number) => void;
  onPageSizeChange: (size: number) => void;
}

/** Virtualized spreadsheet grid with resizable columns, quick filters, range select, inline edit, and clipboard shortcuts. */
export function VirtualizedUnitGrid(props: VirtualizedUnitGridProps) {
  const scrollRef = useRef<HTMLDivElement>(null);
  const { gridTemplateColumns, startResize, resetColumns } = useGridColumns();
  const [showQuickFilters, setShowQuickFilters] = useState(false);

  const virtualizer = useVirtualizer({
    count: props.rows.length,
    getScrollElement: () => scrollRef.current,
    estimateSize: () => 32,
    overscan: 12
  });

  const interaction = useSpreadsheetGridInteraction({
    rows: props.rows, selectedUnitId: props.selectedUnitId, selectedIds: props.selectedIds,
    scrollToIndex: (idx) => virtualizer.scrollToIndex(idx, { align: 'auto' }),
    onSelectUnit: props.onSelectUnit, onToggleCheck: props.onToggleCheck, onSelectRange: props.onSelectRange,
    onInlineSave: props.onInlineSave, onCopySourceApprove: props.onCopySourceApprove,
    onFillDown: props.onFillDown, onCopyRowsTsv: props.onCopyRowsTsv, onPasteTsv: props.onPasteTsv, onUndo: props.onUndo
  });

  useEffect(() => {
    if (scrollRef.current) scrollRef.current.scrollTop = 0;
    interaction.setEditingUnitId(null);
  }, [props.pageOffset, props.searchQuery, props.sortField, props.sortDirection]);

  useEffect(() => {
    if (!props.inlineEditTrigger) return;
    const row = props.rows.find((r) => r.unitId === props.inlineEditTrigger?.unitId);
    if (row) interaction.startInlineEdit(row);
  }, [props.inlineEditTrigger]);

  const allPageChecked = props.rows.length > 0 && props.rows.every((r) => props.selectedIds.has(r.unitId));
  const activeUnit = props.rows.find((r) => r.unitId === props.selectedUnitId);

  return (
    <div style={{ display: 'flex', flexDirection: 'column', flex: 1, minHeight: 0 }} tabIndex={0} onKeyDown={interaction.handleKeyDown}>
      <GridCommandToolbar
        totalMatched={props.totalMatched} selectedCount={props.selectedIds.size} searchQuery={props.searchQuery}
        searchMode={props.searchMode} searchScope={props.searchScope} caseSensitive={props.caseSensitive}
        pageOffset={props.pageOffset} pageSize={props.pageSize} pageRowCount={props.rows.length} showQuickFilters={showQuickFilters}
        onSearchChange={props.onSearchChange} onExecuteSearch={props.onExecuteSearch} onSearchModeChange={props.onSearchModeChange}
        onSearchScopeChange={props.onSearchScopeChange} onToggleCaseSensitive={props.onToggleCaseSensitive}
        onToggleQuickFilters={() => setShowQuickFilters((v) => !v)} onClearSelection={props.onClearSelection}
        onOpenDataOps={props.onOpenDataOps} onUndo={() => void props.onUndo()}
        onCopySourceApproveSelected={() => void props.onCopySourceApprove(interaction.getCheckedOrActive())}
        onPropagateSameSource={() => void props.onPropagateSameSource()} onCopyRowsTsv={() => void props.onCopyRowsTsv(activeUnit)}
        onPasteTsv={() => void props.onPasteTsv()} onResetColumns={resetColumns} onPageChange={props.onPageChange} onPageSizeChange={props.onPageSizeChange}
      />
      <GridColumnHeaders
        gridTemplateColumns={gridTemplateColumns} allPageChecked={allPageChecked} sortField={props.sortField} sortDirection={props.sortDirection}
        onToggleCheckPage={props.onToggleCheckPage} onToggleSort={props.onToggleSort} onStartResize={startResize}
      />
      {showQuickFilters && (
        <GridQuickFilterRow
          gridTemplateColumns={gridTemplateColumns} identityFilter={props.identityFilter} recordFilter={props.recordFilter}
          sourceFilter={props.sourceFilter} targetFilter={props.targetFilter} onChange={props.onColumnFilterChange}
        />
      )}
      <div ref={scrollRef} style={{ flex: 1, overflowY: 'auto', minHeight: 0 }}>
        <div style={{ height: virtualizer.getTotalSize(), position: 'relative' }}>
          {virtualizer.getVirtualItems().map((vRow) => {
            const row = props.rows[vRow.index];
            return (
              <UnitGridRow
                key={row.unitId} row={row} rowIndex={vRow.index} rowNumber={props.pageOffset + vRow.index + 1}
                top={vRow.start} size={vRow.size} gridTemplateColumns={gridTemplateColumns}
                isCurrent={row.unitId === props.selectedUnitId} isChecked={props.selectedIds.has(row.unitId)}
                isEditing={interaction.editingUnitId === row.unitId} editDraft={interaction.editDraft}
                onChangeDraft={interaction.setEditDraft} onCommitEdit={(app, delta, next) => void interaction.commitInlineEdit(app, delta, next)}
                onCancelEdit={() => interaction.setEditingUnitId(null)} onStartEdit={interaction.startInlineEdit}
                onRowClick={interaction.handleRowClick} onToggleCheck={props.onToggleCheck}
                onQuickCopySource={(r) => void props.onCopySourceApprove([r])} onContextMenu={props.onRowContextMenu}
              />
            );
          })}
        </div>
      </div>
    </div>
  );
}
