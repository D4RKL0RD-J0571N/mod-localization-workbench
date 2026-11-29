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
import type { PerspectiveId } from '../../types/workbench';
import { useDockPanelRenderers } from './DockPanelContext';

export const PANEL_IDS = {
  filters: 'filters-rail',
  grid: 'unit-grid',
  editor: 'tag-editor',
  inspector: 'context-inspector',
  dictionaries: 'dictionary-panel',
  consistency: 'consistency-panel',
  bookPreview: 'book-preview'
} as const;

function FiltersDockPanel(_props: IDockviewPanelProps) {
  return <div className="dock-panel-fill">{useDockPanelRenderers().renderFilters()}</div>;
}

function GridDockPanel(_props: IDockviewPanelProps) {
  return <div className="dock-panel-fill center-pane">{useDockPanelRenderers().renderGrid()}</div>;
}

function EditorDockPanel(_props: IDockviewPanelProps) {
  return <div className="dock-panel-fill">{useDockPanelRenderers().renderEditor()}</div>;
}

function InspectorDockPanel(_props: IDockviewPanelProps) {
  return <div className="dock-panel-fill">{useDockPanelRenderers().renderInspector()}</div>;
}

function DictionariesDockPanel(_props: IDockviewPanelProps) {
  return <div className="dock-panel-fill">{useDockPanelRenderers().renderDictionaries()}</div>;
}

function ConsistencyDockPanel(_props: IDockviewPanelProps) {
  return <div className="dock-panel-fill">{useDockPanelRenderers().renderConsistency()}</div>;
}

function BookPreviewDockPanel(_props: IDockviewPanelProps) {
  return <div className="dock-panel-fill">{useDockPanelRenderers().renderBookPreview()}</div>;
}

const DOCK_COMPONENTS: Record<string, React.FunctionComponent<IDockviewPanelProps>> = {
  [PANEL_IDS.filters]: FiltersDockPanel,
  [PANEL_IDS.grid]: GridDockPanel,
  [PANEL_IDS.editor]: EditorDockPanel,
  [PANEL_IDS.inspector]: InspectorDockPanel,
  [PANEL_IDS.dictionaries]: DictionariesDockPanel,
  [PANEL_IDS.consistency]: ConsistencyDockPanel,
  [PANEL_IDS.bookPreview]: BookPreviewDockPanel
};

function buildPerspectiveLayout(api: DockviewApi, perspective: PerspectiveId, t: (k: TranslationKey) => string): void {
  api.clear();
  api.addPanel({ id: PANEL_IDS.grid, component: PANEL_IDS.grid, title: t('dock.grid') });

  if (perspective !== 'review-qa') {
    api.addPanel({
      id: PANEL_IDS.filters,
      component: PANEL_IDS.filters,
      title: t('dock.filters'),
      position: { referencePanel: PANEL_IDS.grid, direction: 'left' },
      initialWidth: 230
    });
  }

  api.addPanel({
    id: PANEL_IDS.editor,
    component: PANEL_IDS.editor,
    title: t('dock.editor'),
    position: { referencePanel: PANEL_IDS.grid, direction: 'below' },
    initialHeight: perspective === 'review-qa' ? 280 : 255
  });

  const rightWidth = perspective === 'consistency-rules' || perspective === 'multi-mod' ? 390 : 345;
  api.addPanel({
    id: PANEL_IDS.inspector,
    component: PANEL_IDS.inspector,
    title: t('dock.inspector'),
    position: { referencePanel: PANEL_IDS.grid, direction: 'right' },
    initialWidth: rightWidth
  });
  api.addPanel({
    id: PANEL_IDS.dictionaries,
    component: PANEL_IDS.dictionaries,
    title: t('dock.dictionaries'),
    position: { referencePanel: PANEL_IDS.inspector, direction: 'within' }
  });
  api.addPanel({
    id: PANEL_IDS.consistency,
    component: PANEL_IDS.consistency,
    title: t('dock.consistency'),
    position: { referencePanel: PANEL_IDS.inspector, direction: 'within' }
  });
  api.addPanel({
    id: PANEL_IDS.bookPreview,
    component: PANEL_IDS.bookPreview,
    title: t('dock.bookPreview'),
    position: { referencePanel: PANEL_IDS.inspector, direction: 'within' }
  });

  if (perspective === 'multi-mod') api.getPanel(PANEL_IDS.dictionaries)?.api.setActive();
  else if (perspective === 'consistency-rules') api.getPanel(PANEL_IDS.consistency)?.api.setActive();
  else api.getPanel(PANEL_IDS.inspector)?.api.setActive();

  api.getPanel(PANEL_IDS.grid)?.api.setActive();
}

interface WorkbenchDockHostProps {
  projectId: string;
  initialLayout?: unknown;
  perspective: PerspectiveId;
  perspectiveNonce: number;
  showLeftRail: boolean;
  showRightInspector: boolean;
  resetNonce: number;
  focusPanelRequest?: { panelId: string; nonce: number } | null;
  onLayoutChange: (layout: SerializedDockview) => void;
  onSyncPaneVisibility?: (leftVisible: boolean, rightVisible: boolean) => void;
}

/** IDE-grade Dockview workspace host supporting Perspectives, layout persistence, theme sync, and safe default fallback. */
export function WorkbenchDockHost(props: WorkbenchDockHostProps) {
  const { t } = useI18n();
  const apiRef = useRef<DockviewApi | null>(null);
  const lastResetRef = useRef(props.resetNonce);
  const lastPerspNonceRef = useRef(props.perspectiveNonce);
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
        if (restored && !api.getPanel(PANEL_IDS.consistency) && api.getPanel(PANEL_IDS.inspector)) {
          api.addPanel({
            id: PANEL_IDS.consistency,
            component: PANEL_IDS.consistency,
            title: t('dock.consistency'),
            position: { referencePanel: PANEL_IDS.inspector, direction: 'within' }
          });
        }
        if (restored && !api.getPanel(PANEL_IDS.bookPreview) && api.getPanel(PANEL_IDS.inspector)) {
          api.addPanel({
            id: PANEL_IDS.bookPreview,
            component: PANEL_IDS.bookPreview,
            title: t('dock.bookPreview'),
            position: { referencePanel: PANEL_IDS.inspector, direction: 'within' }
          });
        }
      } catch {
        restored = false;
      }
    }

    if (!restored) buildPerspectiveLayout(api, props.perspective, t);
    suppressSaveRef.current = false;

    api.onDidLayoutChange(() => {
      if (suppressSaveRef.current) return;
      props.onLayoutChange(api.toJSON());
      props.onSyncPaneVisibility?.(
        Boolean(api.getPanel(PANEL_IDS.filters)),
        Boolean(api.getPanel(PANEL_IDS.inspector) || api.getPanel(PANEL_IDS.dictionaries) || api.getPanel(PANEL_IDS.consistency) || api.getPanel(PANEL_IDS.bookPreview))
      );
    });
  };

  useEffect(() => {
    const api = apiRef.current;
    if (!api) return;
    api.getPanel(PANEL_IDS.filters)?.api.setTitle(t('dock.filters'));
    api.getPanel(PANEL_IDS.grid)?.api.setTitle(t('dock.grid'));
    api.getPanel(PANEL_IDS.editor)?.api.setTitle(t('dock.editor'));
    api.getPanel(PANEL_IDS.inspector)?.api.setTitle(t('dock.inspector'));
    api.getPanel(PANEL_IDS.dictionaries)?.api.setTitle(t('dock.dictionaries'));
    api.getPanel(PANEL_IDS.consistency)?.api.setTitle(t('dock.consistency'));
    api.getPanel(PANEL_IDS.bookPreview)?.api.setTitle(t('dock.bookPreview'));
  }, [t]);

  useEffect(() => {
    const req = props.focusPanelRequest;
    const api = apiRef.current;
    if (!req || !api) return;
    const existing = api.getPanel(req.panelId);
    if (existing) {
      existing.api.setActive();
      return;
    }
    if (req.panelId === PANEL_IDS.bookPreview) {
      const refPanel = api.getPanel(PANEL_IDS.inspector) ?? api.getPanel(PANEL_IDS.grid);
      api.addPanel({
        id: PANEL_IDS.bookPreview,
        component: PANEL_IDS.bookPreview,
        title: t('dock.bookPreview'),
        position: refPanel ? { referencePanel: refPanel.id, direction: refPanel.id === PANEL_IDS.inspector ? 'within' : 'right' } : undefined,
        initialWidth: 380
      });
      api.getPanel(PANEL_IDS.bookPreview)?.api.setActive();
    }
  }, [props.focusPanelRequest, t]);

  useEffect(() => {
    if (props.resetNonce === lastResetRef.current && props.perspectiveNonce === lastPerspNonceRef.current) return;
    lastResetRef.current = props.resetNonce;
    lastPerspNonceRef.current = props.perspectiveNonce;
    const api = apiRef.current;
    if (!api) return;
    suppressSaveRef.current = true;
    buildPerspectiveLayout(api, props.perspective, t);
    suppressSaveRef.current = false;
    props.onLayoutChange(api.toJSON());
  }, [props.resetNonce, props.perspectiveNonce, props.perspective, props.onLayoutChange, t]);

  useEffect(() => {
    const api = apiRef.current;
    if (!api) return;
    const existing = api.getPanel(PANEL_IDS.filters);
    if (props.showLeftRail && !existing) {
      const refId = api.getPanel(PANEL_IDS.grid) ? PANEL_IDS.grid : undefined;
      api.addPanel({
        id: PANEL_IDS.filters, component: PANEL_IDS.filters, title: t('dock.filters'),
        position: refId ? { referencePanel: refId, direction: 'left' } : undefined, initialWidth: 230
      });
    } else if (!props.showLeftRail && existing) {
      api.removePanel(existing);
    }
  }, [props.showLeftRail, t]);

  useEffect(() => {
    const api = apiRef.current;
    if (!api) return;
    const insp = api.getPanel(PANEL_IDS.inspector);
    const dict = api.getPanel(PANEL_IDS.dictionaries);
    const cons = api.getPanel(PANEL_IDS.consistency);
    const book = api.getPanel(PANEL_IDS.bookPreview);
    if (props.showRightInspector && !insp && !dict && !cons && !book) {
      const refId = api.getPanel(PANEL_IDS.grid) ? PANEL_IDS.grid : undefined;
      api.addPanel({
        id: PANEL_IDS.inspector, component: PANEL_IDS.inspector, title: t('dock.inspector'),
        position: refId ? { referencePanel: refId, direction: 'right' } : undefined, initialWidth: 345
      });
      api.addPanel({ id: PANEL_IDS.dictionaries, component: PANEL_IDS.dictionaries, title: t('dock.dictionaries'), position: { referencePanel: PANEL_IDS.inspector, direction: 'within' } });
      api.addPanel({ id: PANEL_IDS.consistency, component: PANEL_IDS.consistency, title: t('dock.consistency'), position: { referencePanel: PANEL_IDS.inspector, direction: 'within' } });
      api.addPanel({ id: PANEL_IDS.bookPreview, component: PANEL_IDS.bookPreview, title: t('dock.bookPreview'), position: { referencePanel: PANEL_IDS.inspector, direction: 'within' } });
      api.getPanel(PANEL_IDS.inspector)?.api.setActive();
    } else if (!props.showRightInspector) {
      if (insp) api.removePanel(insp);
      if (dict) api.removePanel(dict);
      if (cons) api.removePanel(cons);
      if (book) api.removePanel(book);
    }
  }, [props.showRightInspector, t]);

  return (
    <div className="workbench-dock-container" data-project-id={props.projectId} data-perspective={props.perspective}>
      <DockviewReact className="workbench-dockview" components={DOCK_COMPONENTS} onReady={handleReady} />
    </div>
  );
}
