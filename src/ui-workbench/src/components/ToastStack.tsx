import { AlertCircle, AlertTriangle, CheckCircle2, Info, X } from 'lucide-react';
import type { ToastItem } from '../types/workbench';

interface ToastStackProps {
  toasts: ToastItem[];
  onDismiss: (id: number) => void;
}

function ToastIcon({ kind }: { kind: ToastItem['kind'] }) {
  if (kind === 'success') return <CheckCircle2 size={14} />;
  if (kind === 'error') return <AlertCircle size={14} />;
  if (kind === 'warn') return <AlertTriangle size={14} />;
  return <Info size={14} />;
}

/** Non-blocking floating notification stack preventing layout shift during saves, imports, and errors. */
export function ToastStack({ toasts, onDismiss }: ToastStackProps) {
  if (toasts.length === 0) return null;
  return (
    <div className="toast-stack" role="status" aria-live="polite">
      {toasts.map((t) => (
        <div key={t.id} className={`toast-card toast-${t.kind}`}>
          <span className="toast-icon"><ToastIcon kind={t.kind} /></span>
          <span className="toast-msg grid-cell-selectable">{t.message}</span>
          <button type="button" className="toast-close" onClick={() => onDismiss(t.id)} aria-label="Dismiss notification">
            <X size={13} />
          </button>
        </div>
      ))}
    </div>
  );
}
