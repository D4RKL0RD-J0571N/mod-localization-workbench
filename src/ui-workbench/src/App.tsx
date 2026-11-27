import { useCallback, useEffect, useState } from 'react';
import { callRpc, subscribeNotifications } from './rpc/bridge';
import type {
  AiPreflightEstimate,
  AssetTaskDto,
  HitlState,
  InitialStateResult,
  ProjectSummaryDto,
  QaSeverity,
  TranslationUnitRowDto,
  UnitContextInspectorDto,
  UnitPageResult,
  UpstreamDiffStatus
} from './types/workbench';
import { TopCommandStrip } from './components/TopCommandStrip';
import { LeftFilterRail } from './components/LeftFilterRail';
import { VirtualizedUnitGrid } from './components/VirtualizedUnitGrid';
import { ProtectedTagEditor } from './components/ProtectedTagEditor';
import { RightInspectorPane } from './components/RightInspectorPane';
import { AssetChecklistView } from './components/AssetChecklistView';
import { AiPreflightModal, ExportPackageModal } from './components/Modals';

const PAGE_SIZE = 200;

export function App() {
  const [theme, setTheme] = useState<'dark' | 'paper'>('dark');
  const [project, setProject] = useState<ProjectSummaryDto | undefined>();
  const [branchSlug, setBranchSlug] = useState('2.0.2beta');
  const [viewMode, setViewMode] = useState<'strings' | 'assets'>('strings');
  const [statusBanner, setStatusBanner] = useState('');

  const [selectedState, setSelectedState] = useState<HitlState | 'all'>('all');
  const [selectedDiff, setSelectedDiff] = useState<UpstreamDiffStatus | 'all'>('all');
  const [selectedQa, setSelectedQa] = useState<QaSeverity | 'all'>('all');
  const [selectedRecordSig, setSelectedRecordSig] = useState('');
  const [selectedContainer, setSelectedContainer] = useState('');
  const [searchQuery, setSearchQuery] = useState('');
  const [pageOffset, setPageOffset] = useState(0);

  const [page, setPage] = useState<UnitPageResult>({ totalMatched: 0, rows: [], stateCounts: {}, diffCounts: {}, qaCounts: {} });
  const [inspector, setInspector] = useState<UnitContextInspectorDto | undefined>();
  const [assets, setAssets] = useState<AssetTaskDto[]>([]);
  const [showAiModal, setShowAiModal] = useState(false);
  const [showExportModal, setShowExportModal] = useState(false);

  useEffect(() => {
    document.documentElement.setAttribute('data-theme', theme);
  }, [theme]);

  const loadInitial = useCallback(async () => {
    try {
      const state = await callRpc<InitialStateResult>('app.getInitialState');
      if (state.hasProject && state.project) {
        setProject(state.project);
        const primary = state.project.branches.find((b) => b.isPrimary) ?? state.project.branches[0];
        if (primary) setBranchSlug(primary.branchSlug);
      }
    } catch (err) {
      setStatusBanner(err instanceof Error ? err.message : String(err));
    }
  }, []);

  const refreshGrid = useCallback(async () => {
    if (!project) return;
    const res = await callRpc<UnitPageResult>('units.queryPage', {
      branchSlug,
      offset: pageOffset,
      limit: PAGE_SIZE,
      hitlStates: selectedState === 'all' ? null : [selectedState],
      diffStatuses: selectedDiff === 'all' ? null : [selectedDiff],
      qaSeverities: selectedQa === 'all' ? null : [selectedQa],
      recordSigs: selectedRecordSig ? [selectedRecordSig] : null,
      containerPath: selectedContainer || null,
      searchQuery: searchQuery || null
    });
    setPage(res);
  }, [project, branchSlug, pageOffset, selectedState, selectedDiff, selectedQa, selectedRecordSig, selectedContainer, searchQuery]);

  useEffect(() => { void loadInitial(); }, [loadInitial]);
  useEffect(() => { void refreshGrid(); }, [refreshGrid]);
  useEffect(() => {
    if (project && viewMode === 'assets') {
      void callRpc<AssetTaskDto[]>('assets.list', { branchSlug }).then(setAssets);
    }
  }, [project, branchSlug, viewMode]);

  useEffect(() => {
    return subscribeNotifications((method, params) => {
      if (method === 'ai.progress') {
        const p = params as { completedBatches: number; totalBatches: number; candidatesCreated: number };
        setStatusBanner(`AI Batch: ${p.completedBatches}/${p.totalBatches} batches · ${p.candidatesCreated} candidates`);
      }
    });
  }, []);

  const selectUnit = async (unit: TranslationUnitRowDto) => {
    const det = await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId: unit.unitId });
    setInspector(det);
  };

  const handleSave = async (unitId: number, targetText: string, reviewerComment: string, approve: boolean) => {
    await callRpc('units.saveEdit', { branchSlug, unitId, targetText, reviewerComment, approve });
    await Promise.all([refreshGrid(), loadInitial()]);
    const det = await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId });
    setInspector(det);
  };

  const handleLock = async (unitId: number) => {
    await callRpc('units.setHitlState', { branchSlug, unitId, hitlState: 'locked' });
    await Promise.all([refreshGrid(), loadInitial()]);
    const det = await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId });
    setInspector(det);
  };

  return (
    <div className="workbench-shell">
      <TopCommandStrip
        project={project}
        activeBranchSlug={branchSlug}
        viewMode={viewMode}
        theme={theme}
        onPickProject={async () => {
          const st = await callRpc<InitialStateResult>('project.pickAndOpen');
          if (st.hasProject && st.project) setProject(st.project);
        }}
        onBranchChange={(slug) => { setBranchSlug(slug); setPageOffset(0); setInspector(undefined); }}
        onSyncBranches={async () => {
          if (!project || project.branches.length < 2) return;
          const src = project.branches.find((b) => b.branchSlug !== branchSlug)!;
          const dst = project.branches.find((b) => b.branchSlug === branchSlug)!;
          const res = await callRpc<{ copiedCount: number; project: ProjectSummaryDto }>('project.propagateBranches', {
            sourceBranchId: src.branchId,
            targetBranchId: dst.branchId
          });
          setProject(res.project);
          setStatusBanner(`Synced ${res.copiedCount} identical translations from ${src.displayName}.`);
          await refreshGrid();
        }}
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
          <button className="btn" style={{ height: 20, fontSize: 11 }} onClick={() => setStatusBanner('')}>Dismiss</button>
        </div>
      )}

      <div className="workspace-body">
        {viewMode === 'assets' ? (
          <AssetChecklistView
            assets={assets}
            onSaveAsset={async (task) => {
              const updated = await callRpc<AssetTaskDto[]>('assets.update', { branchSlug, ...task });
              setAssets(updated);
              setStatusBanner(`Saved poster task: ${task.relativeAssetPath}`);
            }}
          />
        ) : (
          <>
            <LeftFilterRail
              containers={project?.branches.find((b) => b.branchSlug === branchSlug)?.containers ?? []}
              stateCounts={page.stateCounts}
              diffCounts={page.diffCounts}
              qaCounts={page.qaCounts}
              selectedState={selectedState}
              selectedDiff={selectedDiff}
              selectedQa={selectedQa}
              selectedRecordSig={selectedRecordSig}
              selectedContainer={selectedContainer}
              onSelectState={(v) => { setSelectedState(v); setPageOffset(0); }}
              onSelectDiff={(v) => { setSelectedDiff(v); setPageOffset(0); }}
              onSelectQa={(v) => { setSelectedQa(v); setPageOffset(0); }}
              onSelectRecordSig={(v) => { setSelectedRecordSig(v); setPageOffset(0); }}
              onSelectContainer={(v) => { setSelectedContainer(v); setPageOffset(0); }}
            />

            <main className="center-pane">
              <VirtualizedUnitGrid
                rows={page.rows}
                totalMatched={page.totalMatched}
                selectedUnitId={inspector?.unit.unitId}
                searchQuery={searchQuery}
                pageOffset={pageOffset}
                pageSize={PAGE_SIZE}
                onSearchChange={(q) => { setSearchQuery(q); setPageOffset(0); }}
                onSelectUnit={selectUnit}
                onPageChange={setPageOffset}
              />
              <ProtectedTagEditor unit={inspector?.unit} onSave={handleSave} onLock={handleLock} />
            </main>

            <RightInspectorPane
              inspector={inspector}
              onApplyTm={async (unitId, text) => handleSave(unitId, text, inspector?.unit.reviewerComment ?? '', false)}
              onResolveCandidate={async (candidateId, accept, approve) => {
                await callRpc('ai.resolveCandidate', { branchSlug, candidateId, accept, approveImmediately: approve });
                if (inspector) {
                  const det = await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId: inspector.unit.unitId });
                  setInspector(det);
                }
                await refreshGrid();
              }}
            />
          </>
        )}
      </div>

      {showAiModal && (
        <AiPreflightModal
          branchSlug={branchSlug}
          onClose={() => setShowAiModal(false)}
          onPreflight={(cfg) => callRpc<AiPreflightEstimate>('ai.preflightEstimate', cfg)}
          onStartBatch={async (cfg) => {
            const res = await callRpc<{ jobId: string; candidatesStored: number }>('ai.startBatch', cfg);
            setStatusBanner(`AI Job ${res.jobId} stored ${res.candidatesStored} candidates for human review.`);
            if (inspector) {
              const det = await callRpc<UnitContextInspectorDto>('units.getContextInspector', { branchSlug, unitId: inspector.unit.unitId });
              setInspector(det);
            }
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
