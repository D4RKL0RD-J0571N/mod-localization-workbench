import { useCallback, useEffect, useRef } from 'react';
import { callRpc } from '../rpc/bridge';
import type { ProjectWorkspaceSession } from '../types/workbench';

export const CURRENT_LAYOUT_VERSION = 1;
const STORAGE_PREFIX = 'mt_ws_session_v1:';

function readCachedSession(projectId: string): ProjectWorkspaceSession | null {
  try {
    const raw = localStorage.getItem(`${STORAGE_PREFIX}${projectId}`);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as ProjectWorkspaceSession;
    return parsed.layoutVersion === CURRENT_LAYOUT_VERSION ? parsed : { ...parsed, dockviewLayout: undefined, layoutVersion: CURRENT_LAYOUT_VERSION };
  } catch {
    return null;
  }
}

function writeCachedSession(projectId: string, session: ProjectWorkspaceSession): void {
  try {
    localStorage.setItem(`${STORAGE_PREFIX}${projectId}`, JSON.stringify(session));
  } catch { /* ignore storage quota errors */ }
}

/**
 * Debounced per-project workspace UI session synchronizer persisting dock layouts, tabs, filters,
 * and active unit keyed by immutable `projectId` (UUID) into host `workspace.state.json` + localStorage.
 */
export function useWorkspaceSession(projectId?: string, databasePath?: string) {
  const timerRef = useRef<number | null>(null);
  const pendingRef = useRef<ProjectWorkspaceSession | null>(null);

  const flushNow = useCallback(async () => {
    if (!projectId || !pendingRef.current) return;
    const payload = pendingRef.current;
    pendingRef.current = null;
    writeCachedSession(projectId, payload);
    try {
      await callRpc('session.saveProjectState', { projectId, projectSession: payload });
    } catch {
      // Keep localStorage copy active if host bridge is offline/mocked.
    }
  }, [projectId]);

  const scheduleSave = useCallback((partial: Partial<ProjectWorkspaceSession>) => {
    if (!projectId) return;
    const base = pendingRef.current ?? readCachedSession(projectId) ?? {
      lastKnownPath: databasePath ?? '',
      layoutVersion: CURRENT_LAYOUT_VERSION,
      activePerspective: 'fast-translation',
      activeTabId: 'tab-all'
    };
    pendingRef.current = {
      ...base,
      ...partial,
      lastKnownPath: databasePath || base.lastKnownPath,
      layoutVersion: CURRENT_LAYOUT_VERSION
    };
    writeCachedSession(projectId, pendingRef.current);

    if (timerRef.current !== null) window.clearTimeout(timerRef.current);
    timerRef.current = window.setTimeout(() => {
      timerRef.current = null;
      void flushNow();
    }, 400);
  }, [projectId, databasePath, flushNow]);

  const resolveInitialSession = useCallback((hostSession?: ProjectWorkspaceSession | null): ProjectWorkspaceSession | null => {
    if (!projectId) return null;
    if (hostSession) {
      return hostSession.layoutVersion === CURRENT_LAYOUT_VERSION
        ? hostSession
        : { ...hostSession, dockviewLayout: undefined, layoutVersion: CURRENT_LAYOUT_VERSION };
    }
    return readCachedSession(projectId);
  }, [projectId]);

  const resetLayout = useCallback(async () => {
    if (!projectId) return;
    const existing = readCachedSession(projectId);
    if (existing) writeCachedSession(projectId, { ...existing, dockviewLayout: undefined, layoutVersion: CURRENT_LAYOUT_VERSION });
    pendingRef.current = null;
    try {
      await callRpc('session.resetProjectLayout', { projectId });
    } catch { /* ignore */ }
  }, [projectId]);

  useEffect(() => {
    const onUnload = () => { void flushNow(); };
    window.addEventListener('beforeunload', onUnload);
    return () => {
      window.removeEventListener('beforeunload', onUnload);
      if (timerRef.current !== null) window.clearTimeout(timerRef.current);
    };
  }, [flushNow]);

  return { resolveInitialSession, scheduleSave, resetLayout };
}
