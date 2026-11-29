import { useState } from 'react';
import { Image as ImageIcon, Plus } from 'lucide-react';
import type { AssetTaskDto } from '../types/workbench';

interface AssetChecklistViewProps {
  assets: AssetTaskDto[];
  sourceLocaleCode: string;
  targetLocaleCode: string;
  onCreateAsset: (task: { relativeAssetPath: string; transcribedSourceText: string; approvedTargetText: string; notes: string }) => Promise<void>;
  onSaveAsset: (task: AssetTaskDto) => Promise<void>;
}

/** Rasterized texture & poster text QA tracker with dynamic locales and inline task creation. */
export function AssetChecklistView({ assets, sourceLocaleCode, targetLocaleCode, onCreateAsset, onSaveAsset }: AssetChecklistViewProps) {
  const [editing, setEditing] = useState<Record<number, AssetTaskDto>>({});
  const [showAdd, setShowAdd] = useState(false);
  const [newPath, setNewPath] = useState('');
  const [newSrc, setNewSrc] = useState('');
  const [newDst, setNewDst] = useState('');
  const [newNotes, setNewNotes] = useState('');
  const [busy, setBusy] = useState(false);

  const updateDraft = (task: AssetTaskDto, patch: Partial<AssetTaskDto>) => {
    const base = editing[task.assetTaskId] ?? task;
    setEditing((prev) => ({ ...prev, [task.assetTaskId]: { ...base, ...patch } }));
  };

  const handleAdd = async () => {
    if (!newPath.trim()) return;
    setBusy(true);
    try {
      await onCreateAsset({ relativeAssetPath: newPath.trim(), transcribedSourceText: newSrc, approvedTargetText: newDst, notes: newNotes });
      setNewPath(''); setNewSrc(''); setNewDst(''); setNewNotes(''); setShowAdd(false);
    } finally { setBusy(false); }
  };

  return (
    <div style={{ flex: 1, overflowY: 'auto', padding: 16, display: 'flex', flexDirection: 'column', gap: 12 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12 }}>
        <div>
          <h3 style={{ margin: 0 }}>Texture &amp; Poster Text QA Tracker ({assets.length})</h3>
          <span style={{ color: 'var(--text-secondary)', fontSize: 12 }}>
            Verify and approve embedded {sourceLocaleCode} → {targetLocaleCode} text before rendering localized .dds textures.
          </span>
        </div>
        <button type="button" className="btn btn-primary" onClick={() => setShowAdd((v) => !v)}>
          <Plus size={14} /> Add Texture Task
        </button>
      </div>

      {showAdd && (
        <div className="card" style={{ display: 'grid', gridTemplateColumns: '1.2fr 1fr 1fr 1fr auto', gap: 8, alignItems: 'center' }}>
          <input className="input mono" placeholder="textures\mod\sign_01.dds" value={newPath} onChange={(e) => setNewPath(e.target.value)} />
          <input className="input" placeholder={`Source (${sourceLocaleCode}) text...`} value={newSrc} onChange={(e) => setNewSrc(e.target.value)} />
          <input className="input" placeholder={`Target (${targetLocaleCode}) text...`} value={newDst} onChange={(e) => setNewDst(e.target.value)} />
          <input className="input" placeholder="Style / font notes..." value={newNotes} onChange={(e) => setNewNotes(e.target.value)} />
          <button type="button" className="btn btn-primary" disabled={busy || !newPath.trim()} onClick={() => void handleAdd()}>Add</button>
        </div>
      )}

      {assets.length === 0 && !showAdd && (
        <div className="grid-empty-state" style={{ marginTop: 24 }}>
          <ImageIcon size={26} color="var(--text-muted)" />
          <strong>No texture localization tasks tracked in this branch</strong>
          <span style={{ fontSize: 12, color: 'var(--text-secondary)' }}>Track signs, posters, or loading cards containing baked text so wording is reviewed before editing .dds files.</span>
          <button type="button" className="btn btn-primary" onClick={() => setShowAdd(true)}><Plus size={13} /> Add First Texture Task</button>
        </div>
      )}

      {assets.map((raw) => {
        const task = editing[raw.assetTaskId] ?? raw;
        return (
          <div key={task.assetTaskId} className="card" style={{ display: 'grid', gridTemplateColumns: '240px 1fr 1fr 170px 76px', gap: 10, alignItems: 'center' }}>
            <div style={{ minWidth: 0 }}>
              <div className="mono truncate" style={{ fontSize: 11, fontWeight: 600 }} title={task.relativeAssetPath}>{task.relativeAssetPath.split(/[\\/]/).pop()}</div>
              {task.notes && <div className="truncate" style={{ fontSize: 11, color: 'var(--text-secondary)', marginTop: 2 }} title={task.notes}>{task.notes}</div>}
            </div>
            <input className="input" placeholder={`Transcribed ${sourceLocaleCode} text...`} value={task.transcribedSourceText} onChange={(e) => updateDraft(raw, { transcribedSourceText: e.target.value })} />
            <input className="input" placeholder={`Approved ${targetLocaleCode} text...`} value={task.approvedTargetText} onChange={(e) => updateDraft(raw, { approvedTargetText: e.target.value })} />
            <select className="select" value={task.qaStatus} onChange={(e) => updateDraft(raw, { qaStatus: e.target.value })}>
              <option value="PENDING_TRANSCRIPTION">Pending Transcription</option>
              <option value="TEXT_APPROVED">Text Approved</option>
              <option value="RENDERED">Rendered</option>
              <option value="QA_PASSED">QA Passed</option>
              <option value="QA_FAILED">QA Failed</option>
            </select>
            <button type="button" className="btn btn-primary" onClick={() => void onSaveAsset(task)}>Save</button>
          </div>
        );
      })}
    </div>
  );
}
