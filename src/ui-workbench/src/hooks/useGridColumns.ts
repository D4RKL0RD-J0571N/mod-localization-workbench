import { useEffect, useState } from 'react';
import type { MouseEvent as ReactMouseEvent } from 'react';

const STORAGE_KEY = 'mt_grid_col_widths_v2';

/** Default pixel widths for [Check, #, State, Diff, Identity, Rec:Sub, Source, Target, QA] (fits <= 940px). */
export const DEFAULT_COL_WIDTHS: number[] = [28, 38, 82, 70, 128, 72, 220, 220, 52];
const MIN_WIDTHS: number[] = [26, 34, 68, 58, 90, 62, 130, 130, 46];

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

/** Manages resizable spreadsheet column widths with localStorage persistence and safe horizontal bounds. */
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
  const minTableWidth = widths.reduce((sum, w) => sum + w, 0) + 20;

  return { widths, gridTemplateColumns, minTableWidth, startResize, resetColumns: () => setWidths(DEFAULT_COL_WIDTHS) };
}
