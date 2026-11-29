import { BookMarked, Check, Sparkles } from 'lucide-react';
import { useI18n } from '../../i18n/I18nContext';
import type { CascadeMatchLevel, CascadeMatchResult } from '../../types/workbench';

interface SubSegmentHintBarProps {
  match?: CascadeMatchResult | null;
  disabled?: boolean;
  onInsertTerm: (targetTerm: string) => void;
  onApplyProposed: (targetText: string) => void;
}

const LEVEL_BADGES: Record<CascadeMatchLevel, string> = {
  none: '',
  n1ExactIdentity: 'N1',
  n2ExactDomain: 'N2',
  n3ExactGlobal: 'N3',
  n4Structural: 'N4',
  n5SubSegment: 'N5',
  n6LlmContextual: 'N6'
};

/**
 * Interactive N1–N5 dictionary hint strip inside the Protected Editor.
 * N5 word-by-word chips NEVER auto-overwrite target text; clicking a chip inserts the canonical term at the cursor.
 */
export function SubSegmentHintBar({ match, disabled, onInsertTerm, onApplyProposed }: SubSegmentHintBarProps) {
  const { t } = useI18n();
  if (!match || (match.level === 'none' && match.subSegmentHints.length === 0))
    return null;

  const hasDirectProposal = Boolean(match.proposedTargetText) && match.level !== 'n5SubSegment';
  const badgeText = `${LEVEL_BADGES[match.level]} · ${Math.round(match.confidencePct)}%`;

  return (
    <div className="n5-hint-strip" data-testid="n5-hint-strip">
      <div className="n5-hint-lead">
        <BookMarked size={12} color="var(--accent)" />
        <span className={`pill ${match.confidencePct >= 90 ? 'pill-approved' : match.confidencePct >= 75 ? 'pill-mtsuggested' : 'pill-needsreview'} mono`}>
          {badgeText}
        </span>
        {hasDirectProposal && match.proposedTargetText && (
          <button
            type="button"
            className="btn btn-sm"
            disabled={disabled}
            onClick={() => onApplyProposed(match.proposedTargetText!)}
            title={match.blockedReason ? `${match.blockedReason}: ${match.proposedTargetText}` : match.proposedTargetText}
          >
            <Check size={11} /> {t('dict.applySuggestion')}: <span className="truncate" style={{ maxWidth: 180 }}>{match.proposedTargetText}</span>
          </button>
        )}
        {match.level === 'n5SubSegment' && (
          <span style={{ fontSize: 11, color: 'var(--text-secondary)', display: 'inline-flex', alignItems: 'center', gap: 4 }}>
            <Sparkles size={11} /> {t('dict.n5Guard')}
          </span>
        )}
      </div>

      {match.subSegmentHints.length > 0 && (
        <div className="n5-chip-row">
          {match.subSegmentHints.map((chip) => {
            const isAmbiguous = chip.shannonEntropy > 0.35;
            return (
              <button
                key={`${chip.sourceTerm}-${chip.targetTerm}`}
                type="button"
                disabled={disabled}
                className={`n5-term-chip ${isAmbiguous ? 'ambiguous' : ''}`}
                onClick={() => onInsertTerm(chip.targetTerm)}
                title={`${chip.sourceTerm} → ${chip.targetTerm} | Domain: ${chip.domain} | Confidence: ${chip.confidencePct}% | Stability: ${Math.round(chip.stabilityRatio * 100)}% | H=${chip.shannonEntropy}`}
              >
                <span className="n5-chip-src">{chip.sourceTerm}</span>
                <span>→</span>
                <strong>{chip.targetTerm}</strong>
                <span className="mono n5-chip-pct">{Math.round(chip.confidencePct)}%</span>
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}
