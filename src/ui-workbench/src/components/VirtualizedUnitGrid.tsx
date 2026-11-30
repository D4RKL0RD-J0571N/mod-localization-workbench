import { useEffect, useRef, useState } from 'react';
import type { MouseEvent as ReactMouseEvent } from 'react';
import { FilePlus2, RotateCcw, SearchX } from 'lucide-react';
import { useVirtualizer } from '@tanstack/react-virtual';
import { useGridColumns } from '../hooks/useGridColumns';
import { useSpreadsheetGridInteraction } from '../hooks/useSpreadsheetGridInteraction';
import { useI18n } from '../i18n/I18nContext';
import type { SearchMode, SearchScope, TranslationUnitRowDto } from '../types/workbench';
import { GridColumnHeaders, GridCommandToolbar, GridQuickFilterRow } from './GridHeaderAndFilters';
import { UnitGridRow } from './UnitGridRow';

interface VirtualizedUnitGridProps {
  rows: TranslationUnitRowDto[];
  totalMatched: number;
  activeFilterCount: number;
  sourceLocaleCode: string;
  containers?: string[];
  selectedContainer?: string;
  onSelectContainer?: (container: string) => void;
  rowHeightPx: number;
  defaultShowQuickFilters: boolean;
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
  onResetFilters: () => void;
  onQuickImportFile: () => void;
  onOpenDataOps: () => void;
  onInlineSave: (unit: TranslationUnitRowDto, targetText: string, approve: boolean) => Promise<void>;
  onCopySourceApprove: (units: TranslationUnitRowDto[]) => Promise<void>;
  onPropagateSameSource: () => Promise<void>;
  onFillDown: () => Promise<void>;
  onCopyRowsTsv: (unit?: TranslationUnitRowDto) => Promise<void>;
  onPasteTsv: () => Promise<void>;
  onUndo: () => Promise<void>;
  onQueueForMcp: (unitIds: number[], queued: boolean) => Promise<void>;
  onCopyMcpRef: (units: TranslationUnitRowDto[]) => void;
  onRowContextMenu: (unit: TranslationUnitRowDto, e: ReactMouseEvent) => void;
  onPageChange: (offset: number) => void;
  onPageSizeChange: (size: number) => void;
}

/** Virtualized spreadsheet grid with dynamic row density, resizable columns, inline editing, and localized empty states. */
export function VirtualizedUnitGrid(props: VirtualizedUnitGridProps) {
  const { t } = useI18n();
  const scrollRef = useRef<HTMLDivElement>(null);
  const { gridTemplateColumns, minTableWidth, startResize, resetColumns } = useGridColumns();
  const [showQuickFilters, setShowQuickFilters] = useState(props.defaultShowQuickFilters);

  useEffect(() => {
    setShowQuickFilters(props.defaultShowQuickFilters);
  }, [props.defaultShowQuickFilters]);

  const virtualizer = useVirtualizer({
    count: props.rows.length,
    getScrollElement: () => scrollRef.current,
    estimateSize: () => props.rowHeightPx || 32,
    overscan: 12
  });

  useEffect(() => {
    virtualizer.measure();
  }, [props.rowHeightPx, virtualizer]);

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
    <div style={{ display: 'flex', flexDirection: 'column', flex: 1, minHeight: 0, minWidth: 0, overflow: 'hidden' }} tabIndex={0} onKeyDown={interaction.handleKeyDown}>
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
        onPasteTsv={() => void props.onPasteTsv()} onResetColumns={resetColumns}
        onQueueSelectedForMcp={() => void props.onQueueForMcp(interaction.getCheckedOrActive().map((u) => u.unitId), true)}
        onCopyMcpRefSelected={() => props.onCopyMcpRef(interaction.getCheckedOrActive())}
        onPageChange={props.onPageChange} onPageSizeChange={props.onPageSizeChange}
      />

      {props.containers && props.containers.length > 1 && props.onSelectContainer && (
        <div className="multimod-tab-strip" data-testid="multimod-tab-strip">
          <button
            type="button"
            className={`multimod-tab ${!props.selectedContainer ? 'active' : ''}`}
            onClick={() => props.onSelectContainer?.('')}
          >
            {t('multimod.allMods')} ({props.containers.length})
          </button>
          {props.containers.map((c) => (
            <button
              key={c}
              type="button"
              className={`multimod-tab mono ${props.selectedContainer === c ? 'active' : ''}`}
              onClick={() => props.onSelectContainer?.(c)}
              title={c}
            >
              {c.split(/[\\/]/).pop()}
            </button>
          ))}
        </div>
      )}

      <div ref={scrollRef} className="grid-scroll-viewport">
        <div style={{ minWidth: minTableWidth, display: 'flex', flexDirection: 'column', minHeight: '100%' }}>
          <div className="grid-sticky-head">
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
          </div>

          {props.rows.length === 0 ? (
            <div className="grid-empty-state">
              {props.activeFilterCount > 0 ? (
                <>
                  <SearchX size={24} color="var(--text-muted)" />
                  <strong>{t('grid.emptySearchTitle')}</strong>
                  <span style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{t('grid.emptySearchHint')}</span>
                  <button type="button" className="btn btn-primary" onClick={props.onResetFilters}><RotateCcw size={13} /> {t('filter.reset', { count: props.activeFilterCount })}</button>
                </>
              ) : (
                <>
                  <FilePlus2 size={24} color="var(--text-muted)" />
                  <strong>{t('grid.emptyBranchTitle')}</strong>
                  <span style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{t('grid.emptyBranchHint')}</span>
                  <button type="button" className="btn btn-primary" onClick={props.onQuickImportFile}><FilePlus2 size={13} /> {t('grid.importCta')}</button>
                </>
              )}
            </div>
          ) : (
            <div style={{ height: virtualizer.getTotalSize(), position: 'relative' }}>
              {virtualizer.getVirtualItems().map((vRow) => {
                const row = props.rows[vRow.index];
                return (
                  <UnitGridRow
                    key={row.unitId} row={row} rowIndex={vRow.index} rowNumber={props.pageOffset + vRow.index + 1}
                    sourceLocaleCode={props.sourceLocaleCode}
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
          )}
        </div>
      </div>
    </div>
  );
}
