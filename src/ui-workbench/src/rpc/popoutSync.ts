import { callRpc } from './bridge';
import type { AppThemeId, CascadeMatchResult, UnitContextInspectorDto } from '../types/workbench';

const CHANNEL_NAME = 'mod-workbench-sync';

export interface PopoutSharedState {
  projectName: string;
  branchSlug: string;
  theme: AppThemeId;
  accentColor: string;
  uiLanguage: string;
  inspector?: UnitContextInspectorDto;
  dictionaryMatch?: CascadeMatchResult | null;
}

type ChannelMsg =
  | { type: 'state-request' }
  | { type: 'state-sync'; payload: PopoutSharedState }
  | { type: 'rpc-req'; reqId: string; method: string; params?: Record<string, unknown> }
  | { type: 'rpc-res'; reqId: string; result?: unknown; error?: string };

/**
 * Registers the primary window's BroadcastChannel responder so detached pop-out windows
 * never open duplicate C# JsonRpcDispatcher bridges (Audit #6).
 */
export function registerPrimaryPopoutHub(getLatestState: () => PopoutSharedState): {
  broadcastState: (state: PopoutSharedState) => void;
  dispose: () => void;
} {
  if (typeof BroadcastChannel === 'undefined') {
    return { broadcastState: () => {}, dispose: () => {} };
  }

  const channel = new BroadcastChannel(CHANNEL_NAME);
  channel.onmessage = (ev: MessageEvent<ChannelMsg>) => {
    const msg = ev.data;
    if (!msg) return;
    if (msg.type === 'state-request') {
      channel.postMessage({ type: 'state-sync', payload: getLatestState() } satisfies ChannelMsg);
    } else if (msg.type === 'rpc-req') {
      void callRpc(msg.method, msg.params)
        .then((result) => channel.postMessage({ type: 'rpc-res', reqId: msg.reqId, result } satisfies ChannelMsg))
        .catch((err) => channel.postMessage({ type: 'rpc-res', reqId: msg.reqId, error: err instanceof Error ? err.message : String(err) } satisfies ChannelMsg));
    }
  };

  return {
    broadcastState: (payload) => channel.postMessage({ type: 'state-sync', payload } satisfies ChannelMsg),
    dispose: () => channel.close()
  };
}

/** Subscribes a detached pop-out child window to live state updates from the primary window via BroadcastChannel. */
export function subscribePopoutChildState(onState: (state: PopoutSharedState) => void): () => void {
  if (typeof BroadcastChannel === 'undefined') return () => {};
  const channel = new BroadcastChannel(CHANNEL_NAME);
  channel.onmessage = (ev: MessageEvent<ChannelMsg>) => {
    if (ev.data?.type === 'state-sync') onState(ev.data.payload);
  };
  channel.postMessage({ type: 'state-request' } satisfies ChannelMsg);
  return () => channel.close();
}

/** Sends a proxied RPC call from a pop-out child window through the primary window's single C# bridge. */
export function callRpcViaPrimaryWindow<T>(method: string, params?: Record<string, unknown>): Promise<T> {
  return new Promise((resolve, reject) => {
    if (typeof BroadcastChannel === 'undefined') {
      reject(new Error('BroadcastChannel unavailable.'));
      return;
    }

    const channel = new BroadcastChannel(CHANNEL_NAME);
    const reqId = `pop-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
    const timer = window.setTimeout(() => {
      channel.close();
      reject(new Error('Pop-out RPC proxy timed out waiting for primary window.'));
    }, 15_000);

    channel.onmessage = (ev: MessageEvent<ChannelMsg>) => {
      if (ev.data?.type === 'rpc-res' && ev.data.reqId === reqId) {
        window.clearTimeout(timer);
        channel.close();
        if (ev.data.error) reject(new Error(ev.data.error));
        else resolve(ev.data.result as T);
      }
    };
    channel.postMessage({ type: 'rpc-req', reqId, method, params } satisfies ChannelMsg);
  });
}

/** Opens a detached pop-out window for a supported panel using the same origin & BroadcastChannel sync. */
export function openPopoutPanelWindow(panelId: 'context-inspector' | 'dictionary-panel'): void {
  const url = new URL(window.location.href);
  url.searchParams.set('popout', panelId);
  window.open(url.toString(), `mt_popout_${panelId}`, 'width=480,height=780,menubar=no,toolbar=no,location=no');
}
