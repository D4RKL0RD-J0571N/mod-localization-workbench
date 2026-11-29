import { ArrowRight, Clock, FileCode2, FolderOpen, Plus, Trash2, Upload } from 'lucide-react';
import type { RecentProjectEntry } from '../types/workbench';
import { formatLocaleCode } from '../constants/languages';

interface WelcomeHubProps {
  recentProjects: RecentProjectEntry[];
  onOpenPlugin: () => void;
  onOpenProject: () => void;
  onCreateEmptyWorkspace: () => void;
  onOpenRecent: (path: string) => void;
  onRemoveRecent: (path: string) => void;
}

/** Action-oriented start screen guiding new users straight from a Bethesda plugin (.esp/.esm/.esl) into translation. */
export function WelcomeHub(props: WelcomeHubProps) {
  return (
    <main className="welcome-hub">
      <div className="welcome-grid">
        <section className="welcome-primary">
          <div className="welcome-eyebrow mono">SKYRIM SE / AE LOCALIZATION WORKBENCH</div>
          <h1 className="welcome-title">Start translating a mod plugin</h1>
          <p className="welcome-subtitle">
            Open any Bethesda plugin directly — the workbench creates a portable <span className="mono">.locproj</span> workspace automatically,
            tracks engine tags and context, and exports zero-overwrite DSD / FOMOD packages.
          </p>

          <div className="welcome-actions">
            <button type="button" className="btn btn-primary welcome-cta" onClick={props.onOpenPlugin}>
              <FileCode2 size={16} /> Open Plugin (.esp / .esm / .esl)
            </button>
            <button type="button" className="btn welcome-cta-secondary" onClick={props.onOpenProject}>
              <FolderOpen size={15} /> Open Project (.locproj)
            </button>
            <button type="button" className="btn welcome-cta-secondary" onClick={props.onCreateEmptyWorkspace}>
              <Plus size={15} /> Empty Multi-Branch Project
            </button>
          </div>

          <div className="welcome-dropzone">
            <Upload size={16} />
            <div>
              <strong>Drag &amp; drop files anywhere in this window</strong>
              <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
                Supports <span className="mono">.esp</span>, <span className="mono">.esm</span>, <span className="mono">.esl</span>,{' '}
                <span className="mono">.pex</span>, SkyUI <span className="mono">.txt</span>, or existing <span className="mono">.locproj</span> files.
              </div>
            </div>
          </div>

          <ol className="welcome-steps">
            <li><span className="step-num mono">1</span><span><strong>Load Plugin</strong> — pick an <span className="mono">.esp</span> &amp; target language (optionally attach <span className="mono">.pex</span> scripts or a legacy translation).</span></li>
            <li><span className="step-num mono">2</span><span><strong>Translate &amp; Verify</strong> — edit inline or with tag-protected CodeMirror, AI/MCP candidates, and deterministic QA.</span></li>
            <li><span className="step-num mono">3</span><span><strong>Export Cleanly</strong> — build a DSD JSON + Patched <span className="mono">.pex</span> + FOMOD installer, CSV/TSV/TMX, or surgical <span className="mono">.esp</span> copy.</span></li>
          </ol>
        </section>

        <aside className="welcome-recents">
          <div className="section-label">
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 5 }}><Clock size={12} /> Recent Workspaces</span>
            <span className="mono">{props.recentProjects.length}</span>
          </div>
          {props.recentProjects.length === 0 ? (
            <div className="welcome-empty-recents">
              No recent <span className="mono">.locproj</span> workspaces yet. Opening your first plugin will save it here for 1-click resume.
            </div>
          ) : (
            <div className="recent-list">
              {props.recentProjects.map((item) => (
                <div key={item.path} className="recent-item">
                  <button type="button" className="recent-item-btn" onClick={() => props.onOpenRecent(item.path)} title={item.path}>
                    <div className="recent-item-head">
                      <strong className="truncate">{item.name}</strong>
                      <span className="pill pill-humanedited mono">
                        {formatLocaleCode(item.sourceLocale)} <ArrowRight size={9} /> {formatLocaleCode(item.targetLocale)}
                      </span>
                    </div>
                    <div className="mono truncate recent-item-path">{item.path}</div>
                  </button>
                  <button type="button" className="copy-chip-btn" title="Remove from recent list" onClick={() => props.onRemoveRecent(item.path)}>
                    <Trash2 size={13} />
                  </button>
                </div>
              ))}
            </div>
          )}
        </aside>
      </div>
    </main>
  );
}
