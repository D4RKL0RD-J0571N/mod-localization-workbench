import { useEffect, useRef } from 'react';
import {
  DockviewReact,
  type DockviewApi,
  type DockviewReadyEvent,
  type IDockviewPanelProps,
  type SerializedDockview
} from 'dockview-react';
import 'dockview/dist/styles/dockview.css';
import { useI18n } from '../../i18n/I18nContext';
import type { TranslationKey } from '../../i18n/en';
import { useDockPanelRenderers } from './DockPanelContext';

export const PANEL_IDS = {
  filters: 'filters-rail',
  grid: 'unit-grid',
  editor: 'tag-editor',
  inspector: 'context-inspector',
  dictionaries: 'dictionary-panel'
} as const;

function FiltersDockPanel(_props: IDockviewPanelProps) {
  const { renderFilters } = useDockPanelRenderers();
  return <div className="dock-panel-fill">{renderFilters()}</div>;
}

function GridDockPanel(_props: IDockviewPanelProps) {
  const { renderGrid } = useDockPanelRenderers();
  return <div className="dock-panel-fill center-pane">{renderGrid()}</div>;
}

function EditorDockPanel(_props: IDockviewPanelProps) {
  const { renderEditor } = useDockPanelRenderers();
  return <div className="dock-panel-fill">{renderEditor()}</div>;
}

function InspectorDockPanel(_props: IDockviewPanelProps) {
  const { renderInspector } = useDockPanelRenderers();
  return <div className="dock-panel-fill">{renderInspector()}</div>;
}

function DictionariesDockPanel(_props: IDockviewPanelProps) {
  const { renderDictionaries } = useDockPanelRenderers();
  return <div className="dock-panel-fill">{renderDictionaries()}</div>;
}

const DOCK_COMPONENTS: Record<string, React.FunctionComponent<IDockviewPanelProps>> = {
  [PANEL_IDS.filters]: FiltersDockPanel,
  [PANEL_IDS.grid]: GridDockPanel,
  [PANEL_IDS.editor]: EditorDockPanel,
  [PANEL_IDS.inspector]: InspectorDockPanel,
  [PANEL_IDS.dictionaries]: DictionariesDockPanel
};

function buildDefaultLayout(api: DockviewApi, t: (k: TranslationKey) => string): void {
  api.clear();
  api.addPanel({ id: PANEL_IDS.grid, component: PANEL_IDS.grid, title: t('dock.grid') });
  api.addPanel({
    id: PANEL_IDS.filters,
    component: PANEL_IDS.filters,
    title: t('dock.filters'),
    position: { referencePanel: PANEL_IDS.grid, direction: 'left' },
    initialWidth: 230
  });
  api.addPanel({
    id: PANEL_IDS.editor,
    component: PANEL_IDS.editor,
    title: t('dock.editor'),
    position: { referencePanel: PANEL_IDS.grid, direction: 'below' },
    initialHeight: 255
  });
  api.addPanel({
    id: PANEL_IDS.inspector,
    component: PANEL_IDS.inspector,
    title: t('dock.inspector'),
    position: { referencePanel: PANEL_IDS.grid, direction: 'right' },
    initialWidth: 345
  });
  api.addPanel({
    id: PANEL_IDS.dictionaries,
    component: PANEL_IDS.dictionaries,
    title: t('dock.dictionaries'),
    position: { referencePanel: PANEL_IDS.inspector, direction: 'within' }
  });
  api.getPanel(PANEL_IDS.inspector)?.api.setActive();
  api.getPanel(PANEL_IDS.grid)?.api.setActive();
}

interface WorkbenchDockHostProps {
  projectId: string;
  initialLayout?: unknown;
  showLeftRail: boolean;
  showRightInspector: boolean;
  resetNonce: number;
  onLayoutChange: (layout: SerializedDockview) => void;
  onSyncPaneVisibility?: (leftVisible: boolean, rightVisible: boolean) => void;
}

/** IDE-grade Dockview workspace host with serialized layout persistence, theme sync, and safe default fallback. */
export function WorkbenchDockHost(props: WorkbenchDockHostProps) {
  const { t } = useI18n();
  const apiRef = useRef<DockviewApi | null>(null);
  const lastResetRef = useRef(props.resetNonce);
  const suppressSaveRef = useRef(false);

  const handleReady = (event: DockviewReadyEvent) => {
    const api = event.api;
    apiRef.current = api;
    suppressSaveRef.current = true;

    let restored = false;
    if (props.initialLayout && typeof props.initialLayout === 'object') {
      try {
        api.fromJSON(props.initialLayout as SerializedDockview);
        restored = Boolean(api.getPanel(PANEL_IDS.grid));
      } catch {
        restored = false;
      }
    }

    if (!restored) buildDefaultLayout(api, t);
    suppressSaveRef.current = false;

    api.onDidLayoutChange(() => {
      if (suppressSaveRef.current) return;
      props.onLayoutChange(api.toJSON());
      props.onSyncPaneVisibility?.(
        Boolean(api.getPanel(PANEL_IDS.filters)),
        Boolean(api.getPanel(PANEL_IDS.inspector) || api.getPanel(PANEL_IDS.dictionaries))
      );
    });
  };

  // Update localized panel titles live when UI language changes
  useEffect(() => {
    const api = apiRef.current;
    if (!api) return;
    api.getPanel(PANEL_IDS.filters)?.api.setTitle(t('dock.filters'));
    api.getPanel(PANEL_IDS.grid)?.api.setTitle(t('dock.grid'));
    api.getPanel(PANEL_IDS.editor)?.api.setTitle(t('dock.editor'));
    api.getPanel(PANEL_IDS.inspector)?.api.setTitle(t('dock.inspector'));
    api.getPanel(PANEL_IDS.dictionaries)?.api.setTitle(t('dock.dictionaries'));
  }, [t]);

  // Handle explicit Reset Layout request
  useEffect(() => {
    if (props.resetNonce === lastResetRef.current) return;
    lastResetRef.current = props.resetNonce;
    const api = apiRef.current;
    if (!api) return;
    suppressSaveRef.current = true;
    buildDefaultLayout(api, t);
    suppressSaveRef.current = false;
    props.onLayoutChange(api.toJSON());
  }, [props.resetNonce, props.onLayoutChange, t]);

  // Synchronize top-bar Left Rail toggle button
  useEffect(() => {
    const api = apiRef.current;
    if (!api) return;
    const existing = api.getPanel(PANEL_IDS.filters);
    if (props.showLeftRail && !existing) {
      const refId = api.getPanel(PANEL_IDS.grid) ? PANEL_IDS.grid : undefined;
      api.addPanel({
        id: PANEL_IDS.filters,
        component: PANEL_IDS.filters,
        title: t('dock.filters'),
        position: refId ? { referencePanel: refId, direction: 'left' } : undefined,
        initialWidth: 230
      });
    } else if (!props.showLeftRail && existing) {
      api.removePanel(existing);
    }
  }, [props.showLeftRail, t]);

  // Synchronize top-bar Right Inspector toggle button
  useEffect(() => {
    const api = apiRef.current;
    if (!api) return;
    const insp = api.getPanel(PANEL_IDS.inspector);
    const dict = api.getPanel(PANEL_IDS.dictionaries);
    if (props.showRightInspector && !insp && !dict) {
      const refId = api.getPanel(PANEL_IDS.grid) ? PANEL_IDS.grid : undefined;
      api.addPanel({
        id: PANEL_IDS.inspector,
        component: PANEL_IDS.inspector,
        title: t('dock.inspector'),
        position: refId ? { referencePanel: refId, direction: 'right' } : undefined,
        initialWidth: 345
      });
      api.addPanel({
        id: PANEL_IDS.dictionaries,
        component: PANEL_IDS.dictionaries,
        title: t('dock.dictionaries'),
        position: { referencePanel: PANEL_IDS.inspector, direction: 'within' }
      });
      api.getPanel(PANEL_IDS.inspector)?.api.setActive();
    } else if (!props.showRightInspector) {
      if (insp) api.removePanel(insp);
      if (dict) api.removePanel(dict);
    }
  }, [props.showRightInspector, t]);

  return (
    <div className="workbench-dock-container" data-project-id={props.projectId}>
      <DockviewReact
        className="workbench-dockview"
        components={DOCK_COMPONENTS}
        onReady={handleReady}
      />
    </div>
  );
}
