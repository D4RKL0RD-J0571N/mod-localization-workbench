import { useState } from 'react';
export { AiConnectionModal } from './AiConnectionModal';

interface ExportModalProps {
  branchSlug: string;
  onClose: () => void;
  onExport: (profile: string, outputDir: string) => Promise<void>;
}

/** Modal configuring DSD+FOMOD, Excel CSV/TSV, W3C TMX, or .locbundle release output. */
export function ExportPackageModal({ branchSlug, onClose, onExport }: ExportModalProps) {
  const [profile, setProfile] = useState('DSD_MULTI_BRANCH_FOMOD');
  const [outputDir, setOutputDir] = useState('release-build');
  const [busy, setBusy] = useState(false);

  return (
    <div className="modal-backdrop">
      <div className="modal-box">
        <h3 style={{ margin: 0 }}>Build Release Package ({branchSlug})</h3>
        <select className="select" value={profile} onChange={(e) => setProfile(e.target.value)}>
          <option value="DSD_MULTI_BRANCH_FOMOD">Multi-Branch DSD + Patched PEX + FOMOD (All Branches)</option>
          <option value="DSD_HYBRID_FOMOD">Single-Branch DSD + Patched PEX + FOMOD ({branchSlug})</option>
          <option value="TSV">Excel Tab-Delimited Table (.tsv UTF-8 BOM)</option>
          <option value="CSV">Excel Comma-Separated Table (.csv UTF-8 BOM)</option>
          <option value="TMX">Open Standard W3C TMX 1.4b (.tmx)</option>
          <option value="LOCBUNDLE">Portable Workbench Bundle (.locbundle.json)</option>
        </select>
        <input className="input" value={outputDir} onChange={(e) => setOutputDir(e.target.value)} />
        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
          <button type="button" className="btn" onClick={onClose}>Cancel</button>
          <button type="button" className="btn btn-primary" disabled={busy} onClick={async () => {
            setBusy(true);
            try { await onExport(profile, outputDir); onClose(); } finally { setBusy(false); }
          }}>Build Package</button>
        </div>
      </div>
    </div>
  );
}
