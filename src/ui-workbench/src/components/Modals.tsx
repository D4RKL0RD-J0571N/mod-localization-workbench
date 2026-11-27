import { useState } from 'react';
import type { AiPreflightEstimate } from '../types/workbench';

interface AiModalProps {
  branchSlug: string;
  onClose: () => void;
  onPreflight: (cfg: Record<string, unknown>) => Promise<AiPreflightEstimate>;
  onStartBatch: (cfg: Record<string, unknown>) => Promise<void>;
}

export function AiPreflightModal({ branchSlug, onClose, onPreflight, onStartBatch }: AiModalProps) {
  const [providerKind, setProviderKind] = useState('lmStudio');
  const [endpointUrl, setEndpointUrl] = useState('http://localhost:1234/v1');
  const [modelId, setModelId] = useState('qwen2.5-14b-instruct');
  const [apiKey, setApiKey] = useState('');
  const [maxUnits, setMaxUnits] = useState(50);
  const [estimate, setEstimate] = useState<AiPreflightEstimate | null>(null);
  const [busy, setBusy] = useState(false);

  const buildPayload = () => ({
    branchSlug,
    providerKind,
    endpointUrl,
    modelId,
    apiKey: apiKey || null,
    sourceLocale: 'en',
    targetLocale: 'es',
    recordSigs: ['INFO', 'QUST', 'BOOK', 'MESG'],
    batchSize: 10,
    maxConcurrency: 2,
    maxUnits
  });

  return (
    <div className="modal-backdrop">
      <div className="modal-box">
        <h3 style={{ margin: 0 }}>Optional AI Candidate Batch (Never Overwrites Approved)</h3>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 8 }}>
          <select className="select" value={providerKind} onChange={(e) => {
            const p = e.target.value;
            setProviderKind(p);
            if (p === 'lmStudio') setEndpointUrl('http://localhost:1234/v1');
            else if (p === 'ollama') setEndpointUrl('http://localhost:11434/v1');
            else if (p === 'gemini') setEndpointUrl('https://generativelanguage.googleapis.com/v1beta');
          }}>
            <option value="lmStudio">LM Studio (Local)</option>
            <option value="ollama">Ollama (Local)</option>
            <option value="gemini">Google Gemini</option>
            <option value="openAiCompat">OpenAI Compatible</option>
          </select>
          <input className="input" value={modelId} onChange={(e) => setModelId(e.target.value)} placeholder="Model ID" />
          <input className="input" value={endpointUrl} onChange={(e) => setEndpointUrl(e.target.value)} placeholder="Endpoint URL" />
          <input className="input" type="password" value={apiKey} onChange={(e) => setApiKey(e.target.value)} placeholder="API Key (optional local)" />
          <input className="input" type="number" value={maxUnits} onChange={(e) => setMaxUnits(Number(e.target.value))} />
        </div>

        {estimate && (
          <div className="card mono" style={{ fontSize: 12 }}>
            Eligible: {estimate.eligibleUnitCount} | Protected Excluded: {estimate.excludedProtectedCount} | PEX Locked: {estimate.excludedPexLocked}<br />
            Batches: {estimate.batchCount} | Est. Tokens: ~{estimate.estimatedInputTokens} in / ~{estimate.estimatedOutputTokens} out | Est. Cost: ${estimate.estimatedCostUsd}
          </div>
        )}

        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
          <button className="btn" onClick={onClose}>Close</button>
          <button className="btn" disabled={busy} onClick={async () => {
            setBusy(true);
            try { setEstimate(await onPreflight(buildPayload())); } finally { setBusy(false); }
          }}>Pre-Flight Estimate</button>
          <button className="btn btn-primary" disabled={busy || !estimate} onClick={async () => {
            setBusy(true);
            try { await onStartBatch(buildPayload()); onClose(); } finally { setBusy(false); }
          }}>Run Candidate Batch</button>
        </div>
      </div>
    </div>
  );
}

interface ExportModalProps {
  branchSlug: string;
  onClose: () => void;
  onExport: (profile: string, outputDir: string) => Promise<void>;
}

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
