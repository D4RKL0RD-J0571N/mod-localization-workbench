import { useEffect, useMemo, useRef, useState } from 'react';
import { EditorState } from '@codemirror/state';
import { Decoration, DecorationSet, EditorView, MatchDecorator, ViewPlugin, ViewUpdate, WidgetType, keymap } from '@codemirror/view';
import { defaultKeymap, history, historyKeymap } from '@codemirror/commands';
import { BookOpen, Check, CheckSquare, Copy, Eraser, Flag, Lock, Save, Sparkles, Unlock } from 'lucide-react';
import { useI18n } from '../i18n/I18nContext';
import type { CascadeMatchResult, HitlState, TranslationUnitRowDto } from '../types/workbench';
import { isBookLikeUnit } from '../utils/skyrimBookMarkup';
import { CopyableValue } from './CopyableValue';
import { SubSegmentHintBar } from './dictionaries/SubSegmentHintBar';

interface ProtectedTagEditorProps {
  unit?: TranslationUnitRowDto;
  sourceLocaleCode: string;
  targetLocaleCode: string;
  defaultAutoPropagate?: boolean;
  dictionaryMatch?: CascadeMatchResult | null;
  onDraftChange?: (unitId: number, draftText: string) => void;
  onOpenBookPreview?: () => void;
  onLoadRereading?: () => void;
  onClearRereading?: () => void;
  onAdoptRereading?: (unitId: number, approve: boolean) => Promise<void>;
  onToggleMcpQueue?: (unit: TranslationUnitRowDto) => Promise<void>;
  onCopyMcpRef?: (unit: TranslationUnitRowDto) => void;
  onSave: (unitId: number, targetText: string, comment: string, approve: boolean, advanceNext?: boolean, propagateSameSource?: boolean) => Promise<void>;
  onSetState: (unitId: number, hitlState: HitlState) => Promise<void>;
}

const TOKEN_PATTERN = /<(?:Alias|Global|Token)[^>]*>|<(?:mag|dur|bur|font[^>]*)>|\[pagebreak\]|\{\d+(?::[^}\r\n]+)?\}|%[-+#0]*\d*(?:\.\d+)?[sdfox]|\\n/gi;

class TokenPillWidget extends WidgetType {
  constructor(readonly tokenText: string) { super(); }
  toDOM(): HTMLElement {
    const span = document.createElement('span');
    span.className = 'cm-bethesda-token';
    span.textContent = this.tokenText;
    return span;
  }
}

const tokenDecorator = new MatchDecorator({
  regexp: TOKEN_PATTERN,
  decoration: (match) => Decoration.replace({ widget: new TokenPillWidget(match[0]) })
});

const tokenPlugin = ViewPlugin.fromClass(
  class {
    decorations: DecorationSet;
    constructor(view: EditorView) { this.decorations = tokenDecorator.createDeco(view); }
    update(update: ViewUpdate) { this.decorations = tokenDecorator.updateDeco(update, this.decorations); }
  },
  {
    decorations: (v) => v.decorations,
    provide: (plugin) => EditorView.atomicRanges.of((view) => view.plugin(plugin)?.decorations ?? Decoration.none)
  }
);

function setEditorContent(view: EditorView | null, nextText: string): void {
  if (!view || view.state.doc.toString() === nextText) return;
  view.dispatch({ changes: { from: 0, to: view.state.doc.length, insert: nextText } });
}

/** Dual-pane source/target editor protecting Bethesda engine tokens via atomic CodeMirror widgets. */
export function ProtectedTagEditor({ unit, sourceLocaleCode, targetLocaleCode, defaultAutoPropagate, dictionaryMatch, onDraftChange, onOpenBookPreview, onLoadRereading, onClearRereading, onAdoptRereading, onToggleMcpQueue, onCopyMcpRef, onSave, onSetState }: ProtectedTagEditorProps) {
  const { t } = useI18n();
  const hostRef = useRef<HTMLDivElement>(null);
  const viewRef = useRef<EditorView | null>(null);
  const [draft, setDraft] = useState('');
  const [comment, setComment] = useState('');
  const [autoPropagate, setAutoPropagate] = useState(Boolean(defaultAutoPropagate));

  useEffect(() => {
    setAutoPropagate(Boolean(defaultAutoPropagate));
  }, [defaultAutoPropagate]);

  const sourceTokens = useMemo(() => (unit ? Array.from(new Set(unit.sourceText.match(TOKEN_PATTERN) ?? [])) : []), [unit]);

  useEffect(() => {
    setDraft(unit?.targetText ?? '');
    setComment(unit?.reviewerComment ?? '');
    setEditorContent(viewRef.current, unit?.targetText ?? '');
  }, [unit?.unitId, unit?.targetText, unit?.reviewerComment]);

  useEffect(() => {
    if (unit && onDraftChange) onDraftChange(unit.unitId, draft);
  }, [unit?.unitId, draft, onDraftChange]);

  useEffect(() => {
    if (!hostRef.current) return;
    const state = EditorState.create({
      doc: unit?.targetText ?? '',
      extensions: [
        history(),
        keymap.of([...defaultKeymap, ...historyKeymap]),
        EditorView.lineWrapping,
        tokenPlugin,
        EditorView.updateListener.of((u) => { if (u.docChanged) setDraft(u.state.doc.toString()); })
      ]
    });
    const view = new EditorView({ state, parent: hostRef.current });
    viewRef.current = view;
    return () => { view.destroy(); viewRef.current = null; };
  }, [unit?.unitId]);

  if (!unit) {
    return (
      <div className="editor-dock" style={{ alignItems: 'center', justifyContent: 'center', color: 'var(--text-muted)' }}>
        {t('editor.empty')}
      </div>
    );
  }

  const isPexLocked = unit.pexSafetyTier === 'tier3StructuralLocked';
  const isLocked = unit.hitlState === 'locked';
  const isDirty = draft !== unit.targetText || comment !== unit.reviewerComment;
  const replaceDraft = (next: string) => { setDraft(next); setEditorContent(viewRef.current, next); };
  const cleanCurrent = () => replaceDraft(draft.replace(/\r\n/g, '\n').replace(/[ \t]{2,}/g, ' ').trim());

  const insertToken = (token: string) => {
    const view = viewRef.current;
    if (!view) return;
    const pos = view.state.selection.main.head;
    view.dispatch({ changes: { from: pos, insert: token }, selection: { anchor: pos + token.length } });
    view.focus();
  };

  return (
    <section
      className="editor-dock"
      onKeyDown={(e) => {
        if (isPexLocked) return;
        if (e.ctrlKey && e.key === 's') { e.preventDefault(); void onSave(unit.unitId, draft, comment, false, false, autoPropagate); }
        else if (e.ctrlKey && e.key === 'Enter') { e.preventDefault(); void onSave(unit.unitId, draft, comment, true, true, autoPropagate); }
        else if (e.altKey && e.key.toLowerCase() === 'c') { e.preventDefault(); void onSave(unit.unitId, unit.sourceText, comment, true, true, autoPropagate); }
      }}
    >
      <div className="grid-toolbar" style={{ minHeight: 34 }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 6, flexWrap: 'wrap' }}>
          <CopyableValue value={unit.stableUnitKey} className="mono" />
          {unit.edid && <CopyableValue value={unit.edid} className="mono" />}
          {sourceTokens.map((tok) => (
            <button key={tok} type="button" className="btn btn-sm" onClick={() => insertToken(tok)}>+ {tok}</button>
          ))}
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 4, flexWrap: 'wrap' }}>
          <label style={{ fontSize: 11, display: 'inline-flex', alignItems: 'center', gap: 3 }}>
            <input type="checkbox" checked={autoPropagate} onChange={(e) => setAutoPropagate(e.target.checked)} /> {t('editor.autoFill')}
          </label>
          <input className="input" style={{ width: 115, height: 24 }} placeholder={t('editor.commentPlaceholder')} value={comment} onChange={(e) => setComment(e.target.value)} />
          <button type="button" className="btn btn-sm" disabled={isPexLocked} onClick={() => replaceDraft(unit.sourceText)}><Copy size={12} /> {t('editor.copy')}</button>
          <button type="button" className="btn btn-sm" disabled={isPexLocked} onClick={() => void onSave(unit.unitId, unit.sourceText, comment, true, true, autoPropagate)} title="Alt+C"><CheckSquare size={12} /> {t('editor.keepOriginal')}</button>
          <button type="button" className="btn btn-sm" disabled={isPexLocked} onClick={cleanCurrent}><Sparkles size={12} /> {t('editor.clean')}</button>
          <button type="button" className="btn btn-sm" disabled={isPexLocked} onClick={() => replaceDraft('')}><Eraser size={12} /> {t('editor.clear')}</button>
          <button type="button" className="btn btn-sm" disabled={isPexLocked || isLocked} onClick={() => void onSetState(unit.unitId, 'needsReview')}><Flag size={12} /> {t('editor.review')}</button>
          <button type="button" className="btn btn-sm" disabled={isPexLocked} onClick={() => void onSave(unit.unitId, draft, comment, false, false, autoPropagate)} title="Ctrl+S"><Save size={12} /> {t('editor.save')}</button>
          <button type="button" className="btn btn-sm btn-primary" disabled={isPexLocked} onClick={() => void onSave(unit.unitId, draft, comment, true, true, autoPropagate)} title="Ctrl+Enter"><Check size={12} /> {t('editor.approveNext')}</button>
          <button type="button" className="btn btn-sm" disabled={isPexLocked} onClick={() => void onSetState(unit.unitId, isLocked ? (unit.qaSeverity !== 'error' && draft.trim() ? 'approved' : 'humanEdited') : 'locked')}>
            {isLocked ? <Unlock size={12} /> : <Lock size={12} />} {isLocked ? t('editor.unlock') : t('editor.lock')}
          </button>
          {onLoadRereading && (
            <button type="button" className="btn btn-sm" onClick={onLoadRereading} title="Load comparison translation (.esp/.json DSD/.tsv/.locproj)">
              {t('reread.load')}
            </button>
          )}
          {onOpenBookPreview && isBookLikeUnit(unit.recordSig, unit.subrecordSig, unit.sourceText) && (
            <button type="button" className="btn btn-sm" onClick={onOpenBookPreview} title={t('dock.bookPreview')}>
              <BookOpen size={12} /> {t('book.button')}
            </button>
          )}
          {onToggleMcpQueue && (
            <button
              type="button"
              className={`btn btn-sm ${unit.queuedForMcp ? 'btn-primary' : ''}`}
              disabled={isPexLocked || isLocked}
              onClick={() => void onToggleMcpQueue(unit)}
              data-testid="editor-queue-mcp-btn"
              title="Mark or unmark this string for external MCP AI agents (Antigravity / Claude / Cursor)"
            >
              {unit.queuedForMcp ? t('mcp.queuedUnit') : t('mcp.queueUnit')}
            </button>
          )}
          {onCopyMcpRef && (
            <button
              type="button"
              className="btn btn-sm"
              onClick={() => onCopyMcpRef(unit)}
              data-testid="editor-copy-mcp-btn"
              title="Copy ready-to-paste MCP prompt & unitId reference for an external AI agent"
            >
              <Copy size={11} /> {t('mcp.copyRef')}
            </button>
          )}
        </div>
      </div>

      {unit.rereadingText && (
        <div className="reread-banner" data-testid="reread-banner">
          <div style={{ flex: 1, minWidth: 0 }}>
            <span className="pill pill-mtsuggested mono" style={{ marginRight: 6 }}>{t('reread.label')}</span>
            <span style={{ fontSize: 12 }}>{unit.rereadingText}</span>
          </div>
          <div style={{ display: 'flex', gap: 4, flexShrink: 0 }}>
            {onAdoptRereading && (
              <button type="button" className="btn btn-sm btn-primary" disabled={isPexLocked} onClick={() => void onAdoptRereading(unit.unitId, false)}>
                <Check size={11} /> {t('reread.adopt')}
              </button>
            )}
            {onClearRereading && (
              <button type="button" className="btn btn-sm" onClick={onClearRereading}>{t('reread.clear')}</button>
            )}
          </div>
        </div>
      )}

      <SubSegmentHintBar
        match={dictionaryMatch}
        disabled={isPexLocked}
        onInsertTerm={(term) => insertToken(term)}
        onApplyProposed={(text) => replaceDraft(text)}
      />

      <div className="editor-columns">
        <div className="editor-col">
          <div className="section-label" style={{ marginBottom: 0 }}>
            <span>{unit.previousSourceText ? t('editor.sourceUpdated') : t('editor.sourceLabel', { code: sourceLocaleCode })}</span>
            <CopyableValue value={unit.sourceText} label={t('editor.copy')} mono={false} />
          </div>
          <div className="source-box">
            {unit.previousSourceText && (
              <div style={{ marginBottom: 6, padding: 4, background: 'var(--diff-del-bg)', borderRadius: 4, fontSize: 12 }}>
                <strong style={{ fontSize: 11 }}>Previous:</strong> {unit.previousSourceText}
              </div>
            )}
            <div style={unit.previousSourceText ? { padding: 4, background: 'var(--diff-add-bg)', borderRadius: 4 } : undefined}>{unit.sourceText}</div>
          </div>
        </div>
        <div className="editor-col">
          <div className="section-label" style={{ marginBottom: 0 }}>
            <span>{t('editor.targetLabel', { code: targetLocaleCode, chars: draft.length, state: unit.hitlState.toUpperCase() })}</span>
            {isDirty && <span className="pill pill-needsreview">{t('editor.unsaved')}</span>}
          </div>
          <div ref={hostRef} className="cm-host" />
        </div>
      </div>
    </section>
  );
}
