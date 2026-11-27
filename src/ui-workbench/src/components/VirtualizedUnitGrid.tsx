import { useRef } from 'react';
import { useVirtualizer } from '@tanstack/react-virtual';
import { Lock, Search } from 'lucide-react';
import type { TranslationUnitRowDto } from '../types/workbench';

interface VirtualizedUnitGridProps {
  rows: TranslationUnitRowDto[];
  totalMatched: number;
  selectedUnitId?: number;
  searchQuery: string;
  pageOffset: number;
  pageSize: number;
  onSearchChange: (q: string) => void;
  onSelectUnit: (unit: TranslationUnitRowDto) => void;
  onPageChange: (offset: number) => void;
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

export function VirtualizedUnitGrid(props: VirtualizedUnitGridProps) {
  const scrollRef = useRef<HTMLDivElement>(null);
  const virtualizer = useVirtualizer({
    count: props.rows.length,
    getScrollElement: () => scrollRef.current,
    estimateSize: () => 32,
    overscan: 12
  });

  const maxOffset = Math.max(0, Math.floor((props.totalMatched - 1) / props.pageSize) * props.pageSize);

  return (
    <div style={{ display: 'flex', flexDirection: 'column', flex: 1, minHeight: 0 }}>
      <div className="grid-toolbar">
        <div style={{ display: 'flex', alignItems: 'center', gap: 6, flex: 1 }}>
          <Search size={14} color="var(--text-muted)" />
          <input
            className="input"
            style={{ width: 320 }}
            placeholder="FTS5 search source, target, EDID, or notes..."
            value={props.searchQuery}
            onChange={(e) => props.onSearchChange(e.target.value)}
          />
          <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
            {props.totalMatched.toLocaleString()} matching units
          </span>
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          <button
            className="btn"
            disabled={props.pageOffset <= 0}
            onClick={() => props.onPageChange(Math.max(0, props.pageOffset - props.pageSize))}
          >
            Prev
          </button>
          <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
            {props.totalMatched === 0 ? 0 : props.pageOffset + 1}–{Math.min(props.pageOffset + props.rows.length, props.totalMatched)}
          </span>
          <button
            className="btn"
            disabled={props.pageOffset >= maxOffset}
            onClick={() => props.onPageChange(props.pageOffset + props.pageSize)}
          >
            Next
          </button>
        </div>
      </div>

      <div className="grid-header">
        <span>State</span>
        <span>Diff</span>
        <span>FormKey / EDID</span>
        <span>Rec:Sub</span>
        <span>Source (EN)</span>
        <span>Target (ES)</span>
        <span>QA</span>
      </div>

      <div ref={scrollRef} style={{ flex: 1, overflowY: 'auto', minHeight: 0 }}>
        <div style={{ height: virtualizer.getTotalSize(), position: 'relative' }}>
          {virtualizer.getVirtualItems().map((vRow) => {
            const row = props.rows[vRow.index];
            const st = stateLabel(row.hitlState);
            const isSel = row.unitId === props.selectedUnitId;

            return (
              <div
                key={row.unitId}
                className={`grid-row ${isSel ? 'selected' : ''}`}
                style={{
                  position: 'absolute',
                  top: 0,
                  left: 0,
                  width: '100%',
                  height: vRow.size,
                  transform: `translateY(${vRow.start}px)`
                }}
                onClick={() => props.onSelectUnit(row)}
              >
                <div>
                  <span className={`pill ${st.cls}`}>
                    {row.hitlState === 'locked' && <Lock size={10} />}
                    {st.text}
                  </span>
                </div>
                <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
                  {row.diffStatus === 'sourceModified' ? 'MODIFIED' : row.diffStatus.toUpperCase()}
                </span>
                <span className="mono truncate" title={`${row.formKey} (${row.edid})`}>
                  {row.edid || row.formKey}
                </span>
                <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
                  {row.recordSig}:{row.subrecordSig}
                </span>
                <span className="truncate" title={row.sourceText}>{row.sourceText}</span>
                <span className="truncate" style={{ color: row.targetText ? 'var(--text-primary)' : 'var(--text-muted)' }}>
                  {row.targetText || '—'}
                </span>
                <div>
                  <span className={`pill pill-qa-${row.qaSeverity}`}>{row.qaSeverity.toUpperCase()}</span>
                </div>
              </div>
            );
          })}
        </div>
      </div>
    </div>
  );
}
