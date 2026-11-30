import { useEffect, useRef, useState } from 'react';
import type { MouseEvent as ReactMouseEvent } from 'react';
import {
  ArrowDown, ArrowUp, CheckSquare, ChevronDown, ClipboardCopy, ClipboardPaste,
  Columns3, CopyCheck, Database, Filter, Search, Undo2, X
} from 'lucide-react';
import { useI18n } from '../i18n/I18nContext';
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
  onQueueSelectedForMcp: () => void;
  onCopyMcpRefSelected: () => void;
  onPageChange: (offset: number) => void;
  onPageSizeChange: (size: number) => void;
}

function SheetToolsMenu(props: {
  onPropagateSameSource: () => void;
  onCopyRowsTsv: () => void;
  onPasteTsv: () => void;
  onResetColumns: () => void;
}) {
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const wrapRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => { if (wrapRef.current && !wrapRef.current.contains(e.target as Node)) setOpen(false); };
    window.addEventListener('mousedown', onDown);
    return () => window.removeEventListener('mousedown', onDown);
  }, [open]);

  return (
    <div ref={wrapRef} style={{ position: 'relative' }}>
      <button type="button" className="btn btn-sm" onClick={() => setOpen((v) => !v)} title={t('grid.sheet')}>
        {t('grid.sheet')} <ChevronDown size={11} />
      </button>
      {open && (
        <div className="popover-menu">
          <button type="button" className="ctx-item" onClick={() => { props.onPropagateSameSource(); setOpen(false); }}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}><CopyCheck size={12} /> {t('grid.fillIdentical')}</span>
          </button>
          <button type="button" className="ctx-item" onClick={() => { props.onCopyRowsTsv(); setOpen(false); }}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}><ClipboardCopy size={12} /> {t('grid.copyTsv')}</span>
            <span className="ctx-shortcut">Ctrl+C</span>
          </button>
          <button type="button" className="ctx-item" onClick={() => { props.onPasteTsv(); setOpen(false); }}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}><ClipboardPaste size={12} /> {t('grid.pasteTsv')}</span>
            <span className="ctx-shortcut">Ctrl+V</span>
          </button>
          <div className="ctx-sep" />
          <button type="button" className="ctx-item" onClick={() => { props.onResetColumns(); setOpen(false); }}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}><Columns3 size={12} /> {t('grid.resetCols')}</span>
          </button>
        </div>
      )}
    </div>
  );
}

/** Compact grid search, spreadsheet action bar, and pagination controls designed not to stack into 4 rows. */
export function GridCommandToolbar(props: GridToolbarProps) {
  const { t } = useI18n();
  const maxOffset = Math.max(0, Math.floor((props.totalMatched - 1) / props.pageSize) * props.pageSize);
  return (
    <div className="grid-toolbar">
      <div className="toolbar-cluster" style={{ flex: '1 1 280px' }}>
        <div style={{ position: 'relative', display: 'flex', alignItems: 'center', flex: '1 1 160px', maxWidth: 260 }}>
          <Search size={13} color="var(--text-muted)" style={{ position: 'absolute', left: 8, pointerEvents: 'none' }} />
          <input
            className="input"
            style={{ width: '100%', paddingLeft: 26, paddingRight: 22, height: 25 }}
            placeholder={t('grid.searchPlaceholder')}
            value={props.searchQuery}
            onChange={(e) => props.onSearchChange(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') { e.preventDefault(); props.onExecuteSearch(); }
              else if (e.key === 'Escape') { e.preventDefault(); props.onSearchChange(''); }
            }}
          />
          {props.searchQuery && (
            <button type="button" className="btn btn-sm" style={{ position: 'absolute', right: 2, height: 20, width: 20, padding: 0, justifyContent: 'center', border: 'none', background: 'transparent' }} onClick={() => props.onSearchChange('')} title="Esc"><X size={12} /></button>
          )}
        </div>
        <select className="select" style={{ height: 25 }} value={props.searchScope} onChange={(e) => props.onSearchScopeChange(e.target.value as SearchScope)} aria-label="Search scope">
          <option value="all">All Fields</option>
          <option value="source">Source</option>
          <option value="target">Target</option>
          <option value="identity">FormKey / EDID</option>
          <option value="notes">Notes</option>
        </select>
        <select className="select" style={{ height: 25 }} value={props.searchMode} onChange={(e) => props.onSearchModeChange(e.target.value as SearchMode)} aria-label="Search mode">
          <option value="smart">Smart</option>
          <option value="substring">Substring</option>
          <option value="exact">Exact</option>
          <option value="regex">Regex</option>
          <option value="fts5">FTS5</option>
        </select>
        <button type="button" className={`btn btn-sm ${props.caseSensitive ? 'btn-primary' : ''}`} onClick={props.onToggleCaseSensitive} title="Case-sensitive">Aa</button>
        <button type="button" className={`btn btn-sm ${props.showQuickFilters ? 'btn-primary' : ''}`} onClick={props.onToggleQuickFilters} title={t('grid.cols')}><Filter size={11} /> {t('grid.cols')}</button>
      </div>

      <div className="toolbar-cluster">
        <button type="button" className="btn btn-sm" onClick={props.onUndo} title="Ctrl+Z"><Undo2 size={11} /> {t('grid.undo')}</button>
        <button type="button" className="btn btn-sm" onClick={props.onCopySourceApproveSelected} title="Alt+C"><CheckSquare size={11} /> {t('grid.keepSource')}</button>
        <SheetToolsMenu
          onPropagateSameSource={props.onPropagateSameSource}
          onCopyRowsTsv={props.onCopyRowsTsv}
          onPasteTsv={props.onPasteTsv}
          onResetColumns={props.onResetColumns}
        />
        {props.selectedCount > 0 && (
          <>
            <span className="pill pill-mtsuggested">{props.selectedCount} sel</span>
            <button type="button" className="btn btn-sm" onClick={props.onQueueSelectedForMcp} data-testid="grid-queue-mcp-btn">{t('mcp.queueUnit')}</button>
            <button type="button" className="btn btn-sm" onClick={props.onCopyMcpRefSelected} data-testid="grid-copy-mcp-btn">{t('mcp.copyRef')}</button>
            <button type="button" className="btn btn-sm" onClick={props.onOpenDataOps}><Database size={11} /> Bulk</button>
            <button type="button" className="btn btn-sm" onClick={props.onClearSelection}>{t('editor.clear')}</button>
          </>
        )}
        <span className="toolbar-divider" />
        <select className="select" style={{ height: 25 }} value={props.pageSize} onChange={(e) => props.onPageSizeChange(Number(e.target.value))} aria-label="Rows per page">
          <option value={100}>100/pg</option>
          <option value={200}>200/pg</option>
          <option value={500}>500/pg</option>
        </select>
        <button type="button" className="btn btn-sm" disabled={props.pageOffset <= 0} onClick={() => props.onPageChange(Math.max(0, props.pageOffset - props.pageSize))}>{t('grid.prev')}</button>
        <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)', whiteSpace: 'nowrap' }}>
          {props.totalMatched === 0 ? '0' : `${props.pageOffset + 1}–${Math.min(props.pageOffset + props.pageRowCount, props.totalMatched)} / ${props.totalMatched.toLocaleString()}`}
        </span>
        <button type="button" className="btn btn-sm" disabled={props.pageOffset >= maxOffset} onClick={() => props.onPageChange(props.pageOffset + props.pageSize)}>{t('grid.next')}</button>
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
        <span className="sort-col truncate" onClick={() => onToggleSort(sortField)}>
          {label} {isAct && (dir === 'ASC' ? <ArrowUp size={11} /> : <ArrowDown size={11} />)}
        </span>
      ) : <span className="truncate">{label}</span>}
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
      <HeaderCell colIdx={7} label="Target (F2 / Dbl-Click)" sortField="targetText" activeField={props.sortField} dir={props.sortDirection} onToggleSort={props.onToggleSort} onStartResize={props.onStartResize} />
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
      <div /><div /><div /><div />
      <input className="grid-filter-input" placeholder="Filter ID/EDID..." value={props.identityFilter} onChange={(e) => props.onChange('identity', e.target.value)} />
      <input className="grid-filter-input" placeholder="Rec:Sub..." value={props.recordFilter} onChange={(e) => props.onChange('record', e.target.value)} />
      <input className="grid-filter-input" placeholder="Filter Source..." value={props.sourceFilter} onChange={(e) => props.onChange('source', e.target.value)} />
      <input className="grid-filter-input" placeholder="Filter Target..." value={props.targetFilter} onChange={(e) => props.onChange('target', e.target.value)} />
      <div />
    </div>
  );
}
