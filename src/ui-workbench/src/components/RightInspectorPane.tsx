import { useState } from 'react';
import { Check, Sparkles, User, X } from 'lucide-react';
import type { UnitContextInspectorDto } from '../types/workbench';
import { CopyableValue } from './CopyableValue';

interface RightInspectorPaneProps {
  inspector?: UnitContextInspectorDto;
  onApplyTm: (unitId: number, targetText: string) => Promise<void>;
  onResolveCandidate: (candidateId: number, accept: boolean, approve: boolean) => Promise<void>;
}

function ContextTab({ inspector }: { inspector: UnitContextInspectorDto }) {
  const u = inspector.unit;
  const estSec = u.fuzDurationMs && u.fuzDurationMs > 0 ? u.fuzDurationMs / 1000 : Math.max(2.0, u.sourceText.length / 15.0);
  const cps = (u.targetText.length / estSec).toFixed(1);

  return (
    <>
      {inspector.speaker && (
        <div className="card">
          <div className="section-label">Speaker NPC</div>
          <div style={{ display: 'flex', alignItems: 'center', gap: 6, fontWeight: 600 }}>
            <User size={14} /> <CopyableValue value={inspector.speaker.displayName || inspector.speaker.edid} mono={false} />
            <span className="pill pill-humanedited">{inspector.speaker.gender}</span>
          </div>
          <div className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)', marginTop: 4, display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <CopyableValue value={inspector.speaker.formKey} />
            <CopyableValue value={inspector.speaker.edid} />
          </div>
        </div>
      )}
      {inspector.quest && (
        <div className="card">
          <div className="section-label">Owning Quest &amp; Topic</div>
          <div style={{ fontWeight: 600 }}><CopyableValue value={inspector.quest.displayName || inspector.quest.edid} mono={false} /></div>
          <div style={{ marginTop: 3 }}><CopyableValue value={inspector.quest.edid} className="mono" /></div>
          {inspector.topicTitle && <div style={{ color: 'var(--text-secondary)', marginTop: 2 }}>Topic: <CopyableValue value={inspector.topicTitle} mono={false} /></div>}
        </div>
      )}
      {u.recordSig === 'INFO' && (
        <div className="card">
          <div className="section-label">Subtitle Pacing</div>
          <div className="mono" style={{ fontSize: 12 }}>{cps} chars/sec ({estSec.toFixed(1)}s {u.fuzDurationMs ? '.FUZ' : 'Fuz Ro D-oh silent'})</div>
        </div>
      )}
      {inspector.callSiteNote && (
        <div className="card">
          <div className="section-label">Papyrus Call-Site Proof</div>
          <CopyableValue value={inspector.callSiteNote} className="mono" />
          <div style={{ marginTop: 4, fontSize: 11, color: 'var(--text-secondary)' }}>Safety Tier: {u.pexSafetyTier}</div>
        </div>
      )}
      {inspector.dialogueThread.length > 0 && (
        <div className="card">
          <div className="section-label">Topic Thread</div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
            {inspector.dialogueThread.map((line) => (
              <div key={line.unitId} style={{ padding: 6, borderRadius: 4, border: '1px solid var(--border)', background: line.isCurrent ? 'var(--bg-selected)' : 'var(--bg-panel)' }}>
                <div style={{ fontSize: 11, fontWeight: 600 }}>{line.speakerName}</div>
                <div style={{ fontSize: 12 }}>{line.sourceText}</div>
              </div>
            ))}
          </div>
        </div>
      )}
    </>
  );
}

function TmAndAiTab({ inspector, onApplyTm, onResolveCandidate }: {
  inspector: UnitContextInspectorDto;
  onApplyTm: (unitId: number, text: string) => Promise<void>;
  onResolveCandidate: (candidateId: number, accept: boolean, approve: boolean) => Promise<void>;
}) {
  const u = inspector.unit;
  return (
    <>
      <div className="section-label">AI Candidates (Human Review Required)</div>
      {inspector.aiCandidates.length === 0 && <div className="card" style={{ color: 'var(--text-muted)' }}>No AI candidates generated for this unit.</div>}
      {inspector.aiCandidates.map((cand) => (
        <div key={cand.candidateId} className="card">
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 4 }}>
            <span className="mono" style={{ fontSize: 11 }}><Sparkles size={11} /> {cand.modelId}</span>
            <span className={`pill ${cand.qaPassed ? 'pill-approved' : 'pill-qa-error'}`}>{cand.status}</span>
          </div>
          <div style={{ marginBottom: 6 }}><CopyableValue value={cand.candidateText} mono={false} /></div>
          {cand.status === 'PENDING_REVIEW' && (
            <div style={{ display: 'flex', gap: 6 }}>
              <button type="button" className="btn btn-primary" style={{ height: 24 }} onClick={() => void onResolveCandidate(cand.candidateId, true, true)}><Check size={12} /> Accept &amp; Approve</button>
              <button type="button" className="btn" style={{ height: 24 }} onClick={() => void onResolveCandidate(cand.candidateId, false, false)}><X size={12} /> Reject</button>
            </div>
          )}
        </div>
      ))}
      <div className="section-label">Offline Trigram Translation Memory</div>
      {inspector.tmMatches.length === 0 && <div className="card" style={{ color: 'var(--text-muted)' }}>No fuzzy TM matches found.</div>}
      {inspector.tmMatches.map((tm) => (
        <div key={tm.tmId} className="card">
          <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 11, marginBottom: 4 }}>
            <span className="mono">{Math.round(tm.similarity * 100)}% · {tm.provenance}</span>
            <button type="button" className="btn" style={{ height: 22, fontSize: 11 }} onClick={() => void onApplyTm(u.unitId, tm.targetText)}>Apply</button>
          </div>
          <div style={{ color: 'var(--text-secondary)', fontSize: 11 }}>{tm.sourceText}</div>
          <div style={{ marginTop: 3 }}>{tm.targetText}</div>
        </div>
      ))}
    </>
  );
}

function QaAndAuditTab({ inspector, qaIssues }: {
  inspector: UnitContextInspectorDto;
  qaIssues: Array<{ ruleCode: string; severity: string; message: string }>;
}) {
  return (
    <>
      <div className="section-label">Deterministic QA Findings</div>
      {qaIssues.length === 0 && <div className="card" style={{ color: 'var(--text-muted)' }}>No QA issues detected.</div>}
      {qaIssues.map((iss, idx) => (
        <div key={idx} className="card">
          <div className="mono" style={{ fontSize: 11, fontWeight: 600 }}>{iss.ruleCode} ({iss.severity})</div>
          <div style={{ marginTop: 2 }}>{iss.message}</div>
        </div>
      ))}
      <div className="section-label">Immutable Revision Log</div>
      {inspector.revisions.map((rev) => (
        <div key={rev.revId} className="card">
          <div className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>{rev.actorKind} ({rev.actorLabel}) · {rev.prevState} → {rev.newState}</div>
          <div style={{ marginTop: 3 }}>{rev.newTargetText}</div>
        </div>
      ))}
    </>
  );
}

/** Right-hand relational context, AI candidate review, fuzzy TM, and audit inspector pane. */
export function RightInspectorPane({ inspector, onApplyTm, onResolveCandidate }: RightInspectorPaneProps) {
  const [tab, setTab] = useState<'context' | 'tm' | 'qa'>('context');
  if (!inspector) {
    return (
      <aside className="right-inspector" style={{ alignItems: 'center', justifyContent: 'center', color: 'var(--text-muted)' }}>
        Relational Context Inspector
      </aside>
    );
  }

  const qaIssues: Array<{ ruleCode: string; severity: string; message: string }> = (() => {
    try { return JSON.parse(inspector.unit.qaReportJson || '[]'); } catch { return []; }
  })();

  return (
    <aside className="right-inspector">
      <div className="tabs-bar">
        <button type="button" className={`tab-btn ${tab === 'context' ? 'active' : ''}`} onClick={() => setTab('context')}>Context</button>
        <button type="button" className={`tab-btn ${tab === 'tm' ? 'active' : ''}`} onClick={() => setTab('tm')}>
          TM &amp; AI ({inspector.aiCandidates.filter((c) => c.status === 'PENDING_REVIEW').length})
        </button>
        <button type="button" className={`tab-btn ${tab === 'qa' ? 'active' : ''}`} onClick={() => setTab('qa')}>QA &amp; Audit ({qaIssues.length})</button>
      </div>
      <div className="inspector-body">
        {tab === 'context' && <ContextTab inspector={inspector} />}
        {tab === 'tm' && <TmAndAiTab inspector={inspector} onApplyTm={onApplyTm} onResolveCandidate={onResolveCandidate} />}
        {tab === 'qa' && <QaAndAuditTab inspector={inspector} qaIssues={qaIssues} />}
      </div>
    </aside>
  );
}
