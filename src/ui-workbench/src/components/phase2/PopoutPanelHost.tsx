import { useEffect, useState } from 'react';
import { ExternalLink } from 'lucide-react';
import { callRpcViaPrimaryWindow, subscribePopoutChildState, type PopoutSharedState } from '../../rpc/popoutSync';
import { RightInspectorPane } from '../RightInspectorPane';

/**
 * Detached multi-monitor panel window synchronized exclusively with the primary window via BroadcastChannel
 * so only ONE C# JsonRpcDispatcher bridge ever runs (Audit #6).
 */
export function PopoutPanelHost({ panelId }: { panelId: string }) {
  const [shared, setShared] = useState<PopoutSharedState | null>(null);

  useEffect(() => {
    return subscribePopoutChildState((next) => {
      setShared(next);
      document.documentElement.setAttribute('data-theme', next.theme);
      document.documentElement.style.setProperty('--accent', next.accentColor);
    });
  }, []);

  return (
    <div className="workbench-shell">
      <header className="top-strip" style={{ height: 34, minHeight: 34 }}>
        <div className="top-group" style={{ fontSize: 12 }}>
          <ExternalLink size={13} color="var(--accent)" />
          <strong>{shared?.projectName || 'Mod Localization Workbench'}</strong>
          {shared?.branchSlug && <span className="pill pill-humanedited mono">{shared.branchSlug}</span>}
        </div>
        <span className="mono" style={{ fontSize: 10.5, color: 'var(--text-muted)' }}>Synced via BroadcastChannel · {panelId}</span>
      </header>
      <div className="workspace-body">
        <div className="dock-panel-fill">
          <RightInspectorPane
            branchSlug={shared?.branchSlug}
            inspector={shared?.inspector}
            onApplyTm={async (unitId, text) => {
              if (!shared?.branchSlug) return;
              await callRpcViaPrimaryWindow('units.updateTranslation', {
                branchSlug: shared.branchSlug,
                unitId,
                targetText: text,
                reviewerComment: shared.inspector?.unit.reviewerComment ?? '',
                approve: false
              });
            }}
            onResolveCandidate={async (candidateId, accept, approve) => {
              if (!shared?.branchSlug) return;
              await callRpcViaPrimaryWindow('ai.resolveCandidate', {
                branchSlug: shared.branchSlug,
                candidateId,
                accept,
                approveImmediately: approve
              });
            }}
          />
        </div>
      </div>
    </div>
  );
}
