import { useEffect, useState } from 'react';
import { Check, Copy, RefreshCw, Terminal, Wifi, Wrench } from 'lucide-react';
import { callRpc } from '../rpc/bridge';
import type { AiConnectionProbeResult, AiPreflightEstimate, DetectedAiEndpointDto, McpToolInfoDto } from '../types/workbench';
import { buildBatchMcpPrompt } from '../utils/mcpPrompt';

interface AiConnectionModalProps {
  branchSlug: string;
  sourceLocale: string;
  targetLocale: string;
  availableRecordSigs: string[];
  queuedMcpCount: number;
  onNotify?: (kind: 'info' | 'success' | 'warn' | 'error', msg: string) => void;
  onClose: () => void;
  onPreflight: (cfg: Record<string, unknown>) => Promise<AiPreflightEstimate>;
  onStartBatch: (cfg: Record<string, unknown>) => Promise<void>;
}

function DetectedEndpointsStrip({ detected, loading, onSelect }: {
  detected: DetectedAiEndpointDto[]; loading: boolean; onSelect: (d: DetectedAiEndpointDto) => void;
}) {
  return (
    <div className="card">
      <div className="section-label" style={{ marginBottom: 2 }}>
        <span>Outbound AI Runtimes, API Keys &amp; CLIs ({detected.filter((d) => d.isOnline).length} Ready)</span>
        {loading && <span className="mono">Scanning...</span>}
      </div>
      <div style={{ fontSize: 11, color: 'var(--text-muted)', marginBottom: 6 }}>
        Providers that Mod Localization Workbench calls directly when you click <strong>Run Candidate Batch</strong>.
        External IDE agents (Antigravity, Claude Desktop, Cursor) connect <em>into</em> the Workbench via <strong>Inbound MCP Server</strong>.
      </div>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
        {detected.map((d) => (
          <button
            key={d.id}
            className="btn btn-sm"
            style={{ borderColor: d.isOnline ? 'var(--accent)' : 'var(--border)' }}
            onClick={() => onSelect(d)}
            title={`${d.endpointOrCommand} — ${d.notes}`}
          >
            <span className={`pill ${d.isOnline ? 'pill-approved' : 'pill-untranslated'}`}>{d.isOnline ? 'READY' : 'OFFLINE'}</span>
            {d.label}
            {d.latencyMs > 0 && <span className="mono" style={{ opacity: 0.7 }}>{d.latencyMs}ms</span>}
          </button>
        ))}
      </div>
    </div>
  );
}

const MCP_CLIENT_GUIDES: Record<'antigravity' | 'claude' | 'cursor' | 'generic', { label: string; configPath: string; hint: string }> = {
  antigravity: {
    label: 'Antigravity',
    configPath: '~/.gemini/config/mcp_config.json',
    hint: 'After saving or pasting into mcp_config.json, click MCP Servers → Refresh inside Antigravity.'
  },
  claude: {
    label: 'Claude Desktop',
    configPath: '%APPDATA%\\Claude\\claude_desktop_config.json',
    hint: 'Paste into claude_desktop_config.json and restart Claude Desktop to attach the MCP tools.'
  },
  cursor: {
    label: 'Cursor IDE',
    configPath: '~/.cursor/mcp.json',
    hint: 'Paste into Cursor mcp.json and toggle the server on in Cursor Settings → MCP.'
  },
  generic: {
    label: 'Generic stdio',
    configPath: 'MCP stdio client config',
    hint: 'Any MCP 2024-11-05 stdio client can spawn ModLocalizationWorkbench.exe mcp-serve --proj <path.locproj>.'
  }
};

function McpServerBridgeCard({ branchSlug, queuedMcpCount, onNotify }: {
  branchSlug: string;
  queuedMcpCount: number;
  onNotify?: (kind: 'info' | 'success' | 'warn' | 'error', msg: string) => void;
}) {
  const [snippet, setSnippet] = useState<{ databasePath: string; configJson: string } | null>(null);
  const [client, setClient] = useState<'antigravity' | 'claude' | 'cursor' | 'generic'>('antigravity');
  const [copied, setCopied] = useState<'json' | 'prompt' | null>(null);
  const [writingCfg, setWritingCfg] = useState(false);

  useEffect(() => {
    void callRpc<{ databasePath: string; configJson: string }>('ai.getMcpServerSnippet').then(setSnippet);
  }, []);

  const guide = MCP_CLIENT_GUIDES[client];

  const writeAntigravityConfig = async () => {
    setWritingCfg(true);
    try {
      const r = await callRpc<{ configPath: string }>('ai.writeAntigravityMcpConfig');
      onNotify?.('success', `Updated ${r.configPath}. Click MCP Servers → Refresh in Antigravity.`);
    } catch (e) {
      onNotify?.('error', e instanceof Error ? e.message : String(e));
    } finally {
      setWritingCfg(false);
    }
  };

  return (
    <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 8 }} data-testid="inbound-mcp-card">
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' }}>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)', flex: 1 }}>
          External AI IDEs connect <strong>INTO</strong> this Workbench via <code>mcp-serve</code>.
          They do not appear under Outbound Runtimes — configure your IDE once below, then use <strong>Queue MCP</strong> or <strong>Copy MCP Ref</strong> on any string.
        </div>
        <span className="pill pill-mcp-queue mono" data-testid="modal-mcp-queue-badge">
          Queued for MCP: {queuedMcpCount} unit(s)
        </span>
      </div>

      <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap', alignItems: 'center' }}>
        {(Object.keys(MCP_CLIENT_GUIDES) as Array<keyof typeof MCP_CLIENT_GUIDES>).map((k) => (
          <button key={k} type="button" className={`btn btn-sm ${client === k ? 'btn-primary' : ''}`} onClick={() => setClient(k)}>
            {MCP_CLIENT_GUIDES[k].label}
          </button>
        ))}
        <span className="mono" style={{ fontSize: 11, color: 'var(--text-muted)', marginLeft: 'auto' }}>{guide.configPath}</span>
      </div>

      <pre className="source-box mono" style={{ maxHeight: 150, fontSize: 11, margin: 0 }}>{snippet?.configJson ?? 'Loading...'}</pre>
      <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>{guide.hint}</div>

      <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' }}>
        <button
          type="button"
          className="btn btn-sm"
          onClick={() => {
            const prompt = queuedMcpCount > 0
              ? buildBatchMcpPrompt(branchSlug, [], true)
              : `Inspect my active selection in Mod Localization Workbench via get_active_selection, validate_translation_qa, and submit_translation_candidates.`;
            void navigator.clipboard.writeText(prompt);
            setCopied('prompt');
          }}
        >
          <Copy size={12} /> {copied === 'prompt' ? 'Copied Prompt!' : 'Copy Agent Prompt'}
        </button>

        <div style={{ display: 'flex', gap: 6 }}>
          {client === 'antigravity' && (
            <button type="button" className="btn btn-sm" disabled={writingCfg} onClick={() => void writeAntigravityConfig()}>
              <Wrench size={12} /> {writingCfg ? 'Writing...' : 'Write Antigravity MCP Config'}
            </button>
          )}
          <button className="btn btn-sm btn-primary" disabled={!snippet} onClick={() => {
            if (snippet) { void navigator.clipboard.writeText(snippet.configJson); setCopied('json'); }
          }}>
            {copied === 'json' ? <><Check size={12} /> Copied JSON!</> : 'Copy MCP Config'}
          </button>
        </div>
      </div>
    </div>
  );
}

/** Dynamic AI / CLI / MCP Connection & Batch Pre-Flight Modal. */
export function AiConnectionModal({ branchSlug, sourceLocale, targetLocale, availableRecordSigs, queuedMcpCount, onNotify, onClose, onPreflight, onStartBatch }: AiConnectionModalProps) {
  const [mode, setMode] = useState<'http' | 'cli' | 'mcpClient' | 'mcpServer'>('http');
  const [providerKind, setProviderKind] = useState('lmStudio');
  const [endpointUrl, setEndpointUrl] = useState('http://127.0.0.1:1234/v1');
  const [modelId, setModelId] = useState('qwen2.5-14b-instruct');
  const [apiKey, setApiKey] = useState('');
  const [cliCommand, setCliCommand] = useState('ollama');
  const [cliArgsTemplate, setCliArgsTemplate] = useState('run {model}');
  const [mcpCommand, setMcpCommand] = useState('');
  const [mcpArgsText, setMcpArgsText] = useState('');
  const [mcpToolName, setMcpToolName] = useState('');
  const [mcpTools, setMcpTools] = useState<McpToolInfoDto[]>([]);
  const [maxUnits, setMaxUnits] = useState(50);
  const [selectedSigs, setSelectedSigs] = useState<string[]>([]);
  const [detected, setDetected] = useState<DetectedAiEndpointDto[]>([]);
  const [discoveredModels, setDiscoveredModels] = useState<string[]>([]);
  const [probeResult, setProbeResult] = useState<AiConnectionProbeResult | null>(null);
  const [estimate, setEstimate] = useState<AiPreflightEstimate | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !busy) onClose(); };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [busy, onClose]);

  const scan = async () => {
    setBusy(true);
    setError('');
    try { setDetected(await callRpc<DetectedAiEndpointDto[]>('ai.detectConnections')); }
    catch (e) { setError(e instanceof Error ? e.message : String(e)); }
    finally { setBusy(false); }
  };

  useEffect(() => { void scan(); }, []);

  const applyDetected = (d: DetectedAiEndpointDto) => {
    setEstimate(null);
    setProbeResult(null);
    setDiscoveredModels(d.availableModels);
    if (d.availableModels.length > 0) setModelId(d.availableModels[0]);
    if (d.providerKind === 'cliAgent') {
      setMode('cli');
      setProviderKind('cliAgent');
      setCliCommand(d.endpointOrCommand);
      setCliArgsTemplate(d.argsTemplate);
    } else if (d.providerKind === 'mcpClient') {
      setMode('mcpClient');
      setProviderKind('mcpClient');
      setMcpCommand(d.endpointOrCommand);
      setMcpArgsText(d.argsTemplate);
    } else {
      setMode('http');
      setProviderKind(d.providerKind);
      setEndpointUrl(d.endpointOrCommand);
    }
  };

  const buildPayload = () => ({
    branchSlug,
    providerKind: mode === 'cli' ? 'cliAgent' : mode === 'mcpClient' ? 'mcpClient' : providerKind,
    endpointUrl,
    modelId,
    apiKey: apiKey || null,
    sourceLocale,
    targetLocale,
    recordSigs: selectedSigs.length > 0 ? selectedSigs : null,
    batchSize: 10,
    maxConcurrency: mode === 'http' ? 2 : 1,
    maxUnits,
    cliCommand,
    cliArgsTemplate,
    mcpCommand,
    mcpArgs: mcpArgsText.split(/\s+/).filter(Boolean),
    mcpToolName: mcpToolName || null
  });

  const toggleSig = (sig: string) => {
    setEstimate(null);
    setSelectedSigs((prev) => (prev.includes(sig) ? prev.filter((s) => s !== sig) : [...prev, sig]));
  };

  return (
    <div className="modal-backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget && !busy) onClose(); }}>
      <div className="modal-box modal-box-wide">
        <div className="modal-header">
          <h3 style={{ margin: 0 }}>AI, CLI &amp; MCP Connections ({sourceLocale.toUpperCase()} → {targetLocale.toUpperCase()})</h3>
          <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void scan()}><RefreshCw size={12} /> Rescan</button>
        </div>

        <DetectedEndpointsStrip detected={detected} loading={busy} onSelect={applyDetected} />

        <div className="tabs-bar">
          <button className={`tab-btn ${mode === 'http' ? 'active' : ''}`} onClick={() => setMode('http')}>Outbound HTTP / Local</button>
          <button className={`tab-btn ${mode === 'cli' ? 'active' : ''}`} onClick={() => setMode('cli')}>Outbound CLI</button>
          <button className={`tab-btn ${mode === 'mcpClient' ? 'active' : ''}`} onClick={() => setMode('mcpClient')}>Outbound MCP</button>
          <button className={`tab-btn ${mode === 'mcpServer' ? 'active' : ''}`} onClick={() => setMode('mcpServer')}>
            Inbound MCP Server (Antigravity / Claude)
          </button>
        </div>

        {mode === 'mcpServer' ? <McpServerBridgeCard branchSlug={branchSlug} queuedMcpCount={queuedMcpCount} onNotify={onNotify} /> : (
          <>
            {mode === 'http' && (
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 8 }}>
                <select className="select" value={providerKind} onChange={(e) => setProviderKind(e.target.value)}>
                  <option value="lmStudio">LM Studio (Local)</option>
                  <option value="ollama">Ollama (Local)</option>
                  <option value="gemini">Google Gemini API</option>
                  <option value="openAiCompat">OpenAI Compatible</option>
                </select>
                <input className="input" list="discovered-models-list" value={modelId} onChange={(e) => setModelId(e.target.value)} placeholder="Model ID" />
                <datalist id="discovered-models-list">
                  {discoveredModels.map((m) => <option key={m} value={m} />)}
                </datalist>
                <input className="input" value={endpointUrl} onChange={(e) => setEndpointUrl(e.target.value)} placeholder="Endpoint URL" />
                <input className="input" type="password" value={apiKey} onChange={(e) => setApiKey(e.target.value)} placeholder="API Key (or use env var)" />
              </div>
            )}

            {mode === 'cli' && (
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: 8 }}>
                <input className="input" value={cliCommand} onChange={(e) => setCliCommand(e.target.value)} placeholder="CLI executable (ollama, gemini, claude...)" />
                <input className="input" value={cliArgsTemplate} onChange={(e) => setCliArgsTemplate(e.target.value)} placeholder="Args template (e.g. run {model})" />
                <input className="input" value={modelId} onChange={(e) => setModelId(e.target.value)} placeholder="Model ID for {model}" />
              </div>
            )}

            {mode === 'mcpClient' && (
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: 8 }}>
                <input className="input" value={mcpCommand} onChange={(e) => setMcpCommand(e.target.value)} placeholder="MCP server command (node, python, uvx...)" />
                <input className="input" value={mcpArgsText} onChange={(e) => setMcpArgsText(e.target.value)} placeholder="Server args (space separated)" />
                <select className="select" value={mcpToolName} onChange={(e) => setMcpToolName(e.target.value)}>
                  <option value="">{mcpTools.length === 0 ? 'Probe tools first...' : 'Select MCP tool...'}</option>
                  {mcpTools.map((t) => <option key={t.name} value={t.name}>{t.name}</option>)}
                </select>
              </div>
            )}

            <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
              <label style={{ fontSize: 12 }}>Max Units:</label>
              <input className="input" style={{ width: 84 }} type="number" min={1} value={maxUnits} onChange={(e) => setMaxUnits(Math.max(1, Number(e.target.value)))} />
              <button type="button" className="btn btn-sm" disabled={busy} onClick={async () => {
                setBusy(true); setError('');
                try {
                  const res = await callRpc<AiConnectionProbeResult>('ai.testConnection', buildPayload());
                  setProbeResult(res);
                  if (res.discoveredModels.length > 0) setDiscoveredModels(res.discoveredModels);
                  if (res.mcpTools.length > 0) { setMcpTools(res.mcpTools); if (!mcpToolName) setMcpToolName(res.mcpTools[0].name); }
                } catch (e) { setError(e instanceof Error ? e.message : String(e)); }
                finally { setBusy(false); }
              }}>{mode === 'cli' ? <Terminal size={12} /> : <Wifi size={12} />} Test / Probe</button>
              {probeResult && <span className={`pill ${probeResult.success ? 'pill-approved' : 'pill-qa-error'}`}>{probeResult.message} ({probeResult.latencyMs}ms)</span>}
            </div>

            {availableRecordSigs.length > 0 && (
              <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                <div className="section-label" style={{ marginBottom: 0 }}>
                  <span>Target Record Types ({selectedSigs.length === 0 ? 'All Untranslated' : `${selectedSigs.length} selected`})</span>
                  {selectedSigs.length > 0 && <button type="button" className="btn btn-sm" onClick={() => setSelectedSigs([])}>All</button>}
                </div>
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: 4 }}>
                  {availableRecordSigs.map((sig) => (
                    <button key={sig} type="button" className={`btn btn-sm ${selectedSigs.includes(sig) ? 'btn-primary' : ''}`} onClick={() => toggleSig(sig)}>
                      {sig}
                    </button>
                  ))}
                </div>
              </div>
            )}

            {error && <div className="inline-error">{error}</div>}

            {estimate && (
              <div className="card mono" style={{ fontSize: 12 }}>
                Eligible: {estimate.eligibleUnitCount} | Protected Excluded: {estimate.excludedProtectedCount} | PEX Locked: {estimate.excludedPexLockedCount}<br />
                Batches: {estimate.batchCount} | Est. Tokens: ~{estimate.estimatedInputTokens} in / ~{estimate.estimatedOutputTokens} out | Est. Cost: ${estimate.estimatedCostUsd}
              </div>
            )}
          </>
        )}

        <div className="modal-footer">
          <button type="button" className="btn" disabled={busy} onClick={onClose}>Close</button>
          {mode !== 'mcpServer' && (
            <>
              <button type="button" className="btn" disabled={busy} onClick={async () => {
                setBusy(true); setError('');
                try { setEstimate(await onPreflight(buildPayload())); }
                catch (e) { setError(e instanceof Error ? e.message : String(e)); }
                finally { setBusy(false); }
              }}>Pre-Flight Estimate</button>
              <button type="button" className="btn btn-primary" disabled={busy || !estimate} onClick={async () => {
                setBusy(true); setError('');
                try { await onStartBatch(buildPayload()); onClose(); }
                catch (e) { setError(e instanceof Error ? e.message : String(e)); }
                finally { setBusy(false); }
              }}>{busy ? 'Running Batch...' : 'Run Candidate Batch'}</button>
            </>
          )}
        </div>
      </div>
    </div>
  );
}
