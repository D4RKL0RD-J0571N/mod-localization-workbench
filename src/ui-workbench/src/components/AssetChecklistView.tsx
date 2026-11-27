import { useState } from 'react';
import type { AssetTaskDto } from '../types/workbench';

interface AssetChecklistViewProps {
  assets: AssetTaskDto[];
  onSaveAsset: (task: AssetTaskDto) => Promise<void>;
}

export function AssetChecklistView({ assets, onSaveAsset }: AssetChecklistViewProps) {
  const [editing, setEditing] = useState<Record<number, AssetTaskDto>>({});

  function updateDraft(task: AssetTaskDto, patch: Partial<AssetTaskDto>): void {
    const base = editing[task.assetTaskId] ?? task;
    setEditing((prev) => ({ ...prev, [task.assetTaskId]: { ...base, ...patch } }));
  }

  return (
    <div style={{ flex: 1, overflowY: 'auto', padding: 14, display: 'flex', flexDirection: 'column', gap: 10 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <div>
          <h3 style={{ margin: 0 }}>Rasterized Texture &amp; Asset QA Tracker ({assets.length} Assets)</h3>
          <span style={{ color: 'var(--text-secondary)', fontSize: 12 }}>
            Pre-render text approval prevents baking Spanish spelling errors into DDS textures.
          </span>
        </div>
      </div>

      {assets.map((raw) => {
        const task = editing[raw.assetTaskId] ?? raw;
        return (
          <div key={task.assetTaskId} className="card" style={{ display: 'grid', gridTemplateColumns: '260px 1fr 1fr 160px 80px', gap: 10, alignItems: 'center' }}>
            <div>
              <div className="mono" style={{ fontSize: 11, fontWeight: 600 }}>{task.relativeAssetPath.split('\\').pop()}</div>
              <div style={{ fontSize: 11, color: '#f59e0b', marginTop: 2 }}>{task.notes}</div>
            </div>
            <input
              className="input"
              placeholder="Transcribed EN poster text..."
              value={task.transcribedSourceText}
              onChange={(e) => updateDraft(raw, { transcribedSourceText: e.target.value })}
            />
            <input
              className="input"
              placeholder="QA-approved ES poster text..."
              value={task.approvedTargetText}
              onChange={(e) => updateDraft(raw, { approvedTargetText: e.target.value })}
            />
            <select
              className="select"
              value={task.qaStatus}
              onChange={(e) => updateDraft(raw, { qaStatus: e.target.value })}
            >
              <option value="PENDING_TRANSCRIPTION">PENDING_TRANSCRIPTION</option>
              <option value="TEXT_APPROVED">TEXT_APPROVED</option>
              <option value="RENDERED">RENDERED</option>
              <option value="QA_PASSED">QA_PASSED</option>
              <option value="QA_FAILED">QA_FAILED</option>
            </select>
            <button className="btn btn-primary" onClick={() => void onSaveAsset(task)}>Save</button>
          </div>
        );
      })}
    </div>
  );
}
