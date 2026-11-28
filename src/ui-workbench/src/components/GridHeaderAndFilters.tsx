import type { MouseEvent as ReactMouseEvent } from 'react';
import { ArrowDown, ArrowUp, CheckSquare, ClipboardCopy, ClipboardPaste, Columns3, CopyCheck, Database, Filter, Search, Undo2, X } from 'lucide-react';
import type { SearchMode, SearchScope } from '../types/workbench';

export interface GridToolbarProps {
  totalMatched: number;
  selectedCount: number;
  searchQuery: string;
  searchMode: SearchMode;
  searchScope: SearchScope;
  caseSensitive: boolean;
  pageOffset: number;
  pageSize: number;
  pageRowCount: number;
  showQuickFilters: boolean;
  onSearchChange: (q: string) => void;
  onExecuteSearch: () => void;
  onSearchModeChange: (m: SearchMode) => void;
  onSearchScopeChange: (s: SearchScope) => void;
  onToggleCaseSensitive: () => void;
  onToggleQuickFilters: () => void;
  onClearSelection: () => void;
  onOpenDataOps: () => void;
  onUndo: () => void;
  onCopySourceApproveSelected: () => void;
  onPropagateSameSource: () => void;
  onCopyRowsTsv: () => void;
  onPasteTsv: () => void;
  onResetColumns: () => void;
  onPageChange: (offset: number) => void;
  onPageSizeChange: (size: number) => void;
}

/** Primary grid search, spreadsheet action bar, and pagination controls. */
export function GridCommandToolbar(props: GridToolbarProps) {
  const maxOffset = Math.max(0, Math.floor((props.totalMatched - 1) / props.pageSize) * props.pageSize);
  return (
    <div className="grid-toolbar">
      <div style={{ display: 'flex', alignItems: 'center', gap: 5, flexWrap: 'wrap', flex: 1 }}>
        <div style={{ position: 'relative', display: 'flex', alignItems: 'center' }}>
          <Search size={13} color="var(--text-muted)" style={{ position: 'absolute', left: 8, pointerEvents: 'none' }} />
          <input
            className="input"
            style={{ width: 220, paddingLeft: 26, paddingRight: 24 }}
            placeholder="Search text, FormKey, EDID..."
            value={props.searchQuery}
            onChange={(e) => props.onSearchChange(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') { e.preventDefault(); props.onExecuteSearch(); }
              else if (e.key === 'Escape') { e.preventDefault(); props.onSearchChange(''); }
            }}
          />
          {props.searchQuery && (
            <button type="button" className="btn btn-sm" style={{ position: 'absolute', right: 3, height: 20, width: 20, padding: 0, justifyContent: 'center', border: 'none', background: 'transparent' }} onClick={() => props.onSearchChange('')} title="Clear search (Esc)"><X size={12} /></button>
          )}
        </div>
        <button type="button" className="btn btn-sm" onClick={props.onExecuteSearch}>Find</button>
        <select className="select" style={{ height: 25 }} value={props.searchScope} onChange={(e) => props.onSearchScopeChange(e.target.value as SearchScope)}>
          <option value="all">Scope: All</option>
          <option value="source">Source</option>
          <option value="target">Target</option>
          <option value="identity">FormKey / EDID</option>
          <option value="notes">Notes</option>
        </select>
        <select className="select" style={{ height: 25 }} value={props.searchMode} onChange={(e) => props.onSearchModeChange(e.target.value as SearchMode)}>
          <option value="smart">Smart</option>
          <option value="substring">Substring</option>
          <option value="exact">Exact</option>
          <option value="regex">Regex</option>
          <option value="fts5">FTS5</option>
        </select>
        <button type="button" className={`btn btn-sm ${props.caseSensitive ? 'btn-primary' : ''}`} onClick={props.onToggleCaseSensitive} title="Case-sensitive">Aa</button>
        <button type="button" className={`btn btn-sm ${props.showQuickFilters ? 'btn-primary' : ''}`} onClick={props.onToggleQuickFilters} title="Toggle per-column quick filters"><Filter size={11} /> Cols</button>
        <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>{props.totalMatched.toLocaleString()}</span>
      </div>

      <div style={{ display: 'flex', alignItems: 'center', gap: 4, flexWrap: 'wrap' }}>
        <button type="button" className="btn btn-sm" onClick={props.onUndo} title="Undo last edit/batch (Ctrl+Z)"><Undo2 size={11} /> Undo</button>
        <button type="button" className="btn btn-sm" onClick={props.onCopySourceApproveSelected} title="Keep original source as final APPROVED translation (Alt+C)"><CheckSquare size={11} /> = Source ✓</button>
        <button type="button" className="btn btn-sm" onClick={props.onPropagateSameSource} title="Fill untranslated rows sharing identical source text"><CopyCheck size={11} /> Fill Same</button>
        <button type="button" className="btn btn-sm" onClick={props.onCopyRowsTsv} title="Copy checked/active row(s) as Excel TSV (Ctrl+C)"><ClipboardCopy size={11} /> TSV</button>
        <button type="button" className="btn btn-sm" onClick={props.onPasteTsv} title="Paste Excel TSV/CSV into grid (Ctrl+V)"><ClipboardPaste size={11} /> Paste</button>
        <button type="button" className="btn btn-sm" onClick={props.onResetColumns} title="Reset column widths"><Columns3 size={11} /></button>
        {props.selectedCount > 0 && (
          <>
            <span className="pill pill-mtsuggested">{props.selectedCount} sel</span>
            <button type="button" className="btn btn-sm" onClick={props.onOpenDataOps}><Database size={11} /> Bulk</button>
            <button type="button" className="btn btn-sm" onClick={props.onClearSelection}>Clear</button>
          </>
        )}
        <select className="select" style={{ height: 25 }} value={props.pageSize} onChange={(e) => props.onPageSizeChange(Number(e.target.value))}>
          <option value={100}>100/pg</option>
          <option value={200}>200/pg</option>
          <option value={500}>500/pg</option>
        </select>
        <button type="button" className="btn btn-sm" disabled={props.pageOffset <= 0} onClick={() => props.onPageChange(Math.max(0, props.pageOffset - props.pageSize))}>Prev</button>
        <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
          {props.totalMatched === 0 ? 0 : props.pageOffset + 1}–{Math.min(props.pageOffset + props.pageRowCount, props.totalMatched)}
        </span>
        <button type="button" className="btn btn-sm" disabled={props.pageOffset >= maxOffset} onClick={() => props.onPageChange(props.pageOffset + props.pageSize)}>Next</button>
      </div>
    </div>
  );
}

function HeaderCell({ colIdx, label, sortField, activeField, dir, onToggleSort, onStartResize }: {
  colIdx: number; label: string; sortField?: string; activeField: string; dir: 'ASC' | 'DESC';
  onToggleSort: (f: string) => void; onStartResize: (idx: number, e: ReactMouseEvent) => void;
}) {
  const isAct = sortField && activeField === sortField;
  return (
    <div className="grid-header-cell">
      {sortField ? (
        <span className="sort-col" onClick={() => onToggleSort(sortField)}>
          {label} {isAct && (dir === 'ASC' ? <ArrowUp size={11} /> : <ArrowDown size={11} />)}
        </span>
      ) : <span>{label}</span>}
      <div className="col-resizer" onMouseDown={(e) => onStartResize(colIdx, e)} title="Drag to resize column" />
    </div>
  );
}

/** Resizable, sortable spreadsheet column header row. */
export function GridColumnHeaders(props: {
  gridTemplateColumns: string;
  allPageChecked: boolean;
  sortField: string;
  sortDirection: 'ASC' | 'DESC';
  onToggleCheckPage: () => void;
  onToggleSort: (f: string) => void;
  onStartResize: (colIdx: number, e: ReactMouseEvent) => void;
}) {
  return (
    <div className="grid-header" style={{ gridTemplateColumns: props.gridTemplateColumns }}>
      <div className="grid-header-cell"><input type="checkbox" checked={props.allPageChecked} onChange={props.onToggleCheckPage} title="Select/Unselect page" /></div>
      <HeaderCell colIdx={1} label="#" activeField={props.sortField} dir={props.sortDirection} onToggleSort={props.onToggleSort} onStartResize={props.onStartResize} />
      <HeaderCell colIdx={2} label="State" sortField="hitlState" activeField={props.sortField} dir={props.sortDirection} onToggleSort={props.onToggleSort} onStartResize={props.onStartResize} />
      <HeaderCell colIdx={3} label="Diff" sortField="diffStatus" activeField={props.sortField} dir={props.sortDirection} onToggleSort={props.onToggleSort} onStartResize={props.onStartResize} />
      <HeaderCell colIdx={4} label="FormKey / EDID" sortField="formKey" activeField={props.sortField} dir={props.sortDirection} onToggleSort={props.onToggleSort} onStartResize={props.onStartResize} />
      <HeaderCell colIdx={5} label="Rec:Sub" sortField="recordSig" activeField={props.sortField} dir={props.sortDirection} onToggleSort={props.onToggleSort} onStartResize={props.onStartResize} />
      <HeaderCell colIdx={6} label="Source" sortField="sourceText" activeField={props.sortField} dir={props.sortDirection} onToggleSort={props.onToggleSort} onStartResize={props.onStartResize} />
      <HeaderCell colIdx={7} label="Target (Double-Click / F2)" sortField="targetText" activeField={props.sortField} dir={props.sortDirection} onToggleSort={props.onToggleSort} onStartResize={props.onStartResize} />
      <HeaderCell colIdx={8} label="QA" sortField="qaSeverity" activeField={props.sortField} dir={props.sortDirection} onToggleSort={props.onToggleSort} onStartResize={props.onStartResize} />
    </div>
  );
}

/** Toggleable Excel-style inline per-column filter strip. */
export function GridQuickFilterRow(props: {
  gridTemplateColumns: string;
  identityFilter: string;
  recordFilter: string;
  sourceFilter: string;
  targetFilter: string;
  onChange: (field: 'identity' | 'record' | 'source' | 'target', value: string) => void;
}) {
  return (
    <div className="grid-filter-row" style={{ gridTemplateColumns: props.gridTemplateColumns }}>
      <div />
      <div />
      <div />
      <div />
      <input className="grid-filter-input" placeholder="Filter ID/EDID..." value={props.identityFilter} onChange={(e) => props.onChange('identity', e.target.value)} />
      <input className="grid-filter-input" placeholder="Rec:Sub..." value={props.recordFilter} onChange={(e) => props.onChange('record', e.target.value)} />
      <input className="grid-filter-input" placeholder="Filter Source..." value={props.sourceFilter} onChange={(e) => props.onChange('source', e.target.value)} />
      <input className="grid-filter-input" placeholder="Filter Target..." value={props.targetFilter} onChange={(e) => props.onChange('target', e.target.value)} />
      <div />
    </div>
  );
}
