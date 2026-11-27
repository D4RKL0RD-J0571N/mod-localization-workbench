import { useEffect, useMemo, useRef, useState } from 'react';
import { EditorState } from '@codemirror/state';
import { Decoration, DecorationSet, EditorView, MatchDecorator, ViewPlugin, ViewUpdate, WidgetType, keymap } from '@codemirror/view';
import { defaultKeymap, history, historyKeymap } from '@codemirror/commands';
import { Check, Copy, Eraser, Flag, Lock, Save, Sparkles, Unlock } from 'lucide-react';
import type { HitlState, TranslationUnitRowDto } from '../types/workbench';

interface ProtectedTagEditorProps {
  unit?: TranslationUnitRowDto;
  onSave: (unitId: number, targetText: string, comment: string, approve: boolean, advanceNext?: boolean) => Promise<void>;
  onSetState: (unitId: number, hitlState: HitlState) => Promise<void>;
}

const TOKEN_PATTERN = /<(?:Alias|Global|Token)[^>]*>|<(?:mag|dur|bur|font[^>]*)>|\[pagebreak\]|%[-+#0]*\d*(?:\.\d+)?[sdfox]|\\n/gi;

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
export function ProtectedTagEditor({ unit, onSave, onSetState }: ProtectedTagEditorProps) {
  const hostRef = useRef<HTMLDivElement>(null);
  const viewRef = useRef<EditorView | null>(null);
  const [draft, setDraft] = useState('');
  const [comment, setComment] = useState('');

  const sourceTokens = useMemo(() => (unit ? Array.from(new Set(unit.sourceText.match(TOKEN_PATTERN) ?? [])) : []), [unit]);

  useEffect(() => {
    setDraft(unit?.targetText ?? '');
    setComment(unit?.reviewerComment ?? '');
    setEditorContent(viewRef.current, unit?.targetText ?? '');
  }, [unit?.unitId, unit?.targetText, unit?.reviewerComment]);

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
        Select a translation unit above to inspect source context and edit target text.
      </div>
    );
  }

  const isPexLocked = unit.pexSafetyTier === 'tier3StructuralLocked';
  const isLocked = unit.hitlState === 'locked';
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
        if (isPexLocked || !e.ctrlKey) return;
        if (e.key === 's') { e.preventDefault(); void onSave(unit.unitId, draft, comment, false); }
        else if (e.key === 'Enter') { e.preventDefault(); void onSave(unit.unitId, draft, comment, true, true); }
      }}
    >
      <div className="grid-toolbar" style={{ minHeight: 34 }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 5, flexWrap: 'wrap' }}>
          <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>{unit.stableUnitKey}</span>
          {sourceTokens.map((tok) => (
            <button key={tok} className="btn btn-sm" onClick={() => insertToken(tok)}>+ {tok}</button>
          ))}
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 5, flexWrap: 'wrap' }}>
          <input className="input" style={{ width: 155, height: 24 }} placeholder="Reviewer comment..." value={comment} onChange={(e) => setComment(e.target.value)} />
          <button className="btn btn-sm" disabled={isPexLocked} onClick={() => replaceDraft(unit.sourceText)} title="Copy source text into target"><Copy size={12} /> Copy</button>
          <button className="btn btn-sm" disabled={isPexLocked} onClick={cleanCurrent} title="Trim & collapse spaces"><Sparkles size={12} /> Clean</button>
          <button className="btn btn-sm" disabled={isPexLocked} onClick={() => replaceDraft('')} title="Clear target text"><Eraser size={12} /> Clear</button>
          <button className="btn btn-sm" disabled={isPexLocked || isLocked} onClick={() => void onSetState(unit.unitId, 'needsReview')}><Flag size={12} /> Review</button>
          <button className="btn btn-sm" disabled={isPexLocked} onClick={() => void onSave(unit.unitId, draft, comment, false)} title="Ctrl+S"><Save size={12} /> Save</button>
          <button className="btn btn-sm btn-primary" disabled={isPexLocked} onClick={() => void onSave(unit.unitId, draft, comment, true, true)} title="Ctrl+Enter"><Check size={12} /> Approve &amp; Next</button>
          <button className="btn btn-sm" disabled={isPexLocked} onClick={() => void onSetState(unit.unitId, isLocked ? (unit.qaSeverity !== 'error' && draft.trim() ? 'approved' : 'humanEdited') : 'locked')}>
            {isLocked ? <Unlock size={12} /> : <Lock size={12} />} {isLocked ? 'Unlock' : 'Lock'}
          </button>
        </div>
      </div>

      <div className="editor-columns">
        <div className="editor-col">
          <div className="section-label" style={{ marginBottom: 0 }}>Source ({unit.previousSourceText ? 'Updated Upstream' : 'EN'})</div>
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
          <div className="section-label" style={{ marginBottom: 0 }}>Target ({draft.length} chars) · {unit.hitlState.toUpperCase()}</div>
          <div ref={hostRef} className="cm-host" />
        </div>
      </div>
    </section>
  );
}
