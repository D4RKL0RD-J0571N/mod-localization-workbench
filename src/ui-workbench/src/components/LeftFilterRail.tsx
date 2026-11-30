import { RotateCcw } from 'lucide-react';
import { useI18n } from '../i18n/I18nContext';
import type { TranslationKey } from '../i18n/en';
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
  onlyQueuedForMcp: boolean;
  queuedMcpCount: number;
  activeFilterCount: number;
  onSelectState: (v: HitlState | 'all') => void;
  onSelectDiff: (v: UpstreamDiffStatus | 'all') => void;
  onSelectQa: (v: QaSeverity | 'all') => void;
  onSelectRecordSig: (v: string) => void;
  onSelectContainer: (v: string) => void;
  onSelectTargetPresence: (v: TargetPresenceFilter) => void;
  onSelectPexTier: (v: PexSafetyTier | 'all') => void;
  onToggleQueuedForMcp: () => void;
  onClearMcpQueue: () => void;
  onResetFilters: () => void;
}

const STATE_OPTIONS: Array<{ key: HitlState | 'all'; dbKey?: string; labelKey: TranslationKey }> = [
  { key: 'all', labelKey: 'filter.allUnits' },
  { key: 'untranslated', dbKey: 'UNTRANSLATED', labelKey: 'filter.untranslated' },
  { key: 'mtSuggested', dbKey: 'MT_SUGGESTED', labelKey: 'filter.mtSuggested' },
  { key: 'needsReview', dbKey: 'NEEDS_REVIEW', labelKey: 'filter.needsReview' },
  { key: 'humanEdited', dbKey: 'HUMAN_EDITED', labelKey: 'filter.humanEdited' },
  { key: 'approved', dbKey: 'APPROVED', labelKey: 'filter.approved' },
  { key: 'locked', dbKey: 'LOCKED', labelKey: 'filter.locked' }
];

const TARGET_PRESENCE_OPTIONS: Array<{ key: TargetPresenceFilter; label: string }> = [
  { key: 'all', label: 'Any Target Status' },
  { key: 'empty', label: 'Empty Target' },
  { key: 'translated', label: 'Has Target Text' },
  { key: 'identicalToSource', label: 'Same as Source' },
  { key: 'hasPlaceholders', label: 'Contains Engine Tags' },
  { key: 'hasPendingCandidates', label: 'Has AI Candidates' }
];

/** Renders localized dynamic database facet filters in the left rail. */
export function LeftFilterRail(props: LeftFilterRailProps) {
  const { t } = useI18n();
  const totalCount = Object.values(props.stateCounts).reduce((a, b) => a + b, 0);
  const dynamicRecords = Object.entries(props.recordCounts).sort((a, b) => b[1] - a[1]);

  return (
    <aside className="left-rail">
      {props.activeFilterCount > 0 && (
        <button className="btn btn-sm btn-primary" style={{ justifyContent: 'center' }} onClick={props.onResetFilters}>
          <RotateCcw size={12} /> {t('filter.reset', { count: props.activeFilterCount })}
        </button>
      )}

      <div>
        <div className="section-label">{t('filter.container')}</div>
        {['', ...props.containers].map((c) => (
          <button key={c || 'all'} type="button" className={`filter-item ${props.selectedContainer === c ? (c ? 'active' : 'active-default') : ''}`} onClick={() => props.onSelectContainer(c)}>
            <span className="truncate">{c || t('filter.allContainers')}</span>
          </button>
        ))}
      </div>

      <div>
        <div className="section-label">{t('filter.hitlState')}</div>
        {STATE_OPTIONS.map((opt) => (
          <button key={opt.key} type="button" className={`filter-item ${props.selectedState === opt.key ? (opt.key === 'all' ? 'active-default' : 'active') : ''}`} onClick={() => props.onSelectState(opt.key)}>
            <span>{t(opt.labelKey)}</span>
            <span className="mono" style={{ fontSize: 11 }}>{opt.dbKey ? (props.stateCounts[opt.dbKey] ?? 0) : totalCount}</span>
          </button>
        ))}
      </div>

      <div>
        <div className="section-label">{t('filter.targetContent')}</div>
        <select className="select" style={{ width: '100%' }} value={props.targetPresence} onChange={(e) => props.onSelectTargetPresence(e.target.value as TargetPresenceFilter)}>
          {TARGET_PRESENCE_OPTIONS.map((opt) => (
            <option key={opt.key} value={opt.key}>{opt.label}</option>
          ))}
        </select>
        <div style={{ display: 'flex', gap: 4, marginTop: 6, alignItems: 'center' }}>
          <button
            type="button"
            className={`filter-item ${props.onlyQueuedForMcp ? 'active' : ''}`}
            style={{ flex: 1 }}
            onClick={props.onToggleQueuedForMcp}
            data-testid="filter-mcp-queue"
          >
            <span>{t('mcp.queuedFilter')}</span>
            <span className="mono" style={{ fontSize: 11 }}>{props.queuedMcpCount}</span>
          </button>
          {props.queuedMcpCount > 0 && (
            <button type="button" className="btn btn-sm" onClick={props.onClearMcpQueue} title={t('mcp.clearQueue')}>
              {t('mcp.clearBtn')}
            </button>
          )}
        </div>
      </div>

      <div>
        <div className="section-label">{t('filter.diffQa')}</div>
        {[
          { key: 'all' as const, labelKey: 'filter.allDiffs' as TranslationKey, db: '' },
          { key: 'sourceModified' as const, labelKey: 'filter.sourceModified' as TranslationKey, db: 'SOURCE_MODIFIED' },
          { key: 'added' as const, labelKey: 'filter.addedUpstream' as TranslationKey, db: 'ADDED' },
          { key: 'removed' as const, labelKey: 'filter.removedUpstream' as TranslationKey, db: 'REMOVED' }
        ].map((d) => (
          <button key={d.key} type="button" className={`filter-item ${props.selectedDiff === d.key ? (d.key === 'all' ? 'active-default' : 'active') : ''}`} onClick={() => props.onSelectDiff(d.key)}>
            <span>{t(d.labelKey)}</span>
            {d.db && <span className="mono" style={{ fontSize: 11 }}>{props.diffCounts[d.db] ?? 0}</span>}
          </button>
        ))}
        {[
          { key: 'all' as const, labelKey: 'filter.anyQa' as TranslationKey, db: '' },
          { key: 'error' as const, labelKey: 'filter.qaErrors' as TranslationKey, db: 'ERROR' },
          { key: 'warn' as const, labelKey: 'filter.qaWarnings' as TranslationKey, db: 'WARN' },
          { key: 'info' as const, labelKey: 'filter.qaInfo' as TranslationKey, db: 'INFO' }
        ].map((q) => (
          <button key={q.key} type="button" className={`filter-item ${props.selectedQa === q.key ? (q.key === 'all' ? 'active-default' : 'active') : ''}`} onClick={() => props.onSelectQa(q.key)}>
            <span>{t(q.labelKey)}</span>
            {q.db && <span className="mono" style={{ fontSize: 11 }}>{props.qaCounts[q.db] ?? 0}</span>}
          </button>
        ))}
      </div>

      <div>
        <div className="section-label">{t('filter.recordType', { count: dynamicRecords.length })}</div>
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
        <div className="section-label">{t('filter.pexTier')}</div>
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
