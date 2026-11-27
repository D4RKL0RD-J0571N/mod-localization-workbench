import { useCallback, useEffect, useMemo, useState } from 'react';
import { callRpc, subscribeNotifications } from './rpc/bridge';
import type {
  AiPreflightEstimate, AssetTaskDto, GlossaryTermDto, HitlState, InitialStateResult,
  PexSafetyTier, ProjectSummaryDto, QaSeverity, SearchMode, SearchScope,
  TargetPresenceFilter, TranslationUnitRowDto, UnitContextInspectorDto,
  UnitPageResult, UnitQueryFilter, UpstreamDiffStatus
} from './types/workbench';
import { TopCommandStrip } from './components/TopCommandStrip';
import { LeftFilterRail } from './components/LeftFilterRail';
import { VirtualizedUnitGrid } from './components/VirtualizedUnitGrid';
import { ProtectedTagEditor } from './components/ProtectedTagEditor';
import { RightInspectorPane } from './components/RightInspectorPane';
import { AssetChecklistView } from './components/AssetChecklistView';
import { DataOperationsModal } from './components/DataOperationsModal';
import { AiConnectionModal, ExportPackageModal } from './components/Modals';

/** Root workbench shell coordinating project state, filters, virtual grid, protected editor, and RPC modals. */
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
  const [showDataOpsModal, setShowDataOpsModal] = useState(false);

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
    try {
      const state = await callRpc<InitialStateResult>('app.getInitialState');
      applyLoadedState(state, switchToPrimary);
    } catch (err) {
      setStatusBanner(err instanceof Error ? err.message : String(err));
    }
  }, [applyLoadedState]);

  useEffect(() => { void refreshMeta(true); }, []); // initial open only

  const activeFilter: UnitQueryFilter = useMemo(() => ({
    branchSlug,
    offset: pageOffset,
    limit: pageSize,
    hitlStates: selectedState === 'all' ? null : [selectedState],
    diffStatuses: selectedDiff === 'all' ? null : [selectedDiff],
    qaSeverities: selectedQa === 'all' ? null : [selectedQa],
    recordSigs: selectedRecordSig ? [selectedRecordSig] : null,
    containerPath: selectedContainer || null,
    searchQuery: searchQuery || null,
    sortField,
    sortDirection,
    searchMode,
    searchScope,
    caseSensitive,
    targetPresence,
    pexSafetyTiers: selectedPexTier === 'all' ? null : [selectedPexTier]
  }), [branchSlug, pageOffset, pageSize, selectedState, selectedDiff, selectedQa, selectedRecordSig, selectedContainer, searchQuery, sortField, sortDirection, searchMode, searchScope, caseSensitive, targetPresence, selectedPexTier]);

  const refreshGrid = useCallback(async () => {
    if (!project || !branchSlug) return;
    setIsLoading(true);
    try {
      const res = await callRpc<UnitPageResult>('units.queryPage', activeFilter as unknown as Record<string, unknown>);
      setPage(res);
    } catch (err) {
      setStatusBanner(err instanceof Error ? err.message : String(err));
    } finally {
      setIsLoading(false);
    }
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

  const selectUnit = async (unit: TranslationUnitRowDto) => {
    try {
      setInspector(await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId: unit.unitId }));
    } catch (err) { setStatusBanner(err instanceof Error ? err.message : String(err)); }
  };

  const handleSave = async (unitId: number, targetText: string, reviewerComment: string, approve: boolean, advanceNext = false) => {
    try {
      await callRpc('units.saveEdit', { branchSlug, unitId, targetText, reviewerComment, approve });
      await Promise.all([refreshGrid(), refreshMeta(false)]);
      if (advanceNext) {
        const idx = page.rows.findIndex((r) => r.unitId === unitId);
        const nextRow = idx >= 0 && idx + 1 < page.rows.length ? page.rows[idx + 1] : undefined;
        if (nextRow) { await selectUnit(nextRow); return; }
      }
      setInspector(await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId }));
    } catch (err) { setStatusBanner(err instanceof Error ? err.message : String(err)); }
  };

  const handleSetState = async (unitId: number, hitlState: HitlState) => {
    try {
      await callRpc('units.setHitlState', { branchSlug, unitId, hitlState });
      await Promise.all([refreshGrid(), refreshMeta(false)]);
      setInspector(await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId }));
    } catch (err) { setStatusBanner(err instanceof Error ? err.message : String(err)); }
  };

  const activeFilterCount = [selectedState !== 'all', selectedDiff !== 'all', selectedQa !== 'all', Boolean(selectedRecordSig), Boolean(selectedContainer), targetPresence !== 'all', selectedPexTier !== 'all', Boolean(searchQuery)].filter(Boolean).length;
  const resetFilters = () => {
    setSelectedState('all'); setSelectedDiff('all'); setSelectedQa('all'); setSelectedRecordSig('');
    setSelectedContainer(''); setTargetPresence('all'); setSelectedPexTier('all'); setSearchQuery(''); setPageOffset(0);
  };

  return (
    <div className="workbench-shell">
      <TopCommandStrip
        project={project}
        activeBranchSlug={branchSlug}
        viewMode={viewMode}
        theme={theme}
        isLoading={isLoading}
        onPickProject={async () => applyLoadedState(await callRpc<InitialStateResult>('project.pickAndOpen'), true)}
        onBranchChange={(slug) => { setBranchSlug(slug); setPageOffset(0); setInspector(undefined); setSelectedIds(new Set()); }}
        onSyncBranches={async () => {
          if (!project || project.branches.length < 2) return;
          const src = project.branches.find((b) => b.branchSlug !== branchSlug)!;
          const dst = project.branches.find((b) => b.branchSlug === branchSlug)!;
          const res = await callRpc<{ copiedCount: number; project: ProjectSummaryDto }>('project.propagateBranches', { sourceBranchId: src.branchId, targetBranchId: dst.branchId });
          setProject(res.project);
          setStatusBanner(`Synced ${res.copiedCount} identical translations from ${src.displayName}.`);
          await refreshGrid();
        }}
        onOpenDataOpsModal={() => setShowDataOpsModal(true)}
        onOpenAiModal={() => setShowAiModal(true)}
        onRunQa={async () => {
          const res = await callRpc<{ checkedCount: number; errors: number; warnings: number }>('qa.runBranchCheck', { branchSlug });
          setStatusBanner(`QA complete: ${res.checkedCount} checked (${res.errors} errors, ${res.warnings} warnings).`);
          await refreshGrid();
        }}
        onOpenExportModal={() => setShowExportModal(true)}
        onToggleView={setViewMode}
        onToggleTheme={() => setTheme((t) => (t === 'dark' ? 'paper' : 'dark'))}
      />

      {statusBanner && (
        <div style={{ padding: '4px 12px', background: 'var(--bg-elevated)', borderBottom: '1px solid var(--border)', fontSize: 12, display: 'flex', justifyContent: 'space-between' }}>
          <span>{statusBanner}</span>
          <button className="btn btn-sm" onClick={() => setStatusBanner('')}>Dismiss</button>
        </div>
      )}

      <div className="workspace-body">
        {viewMode === 'assets' ? (
          <AssetChecklistView
            assets={assets}
            onSaveAsset={async (task) => {
              setAssets(await callRpc<AssetTaskDto[]>('assets.update', { branchSlug, ...task }));
              setStatusBanner(`Saved asset task: ${task.relativeAssetPath}`);
            }}
          />
        ) : (
          <>
            <LeftFilterRail
              containers={project?.branches.find((b) => b.branchSlug === branchSlug)?.containers ?? []}
              stateCounts={page.stateCounts}
              diffCounts={page.diffCounts}
              qaCounts={page.qaCounts}
              recordCounts={page.recordCounts ?? {}}
              selectedState={selectedState}
              selectedDiff={selectedDiff}
              selectedQa={selectedQa}
              selectedRecordSig={selectedRecordSig}
              selectedContainer={selectedContainer}
              targetPresence={targetPresence}
              selectedPexTier={selectedPexTier}
              activeFilterCount={activeFilterCount}
              onSelectState={(v) => { setSelectedState(v); setPageOffset(0); }}
              onSelectDiff={(v) => { setSelectedDiff(v); setPageOffset(0); }}
              onSelectQa={(v) => { setSelectedQa(v); setPageOffset(0); }}
              onSelectRecordSig={(v) => { setSelectedRecordSig(v); setPageOffset(0); }}
              onSelectContainer={(v) => { setSelectedContainer(v); setPageOffset(0); }}
              onSelectTargetPresence={(v) => { setTargetPresence(v); setPageOffset(0); }}
              onSelectPexTier={(v) => { setSelectedPexTier(v); setPageOffset(0); }}
              onResetFilters={resetFilters}
            />

            <main className="center-pane">
              <VirtualizedUnitGrid
                rows={page.rows}
                totalMatched={page.totalMatched}
                selectedUnitId={inspector?.unit.unitId}
                selectedIds={selectedIds}
                searchQuery={searchQuery}
                searchMode={searchMode}
                searchScope={searchScope}
                caseSensitive={caseSensitive}
                sortField={sortField}
                sortDirection={sortDirection}
                pageOffset={pageOffset}
                pageSize={pageSize}
                onSearchChange={(q) => { setSearchQuery(q); setPageOffset(0); }}
                onExecuteSearch={() => { setPageOffset(0); setSearchTick((t) => t + 1); }}
                onSearchModeChange={(m) => { setSearchMode(m); setPageOffset(0); }}
                onSearchScopeChange={(s) => { setSearchScope(s); setPageOffset(0); }}
                onToggleCaseSensitive={() => { setCaseSensitive((c) => !c); setPageOffset(0); }}
                onToggleSort={(f) => { setSortDirection((d) => (sortField === f && d === 'ASC' ? 'DESC' : 'ASC')); setSortField(f); setPageOffset(0); }}
                onSelectUnit={selectUnit}
                onToggleCheck={(id) => setSelectedIds((prev) => { const n = new Set(prev); if (n.has(id)) n.delete(id); else n.add(id); return n; })}
                onToggleCheckPage={() => setSelectedIds((prev) => {
                  const n = new Set(prev);
                  const all = page.rows.every((r) => n.has(r.unitId));
                  page.rows.forEach((r) => (all ? n.delete(r.unitId) : n.add(r.unitId)));
                  return n;
                })}
                onClearSelection={() => setSelectedIds(new Set())}
                onOpenDataOps={() => setShowDataOpsModal(true)}
                onPageChange={setPageOffset}
                onPageSizeChange={(sz) => { setPageSize(sz); setPageOffset(0); }}
              />
              <ProtectedTagEditor unit={inspector?.unit} onSave={handleSave} onSetState={handleSetState} />
            </main>

            <RightInspectorPane
              inspector={inspector}
              onApplyTm={(unitId, text) => handleSave(unitId, text, inspector?.unit.reviewerComment ?? '', false)}
              onResolveCandidate={async (candidateId, accept, approve) => {
                await callRpc('ai.resolveCandidate', { branchSlug, candidateId, accept, approveImmediately: approve });
                if (inspector) setInspector(await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId: inspector.unit.unitId }));
                await Promise.all([refreshGrid(), refreshMeta(false)]);
              }}
            />
          </>
        )}
      </div>

      {showDataOpsModal && (
        <DataOperationsModal
          branchSlug={branchSlug}
          project={project}
          glossary={glossary}
          selectedIds={Array.from(selectedIds)}
          activeFilter={activeFilter}
          onClose={() => setShowDataOpsModal(false)}
          onGlossaryUpdated={setGlossary}
          onDataChanged={async (msg, projChanged, openedNew) => {
            setStatusBanner(msg);
            if (projChanged) await refreshMeta(Boolean(openedNew));
            await refreshGrid();
            if (inspector) setInspector(await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId: inspector.unit.unitId }));
          }}
        />
      )}

      {showAiModal && (
        <AiConnectionModal
          branchSlug={branchSlug}
          onClose={() => setShowAiModal(false)}
          onPreflight={(cfg) => callRpc<AiPreflightEstimate>('ai.preflightEstimate', cfg)}
          onStartBatch={async (cfg) => {
            const res = await callRpc<{ jobId: string; candidatesStored: number }>('ai.startBatch', cfg);
            setStatusBanner(`AI Job ${res.jobId} stored ${res.candidatesStored} candidates for human review.`);
            await refreshGrid();
            if (inspector) setInspector(await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId: inspector.unit.unitId }));
          }}
        />
      )}

      {showExportModal && (
        <ExportPackageModal
          branchSlug={branchSlug}
          onClose={() => setShowExportModal(false)}
          onExport={async (profile, outputDir) => {
            await callRpc('export.buildPackage', { branchSlug, profile, outputDir });
            setStatusBanner(`Exported ${profile} build to ${outputDir}`);
          }}
        />
      )}
    </div>
  );
}
