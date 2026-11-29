import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, BookOpen, ChevronLeft, ChevronRight, Columns2, FileText, Image as ImageIcon } from 'lucide-react';
import { useI18n } from '../../i18n/I18nContext';
import type { TranslationUnitRowDto } from '../../types/workbench';
import {
  isBookLikeUnit,
  parseSkyrimBook,
  resolveSkyrimFont,
  type BookInlineNode,
  type BookPageAst
} from '../../utils/skyrimBookMarkup';

interface BookPreviewPanelProps {
  unit?: TranslationUnitRowDto;
  liveTargetText?: string;
  sourceLocaleCode: string;
  targetLocaleCode: string;
}

type BookViewScope = 'compare' | 'target' | 'source';

function RenderInline({ node, idx }: { node: BookInlineNode; idx: number }) {
  if (node.kind === 'break') return <br key={idx} />;

  if (node.kind === 'dropcap') {
    return (
      <span key={idx} className="book-dropcap" title={node.src}>
        {node.letter}
      </span>
    );
  }

  if (node.kind === 'illustration') {
    return (
      <span key={idx} className="book-illustration-box" title={node.src}>
        <ImageIcon size={14} />
        <span className="mono truncate">{node.src.replace(/^img:\/\//i, '')}</span>
        {node.width && node.height && <span className="mono" style={{ opacity: 0.7 }}>{node.width}×{node.height}</span>}
      </span>
    );
  }

  const fontSpec = resolveSkyrimFont(node.style.fontAlias);
  const css: React.CSSProperties = {
    fontFamily: fontSpec.fontFamily,
    fontStyle: node.style.italic ? 'italic' : fontSpec.fontStyle,
    fontWeight: node.style.bold ? 700 : fontSpec.fontWeight,
    textDecoration: node.style.underline ? 'underline' : undefined,
    fontSize: node.style.fontSizePx ? `${node.style.fontSizePx}px` : undefined,
    color: node.style.color,
    letterSpacing: fontSpec.letterSpacing
  };

  if (node.kind === 'token') {
    return (
      <span key={idx} className="book-engine-token" style={css} title="Bethesda Engine Token">
        {node.raw}
      </span>
    );
  }

  return (
    <span key={idx} className={fontSpec.cssClass} style={css} title={node.style.fontAlias ? `Skyrim font: ${fontSpec.alias}` : undefined}>
      {node.text}
    </span>
  );
}

function ParchmentPageCard({
  page,
  badgeLabel,
  emptyLabel
}: {
  page?: BookPageAst;
  badgeLabel: string;
  emptyLabel: string;
}) {
  return (
    <div className={`book-parchment-page ${page?.overflowRisk === 'overflow' ? 'overflow-risk' : ''}`}>
      <div className="book-page-meta">
        <span className="mono">{badgeLabel}{page ? ` · p.${page.pageNumber}` : ''}</span>
        {page && (
          <span className={`mono book-page-budget ${page.overflowRisk}`} title={`~${page.estimatedLines} lines · ${page.plainCharCount} chars`}>
            {page.overflowRisk === 'overflow' && <AlertTriangle size={10} />}
            ~{page.estimatedLines}L · {page.plainCharCount}c
          </span>
        )}
      </div>
      <div className="book-page-content">
        {!page || page.blocks.length === 0 ? (
          <div className="book-page-empty">{emptyLabel}</div>
        ) : (
          page.blocks.map((blk, bIdx) => (
            <p key={bIdx} className="book-paragraph" style={{ textAlign: blk.align }}>
              {blk.inlines.map((n, nIdx) => <RenderInline key={nIdx} node={n} idx={nIdx} />)}
            </p>
          ))
        )}
      </div>
    </div>
  );
}

/**
 * Interactive Skyrim Scaleform Book & Note previewer supporting live target typing sync,
 * 2-page parchment spread, [pagebreak] pagination parity checks, <font> aliases, illuminated drop caps, and <img> frames.
 */
export function BookPreviewPanel({ unit, liveTargetText, sourceLocaleCode, targetLocaleCode }: BookPreviewPanelProps) {
  const { t } = useI18n();
  const [viewScope, setViewScope] = useState<BookViewScope>('compare');
  const [spreadMode, setSpreadMode] = useState<'spread' | 'single'>('spread');
  const [pageIdx, setPageIdx] = useState(0);

  const effectiveTarget = liveTargetText !== undefined ? liveTargetText : (unit?.targetText ?? '');
  const sourcePages = useMemo(() => parseSkyrimBook(unit?.sourceText ?? ''), [unit?.sourceText]);
  const targetPages = useMemo(() => parseSkyrimBook(effectiveTarget), [effectiveTarget]);

  const maxPages = Math.max(sourcePages.length, targetPages.length, 1);
  const step = viewScope === 'compare' || spreadMode === 'single' ? 1 : 2;
  const clampedIdx = Math.min(pageIdx, Math.max(0, maxPages - 1));

  useEffect(() => {
    setPageIdx(0);
  }, [unit?.unitId]);

  if (!unit) {
    return (
      <div className="dict-panel" style={{ alignItems: 'center', justifyContent: 'center', color: 'var(--text-muted)', textAlign: 'center' }}>
        <BookOpen size={24} style={{ opacity: 0.45 }} />
        <div>{t('book.emptyUnit')}</div>
      </div>
    );
  }

  const isBook = isBookLikeUnit(unit.recordSig, unit.subrecordSig, unit.sourceText);
  const pageCountMismatch = Boolean(effectiveTarget.trim()) && sourcePages.length !== targetPages.length;
  const canPrev = clampedIdx > 0;
  const canNext = clampedIdx + step < maxPages;

  return (
    <div className="book-preview-root" data-testid="book-preview-panel">
      <div className="book-toolbar">
        <div style={{ display: 'flex', alignItems: 'center', gap: 5, flexWrap: 'wrap' }}>
          <span className="pill pill-humanedited mono">{unit.recordSig}:{unit.subrecordSig}</span>
          {!isBook && <span className="mono" style={{ fontSize: 10.5, color: 'var(--text-muted)' }}>{t('book.nonBookHint')}</span>}
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 4 }}>
          <button
            type="button" className={`btn btn-sm ${viewScope === 'compare' ? 'btn-primary' : ''}`}
            onClick={() => setViewScope('compare')} title={t('book.modeCompare')}
          >
            <Columns2 size={11} /> {t('book.modeCompare')}
          </button>
          <button
            type="button" className={`btn btn-sm ${viewScope === 'target' ? 'btn-primary' : ''}`}
            onClick={() => setViewScope('target')}
          >
            {targetLocaleCode}
          </button>
          <button
            type="button" className={`btn btn-sm ${viewScope === 'source' ? 'btn-primary' : ''}`}
            onClick={() => setViewScope('source')}
          >
            {sourceLocaleCode}
          </button>
          {viewScope !== 'compare' && (
            <button
              type="button" className="btn btn-sm"
              onClick={() => setSpreadMode((m) => (m === 'spread' ? 'single' : 'spread'))}
              title={spreadMode === 'spread' ? t('book.singlePage') : t('book.twoPageSpread')}
            >
              {spreadMode === 'spread' ? <FileText size={11} /> : <BookOpen size={11} />}
            </button>
          )}
        </div>
      </div>

      {pageCountMismatch && (
        <div className="book-parity-warning" data-testid="book-parity-warning">
          <AlertTriangle size={12} />
          <span>{t('book.pageMismatch', { src: sourcePages.length, dst: targetPages.length })}</span>
        </div>
      )}

      <div className="book-nav-bar">
        <button type="button" className="btn btn-sm" disabled={!canPrev} onClick={() => setPageIdx(Math.max(0, clampedIdx - step))}>
          <ChevronLeft size={12} /> {t('book.prevPage')}
        </button>
        <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
          {step === 2 && clampedIdx + 1 < maxPages
            ? `${t('book.pages')} ${clampedIdx + 1}–${clampedIdx + 2} / ${maxPages}`
            : `${t('book.page')} ${clampedIdx + 1} / ${maxPages}`}
        </span>
        <button type="button" className="btn btn-sm" disabled={!canNext} onClick={() => setPageIdx(Math.min(maxPages - 1, clampedIdx + step))}>
          {t('book.nextPage')} <ChevronRight size={12} />
        </button>
      </div>

      <div className={`book-spread-viewport ${viewScope === 'compare' || spreadMode === 'spread' ? 'two-col' : 'one-col'}`}>
        {viewScope === 'compare' ? (
          <>
            <ParchmentPageCard page={sourcePages[clampedIdx]} badgeLabel={sourceLocaleCode} emptyLabel={t('book.blankPage')} />
            <ParchmentPageCard page={targetPages[clampedIdx]} badgeLabel={targetLocaleCode} emptyLabel={t('book.untranslatedPage')} />
          </>
        ) : viewScope === 'target' ? (
          <>
            <ParchmentPageCard page={targetPages[clampedIdx]} badgeLabel={targetLocaleCode} emptyLabel={t('book.untranslatedPage')} />
            {spreadMode === 'spread' && (
              <ParchmentPageCard page={targetPages[clampedIdx + 1]} badgeLabel={targetLocaleCode} emptyLabel={t('book.blankPage')} />
            )}
          </>
        ) : (
          <>
            <ParchmentPageCard page={sourcePages[clampedIdx]} badgeLabel={sourceLocaleCode} emptyLabel={t('book.blankPage')} />
            {spreadMode === 'spread' && (
              <ParchmentPageCard page={sourcePages[clampedIdx + 1]} badgeLabel={sourceLocaleCode} emptyLabel={t('book.blankPage')} />
            )}
          </>
        )}
      </div>
    </div>
  );
}
