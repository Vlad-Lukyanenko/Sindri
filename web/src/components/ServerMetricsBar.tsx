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
} from "lucide-react";
import { serversApi } from "../api";
import type { ServerMetrics } from "../types";

type PruneNotice = {
  kind: "freed" | "empty" | "error";
  text: string;
  detail?: string;
};

interface ServerMetricsBarProps {
  serverId: string;
  refreshTrigger?: number;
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

export function ServerMetricsBar({ serverId, refreshTrigger = 0 }: ServerMetricsBarProps) {
  const [metrics, setMetrics] = useState<ServerMetrics | null>(null);
  const [initialLoading, setInitialLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmPruneOpen, setConfirmPruneOpen] = useState(false);
  const [pruning, setPruning] = useState(false);
  const [pruneNotice, setPruneNotice] = useState<PruneNotice | null>(null);
  const activeServerRef = useRef(serverId);
  const inFlightRef = useRef(false);
  const popoverRef = useRef<HTMLDivElement | null>(null);
  const pruneBtnRef = useRef<HTMLButtonElement | null>(null);
  const noticeTimerRef = useRef<number | null>(null);

  const fetchMetrics = useCallback(
    async (isManual = false) => {
      if (inFlightRef.current && !isManual) return;
      inFlightRef.current = true;
      if (isManual) setRefreshing(true);

      try {
        const data = await serversApi.getMetrics(serverId);
        if (activeServerRef.current !== serverId) return;
        setMetrics(data);
        setError(null);
      } catch (err) {
        if (activeServerRef.current !== serverId) return;
        setError(err instanceof Error ? err.message : "Failed to fetch metrics");
      } finally {
        if (activeServerRef.current === serverId) {
          setInitialLoading(false);
          setRefreshing(false);
        }
        inFlightRef.current = false;
      }
    },
    [serverId]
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
      if (activeServerRef.current !== targetServerId) return;

      await fetchMetrics(true);
      if (activeServerRef.current !== targetServerId) return;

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
      if (activeServerRef.current !== targetServerId) return;
      showPruneNotice({
        kind: "error",
        text: err instanceof Error ? err.message : "Docker prune failed",
      });
    } finally {
      if (activeServerRef.current === targetServerId) {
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
    activeServerRef.current = serverId;
    setMetrics(null);
    setError(null);
    setInitialLoading(true);
    setConfirmPruneOpen(false);
    setPruning(false);
    setPruneNotice(null);
    if (noticeTimerRef.current !== null) {
      window.clearTimeout(noticeTimerRef.current);
      noticeTimerRef.current = null;
    }
    inFlightRef.current = false;

    void fetchMetrics(false);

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
      if (noticeTimerRef.current !== null) {
        window.clearTimeout(noticeTimerRef.current);
        noticeTimerRef.current = null;
      }
    };
  }, [serverId, fetchMetrics]);

  useEffect(() => {
    if (refreshTrigger > 0) {
      void fetchMetrics(true);
    }
  }, [refreshTrigger, fetchMetrics]);

  if (initialLoading) {
    return (
      <div className="shrink-0 border-b border-subtle bg-card/30 px-4 py-3 sm:px-6 sm:py-3.5">
        <div className="grid grid-cols-2 gap-2.5 sm:gap-3 lg:grid-cols-4">
          {[0, 1, 2, 3].map((idx) => (
            <div
              key={idx}
              className="animate-pulse rounded-lg border border-subtle/80 bg-card/70 p-3"
            >
              <div className="h-3 w-16 rounded bg-elevated" />
              <div className="mt-2.5 h-6 w-20 rounded bg-elevated" />
              <div className="mt-2 h-1.5 w-full rounded-full bg-elevated" />
            </div>
          ))}
        </div>
      </div>
    );
  }

  if (!metrics && error) {
    return (
      <div className="flex shrink-0 items-center justify-between border-b border-subtle bg-card/30 px-4 py-2.5 sm:px-6">
        <span
          title={error}
          className="inline-flex items-center gap-1.5 rounded-full bg-elevated/90 px-2.5 py-1 text-xs text-secondary ring-1 ring-strong"
        >
          <AlertCircle className="h-3.5 w-3.5 text-amber-400" />
          Metrics unavailable
        </span>
        <button
          onClick={() => void fetchMetrics(true)}
          disabled={refreshing}
          title="Retry fetching metrics"
          className="inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs text-secondary hover:bg-elevated hover:text-primary disabled:opacity-50 cursor-pointer"
        >
          <RefreshCw className={`h-3 w-3 ${refreshing ? "animate-spin" : ""}`} />
          Retry
        </button>
      </div>
    );
  }

  if (!metrics) return null;

  const load1m = metrics.loadAverage.split(/\s+/)[0] ?? "0.00";

  return (
    <div className="shrink-0 border-b border-subtle bg-card/30 px-4 py-3 sm:px-6 sm:py-3.5">
      <div className="grid grid-cols-2 gap-2.5 sm:gap-3 lg:grid-cols-4">
        {/* CPU */}
        <div
          title={`Load average (1/5/15m): ${metrics.loadAverage}`}
          className="min-w-0 rounded-lg border border-subtle bg-card/70 px-3 py-2.5 sm:px-3.5"
        >
          <div className="flex items-center justify-between gap-1 text-[11px] font-medium text-secondary">
            <span className="inline-flex shrink-0 items-center gap-1.5">
              <Cpu className="h-3.5 w-3.5 text-accent-text" />
              CPU
            </span>
            <span className="truncate font-mono text-[10px] text-muted sm:text-[11px]">
              {metrics.cpuCores}c · {load1m}
            </span>
          </div>
          <div className="mt-1 flex items-baseline justify-between">
            <span className={`text-base font-semibold tabular-nums sm:text-lg ${getPercentTextColor(metrics.cpuPercent)}`}>
              {metrics.cpuPercent.toFixed(1)}%
            </span>
          </div>
          <div className="mt-2 h-1.5 w-full overflow-hidden rounded-full bg-elevated">
            <div
              className={`h-full rounded-full transition-all duration-300 ${getBarColor(metrics.cpuPercent)}`}
              style={{ width: `${Math.min(100, Math.max(0, metrics.cpuPercent))}%` }}
            />
          </div>
        </div>

        {/* Memory */}
        <div className="min-w-0 rounded-lg border border-subtle bg-card/70 px-3 py-2.5 sm:px-3.5">
          <div className="flex items-center justify-between gap-1 text-[11px] font-medium text-secondary">
            <span className="inline-flex shrink-0 items-center gap-1.5">
              <MemoryStick className="h-3.5 w-3.5 text-sky-400" />
              Memory
            </span>
            <span className="truncate font-mono text-[10px] text-muted sm:text-[11px]">
              {formatBytes(metrics.ramUsedBytes)} / {formatBytes(metrics.ramTotalBytes)}
            </span>
          </div>
          <div className="mt-1 flex items-baseline justify-between">
            <span className={`text-base font-semibold tabular-nums sm:text-lg ${getPercentTextColor(metrics.ramPercent)}`}>
              {metrics.ramPercent.toFixed(1)}%
            </span>
          </div>
          <div className="mt-2 h-1.5 w-full overflow-hidden rounded-full bg-elevated">
            <div
              className={`h-full rounded-full transition-all duration-300 ${getBarColor(metrics.ramPercent)}`}
              style={{ width: `${Math.min(100, Math.max(0, metrics.ramPercent))}%` }}
            />
          </div>
        </div>

        {/* Disk / */}
        <div className="relative min-w-0 rounded-lg border border-subtle bg-card/70 px-3 py-2.5 sm:px-3.5">
          <div className="flex items-center justify-between gap-1 text-[11px] font-medium text-secondary">
            <span className="inline-flex shrink-0 items-center gap-1.5">
              <HardDrive className="h-3.5 w-3.5 text-violet-400" />
              Disk /
            </span>
            <div className="flex min-w-0 items-center gap-1">
              <span className="truncate font-mono text-[10px] text-muted sm:text-[11px]">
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
          <div className="mt-1 flex items-baseline justify-between gap-2">
            <span className={`text-base font-semibold tabular-nums sm:text-lg ${getPercentTextColor(metrics.diskPercent)}`}>
              {metrics.diskPercent.toFixed(1)}%
            </span>
            {pruneNotice && (
              <span
                title={pruneNotice.detail ?? pruneNotice.text}
                className={`truncate rounded px-1.5 py-0.5 text-[10px] font-medium ${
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
          <div className="mt-2 h-1.5 w-full overflow-hidden rounded-full bg-elevated">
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
        <div className="flex min-w-0 flex-col justify-between rounded-lg border border-subtle bg-card/70 px-3 py-2.5 sm:px-3.5">
          <div className="flex items-center justify-between gap-1 text-[11px] font-medium text-secondary">
            <span className="inline-flex shrink-0 items-center gap-1.5">
              <Clock className="h-3.5 w-3.5 text-emerald-400" />
              Uptime
            </span>
            <div className="flex items-center gap-1.5">
              {error && (
                <span
                  title={error}
                  className="inline-flex items-center gap-1 rounded bg-amber-500/15 px-1.5 py-0.5 text-[10px] text-amber-300"
                >
                  Stale
                </span>
              )}
              <button
                onClick={() => void fetchMetrics(true)}
                disabled={refreshing}
                title="Refresh metrics now"
                className="rounded p-0.5 text-secondary transition hover:bg-elevated hover:text-primary disabled:opacity-50 cursor-pointer"
              >
                <RefreshCw className={`h-3 w-3 ${refreshing ? "animate-spin" : ""}`} />
              </button>
            </div>
          </div>
          <div className="mt-1 truncate text-base font-semibold tabular-nums text-primary sm:text-lg">
            {formatUptime(metrics.uptimeSeconds)}
          </div>
          <div className="mt-1.5 truncate text-[10px] text-muted sm:text-[11px]">
            Updated {new Date(metrics.collectedAt).toLocaleTimeString()}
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
