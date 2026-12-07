import { useCallback, useEffect, useRef, useState } from "react";
import { Cpu, MemoryStick, HardDrive, Clock, RefreshCw, AlertCircle } from "lucide-react";
import { serversApi } from "../api";
import type { ServerMetrics } from "../types";

interface ServerMetricsBarProps {
  serverId: string;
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
  return "text-slate-100";
}

export function ServerMetricsBar({ serverId }: ServerMetricsBarProps) {
  const [metrics, setMetrics] = useState<ServerMetrics | null>(null);
  const [initialLoading, setInitialLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const activeServerRef = useRef(serverId);
  const inFlightRef = useRef(false);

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

  useEffect(() => {
    activeServerRef.current = serverId;
    setMetrics(null);
    setError(null);
    setInitialLoading(true);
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
    };
  }, [serverId, fetchMetrics]);

  if (initialLoading) {
    return (
      <div className="border-b border-slate-800 bg-slate-900/30 px-6 py-3.5">
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
          {[0, 1, 2, 3].map((idx) => (
            <div
              key={idx}
              className="animate-pulse rounded-lg border border-slate-800/80 bg-slate-900/70 p-3"
            >
              <div className="h-3 w-16 rounded bg-slate-800" />
              <div className="mt-2.5 h-6 w-20 rounded bg-slate-800" />
              <div className="mt-2 h-1.5 w-full rounded-full bg-slate-800" />
            </div>
          ))}
        </div>
      </div>
    );
  }

  if (!metrics && error) {
    return (
      <div className="flex items-center justify-between border-b border-slate-800 bg-slate-900/30 px-6 py-2.5">
        <span
          title={error}
          className="inline-flex items-center gap-1.5 rounded-full bg-slate-800/90 px-2.5 py-1 text-xs text-slate-400 ring-1 ring-slate-700"
        >
          <AlertCircle className="h-3.5 w-3.5 text-amber-400" />
          Metrics unavailable
        </span>
        <button
          onClick={() => void fetchMetrics(true)}
          disabled={refreshing}
          title="Retry fetching metrics"
          className="inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs text-slate-400 hover:bg-slate-800 hover:text-slate-200 disabled:opacity-50 cursor-pointer"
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
    <div className="border-b border-slate-800 bg-slate-900/30 px-6 py-3.5">
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        {/* CPU */}
        <div
          title={`Load average (1/5/15m): ${metrics.loadAverage}`}
          className="rounded-lg border border-slate-800 bg-slate-900/70 px-3.5 py-2.5"
        >
          <div className="flex items-center justify-between text-[11px] font-medium text-slate-400">
            <span className="inline-flex items-center gap-1.5">
              <Cpu className="h-3.5 w-3.5 text-indigo-400" />
              CPU
            </span>
            <span className="font-mono text-[11px] text-slate-500">
              {metrics.cpuCores} {metrics.cpuCores === 1 ? "core" : "cores"} · load {load1m}
            </span>
          </div>
          <div className="mt-1 flex items-baseline justify-between">
            <span className={`text-lg font-semibold tabular-nums ${getPercentTextColor(metrics.cpuPercent)}`}>
              {metrics.cpuPercent.toFixed(1)}%
            </span>
          </div>
          <div className="mt-2 h-1.5 w-full overflow-hidden rounded-full bg-slate-800">
            <div
              className={`h-full rounded-full transition-all duration-300 ${getBarColor(metrics.cpuPercent)}`}
              style={{ width: `${Math.min(100, Math.max(0, metrics.cpuPercent))}%` }}
            />
          </div>
        </div>

        {/* Memory */}
        <div className="rounded-lg border border-slate-800 bg-slate-900/70 px-3.5 py-2.5">
          <div className="flex items-center justify-between text-[11px] font-medium text-slate-400">
            <span className="inline-flex items-center gap-1.5">
              <MemoryStick className="h-3.5 w-3.5 text-sky-400" />
              Memory
            </span>
            <span className="font-mono text-[11px] text-slate-500">
              {formatBytes(metrics.ramUsedBytes)} / {formatBytes(metrics.ramTotalBytes)}
            </span>
          </div>
          <div className="mt-1 flex items-baseline justify-between">
            <span className={`text-lg font-semibold tabular-nums ${getPercentTextColor(metrics.ramPercent)}`}>
              {metrics.ramPercent.toFixed(1)}%
            </span>
          </div>
          <div className="mt-2 h-1.5 w-full overflow-hidden rounded-full bg-slate-800">
            <div
              className={`h-full rounded-full transition-all duration-300 ${getBarColor(metrics.ramPercent)}`}
              style={{ width: `${Math.min(100, Math.max(0, metrics.ramPercent))}%` }}
            />
          </div>
        </div>

        {/* Disk / */}
        <div className="rounded-lg border border-slate-800 bg-slate-900/70 px-3.5 py-2.5">
          <div className="flex items-center justify-between text-[11px] font-medium text-slate-400">
            <span className="inline-flex items-center gap-1.5">
              <HardDrive className="h-3.5 w-3.5 text-violet-400" />
              Disk /
            </span>
            <span className="font-mono text-[11px] text-slate-500">
              {formatBytes(metrics.diskUsedBytes)} / {formatBytes(metrics.diskTotalBytes)}
            </span>
          </div>
          <div className="mt-1 flex items-baseline justify-between">
            <span className={`text-lg font-semibold tabular-nums ${getPercentTextColor(metrics.diskPercent)}`}>
              {metrics.diskPercent.toFixed(1)}%
            </span>
          </div>
          <div className="mt-2 h-1.5 w-full overflow-hidden rounded-full bg-slate-800">
            <div
              className={`h-full rounded-full transition-all duration-300 ${getBarColor(metrics.diskPercent)}`}
              style={{ width: `${Math.min(100, Math.max(0, metrics.diskPercent))}%` }}
            />
          </div>
        </div>

        {/* Uptime */}
        <div className="flex flex-col justify-between rounded-lg border border-slate-800 bg-slate-900/70 px-3.5 py-2.5">
          <div className="flex items-center justify-between text-[11px] font-medium text-slate-400">
            <span className="inline-flex items-center gap-1.5">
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
                className="rounded p-0.5 text-slate-400 transition hover:bg-slate-800 hover:text-slate-200 disabled:opacity-50 cursor-pointer"
              >
                <RefreshCw className={`h-3 w-3 ${refreshing ? "animate-spin" : ""}`} />
              </button>
            </div>
          </div>
          <div className="mt-1 text-lg font-semibold tabular-nums text-slate-100">
            {formatUptime(metrics.uptimeSeconds)}
          </div>
          <div className="mt-1.5 text-[11px] text-slate-500">
            Updated {new Date(metrics.collectedAt).toLocaleTimeString()}
          </div>
        </div>
      </div>
    </div>
  );
}
