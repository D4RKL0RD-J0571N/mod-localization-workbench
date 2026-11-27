import { useEffect, useRef } from 'react';
import { useVirtualizer } from '@tanstack/react-virtual';
import { ArrowDown, ArrowUp, Database, Lock, Search, X } from 'lucide-react';
import type { SearchMode, SearchScope, TranslationUnitRowDto } from '../types/workbench';

interface VirtualizedUnitGridProps {
  rows: TranslationUnitRowDto[];
  totalMatched: number;
  selectedUnitId?: number;
  selectedIds: Set<number>;
  searchQuery: string;
  searchMode: SearchMode;
  searchScope: SearchScope;
  caseSensitive: boolean;
  sortField: string;
  sortDirection: 'ASC' | 'DESC';
  pageOffset: number;
  pageSize: number;
  onSearchChange: (q: string) => void;
  onExecuteSearch: () => void;
  onSearchModeChange: (m: SearchMode) => void;
  onSearchScopeChange: (s: SearchScope) => void;
  onToggleCaseSensitive: () => void;
  onToggleSort: (field: string) => void;
  onSelectUnit: (unit: TranslationUnitRowDto) => void;
  onToggleCheck: (unitId: number) => void;
  onToggleCheckPage: () => void;
  onClearSelection: () => void;
  onOpenDataOps: () => void;
  onPageChange: (offset: number) => void;
  onPageSizeChange: (size: number) => void;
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

function SortLabel({ field, label, activeField, dir, onToggle }: {
  field: string; label: string; activeField: string; dir: 'ASC' | 'DESC'; onToggle: (f: string) => void;
}) {
  const isAct = activeField === field;
  return (
    <span className="sort-col" onClick={() => onToggle(field)}>
      {label}
      {isAct && (dir === 'ASC' ? <ArrowUp size={11} /> : <ArrowDown size={11} />)}
    </span>
  );
}

function SearchControlsBar(props: VirtualizedUnitGridProps) {
  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 5, flexWrap: 'wrap', flex: 1 }}>
      <div style={{ position: 'relative', display: 'flex', alignItems: 'center' }}>
        <Search size={13} color="var(--text-muted)" style={{ position: 'absolute', left: 8, pointerEvents: 'none' }} />
        <input
          className="input"
          style={{ width: 250, paddingLeft: 26, paddingRight: 24 }}
          placeholder="Search text, FormKey, EDID, or regex (Enter)..."
          value={props.searchQuery}
          onChange={(e) => props.onSearchChange(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') { e.preventDefault(); props.onExecuteSearch(); }
            else if (e.key === 'Escape') { e.preventDefault(); props.onSearchChange(''); }
          }}
        />
        {props.searchQuery && (
          <button
            className="btn btn-sm"
            style={{ position: 'absolute', right: 3, height: 20, width: 20, padding: 0, justifyContent: 'center', border: 'none', background: 'transparent' }}
            onClick={() => props.onSearchChange('')}
            title="Clear search (Esc)"
          >
            <X size={12} />
          </button>
        )}
      </div>

      <button className="btn btn-sm" onClick={props.onExecuteSearch} title="Execute search immediately (Enter)">Find</button>

      <select className="select" style={{ height: 26 }} value={props.searchScope} onChange={(e) => props.onSearchScopeChange(e.target.value as SearchScope)}>
        <option value="all">Scope: All</option>
        <option value="source">Source</option>
        <option value="target">Target</option>
        <option value="identity">FormKey / EDID</option>
        <option value="notes">Notes</option>
      </select>

      <select className="select" style={{ height: 26 }} value={props.searchMode} onChange={(e) => props.onSearchModeChange(e.target.value as SearchMode)}>
        <option value="smart">Mode: Smart</option>
        <option value="substring">Substring</option>
        <option value="exact">Exact</option>
        <option value="regex">Regex</option>
        <option value="fts5">FTS5</option>
      </select>

      <button className={`btn btn-sm ${props.caseSensitive ? 'btn-primary' : ''}`} onClick={props.onToggleCaseSensitive} title="Case-sensitive match">Aa</button>

      <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
        {props.totalMatched.toLocaleString()} matches
      </span>

      {props.selectedIds.size > 0 && (
        <>
          <span className="pill pill-mtsuggested">{props.selectedIds.size} selected</span>
          <button className="btn btn-sm" onClick={props.onOpenDataOps}><Database size={11} /> Bulk Edit</button>
          <button className="btn btn-sm" onClick={props.onClearSelection}>Clear</button>
        </>
      )}
    </div>
  );
}

function UnitGridRow({ row, top, size, isCurrent, isChecked, onSelect, onToggleCheck }: {
  row: TranslationUnitRowDto; top: number; size: number; isCurrent: boolean; isChecked: boolean;
  onSelect: (u: TranslationUnitRowDto) => void; onToggleCheck: (id: number) => void;
}) {
  const st = stateLabel(row.hitlState);
  return (
    <div
      className={`grid-row ${isCurrent ? 'selected' : ''}`}
      style={{ position: 'absolute', top: 0, left: 0, width: '100%', height: size, transform: `translateY(${top}px)` }}
      onClick={() => onSelect(row)}
    >
      <div onClick={(e) => e.stopPropagation()}>
        <input type="checkbox" checked={isChecked} onChange={() => onToggleCheck(row.unitId)} aria-label={`Select ${row.stableUnitKey}`} />
      </div>
      <div>
        <span className={`pill ${st.cls}`}>{row.hitlState === 'locked' && <Lock size={10} />}{st.text}</span>
      </div>
      <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
        {row.diffStatus === 'sourceModified' ? 'MODIFIED' : row.diffStatus.toUpperCase()}
      </span>
      <span className="mono truncate" title={`${row.formKey} (${row.edid})`}>{row.edid || row.formKey}</span>
      <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>{row.recordSig}:{row.subrecordSig}</span>
      <span className="truncate" title={row.sourceText}>{row.sourceText}</span>
      <span className="truncate" style={{ color: row.targetText ? 'var(--text-primary)' : 'var(--text-muted)' }}>{row.targetText || '—'}</span>
      <div><span className={`pill pill-qa-${row.qaSeverity}`}>{row.qaSeverity.toUpperCase()}</span></div>
    </div>
  );
}

/** Virtualized string grid with multi-mode search, multi-select checkboxes, sorting, and keyboard navigation. */
export function VirtualizedUnitGrid(props: VirtualizedUnitGridProps) {
  const scrollRef = useRef<HTMLDivElement>(null);
  const virtualizer = useVirtualizer({
    count: props.rows.length,
    getScrollElement: () => scrollRef.current,
    estimateSize: () => 32,
    overscan: 12
  });

  useEffect(() => {
    if (scrollRef.current) scrollRef.current.scrollTop = 0;
  }, [props.pageOffset, props.searchQuery, props.sortField, props.sortDirection]);

  const maxOffset = Math.max(0, Math.floor((props.totalMatched - 1) / props.pageSize) * props.pageSize);
  const allPageChecked = props.rows.length > 0 && props.rows.every((r) => props.selectedIds.has(r.unitId));

  const moveRowSelection = (delta: number) => {
    if (props.rows.length === 0) return;
    const idx = props.rows.findIndex((r) => r.unitId === props.selectedUnitId);
    const nextIdx = idx < 0 ? 0 : Math.max(0, Math.min(props.rows.length - 1, idx + delta));
    props.onSelectUnit(props.rows[nextIdx]);
  };

  return (
    <div
      style={{ display: 'flex', flexDirection: 'column', flex: 1, minHeight: 0 }}
      tabIndex={0}
      onKeyDown={(e) => {
        if ((e.target as HTMLElement)?.tagName === 'INPUT') return;
        if (e.key === 'ArrowDown') { e.preventDefault(); moveRowSelection(1); }
        else if (e.key === 'ArrowUp') { e.preventDefault(); moveRowSelection(-1); }
      }}
    >
      <div className="grid-toolbar">
        <SearchControlsBar {...props} />
        <div style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
          <select className="select" style={{ height: 26 }} value={props.pageSize} onChange={(e) => props.onPageSizeChange(Number(e.target.value))}>
            <option value={100}>100/pg</option>
            <option value={200}>200/pg</option>
            <option value={500}>500/pg</option>
          </select>
          <button className="btn btn-sm" disabled={props.pageOffset <= 0} onClick={() => props.onPageChange(Math.max(0, props.pageOffset - props.pageSize))}>Prev</button>
          <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
            {props.totalMatched === 0 ? 0 : props.pageOffset + 1}–{Math.min(props.pageOffset + props.rows.length, props.totalMatched)}
          </span>
          <button className="btn btn-sm" disabled={props.pageOffset >= maxOffset} onClick={() => props.onPageChange(props.pageOffset + props.pageSize)}>Next</button>
        </div>
      </div>

      <div className="grid-header">
        <div><input type="checkbox" checked={allPageChecked} onChange={props.onToggleCheckPage} title="Select/Unselect current page" /></div>
        <SortLabel field="hitlState" label="State" activeField={props.sortField} dir={props.sortDirection} onToggle={props.onToggleSort} />
        <SortLabel field="diffStatus" label="Diff" activeField={props.sortField} dir={props.sortDirection} onToggle={props.onToggleSort} />
        <SortLabel field="formKey" label="FormKey / EDID" activeField={props.sortField} dir={props.sortDirection} onToggle={props.onToggleSort} />
        <SortLabel field="recordSig" label="Rec:Sub" activeField={props.sortField} dir={props.sortDirection} onToggle={props.onToggleSort} />
        <SortLabel field="sourceText" label="Source" activeField={props.sortField} dir={props.sortDirection} onToggle={props.onToggleSort} />
        <SortLabel field="targetText" label="Target" activeField={props.sortField} dir={props.sortDirection} onToggle={props.onToggleSort} />
        <SortLabel field="qaSeverity" label="QA" activeField={props.sortField} dir={props.sortDirection} onToggle={props.onToggleSort} />
      </div>

      <div ref={scrollRef} style={{ flex: 1, overflowY: 'auto', minHeight: 0 }}>
        <div style={{ height: virtualizer.getTotalSize(), position: 'relative' }}>
          {virtualizer.getVirtualItems().map((vRow) => {
            const row = props.rows[vRow.index];
            return (
              <UnitGridRow
                key={row.unitId}
                row={row}
                top={vRow.start}
                size={vRow.size}
                isCurrent={row.unitId === props.selectedUnitId}
                isChecked={props.selectedIds.has(row.unitId)}
                onSelect={props.onSelectUnit}
                onToggleCheck={props.onToggleCheck}
              />
            );
          })}
        </div>
      </div>
    </div>
  );
}
