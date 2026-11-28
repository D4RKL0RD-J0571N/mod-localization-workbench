import { useCallback, useEffect, useMemo, useState } from 'react';
import { callRpc, subscribeNotifications } from './rpc/bridge';
import type {
  AiPreflightEstimate, AssetTaskDto, ContextMenuState, GlossaryTermDto, HitlState,
  InitialStateResult, PexSafetyTier, ProjectSummaryDto, QaSeverity, SearchMode,
  SearchScope, TargetPresenceFilter, TranslationUnitRowDto, UnitContextInspectorDto,
  UnitPageResult, UnitQueryFilter, UpstreamDiffStatus
} from './types/workbench';
import { useWorkbenchActions } from './hooks/useWorkbenchActions';
import { TopCommandStrip } from './components/TopCommandStrip';
import { LeftFilterRail } from './components/LeftFilterRail';
import { VirtualizedUnitGrid } from './components/VirtualizedUnitGrid';
import { ProtectedTagEditor } from './components/ProtectedTagEditor';
import { RightInspectorPane } from './components/RightInspectorPane';
import { AssetChecklistView } from './components/AssetChecklistView';
import { DataOperationsModal } from './components/DataOperationsModal';
import { AiConnectionModal, ExportPackageModal } from './components/Modals';
import { WorkbenchContextMenu } from './components/WorkbenchContextMenu';

/** Root workbench shell coordinating project state, spreadsheet grid, protected editor, and RPC modals. */
export function App() {
  const [theme, setTheme] = useState<'dark' | 'paper'>('dark');
  const [project, setProject] = useState<ProjectSummaryDto | undefined>();
  const [glossary, setGlossary] = useState<GlossaryTermDto[]>([]);
  const [branchSlug, setBranchSlug] = useState('');
  const [viewMode, setViewMode] = useState<'strings' | 'assets'>('strings');
  const [statusBanner, setStatusBanner] = useState('');
  const [isLoading, setIsLoading] = useState(false);

  const [selectedState, setSelectedState] = useState<HitlState | 'all'>('all');
  const [selectedDiff, setSelectedDiff] = useState<UpstreamDiffStatus | 'all'>('all');
  const [selectedQa, setSelectedQa] = useState<QaSeverity | 'all'>('all');
  const [selectedRecordSig, setSelectedRecordSig] = useState('');
  const [selectedContainer, setSelectedContainer] = useState('');
  const [targetPresence, setTargetPresence] = useState<TargetPresenceFilter>('all');
  const [selectedPexTier, setSelectedPexTier] = useState<PexSafetyTier | 'all'>('all');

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
  const [pageSize, setPageSize] = useState(200);
  const [searchTick, setSearchTick] = useState(0);

  const [selectedIds, setSelectedIds] = useState<Set<number>>(new Set());
  const [page, setPage] = useState<UnitPageResult>({ totalMatched: 0, rows: [], stateCounts: {}, diffCounts: {}, qaCounts: {}, recordCounts: {} });
  const [inspector, setInspector] = useState<UnitContextInspectorDto | undefined>();
  const [assets, setAssets] = useState<AssetTaskDto[]>([]);
  const [showAiModal, setShowAiModal] = useState(false);
  const [showExportModal, setShowExportModal] = useState(false);
  const [dataOpsCfg, setDataOpsCfg] = useState<{ open: boolean; tab: 'replace' | 'clean' | 'spreadsheet' | 'workspace' | 'glossary'; pasteText: string }>({ open: false, tab: 'replace', pasteText: '' });
  const [inlineEditTrigger, setInlineEditTrigger] = useState<{ unitId: number; nonce: number } | null>(null);
  const [contextMenu, setContextMenu] = useState<ContextMenuState | null>(null);

  useEffect(() => { document.documentElement.setAttribute('data-theme', theme); }, [theme]);

  const applyLoadedState = useCallback((state: InitialStateResult, switchToPrimary: boolean) => {
    if (!state.hasProject || !state.project) return;
    setProject(state.project);
    if (state.glossary) setGlossary(state.glossary);
    const exists = state.project.branches.some((b) => b.branchSlug === branchSlug);
    if (switchToPrimary || !exists) {
      const primary = state.project.branches.find((b) => b.isPrimary) ?? state.project.branches[0];
      if (primary) setBranchSlug(primary.branchSlug);
      setInspector(undefined);
      setSelectedIds(new Set());
      setPageOffset(0);
    }
  }, [branchSlug]);

  const refreshMeta = useCallback(async (switchToPrimary = false) => {
    try { applyLoadedState(await callRpc<InitialStateResult>('app.getInitialState'), switchToPrimary); }
    catch (err) { setStatusBanner(err instanceof Error ? err.message : String(err)); }
  }, [applyLoadedState]);

  useEffect(() => { void refreshMeta(true); }, []); // initial open only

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
    sourceFilter: sourceFilter || null, targetFilter: targetFilter || null
  }), [branchSlug, pageOffset, pageSize, selectedState, selectedDiff, selectedQa, selectedRecordSig, selectedContainer, searchQuery, sortField, sortDirection, searchMode, searchScope, caseSensitive, targetPresence, selectedPexTier, identityFilter, recordFilter, sourceFilter, targetFilter]);

  const refreshGrid = useCallback(async () => {
    if (!project || !branchSlug) return;
    setIsLoading(true);
    try { setPage(await callRpc<UnitPageResult>('units.queryPage', activeFilter as unknown as Record<string, unknown>)); }
    catch (err) { setStatusBanner(err instanceof Error ? err.message : String(err)); }
    finally { setIsLoading(false); }
  }, [project, branchSlug, activeFilter, searchTick]);

  useEffect(() => { void refreshGrid(); }, [refreshGrid]);
  useEffect(() => {
    if (project && branchSlug && viewMode === 'assets') {
      void callRpc<AssetTaskDto[]>('assets.list', { branchSlug }).then(setAssets).catch((e) => setStatusBanner(String(e)));
    }
  }, [project, branchSlug, viewMode]);

  useEffect(() => subscribeNotifications((method, params) => {
    if (method === 'ai.progress') {
      const p = params as { completedBatches: number; totalBatches: number; candidatesCreated: number };
      setStatusBanner(`AI Batch: ${p.completedBatches}/${p.totalBatches} batches · ${p.candidatesCreated} candidates`);
    }
  }), []);

  const refreshAll = useCallback(async () => { await Promise.all([refreshGrid(), refreshMeta(false)]); }, [refreshGrid, refreshMeta]);
  const actions = useWorkbenchActions({
    branchSlug, selectedIds, rows: page.rows, setInspector, setStatusBanner, refreshAll,
    openPasteModal: (pasteText) => setDataOpsCfg({ open: true, tab: 'spreadsheet', pasteText })
  });

  const openContextMenu = (e: React.MouseEvent, unit?: TranslationUnitRowDto) => {
    const target = e.target as HTMLElement;
    if (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA') return;
    e.preventDefault();
    setContextMenu({ x: e.clientX, y: e.clientY, selectedText: window.getSelection()?.toString().trim() ?? '', unit });
  };

  const activeFilterCount = [selectedState !== 'all', selectedDiff !== 'all', selectedQa !== 'all', Boolean(selectedRecordSig), Boolean(selectedContainer), targetPresence !== 'all', selectedPexTier !== 'all', Boolean(searchQuery), Boolean(identityFilter), Boolean(recordFilter), Boolean(sourceFilter), Boolean(targetFilter)].filter(Boolean).length;
  const resetFilters = () => {
    setSelectedState('all'); setSelectedDiff('all'); setSelectedQa('all'); setSelectedRecordSig('');
    setSelectedContainer(''); setTargetPresence('all'); setSelectedPexTier('all'); setSearchQuery('');
    setIdentityFilter(''); setRecordFilter(''); setSourceFilter(''); setTargetFilter(''); setPageOffset(0);
  };

  return (
    <div className="workbench-shell" onContextMenu={(e) => openContextMenu(e)}>
      <TopCommandStrip
        project={project} activeBranchSlug={branchSlug} viewMode={viewMode} theme={theme} isLoading={isLoading}
        onPickProject={async () => applyLoadedState(await callRpc<InitialStateResult>('project.pickAndOpen'), true)}
        onBranchChange={(slug) => { setBranchSlug(slug); setPageOffset(0); setInspector(undefined); setSelectedIds(new Set()); }}
        onSyncBranches={async () => {
          if (!project || project.branches.length < 2) return;
          const src = project.branches.find((b) => b.branchSlug !== branchSlug)!;
          const dst = project.branches.find((b) => b.branchSlug === branchSlug)!;
          const res = await callRpc<{ copiedCount: number; project: ProjectSummaryDto }>('project.propagateBranches', { sourceBranchId: src.branchId, targetBranchId: dst.branchId });
          setProject(res.project); setStatusBanner(`Synced ${res.copiedCount} identical translations from ${src.displayName}.`); await refreshGrid();
        }}
        onOpenDataOpsModal={() => setDataOpsCfg({ open: true, tab: 'replace', pasteText: '' })}
        onOpenAiModal={() => setShowAiModal(true)}
        onRunQa={async () => {
          const res = await callRpc<{ checkedCount: number; errors: number; warnings: number }>('qa.runBranchCheck', { branchSlug });
          setStatusBanner(`QA complete: ${res.checkedCount} checked (${res.errors} errors, ${res.warnings} warnings).`); await refreshGrid();
        }}
        onOpenExportModal={() => setShowExportModal(true)}
        onToggleView={setViewMode}
        onToggleTheme={() => setTheme((t) => (t === 'dark' ? 'paper' : 'dark'))}
      />

      {statusBanner && (
        <div style={{ padding: '4px 12px', background: 'var(--bg-elevated)', borderBottom: '1px solid var(--border)', fontSize: 12, display: 'flex', justifyContent: 'space-between' }}>
          <span className="grid-cell-selectable">{statusBanner}</span>
          <button type="button" className="btn btn-sm" onClick={() => setStatusBanner('')}>Dismiss</button>
        </div>
      )}

      <div className="workspace-body">
        {viewMode === 'assets' ? (
          <AssetChecklistView assets={assets} onSaveAsset={async (task) => {
            setAssets(await callRpc<AssetTaskDto[]>('assets.update', { branchSlug, ...task }));
            setStatusBanner(`Saved asset task: ${task.relativeAssetPath}`);
          }} />
        ) : (
          <>
            <LeftFilterRail
              containers={project?.branches.find((b) => b.branchSlug === branchSlug)?.containers ?? []}
              stateCounts={page.stateCounts} diffCounts={page.diffCounts} qaCounts={page.qaCounts} recordCounts={page.recordCounts ?? {}}
              selectedState={selectedState} selectedDiff={selectedDiff} selectedQa={selectedQa} selectedRecordSig={selectedRecordSig}
              selectedContainer={selectedContainer} targetPresence={targetPresence} selectedPexTier={selectedPexTier} activeFilterCount={activeFilterCount}
              onSelectState={(v) => { setSelectedState(v); setPageOffset(0); }} onSelectDiff={(v) => { setSelectedDiff(v); setPageOffset(0); }}
              onSelectQa={(v) => { setSelectedQa(v); setPageOffset(0); }} onSelectRecordSig={(v) => { setSelectedRecordSig(v); setPageOffset(0); }}
              onSelectContainer={(v) => { setSelectedContainer(v); setPageOffset(0); }} onSelectTargetPresence={(v) => { setTargetPresence(v); setPageOffset(0); }}
              onSelectPexTier={(v) => { setSelectedPexTier(v); setPageOffset(0); }} onResetFilters={resetFilters}
            />
            <main className="center-pane">
              <VirtualizedUnitGrid
                rows={page.rows} totalMatched={page.totalMatched} selectedUnitId={inspector?.unit.unitId} selectedIds={selectedIds}
                inlineEditTrigger={inlineEditTrigger}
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
                onOpenDataOps={() => setDataOpsCfg({ open: true, tab: 'replace', pasteText: '' })}
                onInlineSave={(u, txt, app) => actions.saveUnit(u.unitId, txt, u.reviewerComment, app)}
                onCopySourceApprove={actions.copySourceApproveUnits}
                onPropagateSameSource={() => actions.propagateSameSource(inspector?.unit.unitId)}
                onFillDown={actions.fillDown}
                onCopyRowsTsv={actions.copyRowsTsv}
                onPasteTsv={actions.pasteFromClipboard}
                onUndo={actions.undoLast}
                onRowContextMenu={(u, e) => { e.stopPropagation(); openContextMenu(e, u); }}
                onPageChange={setPageOffset}
                onPageSizeChange={(sz) => { setPageSize(sz); setPageOffset(0); }}
              />
              <ProtectedTagEditor unit={inspector?.unit} onSave={actions.saveUnit} onSetState={actions.setHitlState} />
            </main>
            <RightInspectorPane
              inspector={inspector}
              onApplyTm={(unitId, text) => actions.saveUnit(unitId, text, inspector?.unit.reviewerComment ?? '', false)}
              onResolveCandidate={async (candidateId, accept, approve) => {
                await callRpc('ai.resolveCandidate', { branchSlug, candidateId, accept, approveImmediately: approve });
                if (inspector) await actions.reloadInspector(inspector.unit.unitId);
                await refreshAll();
              }}
            />
          </>
        )}
      </div>

      <WorkbenchContextMenu
        menu={contextMenu} selectedCount={selectedIds.size} onClose={() => setContextMenu(null)}
        onSearchSelection={(t) => { setSearchQuery(t); setSearchScope('all'); setPageOffset(0); setSearchTick((x) => x + 1); }}
        onCopySourceAsFinal={(u) => void actions.copySourceApproveUnits([u])}
        onStartInlineEdit={(u) => { void actions.reloadInspector(u.unitId); setInlineEditTrigger({ unitId: u.unitId, nonce: Date.now() }); }}
        onPropagateFromUnit={(u) => void actions.propagateSameSource(u.unitId)}
        onFillDownSelected={() => void actions.fillDown()}
        onCopyRowsTsv={(u) => void actions.copyRowsTsv(u)}
        onPasteTsv={() => void actions.pasteFromClipboard()}
      />

      {dataOpsCfg.open && (
        <DataOperationsModal
          branchSlug={branchSlug} project={project} glossary={glossary} selectedIds={Array.from(selectedIds)} activeFilter={activeFilter}
          initialTab={dataOpsCfg.tab} initialPasteText={dataOpsCfg.pasteText}
          onClose={() => setDataOpsCfg({ open: false, tab: 'replace', pasteText: '' })}
          onGlossaryUpdated={setGlossary}
          onDataChanged={async (msg, projChanged, openedNew) => {
            setStatusBanner(msg);
            if (projChanged) await refreshMeta(Boolean(openedNew));
            await refreshGrid();
            if (inspector) await actions.reloadInspector(inspector.unit.unitId);
          }}
        />
      )}

      {showAiModal && (
        <AiConnectionModal
          branchSlug={branchSlug} onClose={() => setShowAiModal(false)}
          onPreflight={(cfg) => callRpc<AiPreflightEstimate>('ai.preflightEstimate', cfg)}
          onStartBatch={async (cfg) => {
            const res = await callRpc<{ jobId: string; candidatesStored: number }>('ai.startBatch', cfg);
            setStatusBanner(`AI Job ${res.jobId} stored ${res.candidatesStored} candidates for human review.`);
            await refreshGrid();
            if (inspector) await actions.reloadInspector(inspector.unit.unitId);
          }}
        />
      )}

      {showExportModal && (
        <ExportPackageModal
          branchSlug={branchSlug} onClose={() => setShowExportModal(false)}
          onExport={async (profile, outputDir) => {
            await callRpc('export.buildPackage', { branchSlug, profile, outputDir });
            setStatusBanner(`Exported ${profile} build to ${outputDir}`);
          }}
        />
      )}
    </div>
  );
}
