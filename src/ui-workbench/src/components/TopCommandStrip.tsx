import {
  CheckCircle2,
  Database,
  FolderOpen,
  GitCompareArrows,
  Image as ImageIcon,
  Package,
  Sparkles,
  SunMoon
} from 'lucide-react';
import type { ProjectSummaryDto } from '../types/workbench';

interface TopCommandStripProps {
  project?: ProjectSummaryDto;
  activeBranchSlug: string;
  viewMode: 'strings' | 'assets';
  theme: 'dark' | 'paper';
  isLoading: boolean;
  onPickProject: () => void;
  onBranchChange: (slug: string) => void;
  onSyncBranches: () => void;
  onRunQa: () => void;
  onOpenDataOpsModal: () => void;
  onOpenAiModal: () => void;
  onOpenExportModal: () => void;
  onToggleView: (mode: 'strings' | 'assets') => void;
  onToggleTheme: () => void;
}

/** Primary top command strip displaying active project, branch switcher, and core workbench actions. */
export function TopCommandStrip(props: TopCommandStripProps) {
  const branches = props.project?.branches ?? [];
  const active = branches.find((b) => b.branchSlug === props.activeBranchSlug);
  const pct = active && active.totalUnits > 0 ? Math.round((active.translatedUnits / active.totalUnits) * 100) : 0;

  return (
    <header className="top-strip">
      <div className="top-group">
        <button className="btn" onClick={props.onPickProject} title="Open .locproj">
          <FolderOpen size={14} /> Open
        </button>
        <strong style={{ fontSize: 13 }}>{props.project?.name ?? 'No Project Loaded'}</strong>
        {branches.length > 0 && (
          <select className="select" value={props.activeBranchSlug} onChange={(e) => props.onBranchChange(e.target.value)}>
            {branches.map((b) => (
              <option key={b.branchSlug} value={b.branchSlug}>
                {b.displayName} ({b.translatedUnits}/{b.totalUnits})
              </option>
            ))}
          </select>
        )}
        {active && (
          <span className="mono" style={{ color: 'var(--text-secondary)', fontSize: 11 }}>
            {pct}% translated · {active.approvedUnits} approved
          </span>
        )}
        {props.isLoading && <span className="pill pill-mtsuggested">Loading...</span>}
      </div>

      <div className="top-group">
        <button className={`btn ${props.viewMode === 'assets' ? 'btn-primary' : ''}`} onClick={() => props.onToggleView(props.viewMode === 'strings' ? 'assets' : 'strings')}>
          <ImageIcon size={14} /> {props.viewMode === 'strings' ? 'Assets' : 'Strings'}
        </button>
        {branches.length > 1 && (
          <button className="btn" onClick={props.onSyncBranches} title="Propagate identical source hashes across branches">
            <GitCompareArrows size={14} /> Sync Branches
          </button>
        )}
        <button className="btn" onClick={props.onOpenDataOpsModal} title="Find & Replace, Clean, Bulk Actions, Containers & Glossary">
          <Database size={14} /> Data Ops
        </button>
        <button className="btn" onClick={props.onRunQa}>
          <CheckCircle2 size={14} /> Run QA
        </button>
        <button className="btn" onClick={props.onOpenAiModal}>
          <Sparkles size={14} /> AI / MCP
        </button>
        <button className="btn btn-primary" onClick={props.onOpenExportModal}>
          <Package size={14} /> Export
        </button>
        <button className="btn" onClick={props.onToggleTheme} title="Toggle Dark / Paper Theme">
          <SunMoon size={14} />
        </button>
      </div>
    </header>
  );
}
