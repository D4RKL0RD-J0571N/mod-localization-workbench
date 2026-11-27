interface WebViewHost {
  postMessage: (message: unknown) => void;
  addEventListener: (type: 'message', listener: (ev: MessageEvent) => void) => void;
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebViewHost;
    };
  }
}

type PendingCall = {
  resolve: (value: unknown) => void;
  reject: (err: Error) => void;
};

type NotificationHandler = (method: string, params: unknown) => void;

let nextId = 1;
const pending = new Map<string, PendingCall>();
const listeners = new Set<NotificationHandler>();
let initialized = false;

function ensureListener(): void {
  if (initialized || !window.chrome?.webview) return;
  initialized = true;

  window.chrome.webview.addEventListener('message', (event) => {
    const data = typeof event.data === 'string' ? JSON.parse(event.data) : event.data;
    if (data && typeof data.id !== 'undefined') {
      const key = String(data.id);
      const entry = pending.get(key);
      if (!entry) return;
      pending.delete(key);
      if (data.error) entry.reject(new Error(data.error.message ?? 'RPC Error'));
      else entry.resolve(data.result);
    } else if (data && data.method) {
      listeners.forEach((fn) => fn(data.method, data.params));
    }
  });
}

/**
 * Invokes a typed JSON-RPC 2.0 method on the in-process .NET 9 desktop host.
 */
export function callRpc<TResult>(method: string, params: Record<string, unknown> = {}): Promise<TResult> {
  ensureListener();
  const webview = window.chrome?.webview;
  if (!webview) {
    return Promise.reject(new Error('WebView2 host bridge unavailable (launch via ModTranslator.Host.Desktop.exe).'));
  }

  const id = String(nextId++);
  return new Promise<TResult>((resolve, reject) => {
    pending.set(id, { resolve: resolve as (v: unknown) => void, reject });
    webview.postMessage({ jsonrpc: '2.0', id, method, params });
  });
}

/**
 * Subscribes to server-pushed JSON-RPC notifications (such as ai.progress).
 */
export function subscribeNotifications(handler: NotificationHandler): () => void {
  ensureListener();
  listeners.add(handler);
  return () => listeners.delete(handler);
}
