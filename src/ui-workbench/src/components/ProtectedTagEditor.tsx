import { useEffect, useMemo, useRef, useState } from 'react';
import { EditorState } from '@codemirror/state';
import { Decoration, DecorationSet, EditorView, MatchDecorator, ViewPlugin, ViewUpdate, WidgetType, keymap } from '@codemirror/view';
import { defaultKeymap, history, historyKeymap } from '@codemirror/commands';
import { Check, Lock, Save } from 'lucide-react';
import type { TranslationUnitRowDto } from '../types/workbench';

interface ProtectedTagEditorProps {
  unit?: TranslationUnitRowDto;
  onSave: (unitId: number, targetText: string, comment: string, approve: boolean) => Promise<void>;
  onLock: (unitId: number) => Promise<void>;
}

const TOKEN_PATTERN = /<(?:Alias|Global|Token)[^>]*>|<(?:mag|dur|bur|font[^>]*)>|\[pagebreak\]|%[-+#0 ]*\d*(?:\.\d+)?[sdfox]|\\n/gi;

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

export function ProtectedTagEditor({ unit, onSave, onLock }: ProtectedTagEditorProps) {
  const hostRef = useRef<HTMLDivElement>(null);
  const viewRef = useRef<EditorView | null>(null);
  const [draft, setDraft] = useState('');
  const [comment, setComment] = useState('');

  const sourceTokens = useMemo(() => {
    if (!unit) return [];
    return Array.from(new Set(unit.sourceText.match(TOKEN_PATTERN) ?? []));
  }, [unit]);

  useEffect(() => {
    setDraft(unit?.targetText ?? '');
    setComment(unit?.reviewerComment ?? '');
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
        EditorView.updateListener.of((u) => {
          if (u.docChanged) setDraft(u.state.doc.toString());
        })
      ]
    });

    const view = new EditorView({ state, parent: hostRef.current });
    viewRef.current = view;
    return () => { view.destroy(); viewRef.current = null; };
  }, [unit?.unitId]);

  function insertToken(token: string): void {
    const view = viewRef.current;
    if (!view) return;
    const pos = view.state.selection.main.head;
    view.dispatch({ changes: { from: pos, insert: token }, selection: { anchor: pos + token.length } });
    view.focus();
  }

  if (!unit) {
    return (
      <div className="editor-dock" style={{ alignItems: 'center', justifyContent: 'center', color: 'var(--text-muted)' }}>
        Select a translation unit above to inspect source context and edit target text.
      </div>
    );
  }

  const isPexLocked = unit.pexSafetyTier === 'tier3StructuralLocked';

  return (
    <section className="editor-dock">
      <div className="grid-toolbar" style={{ height: 34 }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          <span className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>{unit.stableUnitKey}</span>
          {sourceTokens.map((tok) => (
            <button key={tok} className="btn" style={{ height: 22, padding: '0 6px', fontSize: 11 }} onClick={() => insertToken(tok)}>
              + {tok}
            </button>
          ))}
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          <input
            className="input"
            style={{ width: 190, height: 24 }}
            placeholder="Reviewer comment..."
            value={comment}
            onChange={(e) => setComment(e.target.value)}
          />
          <button className="btn" disabled={isPexLocked} onClick={() => void onSave(unit.unitId, draft, comment, false)}>
            <Save size={13} /> Save
          </button>
          <button className="btn btn-primary" disabled={isPexLocked} onClick={() => void onSave(unit.unitId, draft, comment, true)}>
            <Check size={13} /> Approve
          </button>
          <button className="btn" disabled={isPexLocked} onClick={() => void onLock(unit.unitId)}>
            <Lock size={13} /> Lock
          </button>
        </div>
      </div>

      <div className="editor-columns">
        <div className="editor-col">
          <div className="section-label" style={{ marginBottom: 0 }}>
            Source ({unit.previousSourceText ? 'Updated Upstream — Prior Shown Below' : 'EN'})
          </div>
          <div className="source-box">
            {unit.previousSourceText && (
              <div style={{ marginBottom: 6, padding: 4, background: 'var(--diff-del-bg)', borderRadius: 4, fontSize: 12 }}>
                <strong style={{ fontSize: 11 }}>Previous:</strong> {unit.previousSourceText}
              </div>
            )}
            <div style={unit.previousSourceText ? { padding: 4, background: 'var(--diff-add-bg)', borderRadius: 4 } : undefined}>
              {unit.sourceText}
            </div>
          </div>
        </div>

        <div className="editor-col">
          <div className="section-label" style={{ marginBottom: 0 }}>
            Target (ES) — {draft.length} chars
          </div>
          <div ref={hostRef} className="cm-host" />
        </div>
      </div>
    </section>
  );
}
