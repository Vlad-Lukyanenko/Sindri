import { useCallback, useRef, useState } from "react";
import type { Dispatch, SetStateAction } from "react";
import type { WebApp } from "../types";
import { appsApi } from "../api";

export interface UseInstalledAppsResult {
  /** Currently selected server's applications (empty until first load). */
  apps: WebApp[];
  /** Update the selected server's application list (also invalidates in-flight refreshes). */
  setApps: Dispatch<SetStateAction<WebApp[]>>;
  /** Fast database list followed by a background live-status refresh. */
  loadApps: (serverId: string) => Promise<void>;
  /** Drop the in-memory per-server cache (e.g. on logout). */
  clearApps: () => void;
  /** True only when the selected server has no cached data yet (show skeleton). */
  initialLoading: boolean;
  /** True while a live SSH status refresh is in flight for the selected server. */
  syncingStatus: boolean;
  /** Non-fatal live-sync error message, shown without hiding the cached cards. */
  statusError: string | null;
}

/**
 * Stale-While-Revalidate cache of installed apps keyed by server id. Switching back to
 * an already-visited server renders instantly from memory, then the live Docker status
 * is quietly refreshed in the background.
 */
export function useInstalledApps(selectedServerId: string | null): UseInstalledAppsResult {
  const [appsByServer, setAppsByServer] = useState<Record<string, WebApp[]>>({});
  const appsByServerRef = useRef<Record<string, WebApp[]>>({});
  const controllersRef = useRef<Map<string, AbortController>>(new Map());
  const generationRef = useRef<Map<string, number>>(new Map());

  const [syncingServerId, setSyncingServerId] = useState<string | null>(null);
  const [statusError, setStatusError] = useState<string | null>(null);

  const selectedServerIdRef = useRef(selectedServerId);
  selectedServerIdRef.current = selectedServerId;

  const commit = useCallback((serverId: string, next: WebApp[]) => {
    appsByServerRef.current = { ...appsByServerRef.current, [serverId]: next };
    setAppsByServer(appsByServerRef.current);
  }, []);

  const setApps = useCallback<Dispatch<SetStateAction<WebApp[]>>>(
    (updater) => {
      const serverId = selectedServerIdRef.current;
      if (!serverId) return;

      const current = appsByServerRef.current[serverId] ?? [];
      const next =
        typeof updater === "function" ? (updater as (prev: WebApp[]) => WebApp[])(current) : updater;

      // Invalidate any in-flight refresh so a stale response can't overwrite this local change.
      const generation = (generationRef.current.get(serverId) ?? 0) + 1;
      generationRef.current.set(serverId, generation);
      controllersRef.current.get(serverId)?.abort();
      controllersRef.current.delete(serverId);

      commit(serverId, next);
    },
    [commit]
  );

  const clearApps = useCallback(() => {
    controllersRef.current.forEach((controller) => controller.abort());
    controllersRef.current.clear();
    generationRef.current.clear();
    appsByServerRef.current = {};
    setAppsByServer({});
    setSyncingServerId(null);
    setStatusError(null);
  }, []);

  const loadApps = useCallback(async (serverId: string) => {
    // Supersede any previous request for this server.
    controllersRef.current.get(serverId)?.abort();
    controllersRef.current.delete(serverId);

    const controller = new AbortController();
    controllersRef.current.set(serverId, controller);

    const generation = (generationRef.current.get(serverId) ?? 0) + 1;
    generationRef.current.set(serverId, generation);

    const isCurrent = () =>
      !controller.signal.aborted && generationRef.current.get(serverId) === generation;

    const hasCache = appsByServerRef.current[serverId] !== undefined;

    // Step 1 (instant render): fast database list, only when we have no cached copy yet.
    if (!hasCache) {
      try {
        const list = await appsApi.list(serverId, controller.signal);
        if (isCurrent()) {
          commit(serverId, list);
          setStatusError(null);
        }
      } catch (err) {
        if (isCurrent()) {
          commit(serverId, []);
          setStatusError(err instanceof Error ? err.message : "Could not load applications.");
        }
      }
    }

    // Step 2 (background refresh): live SSH status, applied quietly.
    if (!isCurrent()) return;
    setSyncingServerId(serverId);
    try {
      const fresh = await appsApi.liveStatus(serverId, controller.signal);
      if (isCurrent()) {
        commit(serverId, fresh);
        setStatusError(null);
      }
    } catch (err) {
      if (isCurrent()) {
        setStatusError(err instanceof Error ? err.message : "Could not sync live status.");
      }
    } finally {
      if (isCurrent()) {
        setSyncingServerId((prev) => (prev === serverId ? null : prev));
      }
    }
  }, [commit]);

  const initialLoading =
    selectedServerId !== null && appsByServer[selectedServerId] === undefined;

  return {
    apps: selectedServerId !== null ? appsByServer[selectedServerId] ?? [] : [],
    setApps,
    loadApps,
    clearApps,
    initialLoading,
    syncingStatus: syncingServerId !== null && syncingServerId === selectedServerId,
    statusError,
  };
}