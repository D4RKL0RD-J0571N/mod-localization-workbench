import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { callRpc, subscribeNotifications } from './rpc/bridge';
import { openPopoutPanelWindow, registerPrimaryPopoutHub, type PopoutSharedState } from './rpc/popoutSync';
import type {
  AiPreflightEstimate, AppUserSettings, AssetTaskDto, CascadeMatchResult, ContextMenuState,
  ExportBuildResultDto, ExternalLocaleInfo, GlossaryTermDto, HitlState, InitialStateResult,
  PerspectiveId, PexSafetyTier, PickAndOpenResult, ProjectSummaryDto, ProjectWorkspaceSession, QaSeverity,
  RecentProjectEntry, SearchMode, SearchScope, TargetPresenceFilter, TranslationUnitRowDto,
  UnitContextInspectorDto, UnitPageResult, UnitQueryFilter, UpstreamDiffStatus
} from './types/workbench';
import { formatLocaleCode } from './constants/languages';
import { buildBatchMcpPrompt, buildSingleUnitMcpPrompt } from './utils/mcpPrompt';
import { I18nProvider } from './i18n/I18nContext';
import { useAppSettings } from './hooks/useAppSettings';
import { useWorkspaceSession } from './hooks/useWorkspaceSession';
import { useToastQueue } from './hooks/useToastQueue';
import { useWorkbenchActions } from './hooks/useWorkbenchActions';
import { TopCommandStrip, type WorkbenchViewMode } from './components/TopCommandStrip';
import { WelcomeHub } from './components/WelcomeHub';
import { GuideTipsView } from './components/GuideTipsView';
import { SettingsModal } from './components/SettingsModal';
import { QuickPluginSetupModal } from './components/QuickPluginSetupModal';
import { LeftFilterRail } from './components/LeftFilterRail';
import { VirtualizedUnitGrid } from './components/VirtualizedUnitGrid';
import { ProtectedTagEditor } from './components/ProtectedTagEditor';
import { RightInspectorPane } from './components/RightInspectorPane';
import { DictionaryManagerPanel } from './components/dictionaries/DictionaryManagerPanel';
import { ConsistencyAndMatrixPanel } from './components/phase2/ConsistencyAndMatrixPanel';
import { BsaBrowserModal } from './components/phase2/BsaBrowserModal';
import { PopoutPanelHost } from './components/phase2/PopoutPanelHost';
import { BookPreviewPanel } from './components/phase4/BookPreviewPanel';
import { DockPanelProvider } from './components/dock/DockPanelContext';
import { PANEL_IDS, WorkbenchDockHost } from './components/dock/WorkbenchDockHost';
import { AssetChecklistView } from './components/AssetChecklistView';
import { DataOperationsModal } from './components/DataOperationsModal';
import { AiConnectionModal, ExportPackageModal } from './components/Modals';
import { WorkbenchContextMenu } from './components/WorkbenchContextMenu';
import { ToastStack } from './components/ToastStack';
import { ShortcutsModal } from './components/ShortcutsModal';

function errMsg(e: unknown): string { return e instanceof Error ? e.message : String(e); }

const VALID_PERSPECTIVES: PerspectiveId[] = ['fast-translation', 'review-qa', 'multi-mod', 'consistency-rules'];

interface ShellProps {
  settings: AppUserSettings;
  hydrateFromHost: (s?: AppUserSettings) => void;
  updateSettings: (patch: Partial<AppUserSettings>) => Promise<void>;
  resetSettings: () => Promise<void>;
  onHostLocales: (locales?: ExternalLocaleInfo[], localesDir?: string) => void;
}

/** Root provider binding persistent user settings, live application UI i18n, and single-bridge Pop-Out windows. */
export function App() {
  const { settings, hydrateFromHost, updateSettings, resetSettings } = useAppSettings();
  const [externalLocales, setExternalLocales] = useState<ExternalLocaleInfo[]>([]);
  const [localesDir, setLocalesDir] = useState<string>('locales');
  const popoutPanelId = useMemo(() => new URLSearchParams(window.location.search).get('popout'), []);

  const onHostLocales = useCallback((locales?: ExternalLocaleInfo[], dir?: string) => {
    if (locales) setExternalLocales(locales);
    if (dir) setLocalesDir(dir);
  }, []);

  if (popoutPanelId) {
    return (
      <I18nProvider locale={settings.uiLanguage} initialExternalLocales={externalLocales} initialLocalesDir={localesDir}>
        <PopoutPanelHost panelId={popoutPanelId} />
      </I18nProvider>
    );
  }

  return (
    <I18nProvider locale={settings.uiLanguage} initialExternalLocales={externalLocales} initialLocalesDir={localesDir}>
      <WorkbenchShell
        settings={settings}
        hydrateFromHost={hydrateFromHost}
        updateSettings={updateSettings}
        resetSettings={resetSettings}
        onHostLocales={onHostLocales}
      />
    </I18nProvider>
  );
}

/** Main workbench shell hosting the Dockview IDE layout, session persistence, dictionary cascade, and RPC modals. */
function WorkbenchShell({ settings, hydrateFromHost, updateSettings, resetSettings, onHostLocales }: ShellProps) {
  const { toasts, notify, dismiss } = useToastQueue();
  const hasHydratedStartupRef = useRef(false);
  const [project, setProject] = useState<ProjectSummaryDto | undefined>();
  const [databasePath, setDatabasePath] = useState<string>('');
  const [hostProjectSession, setHostProjectSession] = useState<ProjectWorkspaceSession | null>(null);
  const [recentProjects, setRecentProjects] = useState<RecentProjectEntry[]>([]);
  const [glossary, setGlossary] = useState<GlossaryTermDto[]>([]);
  const [branchSlug, setBranchSlug] = useState('');
  const [viewMode, setViewMode] = useState<WorkbenchViewMode>(() => (settings.showTutorialOnStartup ? 'guide' : 'strings'));
  const [isLoading, setIsLoading] = useState(false);
  const [showLeftRail, setShowLeftRail] = useState(true);
  const [showRightInspector, setShowRightInspector] = useState(true);
  const [perspective, setPerspective] = useState<PerspectiveId>('fast-translation');
  const [perspectiveNonce, setPerspectiveNonce] = useState(0);
  const [dockResetNonce, setDockResetNonce] = useState(0);
  const [focusPanelReq, setFocusPanelReq] = useState<{ panelId: string; nonce: number } | null>(null);
  const [liveDraft, setLiveDraft] = useState<{ unitId: number; text: string } | null>(null);
  const [bsaModal, setBsaModal] = useState<{ open: boolean; archivePath?: string }>({ open: false });

  const [selectedState, setSelectedState] = useState<HitlState | 'all'>('all');
  const [selectedDiff, setSelectedDiff] = useState<UpstreamDiffStatus | 'all'>('all');
  const [selectedQa, setSelectedQa] = useState<QaSeverity | 'all'>('all');
  const [selectedRecordSig, setSelectedRecordSig] = useState('');
  const [selectedContainer, setSelectedContainer] = useState('');
  const [targetPresence, setTargetPresence] = useState<TargetPresenceFilter>('all');
  const [selectedPexTier, setSelectedPexTier] = useState<PexSafetyTier | 'all'>('all');
  const [onlyQueuedForMcp, setOnlyQueuedForMcp] = useState(false);
  const [searchQuery, setSearchQuery] = useState('');
  const [searchMode, setSearchMode] = useState<SearchMode>('smart');
  const [searchScope, setSearchScope] = useState<SearchScope>('all');
  const [caseSensitive, setCaseSensitive] = useState(false);
  const [identityFilter, setIdentityFilter] = useState('');
  const [recordFilter, setRecordFilter] = useState('');
  const [sourceFilter, setSourceFilter] = useState('');
  const [targetFilter, setTargetFilter] = useState('');
  const [sortField, setSortField] = useState('unitId');
  const [sortDirection, setSortDirection] = useState<'ASC' | 'DESC'>('ASC');
  const [pageOffset, setPageOffset] = useState(0);
  const [pageSize, setPageSize] = useState(settings.defaultPageSize || 200);
  const [searchTick, setSearchTick] = useState(0);

  const [selectedIds, setSelectedIds] = useState<Set<number>>(new Set());
  const [page, setPage] = useState<UnitPageResult>({ totalMatched: 0, rows: [], stateCounts: {}, diffCounts: {}, qaCounts: {}, recordCounts: {} });
  const [inspector, setInspector] = useState<UnitContextInspectorDto | undefined>();
  const [dictionaryMatch, setDictionaryMatch] = useState<CascadeMatchResult | null>(null);
  const [dictRevision, setDictRevision] = useState(0);
  const [assets, setAssets] = useState<AssetTaskDto[]>([]);
  const [quickSetup, setQuickSetup] = useState<{ open: boolean; pluginPath?: string; suggestedLocProjPath?: string }>({ open: false });
  const [showAiModal, setShowAiModal] = useState(false);
  const [showExportModal, setShowExportModal] = useState(false);
  const [showSettingsModal, setShowSettingsModal] = useState(false);
  const [showShortcuts, setShowShortcuts] = useState(false);
  const [dataOpsCfg, setDataOpsCfg] = useState<{ open: boolean; tab: 'replace' | 'clean' | 'spreadsheet' | 'workspace' | 'glossary'; pasteText: string }>({ open: false, tab: 'replace', pasteText: '' });
  const [inlineEditTrigger, setInlineEditTrigger] = useState<{ unitId: number; nonce: number } | null>(null);
  const [contextMenu, setContextMenu] = useState<ContextMenuState | null>(null);

  const session = useWorkspaceSession(project?.projectId, databasePath);
  const initialSession = useMemo(() => session.resolveInitialSession(hostProjectSession), [session, hostProjectSession]);

  useEffect(() => { setPageSize(settings.defaultPageSize || 200); }, [settings.defaultPageSize]);

  useEffect(() => {
    const onGlobalKey = (e: KeyboardEvent) => {
      if (e.ctrlKey && e.key === ',') { e.preventDefault(); setShowSettingsModal((v) => !v); return; }
      const tag = (e.target as HTMLElement)?.tagName;
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || (e.target as HTMLElement)?.isContentEditable) return;
      if (e.key === '?' && !e.ctrlKey && !e.altKey) { e.preventDefault(); setShowShortcuts((v) => !v); }
    };
    window.addEventListener('keydown', onGlobalKey);
    return () => window.removeEventListener('keydown', onGlobalKey);
  }, []);

  const popoutHubRef = useRef<{ broadcastState: (state: PopoutSharedState) => void; dispose: () => void } | null>(null);
  const latestPopoutStateRef = useRef<PopoutSharedState>({
    projectName: '',
    branchSlug: '',
    theme: settings.theme,
    accentColor: settings.accentColor,
    uiLanguage: settings.uiLanguage
  });

  useEffect(() => {
    const hub = registerPrimaryPopoutHub(() => latestPopoutStateRef.current);
    popoutHubRef.current = hub;
    return () => {
      hub.dispose();
      popoutHubRef.current = null;
    };
  }, []);

  useEffect(() => {
    const next: PopoutSharedState = {
      projectName: project?.name ?? '',
      branchSlug,
      theme: settings.theme,
      accentColor: settings.accentColor,
      uiLanguage: settings.uiLanguage,
      inspector,
      dictionaryMatch
    };
    latestPopoutStateRef.current = next;
    popoutHubRef.current?.broadcastState(next);
  }, [project?.name, branchSlug, settings.theme, settings.accentColor, settings.uiLanguage, inspector, dictionaryMatch]);

  // Persist active tab filter state into workspace.state.json keyed by projectId
  useEffect(() => {
    if (!project || !branchSlug) return;
    session.scheduleSave({
      activePerspective: perspective,
      openTabs: [{
        tabId: 'tab-all',
        branchSlug,
        containerFilter: selectedContainer,
        searchQuery,
        searchMode,
        searchScope,
        hitlState: selectedState,
        sortField,
        sortDirection,
        pageOffset,
        selectedUnitId: inspector?.unit.unitId ?? null,
        checkedUnitIds: Array.from(selectedIds).slice(0, 500)
      }],
      activeTabId: 'tab-all'
    });
  }, [project, branchSlug, perspective, selectedContainer, searchQuery, searchMode, searchScope, selectedState, sortField, sortDirection, pageOffset, inspector?.unit.unitId, selectedIds, session]);

  // Evaluate live N1–N5 dictionary match & N5 word chips for the selected unit
  useEffect(() => {
    const u = inspector?.unit;
    if (!u) { setDictionaryMatch(null); return; }
    let cancelled = false;
    void callRpc<{ loadedDictionaries: number; match?: CascadeMatchResult | null }>('dictionary.evaluateUnit', {
      unitId: u.unitId, formKey: u.formKey, recordSig: u.recordSig, subrecordSig: u.subrecordSig, sourceText: u.sourceText
    })
      .then((res) => { if (!cancelled) setDictionaryMatch(res.match ?? null); })
      .catch(() => { if (!cancelled) setDictionaryMatch(null); });
    return () => { cancelled = true; };
  }, [inspector?.unit.unitId, inspector?.unit.sourceText, dictRevision]);

  const applyLoadedState = useCallback((state: InitialStateResult, switchToPrimary: boolean) => {
    if (state.settings) hydrateFromHost(state.settings);
    if (state.externalLocales || state.localesDir) onHostLocales(state.externalLocales, state.localesDir);
    if (state.recentProjects) setRecentProjects(state.recentProjects);
    if (state.pendingPluginPath) {
      setQuickSetup({ open: true, pluginPath: state.pendingPluginPath, suggestedLocProjPath: state.suggestedLocProjPath ?? undefined });
    }

    const effectiveShowGuide = state.settings ? state.settings.showTutorialOnStartup : settings.showTutorialOnStartup;
    if (!hasHydratedStartupRef.current) {
      hasHydratedStartupRef.current = true;
      setViewMode(!state.hasProject && !state.pendingPluginPath && effectiveShowGuide ? 'guide' : 'strings');
    } else if (state.hasProject) {
      setViewMode((prev) => (prev === 'guide' ? 'strings' : prev));
    }

    if (!state.hasProject || !state.project) return;
    setProject(state.project);
    if (state.databasePath) setDatabasePath(state.databasePath);
    if (state.workspaceSession !== undefined) {
      setHostProjectSession(state.workspaceSession ?? null);
      const savedPersp = state.workspaceSession?.activePerspective as PerspectiveId | undefined;
      if (savedPersp && VALID_PERSPECTIVES.includes(savedPersp)) setPerspective(savedPersp);
    }
    if (state.glossary) setGlossary(state.glossary);

    const exists = state.project.branches.some((b) => b.branchSlug === branchSlug);
    if (switchToPrimary || !exists) {
      const restoredTab = state.workspaceSession?.openTabs?.[0];
      const restoredBranch = restoredTab && state.project.branches.some((b) => b.branchSlug === restoredTab.branchSlug)
        ? restoredTab.branchSlug
        : (state.project.branches.find((b) => b.isPrimary) ?? state.project.branches[0])?.branchSlug;
      if (restoredBranch) setBranchSlug(restoredBranch);
      setInspector(undefined);
      setSelectedIds(new Set());
      setPageOffset(restoredTab?.pageOffset ?? 0);
    }
  }, [branchSlug, hydrateFromHost, onHostLocales, settings.showTutorialOnStartup]);

  const refreshMeta = useCallback(async (switchToPrimary = false) => {
    try { applyLoadedState(await callRpc<InitialStateResult>('app.getInitialState'), switchToPrimary); }
    catch (err) { notify('error', errMsg(err)); }
  }, [applyLoadedState, notify]);

  useEffect(() => { void refreshMeta(true); }, []);

  const activeFilter: UnitQueryFilter = useMemo(() => ({
    branchSlug, offset: pageOffset, limit: pageSize,
    hitlStates: selectedState === 'all' ? null : [selectedState],
    diffStatuses: selectedDiff === 'all' ? null : [selectedDiff],
    qaSeverities: selectedQa === 'all' ? null : [selectedQa],
    recordSigs: selectedRecordSig ? [selectedRecordSig] : null,
    containerPath: selectedContainer || null, searchQuery: searchQuery || null,
    sortField, sortDirection, searchMode, searchScope, caseSensitive, targetPresence,
    pexSafetyTiers: selectedPexTier === 'all' ? null : [selectedPexTier],
    identityFilter: identityFilter || null, recordFilter: recordFilter || null,
    sourceFilter: sourceFilter || null, targetFilter: targetFilter || null,
    onlyQueuedForMcp
  }), [branchSlug, pageOffset, pageSize, selectedState, selectedDiff, selectedQa, selectedRecordSig, selectedContainer, searchQuery, sortField, sortDirection, searchMode, searchScope, caseSensitive, targetPresence, selectedPexTier, identityFilter, recordFilter, sourceFilter, targetFilter, onlyQueuedForMcp]);

  const refreshGrid = useCallback(async () => {
    if (!project || !branchSlug) return;
    setIsLoading(true);
    try { setPage(await callRpc<UnitPageResult>('units.queryPage', activeFilter as unknown as Record<string, unknown>)); }
    catch (err) { notify('error', errMsg(err)); }
    finally { setIsLoading(false); }
  }, [project, branchSlug, activeFilter, searchTick, notify]);

  useEffect(() => { void refreshGrid(); }, [refreshGrid]);
  useEffect(() => {
    if (project && branchSlug && viewMode === 'assets') {
      void callRpc<AssetTaskDto[]>('assets.list', { branchSlug }).then(setAssets).catch((e) => notify('error', errMsg(e)));
    }
  }, [project, branchSlug, viewMode, notify]);

  const handleDroppedPaths = useCallback(async (paths: string[]) => {
    const locProj = paths.find((p) => p.toLowerCase().endsWith('.locproj'));
    if (locProj) {
      try {
        applyLoadedState(await callRpc<InitialStateResult>('project.openPath', { path: locProj }), true);
        notify('success', `Opened workspace ${locProj.split(/[\\/]/).pop()}.`);
      } catch (e) { notify('error', errMsg(e)); }
      return;
    }
    const bsaDrop = paths.find((p) => p.toLowerCase().endsWith('.bsa'));
    if (bsaDrop && project && branchSlug) {
      setBsaModal({ open: true, archivePath: bsaDrop });
      return;
    }
    const sources = paths.filter((p) => /\.(esp|esm|esl|pex|txt|xml|json)$/i.test(p));
    if (sources.length === 0) { notify('warn', 'Drop a .esp, .esm, .esl, .pex, .txt, .xml, .json, .bsa, or .locproj file.'); return; }
    if (!project || !branchSlug) { setQuickSetup({ open: true, pluginPath: sources[0] }); return; }
    try {
      const r = await callRpc<{ importedFiles: number; added: number; modified: number }>('project.importFilesByPath', { branchSlug, paths: sources });
      notify('success', `Imported ${r.importedFiles} file(s) into ${branchSlug} (${r.added} added, ${r.modified} updated).`);
      await Promise.all([refreshMeta(false), refreshGrid()]);
    } catch (e) { notify('error', errMsg(e)); }
  }, [project, branchSlug, applyLoadedState, notify, refreshMeta, refreshGrid]);

  useEffect(() => subscribeNotifications((method, params) => {
    if (method === 'ai.progress') {
      const p = params as { completedBatches: number; totalBatches: number; candidatesCreated: number };
      notify('info', `AI Batch: ${p.completedBatches}/${p.totalBatches} · ${p.candidatesCreated} candidates`);
    } else if (method === 'host.progress') {
      const p = params as { message?: string; current?: number; total?: number };
      if (p.message) notify('info', p.total ? `${p.message} (${p.current ?? 0}/${p.total})` : p.message);
    } else if (method === 'host.projectExternallyUpdated' || method === 'host.externalCandidatesUpdated') {
      const p = (params ?? {}) as { newCount?: number };
      notify('info', `MCP agent staged ${p.newCount ?? 1} translation candidate(s) for review.`);
      void refreshGrid();
      if (inspector) void actions.reloadInspector(inspector.unit.unitId);
    } else if (method === 'host.filesDropped') {
      const p = params as { paths?: string[] };
      if (p.paths && p.paths.length > 0) void handleDroppedPaths(p.paths);
    }
  }), [notify, handleDroppedPaths]);

  const refreshAll = useCallback(async () => { await Promise.all([refreshGrid(), refreshMeta(false)]); }, [refreshGrid, refreshMeta]);
  const actions = useWorkbenchActions({
    branchSlug, selectedIds, rows: page.rows, setInspector, notify, refreshAll,
    openPasteModal: (pasteText) => setDataOpsCfg({ open: true, tab: 'spreadsheet', pasteText })
  });

  const handleOpenAny = async () => {
    try {
      const r = await callRpc<PickAndOpenResult>('project.pickAndOpen');
      if (r.cancelled) return;
      if (r.pickedPluginPath) { setQuickSetup({ open: true, pluginPath: r.pickedPluginPath, suggestedLocProjPath: r.suggestedLocProjPath }); return; }
      applyLoadedState(r as InitialStateResult, true);
      if (r.project) notify('success', `Opened project '${r.project.name}'.`);
    } catch (e) { notify('error', errMsg(e)); }
  };

  const handleOpenPlugin = async () => {
    try {
      const r = await callRpc<{ cancelled?: boolean; path?: string; suggestedLocProjPath?: string }>('project.pickFile', { kind: 'plugin' });
      if (r.cancelled || !r.path) return;
      setQuickSetup({ open: true, pluginPath: r.path, suggestedLocProjPath: r.suggestedLocProjPath });
    } catch (e) { notify('error', errMsg(e)); }
  };

  const handleQuickImportFile = async () => {
    if (!project || !branchSlug) return;
    try {
      const r = await callRpc<{ cancelled?: boolean; fileName?: string; added?: number; modified?: number }>('project.pickAndImportContainer', { branchSlug });
      if (r.cancelled) return;
      notify('success', `Imported ${r.fileName} (${r.added} added, ${r.modified} modified).`);
      await refreshAll();
    } catch (e) { notify('error', errMsg(e)); }
  };

  const openContextMenu = (e: React.MouseEvent, unit?: TranslationUnitRowDto) => {
    if (!project) return;
    const target = e.target as HTMLElement;
    if (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA') return;
    e.preventDefault();
    setContextMenu({ x: e.clientX, y: e.clientY, selectedText: window.getSelection()?.toString().trim() ?? '', unit });
  };

  const activeFilterCount = [selectedState !== 'all', selectedDiff !== 'all', selectedQa !== 'all', Boolean(selectedRecordSig), Boolean(selectedContainer), targetPresence !== 'all', selectedPexTier !== 'all', onlyQueuedForMcp, Boolean(searchQuery), Boolean(identityFilter), Boolean(recordFilter), Boolean(sourceFilter), Boolean(targetFilter)].filter(Boolean).length;
  const resetFilters = () => {
    setSelectedState('all'); setSelectedDiff('all'); setSelectedQa('all'); setSelectedRecordSig('');
    setSelectedContainer(''); setTargetPresence('all'); setSelectedPexTier('all'); setOnlyQueuedForMcp(false); setSearchQuery('');
    setIdentityFilter(''); setRecordFilter(''); setSourceFilter(''); setTargetFilter(''); setPageOffset(0);
  };

  const handleSetMcpQueue = async (unitIds: number[], queued: boolean) => {
    if (!branchSlug || unitIds.length === 0) return;
    try {
      const r = await callRpc<{ updatedCount: number; totalQueuedInBranch: number }>('units.setMcpQueue', { branchSlug, unitIds, queued });
      notify('success', queued
        ? `Queued ${r.updatedCount} unit(s) for MCP (${r.totalQueuedInBranch} total in queue).`
        : `Removed ${r.updatedCount} unit(s) from MCP queue.`);
      await refreshGrid();
      if (inspector && unitIds.includes(inspector.unit.unitId)) await actions.reloadInspector(inspector.unit.unitId);
    } catch (e) { notify('error', errMsg(e)); }
  };

  const handleClearMcpQueue = async () => {
    if (!branchSlug) return;
    try {
      const r = await callRpc<{ clearedCount: number }>('units.clearMcpQueue', { branchSlug });
      setOnlyQueuedForMcp(false);
      notify('info', `Cleared ${r.clearedCount} unit(s) from MCP queue.`);
      await refreshGrid();
      if (inspector) await actions.reloadInspector(inspector.unit.unitId);
    } catch (e) { notify('error', errMsg(e)); }
  };

  const handleCopyMcpRef = (units: TranslationUnitRowDto[]) => {
    if (!branchSlug || units.length === 0) return;
    const text = units.length === 1
      ? buildSingleUnitMcpPrompt(branchSlug, units[0])
      : buildBatchMcpPrompt(branchSlug, units.map((u) => u.unitId), false);
    void navigator.clipboard.writeText(text);
    notify('success', `Copied MCP reference for ${units.length} unit(s).`);
  };

  const activeBranch = project?.branches.find((b) => b.branchSlug === branchSlug);
  const srcCode = formatLocaleCode(project?.sourceLocale);
  const dstCode = formatLocaleCode(project?.targetLocale);
  const isLightTheme = settings.theme === 'paper' || settings.theme === 'parchment';

  const dockRenderers = {
    renderFilters: () => (
      <LeftFilterRail
        containers={activeBranch?.containers ?? []}
        stateCounts={page.stateCounts} diffCounts={page.diffCounts} qaCounts={page.qaCounts} recordCounts={page.recordCounts ?? {}}
        selectedState={selectedState} selectedDiff={selectedDiff} selectedQa={selectedQa} selectedRecordSig={selectedRecordSig}
        selectedContainer={selectedContainer} targetPresence={targetPresence} selectedPexTier={selectedPexTier}
        onlyQueuedForMcp={onlyQueuedForMcp} queuedMcpCount={page.queuedMcpCount ?? 0} activeFilterCount={activeFilterCount}
        onSelectState={(v) => { setSelectedState(v); setPageOffset(0); }} onSelectDiff={(v) => { setSelectedDiff(v); setPageOffset(0); }}
        onSelectQa={(v) => { setSelectedQa(v); setPageOffset(0); }} onSelectRecordSig={(v) => { setSelectedRecordSig(v); setPageOffset(0); }}
        onSelectContainer={(v) => { setSelectedContainer(v); setPageOffset(0); }} onSelectTargetPresence={(v) => { setTargetPresence(v); setPageOffset(0); }}
        onSelectPexTier={(v) => { setSelectedPexTier(v); setPageOffset(0); }}
        onToggleQueuedForMcp={() => { setOnlyQueuedForMcp((v) => !v); setPageOffset(0); }}
        onClearMcpQueue={() => void handleClearMcpQueue()}
        onResetFilters={resetFilters}
      />
    ),
    renderGrid: () => (
      <VirtualizedUnitGrid
        rows={page.rows} totalMatched={page.totalMatched} activeFilterCount={activeFilterCount} sourceLocaleCode={srcCode}
        containers={activeBranch?.containers ?? []}
        selectedContainer={selectedContainer}
        onSelectContainer={(v) => { setSelectedContainer(v); setPageOffset(0); }}
        rowHeightPx={settings.gridRowHeightPx} defaultShowQuickFilters={settings.defaultShowQuickFilters}
        selectedUnitId={inspector?.unit.unitId} selectedIds={selectedIds} inlineEditTrigger={inlineEditTrigger}
        searchQuery={searchQuery} searchMode={searchMode} searchScope={searchScope} caseSensitive={caseSensitive}
        identityFilter={identityFilter} recordFilter={recordFilter} sourceFilter={sourceFilter} targetFilter={targetFilter}
        sortField={sortField} sortDirection={sortDirection} pageOffset={pageOffset} pageSize={pageSize}
        onSearchChange={(q) => { setSearchQuery(q); setPageOffset(0); }}
        onExecuteSearch={() => { setPageOffset(0); setSearchTick((t) => t + 1); }}
        onSearchModeChange={(m) => { setSearchMode(m); setPageOffset(0); }}
        onSearchScopeChange={(s) => { setSearchScope(s); setPageOffset(0); }}
        onToggleCaseSensitive={() => { setCaseSensitive((c) => !c); setPageOffset(0); }}
        onColumnFilterChange={(f, v) => {
          if (f === 'identity') setIdentityFilter(v); else if (f === 'record') setRecordFilter(v);
          else if (f === 'source') setSourceFilter(v); else setTargetFilter(v);
          setPageOffset(0);
        }}
        onToggleSort={(f) => { setSortDirection((d) => (sortField === f && d === 'ASC' ? 'DESC' : 'ASC')); setSortField(f); setPageOffset(0); }}
        onSelectUnit={(u) => void actions.reloadInspector(u.unitId)}
        onToggleCheck={(id) => setSelectedIds((prev) => { const n = new Set(prev); if (n.has(id)) n.delete(id); else n.add(id); return n; })}
        onSelectRange={(ids, add) => setSelectedIds((prev) => { const n = add ? new Set(prev) : new Set<number>(); ids.forEach((id) => n.add(id)); return n; })}
        onToggleCheckPage={() => setSelectedIds((prev) => { const n = new Set(prev); const all = page.rows.every((r) => n.has(r.unitId)); page.rows.forEach((r) => (all ? n.delete(r.unitId) : n.add(r.unitId))); return n; })}
        onClearSelection={() => setSelectedIds(new Set())}
        onResetFilters={resetFilters}
        onQuickImportFile={() => void handleQuickImportFile()}
        onOpenDataOps={() => setDataOpsCfg({ open: true, tab: 'replace', pasteText: '' })}
        onInlineSave={(u, txt, app) => actions.saveUnit(u.unitId, txt, u.reviewerComment, app)}
        onCopySourceApprove={actions.copySourceApproveUnits}
        onPropagateSameSource={() => actions.propagateSameSource(inspector?.unit.unitId)}
        onFillDown={actions.fillDown}
        onCopyRowsTsv={actions.copyRowsTsv}
        onPasteTsv={actions.pasteFromClipboard}
        onUndo={actions.undoLast}
        onQueueForMcp={handleSetMcpQueue}
        onCopyMcpRef={handleCopyMcpRef}
        onRowContextMenu={(u, e) => { e.stopPropagation(); openContextMenu(e, u); }}
        onPageChange={setPageOffset}
        onPageSizeChange={(sz) => { setPageSize(sz); setPageOffset(0); }}
      />
    ),
    renderEditor: () => (
      <ProtectedTagEditor
        unit={inspector?.unit} sourceLocaleCode={srcCode} targetLocaleCode={dstCode}
        defaultAutoPropagate={settings.defaultAutoPropagate}
        dictionaryMatch={dictionaryMatch}
        onDraftChange={(unitId, text) => setLiveDraft((prev) => (prev && prev.unitId === unitId && prev.text === text ? prev : { unitId, text }))}
        onOpenBookPreview={() => {
          setShowRightInspector(true);
          setFocusPanelReq({ panelId: PANEL_IDS.bookPreview, nonce: Date.now() });
        }}
        onLoadRereading={async () => {
          if (!branchSlug) return;
          try {
            const r = await callRpc<{ cancelled?: boolean; fileName?: string; matchedUnits?: number }>('rereading.loadFile', { branchSlug });
            if (r.cancelled) return;
            notify('success', `Loaded rereading reference from ${r.fileName} (${r.matchedUnits ?? 0} matched).`);
            await refreshGrid();
            if (inspector) await actions.reloadInspector(inspector.unit.unitId);
          } catch (e) { notify('error', errMsg(e)); }
        }}
        onClearRereading={async () => {
          if (!branchSlug) return;
          try {
            await callRpc('rereading.clear', { branchSlug });
            notify('info', 'Cleared side-by-side rereading reference column.');
            await refreshGrid();
            if (inspector) await actions.reloadInspector(inspector.unit.unitId);
          } catch (e) { notify('error', errMsg(e)); }
        }}
        onAdoptRereading={async (unitId, approve) => {
          if (!branchSlug) return;
          try {
            await callRpc('rereading.adopt', { branchSlug, unitId, approve });
            notify('success', 'Adopted reference translation into target.');
            await refreshAll();
            await actions.reloadInspector(unitId);
          } catch (e) { notify('error', errMsg(e)); }
        }}
        onToggleMcpQueue={(u) => handleSetMcpQueue([u.unitId], !u.queuedForMcp)}
        onCopyMcpRef={(u) => handleCopyMcpRef([u])}
        onSave={actions.saveUnit} onSetState={actions.setHitlState}
      />
    ),
    renderInspector: () => (
      <RightInspectorPane
        branchSlug={branchSlug}
        inspector={inspector}
        onOpenBookPreview={() => {
          setShowRightInspector(true);
          setFocusPanelReq({ panelId: PANEL_IDS.bookPreview, nonce: Date.now() });
        }}
        onNotify={notify}
        onApplyTm={(unitId, text) => actions.saveUnit(unitId, text, inspector?.unit.reviewerComment ?? '', false)}
        onResolveCandidate={async (candidateId, accept, approve) => {
          try {
            await callRpc('ai.resolveCandidate', { branchSlug, candidateId, accept, approveImmediately: approve });
            if (inspector) await actions.reloadInspector(inspector.unit.unitId);
            await refreshAll();
          } catch (e) { notify('error', errMsg(e)); }
        }}
      />
    ),
    renderDictionaries: () => (
      <DictionaryManagerPanel
        branchSlug={branchSlug}
        hasProject={Boolean(project)}
        sourceLocale={project?.sourceLocale ?? settings.defaultSourceLocale}
        targetLocale={project?.targetLocale ?? settings.defaultTargetLocale}
        onNotify={notify}
        onProjectRefreshed={refreshAll}
        onDictionariesChanged={() => setDictRevision((r) => r + 1)}
      />
    ),
    renderConsistency: () => (
      <ConsistencyAndMatrixPanel
        branchSlug={branchSlug}
        hasProject={Boolean(project)}
        onNotify={notify}
        onDataChanged={async () => {
          await refreshAll();
          if (inspector) await actions.reloadInspector(inspector.unit.unitId);
        }}
      />
    ),
    renderBookPreview: () => (
      <BookPreviewPanel
        unit={inspector?.unit}
        liveTargetText={liveDraft && inspector && liveDraft.unitId === inspector.unit.unitId ? liveDraft.text : undefined}
        sourceLocaleCode={srcCode}
        targetLocaleCode={dstCode}
      />
    )
  };

  return (
    <div className="workbench-shell" onContextMenu={(e) => openContextMenu(e)}>
      <TopCommandStrip
        project={project} activeBranchSlug={branchSlug} viewMode={viewMode} perspective={perspective} isLoading={isLoading}
        showLeftRail={showLeftRail} showRightInspector={showRightInspector}
        onOpenPlugin={() => void handleOpenPlugin()}
        onPickProject={() => void handleOpenAny()}
        onQuickImportFile={() => void handleQuickImportFile()}
        onOpenBsaBrowser={() => setBsaModal({ open: true })}
        onBranchChange={(slug) => { setBranchSlug(slug); setPageOffset(0); setInspector(undefined); setSelectedIds(new Set()); }}
        onSyncBranches={async () => {
          if (!project || project.branches.length < 2) return;
          try {
            const src = project.branches.find((b) => b.branchSlug !== branchSlug)!;
            const dst = project.branches.find((b) => b.branchSlug === branchSlug)!;
            const res = await callRpc<{ copiedCount: number; project: ProjectSummaryDto }>('project.propagateBranches', { sourceBranchId: src.branchId, targetBranchId: dst.branchId });
            setProject(res.project); notify('success', `Synced ${res.copiedCount} identical translations from ${src.displayName}.`); await refreshGrid();
          } catch (e) { notify('error', errMsg(e)); }
        }}
        onOpenDataOpsModal={() => setDataOpsCfg({ open: true, tab: project ? 'replace' : 'workspace', pasteText: '' })}
        onOpenAiModal={() => setShowAiModal(true)}
        onRunQa={async () => {
          if (!project || !branchSlug) return;
          try {
            const res = await callRpc<{ checkedCount: number; errors: number; warnings: number }>('qa.runBranchCheck', { branchSlug });
            notify(res.errors > 0 ? 'warn' : 'success', `QA complete: ${res.checkedCount.toLocaleString()} checked (${res.errors} errors, ${res.warnings} warnings).`);
            await refreshGrid();
          } catch (e) { notify('error', errMsg(e)); }
        }}
        onOpenExportModal={() => setShowExportModal(true)}
        onToggleView={setViewMode}
        onChangePerspective={(nextPersp) => {
          setPerspective(nextPersp);
          setPerspectiveNonce((n) => n + 1);
          setShowLeftRail(nextPersp !== 'review-qa');
          setShowRightInspector(true);
          session.scheduleSave({ activePerspective: nextPersp });
        }}
        onPopoutInspector={() => openPopoutPanelWindow('context-inspector')}
        onToggleLeftRail={() => setShowLeftRail((v) => !v)}
        onToggleRightInspector={() => setShowRightInspector((v) => !v)}
        onResetDockLayout={() => {
          void session.resetLayout();
          setPerspective('fast-translation');
          setShowLeftRail(true);
          setShowRightInspector(true);
          setDockResetNonce((n) => n + 1);
          notify('info', 'Reset workspace dock layout.');
        }}
        onOpenSettings={() => setShowSettingsModal(true)}
        onOpenShortcuts={() => setShowShortcuts(true)}
        onToggleTheme={() => void updateSettings({ theme: isLightTheme ? 'dark' : 'paper' })}
      />

      <div className="workspace-body">
        {viewMode === 'guide' ? (
          <GuideTipsView
            showOnStartup={settings.showTutorialOnStartup}
            onToggleShowOnStartup={(v) => void updateSettings({ showTutorialOnStartup: v })}
            onStartWorking={() => setViewMode('strings')}
            onOpenSettings={() => setShowSettingsModal(true)}
          />
        ) : !project ? (
          <WelcomeHub
            recentProjects={recentProjects}
            onOpenPlugin={() => void handleOpenPlugin()}
            onOpenProject={() => void handleOpenAny()}
            onCreateEmptyWorkspace={() => setDataOpsCfg({ open: true, tab: 'workspace', pasteText: '' })}
            onOpenGuide={() => setViewMode('guide')}
            onOpenRecent={async (path) => {
              try {
                applyLoadedState(await callRpc<InitialStateResult>('project.openPath', { path }), true);
                notify('success', 'Opened recent workspace.');
              } catch (e) { notify('error', errMsg(e)); }
            }}
            onRemoveRecent={async (path) => {
              try { setRecentProjects(await callRpc<RecentProjectEntry[]>('project.removeRecent', { path })); }
              catch (e) { notify('error', errMsg(e)); }
            }}
          />
        ) : viewMode === 'assets' ? (
          <AssetChecklistView
            assets={assets} sourceLocaleCode={srcCode} targetLocaleCode={dstCode}
            onCreateAsset={async (task) => {
              try {
                setAssets(await callRpc<AssetTaskDto[]>('assets.create', { branchSlug, ...task }));
                notify('success', `Added texture task: ${task.relativeAssetPath}`);
              } catch (e) { notify('error', errMsg(e)); }
            }}
            onSaveAsset={async (task) => {
              try {
                setAssets(await callRpc<AssetTaskDto[]>('assets.update', { branchSlug, ...task }));
                notify('success', `Saved texture task: ${task.relativeAssetPath}`);
              } catch (e) { notify('error', errMsg(e)); }
            }}
          />
        ) : (
          <DockPanelProvider value={dockRenderers}>
            <WorkbenchDockHost
              key={project.projectId}
              projectId={project.projectId}
              initialLayout={initialSession?.dockviewLayout}
              perspective={perspective}
              perspectiveNonce={perspectiveNonce}
              showLeftRail={showLeftRail}
              showRightInspector={showRightInspector}
              resetNonce={dockResetNonce}
              focusPanelRequest={focusPanelReq}
              onLayoutChange={(layout) => session.scheduleSave({ dockviewLayout: layout })}
              onSyncPaneVisibility={(l, r) => { setShowLeftRail(l); setShowRightInspector(r); }}
            />
          </DockPanelProvider>
        )}
      </div>

      <ToastStack toasts={toasts} onDismiss={dismiss} />

      <WorkbenchContextMenu
        menu={contextMenu} selectedCount={selectedIds.size} onClose={() => setContextMenu(null)}
        onSearchSelection={(t) => { setSearchQuery(t); setSearchScope('all'); setPageOffset(0); setSearchTick((x) => x + 1); }}
        onCopySourceAsFinal={(u) => void actions.copySourceApproveUnits([u])}
        onStartInlineEdit={(u) => { void actions.reloadInspector(u.unitId); setInlineEditTrigger({ unitId: u.unitId, nonce: Date.now() }); }}
        onPropagateFromUnit={(u) => void actions.propagateSameSource(u.unitId)}
        onFillDownSelected={() => void actions.fillDown()}
        onCopyRowsTsv={(u) => void actions.copyRowsTsv(u)}
        onPasteTsv={() => void actions.pasteFromClipboard()}
        onToggleMcpQueue={(u) => void handleSetMcpQueue([u.unitId], !u.queuedForMcp)}
        onCopyMcpRef={(u) => handleCopyMcpRef([u])}
      />

      {quickSetup.open && (
        <QuickPluginSetupModal
          initialPluginPath={quickSetup.pluginPath}
          initialSuggestedLocProjPath={quickSetup.suggestedLocProjPath}
          defaultSourceLocale={settings.defaultSourceLocale}
          defaultTargetLocale={settings.defaultTargetLocale}
          onClose={() => setQuickSetup({ open: false })}
          onCreated={(state, summary) => {
            setQuickSetup({ open: false });
            applyLoadedState(state, true);
            notify('success', summary);
          }}
        />
      )}

      {dataOpsCfg.open && (
        <DataOperationsModal
          branchSlug={branchSlug} project={project} glossary={glossary} selectedIds={Array.from(selectedIds)} activeFilter={activeFilter}
          initialTab={dataOpsCfg.tab} initialPasteText={dataOpsCfg.pasteText}
          onClose={() => setDataOpsCfg({ open: false, tab: 'replace', pasteText: '' })}
          onGlossaryUpdated={setGlossary}
          onDataChanged={async (msg, projChanged, openedNew) => {
            notify('success', msg);
            if (projChanged) await refreshMeta(Boolean(openedNew));
            await refreshGrid();
            if (inspector) await actions.reloadInspector(inspector.unit.unitId);
          }}
        />
      )}

      {showAiModal && project && (
        <AiConnectionModal
          branchSlug={branchSlug}
          sourceLocale={project.sourceLocale}
          targetLocale={project.targetLocale}
          availableRecordSigs={Object.keys(page.recordCounts ?? {}).sort()}
          queuedMcpCount={page.queuedMcpCount ?? 0}
          onNotify={notify}
          onClose={() => setShowAiModal(false)}
          onPreflight={(cfg) => callRpc<AiPreflightEstimate>('ai.preflightEstimate', cfg)}
          onStartBatch={async (cfg) => {
            const res = await callRpc<{ jobId: string; candidatesStored: number }>('ai.startBatch', cfg);
            notify('success', `AI Job ${res.jobId} stored ${res.candidatesStored} candidates for human review.`);
            await refreshGrid();
            if (inspector) await actions.reloadInspector(inspector.unit.unitId);
          }}
        />
      )}

      {showExportModal && project && (
        <ExportPackageModal
          branchSlug={branchSlug}
          approvedUnits={activeBranch?.approvedUnits ?? 0}
          translatedUnits={activeBranch?.translatedUnits ?? 0}
          onClose={() => setShowExportModal(false)}
          onExport={async (profile, outputDir) => {
            const res = await callRpc<ExportBuildResultDto>('export.buildPackage', { branchSlug, profile, outputDir });
            notify('success', `Exported ${res.exportedCount.toLocaleString()} entries to ${res.outputDir}`);
            return res;
          }}
        />
      )}

      {showSettingsModal && (
        <SettingsModal
          settings={settings}
          onUpdate={updateSettings}
          onReset={resetSettings}
          onNotify={notify}
          onClose={() => setShowSettingsModal(false)}
        />
      )}

      {bsaModal.open && project && (
        <BsaBrowserModal
          branchSlug={branchSlug}
          initialArchivePath={bsaModal.archivePath}
          onNotify={notify}
          onImported={refreshAll}
          onClose={() => setBsaModal({ open: false })}
        />
      )}

      {showShortcuts && <ShortcutsModal onClose={() => setShowShortcuts(false)} />}
    </div>
  );
}
