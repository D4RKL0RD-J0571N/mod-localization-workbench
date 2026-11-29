import { useCallback, useRef, useState } from 'react';
import type { ToastItem } from '../types/workbench';

/** Manages non-blocking floating toast notifications with auto-dismiss for non-error messages. */
export function useToastQueue() {
  const [toasts, setToasts] = useState<ToastItem[]>([]);
  const idRef = useRef(1);

  const dismiss = useCallback((id: number) => {
    setToasts((prev) => prev.filter((t) => t.id !== id));
  }, []);

  const notify = useCallback((kind: ToastItem['kind'], message: string) => {
    const id = idRef.current++;
    setToasts((prev) => [...prev.slice(-3), { id, kind, message }]);
    if (kind !== 'error') {
      window.setTimeout(() => { setToasts((prev) => prev.filter((t) => t.id !== id)); }, 4500);
    }
  }, []);

  return { toasts, notify, dismiss };
}
