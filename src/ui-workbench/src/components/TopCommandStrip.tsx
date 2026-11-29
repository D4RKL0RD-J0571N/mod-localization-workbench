import {
  CheckCircle2,
  Database,
  FileCode2,
  FilePlus2,
  FolderOpen,
  GitCompareArrows,
  HelpCircle,
  Image as ImageIcon,
  Package,
  PanelLeft,
  PanelRight,
  Sparkles,
  SunMoon
} from 'lucide-react';
import type { ProjectSummaryDto } from '../types/workbench';
import { formatLocaleCode } from '../constants/languages';

interface TopCommandStripProps {
  project?: ProjectSummaryDto;
  activeBranchSlug: string;
  viewMode: 'strings' | 'assets';
  theme: 'dark' | 'paper';
  isLoading: boolean;
  showLeftRail: boolean;
  showRightInspector: boolean;
  onOpenPlugin: () => void;
  onPickProject: () => void;
  onQuickImportFile: () => void;
  onBranchChange: (slug: string) => void;
  onSyncBranches: () => void;
  onRunQa: () => void;
  onOpenDataOpsModal: () => void;
  onOpenAiModal: () => void;
  onOpenExportModal: () => void;
  onToggleView: (mode: 'strings' | 'assets') => void;
  onToggleLeftRail: () => void;
  onToggleRightInspector: () => void;
  onOpenShortcuts: () => void;
  onToggleTheme: () => void;
}

/** Primary single-row command bar with clear Open Plugin / Import actions, progress meter, and guarded controls. */
export function TopCommandStrip(props: TopCommandStripProps) {
  const hasProject = Boolean(props.project);
  const branches = props.project?.branches ?? [];
  const active = branches.find((b) => b.branchSlug === props.activeBranchSlug);
  const pct = active && active.totalUnits > 0 ? Math.round((active.translatedUnits / active.totalUnits) * 100) : 0;

  return (
    <header className="top-strip">
      <div className="top-group" style={{ minWidth: 0, flex: 1 }}>
        <button type="button" className={`btn ${!hasProject ? 'btn-primary' : ''}`} onClick={props.onOpenPlugin} title="Start translating a Bethesda plugin (.esp / .esm / .esl)">
          <FileCode2 size={14} /> Open Plugin
        </button>
        <button type="button" className="btn" onClick={props.onPickProject} title="Open an existing .locproj workspace or plugin">
          <FolderOpen size={14} /> Open
        </button>
        {hasProject && (
          <button type="button" className="btn" onClick={props.onQuickImportFile} title="Import another .esp, .esm, .esl, .pex, or SkyUI .txt into this branch">
            <FilePlus2 size={14} /> Import
          </button>
        )}

        {props.project ? (
          <>
            <strong className="top-project-name truncate" title={props.project.name}>{props.project.name}</strong>
            <span className="pill pill-humanedited mono" title="Source → Target language pair">
              {formatLocaleCode(props.project.sourceLocale)}→{formatLocaleCode(props.project.targetLocale)}
            </span>
            {branches.length > 0 && (
              <select className="select" style={{ maxWidth: 165 }} value={props.activeBranchSlug} onChange={(e) => props.onBranchChange(e.target.value)} aria-label="Active branch">
                {branches.map((b) => (
                  <option key={b.branchSlug} value={b.branchSlug}>
                    {b.displayName} ({b.translatedUnits}/{b.totalUnits})
                  </option>
                ))}
              </select>
            )}
            {active && (
              <div className="top-progress" title={`${active.translatedUnits} translated · ${active.approvedUnits} approved of ${active.totalUnits}`}>
                <div className="progress-track"><div className="progress-fill" style={{ width: `${pct}%` }} /></div>
                <span className="mono">{pct}%</span>
              </div>
            )}
          </>
        ) : (
          <span style={{ color: 'var(--text-muted)', fontSize: 12 }}>No workspace open</span>
        )}
        {props.isLoading && <span className="pill pill-mtsuggested">Loading…</span>}
      </div>

      <div className="top-group">
        {hasProject && props.viewMode === 'strings' && (
          <>
            <button type="button" className={`btn btn-icon ${props.showLeftRail ? 'btn-active-subtle' : ''}`} onClick={props.onToggleLeftRail} title="Toggle Filters rail">
              <PanelLeft size={14} />
            </button>
            <button type="button" className={`btn btn-icon ${props.showRightInspector ? 'btn-active-subtle' : ''}`} onClick={props.onToggleRightInspector} title="Toggle Context Inspector">
              <PanelRight size={14} />
            </button>
          </>
        )}
        <button type="button" className={`btn ${props.viewMode === 'assets' ? 'btn-primary' : ''}`} disabled={!hasProject} onClick={() => props.onToggleView(props.viewMode === 'strings' ? 'assets' : 'strings')}>
          <ImageIcon size={14} /> {props.viewMode === 'strings' ? 'Assets' : 'Strings'}
        </button>
        {branches.length > 1 && (
          <button type="button" className="btn" disabled={!hasProject} onClick={props.onSyncBranches} title="Propagate identical translations across branches">
            <GitCompareArrows size={14} /> Sync
          </button>
        )}
        <button type="button" className="btn" disabled={!hasProject} onClick={props.onOpenDataOpsModal} title="Find & Replace, Clean, Bulk Actions, Containers & Glossary">
          <Database size={14} /> Data Ops
        </button>
        <button type="button" className="btn" disabled={!hasProject} onClick={props.onRunQa} title="Run deterministic tag/encoding QA across branch">
          <CheckCircle2 size={14} /> QA
        </button>
        <button type="button" className="btn" disabled={!hasProject} onClick={props.onOpenAiModal} title="Connect local/cloud AI, CLI, or MCP server">
          <Sparkles size={14} /> AI
        </button>
        <button type="button" className={`btn ${hasProject ? 'btn-primary' : ''}`} disabled={!hasProject} onClick={props.onOpenExportModal} title="Build DSD/FOMOD, CSV/TSV, TMX, or patched .esp">
          <Package size={14} /> Export
        </button>
        <button type="button" className="btn btn-icon" onClick={props.onOpenShortcuts} title="Keyboard shortcuts (?)">
          <HelpCircle size={14} />
        </button>
        <button type="button" className="btn btn-icon" onClick={props.onToggleTheme} title="Toggle Dark / Paper Theme">
          <SunMoon size={14} />
        </button>
      </div>
    </header>
  );
}
