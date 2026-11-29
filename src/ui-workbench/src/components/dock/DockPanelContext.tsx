import { createContext, useContext } from 'react';
import type { ReactNode } from 'react';

export interface DockPanelRenderers {
  renderFilters: () => ReactNode;
  renderGrid: () => ReactNode;
  renderEditor: () => ReactNode;
  renderInspector: () => ReactNode;
  renderDictionaries: () => ReactNode;
  renderConsistency: () => ReactNode;
  renderBookPreview: () => ReactNode;
}

const DockPanelContext = createContext<DockPanelRenderers | null>(null);

/** Provides live React renderers to stable Dockview panel wrappers so state updates never unmount docked panels. */
export function DockPanelProvider({ value, children }: { value: DockPanelRenderers; children: ReactNode }) {
  return <DockPanelContext.Provider value={value}>{children}</DockPanelContext.Provider>;
}

export function useDockPanelRenderers(): DockPanelRenderers {
  const ctx = useContext(DockPanelContext);
  if (!ctx) throw new Error('useDockPanelRenderers must be used inside DockPanelProvider.');
  return ctx;
}
