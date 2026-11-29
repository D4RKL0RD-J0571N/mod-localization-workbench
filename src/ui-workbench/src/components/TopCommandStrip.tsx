import {
  Archive,
  BookOpen,
  CheckCircle2,
  Database,
  ExternalLink,
  FileCode2,
  FilePlus2,
  FolderOpen,
  GitCompareArrows,
  HelpCircle,
  Image as ImageIcon,
  LayoutGrid,
  Package,
  PanelLeft,
  PanelRight,
  Sliders,
  Sparkles,
  SunMoon
} from 'lucide-react';
import type { PerspectiveId, ProjectSummaryDto } from '../types/workbench';
import { formatLocaleCode } from '../constants/languages';
import { useI18n } from '../i18n/I18nContext';

export type WorkbenchViewMode = 'strings' | 'assets' | 'guide';

interface TopCommandStripProps {
  project?: ProjectSummaryDto;
  activeBranchSlug: string;
  viewMode: WorkbenchViewMode;
  perspective: PerspectiveId;
  isLoading: boolean;
  showLeftRail: boolean;
  showRightInspector: boolean;
  onOpenPlugin: () => void;
  onPickProject: () => void;
  onQuickImportFile: () => void;
  onOpenBsaBrowser: () => void;
  onBranchChange: (slug: string) => void;
  onSyncBranches: () => void;
  onRunQa: () => void;
  onOpenDataOpsModal: () => void;
  onOpenAiModal: () => void;
  onOpenExportModal: () => void;
  onToggleView: (mode: WorkbenchViewMode) => void;
  onChangePerspective: (p: PerspectiveId) => void;
  onPopoutInspector: () => void;
  onToggleLeftRail: () => void;
  onToggleRightInspector: () => void;
  onResetDockLayout: () => void;
  onOpenSettings: () => void;
  onOpenShortcuts: () => void;
  onToggleTheme: () => void;
}

/** Primary single-row command bar with localized Open Plugin / Import actions, Guide & Tips, Settings, and progress meter. */
export function TopCommandStrip(props: TopCommandStripProps) {
  const { t } = useI18n();
  const hasProject = Boolean(props.project);
  const branches = props.project?.branches ?? [];
  const active = branches.find((b) => b.branchSlug === props.activeBranchSlug);
  const pct = active && active.totalUnits > 0 ? Math.round((active.translatedUnits / active.totalUnits) * 100) : 0;

  return (
    <header className="top-strip">
      <div className="top-group top-group-left">
        <button type="button" className={`btn ${!hasProject ? 'btn-primary' : ''}`} onClick={props.onOpenPlugin} title={t('top.openPluginTitle')}>
          <FileCode2 size={14} /> {t('top.openPlugin')}
        </button>
        <button type="button" className="btn" onClick={props.onPickProject} title={t('top.openTitle')}>
          <FolderOpen size={14} /> {t('top.open')}
        </button>
        {hasProject && (
          <>
            <button type="button" className="btn" onClick={props.onQuickImportFile} title={t('top.importTitle')}>
              <FilePlus2 size={14} /> {t('top.import')}
            </button>
            <button type="button" className="btn btn-icon" onClick={props.onOpenBsaBrowser} title={t('bsa.title')} aria-label={t('bsa.title')}>
              <Archive size={14} />
            </button>
          </>
        )}

        {props.project ? (
          <>
            <strong className="top-project-name truncate" title={props.project.name}>{props.project.name}</strong>
            <span className="pill pill-humanedited mono" title="Source → Target">
              {formatLocaleCode(props.project.sourceLocale)}→{formatLocaleCode(props.project.targetLocale)}
            </span>
            {branches.length > 0 && (
              <select className="select" style={{ maxWidth: 140 }} value={props.activeBranchSlug} onChange={(e) => props.onBranchChange(e.target.value)} aria-label="Active branch">
                {branches.map((b) => (
                  <option key={b.branchSlug} value={b.branchSlug}>
                    {b.displayName} ({b.translatedUnits}/{b.totalUnits})
                  </option>
                ))}
              </select>
            )}
            {active && (
              <div className="top-progress" title={`${active.translatedUnits} / ${active.totalUnits} (${active.approvedUnits} ✓)`}>
                <div className="progress-track"><div className="progress-fill" style={{ width: `${pct}%` }} /></div>
                <span className="mono">{pct}%</span>
              </div>
            )}
          </>
        ) : (
          <span style={{ color: 'var(--text-muted)', fontSize: 12 }} className="truncate">{t('top.noWorkspace')}</span>
        )}
        {props.isLoading && <span className="pill pill-mtsuggested">{t('top.loading')}</span>}
      </div>

      <div className="top-group">
        {hasProject && props.viewMode === 'strings' && (
          <>
            <select
              className="select"
              style={{ maxWidth: 122 }}
              value={props.perspective}
              onChange={(e) => props.onChangePerspective(e.target.value as PerspectiveId)}
              aria-label="Workspace Perspective"
            >
              <option value="fast-translation">{t('persp.fast')}</option>
              <option value="review-qa">{t('persp.review')}</option>
              <option value="multi-mod">{t('persp.multimod')}</option>
              <option value="consistency-rules">{t('persp.consistency')}</option>
            </select>
            <button type="button" className={`btn btn-icon ${props.showLeftRail ? 'btn-active-subtle' : ''}`} onClick={props.onToggleLeftRail} title={t('top.toggleFilters')}>
              <PanelLeft size={14} />
            </button>
            <button type="button" className={`btn btn-icon ${props.showRightInspector ? 'btn-active-subtle' : ''}`} onClick={props.onToggleRightInspector} title={t('top.toggleInspector')}>
              <PanelRight size={14} />
            </button>
            <button type="button" className="btn btn-icon" onClick={props.onResetDockLayout} title={t('dock.resetLayout')} aria-label={t('dock.resetLayout')}>
              <LayoutGrid size={14} />
            </button>
            <button type="button" className="btn btn-icon" onClick={props.onPopoutInspector} title={t('dock.popout')} aria-label={t('dock.popout')}>
              <ExternalLink size={14} />
            </button>
          </>
        )}
        <button
          type="button"
          className={`btn ${hasProject ? 'btn-icon' : ''} ${props.viewMode === 'guide' ? 'btn-primary' : ''}`}
          onClick={() => props.onToggleView(props.viewMode === 'guide' ? 'strings' : 'guide')}
          title={t('top.guide')}
          aria-label={t('top.guide')}
        >
          <BookOpen size={14} /> {!hasProject && t('top.guide')}
        </button>
        {hasProject && (
          <>
            <button type="button" className={`btn ${props.viewMode === 'assets' ? 'btn-primary' : ''}`} onClick={() => props.onToggleView(props.viewMode === 'assets' ? 'strings' : 'assets')}>
              <ImageIcon size={14} /> {props.viewMode === 'assets' ? t('top.strings') : t('top.assets')}
            </button>
            {branches.length > 1 && (
              <button type="button" className="btn" onClick={props.onSyncBranches} title={t('top.sync')}>
                <GitCompareArrows size={14} /> {t('top.sync')}
              </button>
            )}
            <button type="button" className="btn" onClick={props.onOpenDataOpsModal} title={t('top.dataOps')}>
              <Database size={14} /> {t('top.dataOps')}
            </button>
            <button type="button" className="btn" onClick={props.onRunQa} title={t('top.qa')}>
              <CheckCircle2 size={14} /> {t('top.qa')}
            </button>
            <button type="button" className="btn" onClick={props.onOpenAiModal} title={t('top.ai')}>
              <Sparkles size={14} /> {t('top.ai')}
            </button>
            <button type="button" className="btn btn-primary" onClick={props.onOpenExportModal} title={t('top.export')}>
              <Package size={14} /> {t('top.export')}
            </button>
          </>
        )}
        <button type="button" className="btn btn-icon" onClick={props.onOpenSettings} title={t('top.settings')} aria-label={t('top.settings')}>
          <Sliders size={14} />
        </button>
        <button type="button" className="btn btn-icon" onClick={props.onOpenShortcuts} title={t('top.shortcuts')} aria-label={t('top.shortcuts')}>
          <HelpCircle size={14} />
        </button>
        <button type="button" className="btn btn-icon" onClick={props.onToggleTheme} title={t('top.toggleTheme')} aria-label={t('top.toggleTheme')}>
          <SunMoon size={14} />
        </button>
      </div>
    </header>
  );
}
