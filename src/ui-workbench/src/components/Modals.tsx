import { useState } from 'react';
export { AiConnectionModal } from './AiConnectionModal';

interface ExportModalProps {
  branchSlug: string;
  onClose: () => void;
  onExport: (profile: string, outputDir: string) => Promise<void>;
}

/** Modal configuring DSD+FOMOD or W3C TMX release package output. */
export function ExportPackageModal({ branchSlug, onClose, onExport }: ExportModalProps) {
  const [profile, setProfile] = useState('DSD_HYBRID_FOMOD');
  const [outputDir, setOutputDir] = useState('release-build');
  const [busy, setBusy] = useState(false);

  return (
    <div className="modal-backdrop">
      <div className="modal-box">
        <h3 style={{ margin: 0 }}>Build Release Package ({branchSlug})</h3>
        <select className="select" value={profile} onChange={(e) => setProfile(e.target.value)}>
          <option value="DSD_HYBRID_FOMOD">DSD-First Hybrid + FOMOD (Zero ESP Overwrite)</option>
          <option value="TMX">Open Standard W3C TMX 1.4b</option>
        </select>
        <input className="input" value={outputDir} onChange={(e) => setOutputDir(e.target.value)} />
        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
          <button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn btn-primary" disabled={busy} onClick={async () => {
            setBusy(true);
            try { await onExport(profile, outputDir); onClose(); } finally { setBusy(false); }
          }}>Build Package</button>
        </div>
      </div>
    </div>
  );
}
