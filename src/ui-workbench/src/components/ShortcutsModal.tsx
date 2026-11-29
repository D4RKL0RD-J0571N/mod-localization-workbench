import { useEffect } from 'react';
import { Keyboard, X } from 'lucide-react';

interface ShortcutsModalProps {
  onClose: () => void;
}

const SHORTCUT_GROUPS: Array<{ title: string; items: Array<[string, string]> }> = [
  {
    title: 'Spreadsheet Grid Navigation',
    items: [
      ['↑ / ↓ / PgUp / PgDn', 'Move active row focus'],
      ['Shift + Click / Shift + ↑↓', 'Select contiguous range of rows'],
      ['Ctrl + Click / Ctrl + A', 'Toggle row selection / select entire page'],
      ['Double-Click or F2', 'Edit target cell inline'],
      ['Enter / Shift + Enter', 'Commit inline edit and move down / up'],
      ['Ctrl + Enter', 'Commit & approve inline edit'],
      ['Tab', 'Commit edit and start editing next row']
    ]
  },
  {
    title: 'Quick Translation & Clipboard',
    items: [
      ['Alt + C', 'Keep Original (= Source & Approve) and advance'],
      ['Ctrl + S', 'Save target draft in bottom editor'],
      ['Ctrl + Enter (Editor)', 'Save, approve, and jump to next string'],
      ['Ctrl + D', 'Fill Down first checked target onto checked rows'],
      ['Ctrl + C / Ctrl + V', 'Copy selected rows as Excel TSV / Paste TSV'],
      ['Ctrl + Z', 'Atomic Undo last edit or batch operation'],
      ['Right-Click', 'Context menu for copy, search selection, & bulk actions']
    ]
  }
];

/** Quick-reference keyboard shortcuts dialog accessible via toolbar or ? key. */
export function ShortcutsModal({ onClose }: ShortcutsModalProps) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  return (
    <div className="modal-backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div className="modal-box modal-box-wide">
        <div className="modal-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <Keyboard size={16} color="var(--accent)" />
            <h3 style={{ margin: 0 }}>Keyboard Shortcuts</h3>
          </div>
          <button type="button" className="btn btn-sm" onClick={onClose}><X size={13} /></button>
        </div>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12 }}>
          {SHORTCUT_GROUPS.map((grp) => (
            <div key={grp.title} className="card" style={{ display: 'flex', flexDirection: 'column', gap: 7 }}>
              <div className="section-label" style={{ marginBottom: 2 }}>{grp.title}</div>
              {grp.items.map(([keys, desc]) => (
                <div key={keys} style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: 10, fontSize: 12 }}>
                  <span className="kbd-chip mono" style={{ flexShrink: 0 }}>{keys}</span>
                  <span style={{ color: 'var(--text-secondary)', textAlign: 'right' }}>{desc}</span>
                </div>
              ))}
            </div>
          ))}
        </div>
        <div className="modal-footer">
          <button type="button" className="btn btn-primary" onClick={onClose}>Done</button>
        </div>
      </div>
    </div>
  );
}
