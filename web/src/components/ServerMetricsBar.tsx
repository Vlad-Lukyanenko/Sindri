import { useCallback, useEffect, useRef, useState } from "react";
import {
  Cpu,
  MemoryStick,
  HardDrive,
  Clock,
  RefreshCw,
  AlertCircle,
  Trash2,
  Loader2,
  CheckCircle2,
  XCircle,
  ChevronDown,
} from "lucide-react";
import { serversApi } from "../api";
import type { ServerMetrics, ServerMetricsResponse } from "../types";

type PruneNotice = {
  kind: "freed" | "empty" | "error";
  text: string;
  detail?: string;
};

interface ServerMetricsBarProps {
  serverId: string;
  snapshot?: ServerMetricsResponse;
  onSnapshotChange: (
    serverId: string,
    update: (previous: ServerMetricsResponse | undefined) => ServerMetricsResponse | undefined,
  ) => void;
  onMetricsChange: (serverId: string, metrics: ServerMetrics | null) => void;
  refreshTrigger?: number;
  mobileCollapsed?: boolean;
  onToggleMobileCollapsed?: () => void;
}

const POLL_INTERVAL_MS = 10_000;

function formatBytes(bytes: number): string {
  if (bytes <= 0) return "0 B";
  const units = ["B", "KB", "MB", "GB", "TB"];
  let value = bytes;
  let unitIdx = 0;
  while (value >= 1024 && unitIdx < units.length - 1) {
    value /= 1024;
    unitIdx++;
  }
  return `${value >= 100 ? value.toFixed(0) : value.toFixed(1)} ${units[unitIdx]}`;
}

function formatUptime(totalSeconds: number): string {
  const days = Math.floor(totalSeconds / 86400);
  const hours = Math.floor((totalSeconds % 86400) / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);

  if (days > 0) return `${days}d ${hours}h ${minutes}m`;
  if (hours > 0) return `${hours}h ${minutes}m`;
  return `${minutes}m`;
}

function parseUtc(value: string | null): string | null {
  if (!value) return null;
  return /(Z|[+-]\d{2}:\d{2})$/.test(value) ? value : `${value}Z`;
}

function getBarColor(percent: number): string {
  if (percent > 85) return "bg-red-500";
  if (percent >= 70) return "bg-amber-400";
  return "bg-emerald-500";
}

function getPercentTextColor(percent: number): string {
  if (percent > 85) return "text-red-400";
  if (percent >= 70) return "text-amber-300";
  return "text-primary";
}

export function ServerMetricsBar({
  serverId,
  snapshot,
  onSnapshotChange,
  onMetricsChange,
  refreshTrigger = 0,
  mobileCollapsed = false,
  onToggleMobileCollapsed,
}: ServerMetricsBarProps) {
  const metrics = snapshot?.metrics ?? null;
  const autoEnabled = snapshot?.autoMetricsEnabled ?? null;
  const updatedAt = metrics?.collectedAt ?? parseUtc(snapshot?.metricsUpdatedAt ?? null);
  const [togglingAuto, setTogglingAuto] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmPruneOpen, setConfirmPruneOpen] = useState(false);
  const [pruning, setPruning] = useState(false);
  const [pruneNotice, setPruneNotice] = useState<PruneNotice | null>(null);
  const mountedRef = useRef(false);
  const requestRef = useRef<AbortController | null>(null);
  const previousRefreshTrigger = useRef(refreshTrigger);
  const popoverRef = useRef<HTMLDivElement | null>(null);
  const pruneBtnRef = useRef<HTMLButtonElement | null>(null);
  const noticeTimerRef = useRef<number | null>(null);

  const fetchMetrics = useCallback(
    async (isManual = false) => {
      if (requestRef.current && !isManual) return;
      requestRef.current?.abort();
      const request = new AbortController();
      requestRef.current = request;
      if (isManual) setRefreshing(true);

      try {
        const data = await serversApi.getMetrics(serverId, isManual, request.signal);
        if (request.signal.aborted) return;
        onSnapshotChange(serverId, () => data);
        onMetricsChange(serverId, data.metrics);
        setError(null);
      } catch (err) {
        if (request.signal.aborted) return;
        onMetricsChange(serverId, null);
        setError(err instanceof Error ? err.message : "Failed to fetch metrics");
      } finally {
        if (requestRef.current === request) {
          requestRef.current = null;
          setRefreshing(false);
        }
      }
    },
    [serverId, onSnapshotChange, onMetricsChange]
  );

  const showPruneNotice = useCallback((notice: PruneNotice) => {
    setPruneNotice(notice);
    if (noticeTimerRef.current !== null) {
      window.clearTimeout(noticeTimerRef.current);
    }
    noticeTimerRef.current = window.setTimeout(() => {
      setPruneNotice(null);
      noticeTimerRef.current = null;
    }, 5000);
  }, []);

  const handlePruneDocker = useCallback(async () => {
    const targetServerId = serverId;
    setConfirmPruneOpen(false);
    setPruning(true);

    try {
      const res = await serversApi.pruneDocker(targetServerId);
      if (!mountedRef.current) return;

      await fetchMetrics(true);
      if (!mountedRef.current) return;

      if (res.reclaimedBytes > 0) {
        showPruneNotice({
          kind: "freed",
          text: `Freed ${formatBytes(res.reclaimedBytes)}`,
          detail: res.details || undefined,
        });
      } else {
        showPruneNotice({
          kind: "empty",
          text: "Nothing to prune",
          detail: res.details || undefined,
        });
      }
    } catch (err) {
      if (!mountedRef.current) return;
      showPruneNotice({
        kind: "error",
        text: err instanceof Error ? err.message : "Docker prune failed",
      });
    } finally {
      if (mountedRef.current) {
        setPruning(false);
      }
    }
  }, [serverId, fetchMetrics, showPruneNotice]);

  useEffect(() => {
    if (!confirmPruneOpen) return;

    const handlePointerDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (
        popoverRef.current?.contains(target) ||
        pruneBtnRef.current?.contains(target)
      ) {
        return;
      }
      setConfirmPruneOpen(false);
    };

    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setConfirmPruneOpen(false);
      }
    };

    document.addEventListener("mousedown", handlePointerDown);
    document.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handlePointerDown);
      document.removeEventListener("keydown", handleKeyDown);
    };
  }, [confirmPruneOpen]);

  useEffect(() => {
    mountedRef.current = true;
    onMetricsChange(serverId, null);

    // Server decides: with auto-refresh off it returns the cached snapshot without SSH.
    void fetchMetrics(false);

    return () => {
      mountedRef.current = false;
      requestRef.current?.abort();
      requestRef.current = null;
      if (noticeTimerRef.current !== null) {
        window.clearTimeout(noticeTimerRef.current);
        noticeTimerRef.current = null;
      }
    };
  }, [serverId, fetchMetrics, onMetricsChange]);

  useEffect(() => {
    if (autoEnabled !== true) return;

    const interval = window.setInterval(() => {
      if (document.visibilityState === "visible") {
        void fetchMetrics(false);
      }
    }, POLL_INTERVAL_MS);

    const handleVisibilityChange = () => {
      if (document.visibilityState === "visible") {
        void fetchMetrics(false);
      }
    };

    document.addEventListener("visibilitychange", handleVisibilityChange);
    return () => {
      window.clearInterval(interval);
      document.removeEventListener("visibilitychange", handleVisibilityChange);
    };
  }, [autoEnabled, fetchMetrics]);

  const handleToggleAuto = useCallback(async () => {
    if (autoEnabled === null || togglingAuto) return;
    const next = !autoEnabled;
    setTogglingAuto(true);
    try {
      await serversApi.updateMetricsSettings(serverId, next);
      if (!mountedRef.current) return;
      requestRef.current?.abort();
      requestRef.current = null;
      setRefreshing(false);
      onSnapshotChange(serverId, (previous) => previous && { ...previous, autoMetricsEnabled: next });
      if (next) await fetchMetrics(true);
    } catch (err) {
      if (!mountedRef.current) return;
      onMetricsChange(serverId, null);
      setError(err instanceof Error ? err.message : "Failed to update auto-refresh");
    } finally {
      if (mountedRef.current) setTogglingAuto(false);
    }
  }, [autoEnabled, togglingAuto, serverId, fetchMetrics, onSnapshotChange, onMetricsChange]);

  useEffect(() => {
    if (refreshTrigger !== previousRefreshTrigger.current) {
      previousRefreshTrigger.current = refreshTrigger;
      void fetchMetrics(true);
    }
  }, [refreshTrigger, fetchMetrics]);

  if (!snapshot && !error) {
    return (
      <div
        className={`shrink-0 border-b border-subtle bg-card/30 px-4 sm:px-6 lg:py-3.5 ${
          mobileCollapsed ? "py-2" : "py-2.5"
        }`}
      >
        {mobileCollapsed && (
          <div className="flex items-center justify-between gap-2 lg:hidden">
            <div className="h-4 w-56 animate-pulse rounded bg-elevated" />
            <ChevronDown className="h-3.5 w-3.5 shrink-0 text-muted" />
          </div>
        )}
        <div
          className={`${
            mobileCollapsed ? "hidden lg:grid" : "grid"
          } grid-cols-2 gap-2 sm:gap-2.5 lg:grid-cols-4 lg:gap-3`}
        >
          {[0, 1, 2, 3].map((idx) => (
            <div
              key={idx}
              className="animate-pulse rounded-lg border border-subtle/80 bg-card/70 p-2.5 lg:p-3"
            >
              <div className="h-3 w-16 rounded bg-elevated" />
              <div className="mt-1.5 h-5 w-20 rounded bg-elevated lg:mt-2.5 lg:h-6" />
              <div className="mt-1.5 h-1.5 w-full rounded-full bg-elevated lg:mt-2" />
            </div>
          ))}
        </div>
      </div>
    );
  }

  const controlsPanel = (
    <div
      className={`${
        mobileCollapsed ? "hidden lg:flex" : "flex"
      } mb-2 flex-wrap items-center justify-between gap-x-3 gap-y-1.5 lg:mb-2.5`}
    >
      <span className="text-[11px] font-semibold uppercase tracking-wide text-secondary">
        System Metrics
      </span>
      <div className="flex flex-wrap items-center justify-end gap-x-3 gap-y-1.5">
        {error && metrics && (
          <span
            title={error}
            className="inline-flex items-center gap-1 rounded bg-amber-500/15 px-1.5 py-0.5 text-[10px] text-amber-300"
          >
            Stale
          </span>
        )}
        <span className="text-[11px] tabular-nums text-muted">
          {updatedAt ? `Updated ${new Date(updatedAt).toLocaleTimeString()}` : "Not measured yet"}
        </span>
        <button
          type="button"
          role="switch"
          aria-checked={autoEnabled === true}
          onClick={() => void handleToggleAuto()}
          disabled={autoEnabled === null || togglingAuto}
          title="Automatically poll metrics every 10 seconds while this page is open"
          className="inline-flex items-center gap-1.5 text-[11px] font-medium text-secondary transition hover:text-primary disabled:opacity-50 cursor-pointer"
        >
          <span
            className={`relative inline-flex h-4 w-7 shrink-0 items-center rounded-full transition ${
              autoEnabled ? "bg-accent" : "bg-elevated ring-1 ring-strong"
            }`}
          >
            <span
              className={`inline-block h-3 w-3 rounded-full bg-white shadow transition-transform ${
                autoEnabled ? "translate-x-3.5" : "translate-x-0.5"
              }`}
            />
          </span>
          Auto-refresh
        </button>
        <button
          type="button"
          onClick={() => void fetchMetrics(true)}
          disabled={refreshing}
          title="Refresh system metrics"
          aria-label="Refresh system metrics"
          className="inline-flex h-6 w-6 shrink-0 items-center justify-center rounded-md border border-strong bg-elevated text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
        >
          <RefreshCw className={`h-3 w-3 shrink-0 ${refreshing ? "animate-spin text-accent-text" : ""}`} />
        </button>
      </div>
    </div>
  );

  if (!metrics && !error) {
    return (
      <div
        className={`shrink-0 border-b border-subtle bg-card/30 px-4 sm:px-6 lg:py-3.5 ${
          mobileCollapsed ? "py-2" : "py-2.5"
        }`}
      >
        {controlsPanel}
        <p className="text-xs text-muted">
          No cached metrics yet. Press Refresh to measure this VM.
        </p>
      </div>
    );
  }

  if (!metrics && error) {
    return (
      <div className="shrink-0 border-b border-subtle bg-card/30 px-4 py-2.5 sm:px-6">
        {controlsPanel}
        <span
          title={error}
          className="inline-flex items-center gap-1.5 rounded-full bg-elevated/90 px-2.5 py-1 text-xs text-secondary ring-1 ring-strong"
        >
          <AlertCircle className="h-3.5 w-3.5 text-amber-400" />
          Metrics unavailable
        </span>
      </div>
    );
  }

  if (!metrics) return null;

  const load1m = metrics.loadAverage.split(/\s+/)[0] ?? "0.00";

  return (
    <div
      className={`shrink-0 border-b border-subtle bg-card/30 px-4 sm:px-6 lg:py-3.5 ${
        mobileCollapsed ? "py-2" : "py-2.5"
      }`}
    >
      {mobileCollapsed && (
        <button
          type="button"
          onClick={onToggleMobileCollapsed}
          aria-expanded={false}
          title="Expand server specs and metrics"
          className="flex w-full items-center justify-between gap-2 text-left text-[11px] text-secondary transition hover:text-primary cursor-pointer lg:hidden"
        >
          <div className="flex min-w-0 flex-1 items-center gap-x-1.5 overflow-x-auto whitespace-nowrap tabular-nums">
            <span>
              CPU{" "}
              <span className={`font-semibold ${getPercentTextColor(metrics.cpuPercent)}`}>
                {metrics.cpuPercent.toFixed(1)}%
              </span>
            </span>
            <span className="text-muted" aria-hidden="true">
              ·
            </span>
            <span>
              RAM{" "}
              <span className={`font-semibold ${getPercentTextColor(metrics.ramPercent)}`}>
                {metrics.ramPercent.toFixed(1)}%
              </span>
            </span>
            <span className="text-muted" aria-hidden="true">
              ·
            </span>
            <span>
              Disk{" "}
              <span className={`font-semibold ${getPercentTextColor(metrics.diskPercent)}`}>
                {metrics.diskPercent.toFixed(1)}%
              </span>
            </span>
            <span className="text-muted" aria-hidden="true">
              ·
            </span>
            <span>
              Up{" "}
              <span className="font-semibold text-primary">
                {formatUptime(metrics.uptimeSeconds)}
              </span>
            </span>
          </div>
          <ChevronDown className="h-3.5 w-3.5 shrink-0 text-muted" />
        </button>
      )}

      {controlsPanel}
      <div
        className={`${
          mobileCollapsed ? "hidden lg:grid" : "grid"
        } grid-cols-2 gap-2 sm:gap-2.5 lg:grid-cols-4 lg:gap-3`}
      >
        {/* CPU */}
        <div
          title={`Load average (1/5/15m): ${metrics.loadAverage}`}
          className="min-w-0 rounded-lg border border-subtle bg-card/70 p-2.5 lg:px-3.5 lg:py-2.5"
        >
          <div className="flex items-center justify-between gap-1 text-[11px] font-medium text-secondary">
            <span className="inline-flex shrink-0 items-center gap-1.5">
              <Cpu className="h-3.5 w-3.5 text-accent-text" />
              CPU
            </span>
            <span className="whitespace-nowrap text-[11px] tabular-nums text-muted lg:truncate lg:font-mono">
              {metrics.cpuCores}c · {load1m}
            </span>
          </div>
          <div className="mt-0.5 flex items-baseline justify-between lg:mt-1">
            <span className={`text-sm font-semibold tabular-nums lg:text-lg ${getPercentTextColor(metrics.cpuPercent)}`}>
              {metrics.cpuPercent.toFixed(1)}%
            </span>
          </div>
          <div className="mt-1.5 h-1.5 w-full overflow-hidden rounded-full bg-elevated lg:mt-2">
            <div
              className={`h-full rounded-full transition-all duration-300 ${getBarColor(metrics.cpuPercent)}`}
              style={{ width: `${Math.min(100, Math.max(0, metrics.cpuPercent))}%` }}
            />
          </div>
        </div>

        {/* Memory */}
        <div className="min-w-0 rounded-lg border border-subtle bg-card/70 p-2.5 lg:px-3.5 lg:py-2.5">
          <div className="flex items-center justify-between gap-1 text-[11px] font-medium text-secondary">
            <span className="inline-flex shrink-0 items-center gap-1.5">
              <MemoryStick className="h-3.5 w-3.5 text-sky-400" />
              Memory
            </span>
            <span className="hidden truncate font-mono text-[11px] text-muted lg:inline">
              {formatBytes(metrics.ramUsedBytes)} / {formatBytes(metrics.ramTotalBytes)}
            </span>
          </div>
          <div className="mt-0.5 flex items-baseline justify-between gap-1.5 lg:mt-1">
            <span className={`text-sm font-semibold tabular-nums lg:text-lg ${getPercentTextColor(metrics.ramPercent)}`}>
              {metrics.ramPercent.toFixed(1)}%
            </span>
            <span className="whitespace-nowrap text-[11px] tabular-nums text-muted lg:hidden">
              {formatBytes(metrics.ramUsedBytes)} / {formatBytes(metrics.ramTotalBytes)}
            </span>
          </div>
          <div className="mt-1.5 h-1.5 w-full overflow-hidden rounded-full bg-elevated lg:mt-2">
            <div
              className={`h-full rounded-full transition-all duration-300 ${getBarColor(metrics.ramPercent)}`}
              style={{ width: `${Math.min(100, Math.max(0, metrics.ramPercent))}%` }}
            />
          </div>
        </div>

        {/* Disk / */}
        <div className="relative min-w-0 rounded-lg border border-subtle bg-card/70 p-2.5 lg:px-3.5 lg:py-2.5">
          <div className="flex items-center justify-between gap-1 text-[11px] font-medium text-secondary">
            <span className="inline-flex shrink-0 items-center gap-1.5">
              <HardDrive className="h-3.5 w-3.5 text-violet-400" />
              Disk /
            </span>
            <div className="flex min-w-0 items-center gap-1">
              <span className="hidden truncate font-mono text-[11px] text-muted lg:inline">
                {formatBytes(metrics.diskUsedBytes)} / {formatBytes(metrics.diskTotalBytes)}
              </span>
              <button
                ref={pruneBtnRef}
                type="button"
                onClick={() => setConfirmPruneOpen((open) => !open)}
                disabled={pruning}
                title="Prune unused Docker images & build cache"
                aria-label="Prune unused Docker images & build cache"
                className="shrink-0 rounded p-0.5 text-secondary transition hover:bg-elevated hover:text-violet-300 disabled:opacity-50 cursor-pointer"
              >
                {pruning ? (
                  <Loader2 className="h-3 w-3 animate-spin text-violet-400" />
                ) : (
                  <Trash2 className="h-3 w-3" />
                )}
              </button>
            </div>
          </div>
          <div className="mt-0.5 flex items-baseline justify-between gap-1.5 lg:mt-1 lg:gap-2">
            <span className={`text-sm font-semibold tabular-nums lg:text-lg ${getPercentTextColor(metrics.diskPercent)}`}>
              {metrics.diskPercent.toFixed(1)}%
            </span>
            <span className="whitespace-nowrap text-[11px] tabular-nums text-muted lg:hidden">
              {formatBytes(metrics.diskUsedBytes)} / {formatBytes(metrics.diskTotalBytes)}
            </span>
            {pruneNotice && (
              <span
                title={pruneNotice.detail ?? pruneNotice.text}
                className={`hidden truncate rounded px-1.5 py-0.5 text-[10px] font-medium lg:inline ${
                  pruneNotice.kind === "freed"
                    ? "bg-emerald-500/15 text-emerald-300"
                    : pruneNotice.kind === "empty"
                      ? "bg-elevated text-secondary"
                      : "bg-rose-500/15 text-rose-300"
                }`}
              >
                {pruneNotice.text}
              </span>
            )}
          </div>
          <div className="mt-1.5 h-1.5 w-full overflow-hidden rounded-full bg-elevated lg:mt-2">
            <div
              className={`h-full rounded-full transition-all duration-300 ${getBarColor(metrics.diskPercent)}`}
              style={{ width: `${Math.min(100, Math.max(0, metrics.diskPercent))}%` }}
            />
          </div>

          {confirmPruneOpen && (
            <div
              ref={popoverRef}
              role="dialog"
              aria-label="Confirm Docker prune"
              className="absolute left-0 top-9 z-40 w-[min(18rem,calc(100vw-2rem))] rounded-xl border border-strong/90 bg-card/95 p-3.5 shadow-2xl backdrop-blur-sm sm:left-auto sm:right-0"
            >
              <p className="text-xs leading-relaxed text-secondary">
                Remove dangling Docker images and build cache? Running containers and volumes will not be affected.
              </p>
              <div className="mt-3 flex items-center justify-end gap-2">
                <button
                  type="button"
                  onClick={() => setConfirmPruneOpen(false)}
                  className="rounded-lg border border-strong bg-elevated px-2.5 py-1 text-xs font-medium text-secondary transition hover:bg-card-hover cursor-pointer"
                >
                  Cancel
                </button>
                <button
                  type="button"
                  onClick={() => void handlePruneDocker()}
                  className="rounded-lg bg-accent px-2.5 py-1 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer"
                >
                  Prune
                </button>
              </div>
            </div>
          )}
        </div>

        {/* Uptime */}
        <div className="flex min-w-0 flex-col justify-between rounded-lg border border-subtle bg-card/70 p-2.5 lg:px-3.5 lg:py-2.5">
          <div className="flex items-center justify-between gap-1 text-[11px] font-medium text-secondary">
            <span className="inline-flex shrink-0 items-center gap-1.5">
              <Clock className="h-3.5 w-3.5 text-emerald-400" />
              Uptime
            </span>
          </div>
          <div className="mt-0.5 truncate text-sm font-semibold tabular-nums text-primary lg:mt-1 lg:text-lg">
            {formatUptime(metrics.uptimeSeconds)}
          </div>
        </div>
      </div>

      {pruneNotice && (
        <div
          className={`fixed bottom-[max(1rem,env(safe-area-inset-bottom))] left-3 right-3 sm:left-auto sm:right-5 sm:bottom-5 z-50 flex sm:max-w-sm items-center gap-2 rounded-lg border bg-card/95 px-4 py-2.5 text-xs font-medium shadow-2xl backdrop-blur-xs ${
            pruneNotice.kind === "freed"
              ? "border-emerald-500/40 text-emerald-300"
              : pruneNotice.kind === "empty"
                ? "border-strong text-secondary"
                : "border-rose-500/40 text-rose-300"
          }`}
        >
          {pruneNotice.kind === "error" ? (
            <XCircle className="h-4 w-4 shrink-0 text-rose-400" />
          ) : (
            <CheckCircle2
              className={`h-4 w-4 shrink-0 ${
                pruneNotice.kind === "freed" ? "text-emerald-400" : "text-secondary"
              }`}
            />
          )}
          <span className="break-words">{pruneNotice.text}</span>
        </div>
      )}
    </div>
  );
}
