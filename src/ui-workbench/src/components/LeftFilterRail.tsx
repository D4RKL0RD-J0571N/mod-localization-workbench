import type { HitlState, QaSeverity, UpstreamDiffStatus } from '../types/workbench';

interface LeftFilterRailProps {
  containers: string[];
  stateCounts: Record<string, number>;
  diffCounts: Record<string, number>;
  qaCounts: Record<string, number>;
  selectedState: HitlState | 'all';
  selectedDiff: UpstreamDiffStatus | 'all';
  selectedQa: QaSeverity | 'all';
  selectedRecordSig: string;
  selectedContainer: string;
  onSelectState: (v: HitlState | 'all') => void;
  onSelectDiff: (v: UpstreamDiffStatus | 'all') => void;
  onSelectQa: (v: QaSeverity | 'all') => void;
  onSelectRecordSig: (v: string) => void;
  onSelectContainer: (v: string) => void;
}

const STATE_OPTIONS: Array<{ key: HitlState | 'all'; dbKey?: string; label: string }> = [
  { key: 'all', label: 'All Units' },
  { key: 'untranslated', dbKey: 'UNTRANSLATED', label: 'Untranslated' },
  { key: 'mtSuggested', dbKey: 'MT_SUGGESTED', label: 'MT Suggested' },
  { key: 'needsReview', dbKey: 'NEEDS_REVIEW', label: 'Needs Review' },
  { key: 'humanEdited', dbKey: 'HUMAN_EDITED', label: 'Human Edited' },
  { key: 'approved', dbKey: 'APPROVED', label: 'Approved' },
  { key: 'locked', dbKey: 'LOCKED', label: 'Locked' }
];

const RECORD_FILTERS = ['', 'INFO', 'DIAL', 'QUST', 'BOOK', 'ARMO', 'SPEL', 'MGEF', 'NPC_', 'MESG', 'PEX_'];

export function LeftFilterRail(props: LeftFilterRailProps) {
  const totalCount = Object.values(props.stateCounts).reduce((a, b) => a + b, 0);

  return (
    <aside className="left-rail">
      <div>
        <div className="section-label">Source Container</div>
        {['', ...props.containers].map((c) => (
          <button
            key={c || 'all'}
            className={`filter-item ${props.selectedContainer === c ? 'active' : ''}`}
            onClick={() => props.onSelectContainer(c)}
          >
            <span className="truncate">{c || 'All Containers'}</span>
          </button>
        ))}
      </div>

      <div>
        <div className="section-label">HITL Workflow State</div>
        {STATE_OPTIONS.map((opt) => {
          const count = opt.dbKey ? (props.stateCounts[opt.dbKey] ?? 0) : totalCount;
          return (
            <button
              key={opt.key}
              className={`filter-item ${props.selectedState === opt.key ? 'active' : ''}`}
              onClick={() => props.onSelectState(opt.key)}
            >
              <span>{opt.label}</span>
              <span className="mono" style={{ fontSize: 11 }}>{count}</span>
            </button>
          );
        })}
      </div>

      <div>
        <div className="section-label">Upstream Diff</div>
        {[
          { key: 'all' as const, label: 'All Diffs', db: '' },
          { key: 'sourceModified' as const, label: 'Source Modified', db: 'SOURCE_MODIFIED' },
          { key: 'added' as const, label: 'Added Upstream', db: 'ADDED' },
          { key: 'unchanged' as const, label: 'Unchanged', db: 'UNCHANGED' }
        ].map((d) => (
          <button
            key={d.key}
            className={`filter-item ${props.selectedDiff === d.key ? 'active' : ''}`}
            onClick={() => props.onSelectDiff(d.key)}
          >
            <span>{d.label}</span>
            {d.db && <span className="mono" style={{ fontSize: 11 }}>{props.diffCounts[d.db] ?? 0}</span>}
          </button>
        ))}
      </div>

      <div>
        <div className="section-label">QA Severity</div>
        {[
          { key: 'all' as const, label: 'Any QA', db: '' },
          { key: 'error' as const, label: 'Errors', db: 'ERROR' },
          { key: 'warn' as const, label: 'Warnings', db: 'WARN' }
        ].map((q) => (
          <button
            key={q.key}
            className={`filter-item ${props.selectedQa === q.key ? 'active' : ''}`}
            onClick={() => props.onSelectQa(q.key)}
          >
            <span>{q.label}</span>
            {q.db && <span className="mono" style={{ fontSize: 11 }}>{props.qaCounts[q.db] ?? 0}</span>}
          </button>
        ))}
      </div>

      <div>
        <div className="section-label">Record Type</div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 4 }}>
          {RECORD_FILTERS.map((sig) => (
            <button
              key={sig || 'ALL'}
              className={`btn ${props.selectedRecordSig === sig ? 'btn-primary' : ''}`}
              style={{ height: 22, padding: '0 6px', fontSize: 11 }}
              onClick={() => props.onSelectRecordSig(sig)}
            >
              {sig || 'ALL'}
            </button>
          ))}
        </div>
      </div>
    </aside>
  );
}
