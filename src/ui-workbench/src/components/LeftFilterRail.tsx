import { RotateCcw } from 'lucide-react';
import type { HitlState, PexSafetyTier, QaSeverity, TargetPresenceFilter, UpstreamDiffStatus } from '../types/workbench';

interface LeftFilterRailProps {
  containers: string[];
  stateCounts: Record<string, number>;
  diffCounts: Record<string, number>;
  qaCounts: Record<string, number>;
  recordCounts: Record<string, number>;
  selectedState: HitlState | 'all';
  selectedDiff: UpstreamDiffStatus | 'all';
  selectedQa: QaSeverity | 'all';
  selectedRecordSig: string;
  selectedContainer: string;
  targetPresence: TargetPresenceFilter;
  selectedPexTier: PexSafetyTier | 'all';
  activeFilterCount: number;
  onSelectState: (v: HitlState | 'all') => void;
  onSelectDiff: (v: UpstreamDiffStatus | 'all') => void;
  onSelectQa: (v: QaSeverity | 'all') => void;
  onSelectRecordSig: (v: string) => void;
  onSelectContainer: (v: string) => void;
  onSelectTargetPresence: (v: TargetPresenceFilter) => void;
  onSelectPexTier: (v: PexSafetyTier | 'all') => void;
  onResetFilters: () => void;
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

const TARGET_PRESENCE_OPTIONS: Array<{ key: TargetPresenceFilter; label: string }> = [
  { key: 'all', label: 'Any Target Status' },
  { key: 'empty', label: 'Empty Target' },
  { key: 'translated', label: 'Has Target Text' },
  { key: 'identicalToSource', label: 'Same as Source' },
  { key: 'hasPlaceholders', label: 'Contains Engine Tags' },
  { key: 'hasPendingCandidates', label: 'Has AI Candidates' }
];

/** Renders dynamic database facet filters in the left rail. */
export function LeftFilterRail(props: LeftFilterRailProps) {
  const totalCount = Object.values(props.stateCounts).reduce((a, b) => a + b, 0);
  const dynamicRecords = Object.entries(props.recordCounts).sort((a, b) => b[1] - a[1]);

  return (
    <aside className="left-rail">
      {props.activeFilterCount > 0 && (
        <button className="btn btn-sm btn-primary" style={{ justifyContent: 'center' }} onClick={props.onResetFilters}>
          <RotateCcw size={12} /> Reset Filters ({props.activeFilterCount})
        </button>
      )}

      <div>
        <div className="section-label">Source Container</div>
        {['', ...props.containers].map((c) => (
          <button key={c || 'all'} type="button" className={`filter-item ${props.selectedContainer === c ? (c ? 'active' : 'active-default') : ''}`} onClick={() => props.onSelectContainer(c)}>
            <span className="truncate">{c || 'All Containers'}</span>
          </button>
        ))}
      </div>

      <div>
        <div className="section-label">HITL Workflow State</div>
        {STATE_OPTIONS.map((opt) => (
          <button key={opt.key} type="button" className={`filter-item ${props.selectedState === opt.key ? (opt.key === 'all' ? 'active-default' : 'active') : ''}`} onClick={() => props.onSelectState(opt.key)}>
            <span>{opt.label}</span>
            <span className="mono" style={{ fontSize: 11 }}>{opt.dbKey ? (props.stateCounts[opt.dbKey] ?? 0) : totalCount}</span>
          </button>
        ))}
      </div>

      <div>
        <div className="section-label">Target &amp; Content Filter</div>
        <select className="select" style={{ width: '100%' }} value={props.targetPresence} onChange={(e) => props.onSelectTargetPresence(e.target.value as TargetPresenceFilter)}>
          {TARGET_PRESENCE_OPTIONS.map((opt) => (
            <option key={opt.key} value={opt.key}>{opt.label}</option>
          ))}
        </select>
      </div>

      <div>
        <div className="section-label">Upstream Diff &amp; QA</div>
        {[
          { key: 'all' as const, label: 'All Diffs', db: '' },
          { key: 'sourceModified' as const, label: 'Source Modified', db: 'SOURCE_MODIFIED' },
          { key: 'added' as const, label: 'Added Upstream', db: 'ADDED' },
          { key: 'removed' as const, label: 'Removed Upstream', db: 'REMOVED' }
        ].map((d) => (
          <button key={d.key} type="button" className={`filter-item ${props.selectedDiff === d.key ? (d.key === 'all' ? 'active-default' : 'active') : ''}`} onClick={() => props.onSelectDiff(d.key)}>
            <span>{d.label}</span>
            {d.db && <span className="mono" style={{ fontSize: 11 }}>{props.diffCounts[d.db] ?? 0}</span>}
          </button>
        ))}
        {[
          { key: 'all' as const, label: 'Any QA Severity', db: '' },
          { key: 'error' as const, label: 'QA Errors', db: 'ERROR' },
          { key: 'warn' as const, label: 'QA Warnings', db: 'WARN' },
          { key: 'info' as const, label: 'QA Info / Encoding', db: 'INFO' }
        ].map((q) => (
          <button key={q.key} type="button" className={`filter-item ${props.selectedQa === q.key ? (q.key === 'all' ? 'active-default' : 'active') : ''}`} onClick={() => props.onSelectQa(q.key)}>
            <span>{q.label}</span>
            {q.db && <span className="mono" style={{ fontSize: 11 }}>{props.qaCounts[q.db] ?? 0}</span>}
          </button>
        ))}
      </div>

      <div>
        <div className="section-label">Record Type ({dynamicRecords.length})</div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 4 }}>
          <button className={`btn btn-sm ${props.selectedRecordSig === '' ? 'btn-primary' : ''}`} onClick={() => props.onSelectRecordSig('')}>ALL</button>
          {dynamicRecords.map(([sig, count]) => (
            <button key={sig} className={`btn btn-sm ${props.selectedRecordSig === sig ? 'btn-primary' : ''}`} onClick={() => props.onSelectRecordSig(sig)} title={`${count} units`}>
              {sig} <span className="mono" style={{ opacity: 0.75 }}>{count}</span>
            </button>
          ))}
        </div>
      </div>

      <div>
        <div className="section-label">PEX Safety Tier</div>
        <select className="select" style={{ width: '100%' }} value={props.selectedPexTier} onChange={(e) => props.onSelectPexTier(e.target.value as PexSafetyTier | 'all')}>
          <option value="all">All Script Tiers</option>
          <option value="tier1UiSafe">Tier 1 — UI Safe</option>
          <option value="tier2ReviewGated">Tier 2 — Review Gated</option>
          <option value="tier3StructuralLocked">Tier 3 — Locked Identifier</option>
        </select>
      </div>
    </aside>
  );
}
