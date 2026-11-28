import { useEffect, useState } from 'react';
import type { MouseEvent as ReactMouseEvent } from 'react';

const STORAGE_KEY = 'mt_grid_col_widths_v1';

/** Default pixel widths for [Check, #, State, Diff, Identity, Rec:Sub, Source, Target, QA]. */
export const DEFAULT_COL_WIDTHS: number[] = [28, 46, 90, 76, 150, 82, 320, 320, 58];
const MIN_WIDTHS: number[] = [26, 38, 70, 62, 95, 68, 140, 140, 48];

function loadSavedWidths(): number[] {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) return DEFAULT_COL_WIDTHS;
    const parsed = JSON.parse(raw) as unknown;
    if (Array.isArray(parsed) && parsed.length === DEFAULT_COL_WIDTHS.length && parsed.every((n) => typeof n === 'number' && n >= 24)) {
      return parsed;
    }
  } catch { /* ignore invalid localStorage */ }
  return DEFAULT_COL_WIDTHS;
}

/** Manages resizable spreadsheet column widths with localStorage persistence. */
export function useGridColumns() {
  const [widths, setWidths] = useState<number[]>(loadSavedWidths);

  useEffect(() => {
    try { localStorage.setItem(STORAGE_KEY, JSON.stringify(widths)); } catch { /* ignore */ }
  }, [widths]);

  const startResize = (colIndex: number, e: ReactMouseEvent) => {
    e.preventDefault();
    e.stopPropagation();
    const startX = e.clientX;
    const startWidth = widths[colIndex];
    const onMove = (ev: MouseEvent) => {
      const next = Math.max(MIN_WIDTHS[colIndex], startWidth + (ev.clientX - startX));
      setWidths((prev) => prev.map((w, i) => (i === colIndex ? next : w)));
    };
    const onUp = () => {
      window.removeEventListener('mousemove', onMove);
      window.removeEventListener('mouseup', onUp);
    };
    window.addEventListener('mousemove', onMove);
    window.addEventListener('mouseup', onUp);
  };

  const gridTemplateColumns = widths
    .map((w, idx) => (idx === 6 || idx === 7 ? `minmax(${w}px, 1fr)` : `${w}px`))
    .join(' ');

  return { widths, gridTemplateColumns, startResize, resetColumns: () => setWidths(DEFAULT_COL_WIDTHS) };
}
