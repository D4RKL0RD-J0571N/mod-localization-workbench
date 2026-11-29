import { useEffect, useState } from 'react';
import { CheckCircle2, ExternalLink, FolderOpen, Package, X } from 'lucide-react';
import { callRpc } from '../rpc/bridge';
import type { ExportBuildResultDto } from '../types/workbench';
export { AiConnectionModal } from './AiConnectionModal';

interface ExportModalProps {
  branchSlug: string;
  approvedUnits: number;
  translatedUnits: number;
  onClose: () => void;
  onExport: (profile: string, outputDir: string) => Promise<ExportBuildResultDto>;
}

const PROFILE_HINTS: Record<string, string> = {
  DSD_MULTI_BRANCH_FOMOD: 'Recommended for Skyrim SE/AE — exports zero-overwrite DSD JSON, patched .pex scripts, and a FOMOD installer for all branches.',
  DSD_HYBRID_FOMOD: 'Exports zero-overwrite DSD JSON, patched .pex scripts, and FOMOD manifest for the active branch only.',
  PATCHED_ESP: 'Writes a surgically patched .esp copy to the output folder (untouched records remain bit-for-bit identical; original plugin is never overwritten).',
  TSV: 'Excel-friendly UTF-8 BOM tab-delimited table for offline review or re-import.',
  CSV: 'Excel-friendly UTF-8 BOM comma-separated table.',
  TMX: 'Open standard W3C TMX 1.4b Translation Memory exchange file.',
  LOCBUNDLE: 'Portable JSON snapshot of the branch translations.'
};

/** Modal configuring DSD+FOMOD, surgical .esp copy, Excel CSV/TSV, W3C TMX, or .locbundle release output. */
export function ExportPackageModal({ branchSlug, approvedUnits, translatedUnits, onClose, onExport }: ExportModalProps) {
  const [profile, setProfile] = useState('DSD_MULTI_BRANCH_FOMOD');
  const [outputDir, setOutputDir] = useState('release-build');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [result, setResult] = useState<ExportBuildResultDto | null>(null);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !busy) onClose(); };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [busy, onClose]);

  const browseFolder = async () => {
    try {
      const r = await callRpc<{ cancelled?: boolean; path?: string }>('system.pickFolder', { initialDirectory: outputDir });
      if (!r.cancelled && r.path) setOutputDir(r.path);
    } catch (e) { setError(e instanceof Error ? e.message : String(e)); }
  };

  const runBuild = async () => {
    setBusy(true);
    setError('');
    try { setResult(await onExport(profile, outputDir)); }
    catch (e) { setError(e instanceof Error ? e.message : String(e)); }
    finally { setBusy(false); }
  };

  return (
    <div className="modal-backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget && !busy) onClose(); }}>
      <div className="modal-box">
        <div className="modal-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <Package size={16} color="var(--accent)" />
            <h3 style={{ margin: 0 }}>Export Release Package ({branchSlug})</h3>
          </div>
          <button type="button" className="btn btn-sm" disabled={busy} onClick={onClose}><X size={13} /></button>
        </div>

        <div className="card" style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
          Exportable units in <strong className="mono">{branchSlug}</strong>: <strong>{translatedUnits.toLocaleString()}</strong> translated ({approvedUnits.toLocaleString()} approved). Untranslated &amp; identical-to-source entries are skipped in DSD/ESP output.
        </div>

        <div className="field-group">
          <label className="field-label">Export Format</label>
          <select className="select" value={profile} onChange={(e) => { setProfile(e.target.value); setResult(null); }}>
            <option value="DSD_MULTI_BRANCH_FOMOD">Recommended: Multi-Branch DSD + Patched PEX + FOMOD (All Branches)</option>
            <option value="DSD_HYBRID_FOMOD">Single-Branch DSD + Patched PEX + FOMOD ({branchSlug})</option>
            <option value="PATCHED_ESP">Surgical Patched Plugin Copy (.esp — Non-Destructive)</option>
            <option value="TSV">Excel Tab-Delimited Table (.tsv UTF-8 BOM)</option>
            <option value="CSV">Excel Comma-Separated Table (.csv UTF-8 BOM)</option>
            <option value="TMX">Open Standard W3C TMX 1.4b (.tmx)</option>
            <option value="LOCBUNDLE">Portable Workbench Bundle (.locbundle.json)</option>
          </select>
          <span className="field-hint">{PROFILE_HINTS[profile]}</span>
        </div>

        <div className="field-group">
          <label className="field-label">Output Folder (relative to .locproj folder or absolute path)</label>
          <div style={{ display: 'flex', gap: 6 }}>
            <input className="input mono" style={{ flex: 1 }} value={outputDir} onChange={(e) => setOutputDir(e.target.value)} placeholder="release-build" />
            <button type="button" className="btn" disabled={busy} onClick={() => void browseFolder()}><FolderOpen size={13} /> Browse</button>
          </div>
        </div>

        {error && <div className="inline-error">{error}</div>}

        {result && (
          <div className="inline-success">
            <div style={{ display: 'flex', alignItems: 'center', gap: 6, fontWeight: 600 }}>
              <CheckCircle2 size={14} /> Export complete ({result.exportedCount.toLocaleString()} entries{result.pexPatchedCount ? `, ${result.pexPatchedCount} .pex patched` : ''})
            </div>
            <div className="mono truncate" style={{ fontSize: 11, marginTop: 4 }} title={result.outputPath || result.outputDir}>{result.outputPath || result.outputDir}</div>
            <div style={{ marginTop: 8 }}>
              <button type="button" className="btn btn-sm" onClick={() => void callRpc('system.openFolder', { path: result.outputDir })}>
                <ExternalLink size={12} /> Open Output Folder
              </button>
            </div>
          </div>
        )}

        <div className="modal-footer">
          <button type="button" className="btn" disabled={busy} onClick={onClose}>{result ? 'Done' : 'Cancel'}</button>
          <button type="button" className="btn btn-primary" disabled={busy || !outputDir.trim()} onClick={() => void runBuild()}>
            {busy ? 'Building Package...' : 'Build Package'}
          </button>
        </div>
      </div>
    </div>
  );
}
