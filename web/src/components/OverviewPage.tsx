import { useCallback, useEffect, useRef, useState } from "react";
import {
  Activity,
  AlertTriangle,
  CheckCircle2,
  Clock,
  Code2,
  Container,
  Cpu,
  GitBranch,
  HardDrive,
  Layers,
  Loader2,
  MemoryStick,
  Plus,
  RefreshCw,
  Server as ServerIcon,
  ShieldCheck,
  Terminal,
  WifiOff,
  XCircle,
} from "lucide-react";
import { overviewApi } from "../api";
import type { OverviewAlert, OverviewResponse, OverviewServer } from "../types";

interface OverviewPageProps {
  refreshTrigger?: number;
  onSelectServer: (serverId: string) => void;
  onOpenTerminal: (serverId: string) => void;
  onOpenHardening: (serverId: string) => void;
  onAddServer: () => void;
  onSyncOnlineStatus: (servers: OverviewServer[]) => void;
}

const POLL_INTERVAL_MS = 15_000;

function getBarColor(percent: number): string {
  if (percent > 85) return "bg-rose-500";
  if (percent >= 70) return "bg-amber-400";
  return "bg-emerald-500";
}

function getPercentTextColor(percent: number): string {
  if (percent > 85) return "text-rose-400";
  if (percent >= 70) return "text-amber-300";
  return "text-emerald-400";
}

function formatGb(gb: number): string {
  if (gb >= 100) return gb.toFixed(0);
  return gb.toFixed(1);
}

function formatRelativeTime(isoDate: string): string {
  const ts = new Date(isoDate).getTime();
  if (Number.isNaN(ts)) return isoDate;
  const diffSec = Math.max(0, Math.floor((Date.now() - ts) / 1000));
  if (diffSec < 45) return "just now";
  const diffMin = Math.floor(diffSec / 60);
  if (diffMin < 60) return `${diffMin}m ago`;
  const diffHr = Math.floor(diffMin / 60);
  if (diffHr < 24) return `${diffHr}h ago`;
  const diffDays = Math.floor(diffHr / 24);
  if (diffDays < 30) return `${diffDays}d ago`;
  return new Date(isoDate).toLocaleDateString();
}

function ResourceRow({
  icon,
  label,
  percent,
  detail,
}: {
  icon: React.ReactNode;
  label: string;
  percent: number;
  detail?: string;
}) {
  const clamped = Math.min(100, Math.max(0, percent));

  return (
    <div>
      <div className="mb-1 flex items-center justify-between text-[11px]">
        <span className="inline-flex items-center gap-1.5 font-medium text-slate-400">
          {icon}
          {label}
        </span>
        <div className="flex items-center gap-2 font-mono tabular-nums">
          {detail && <span className="text-slate-500">{detail}</span>}
          <span className={`font-semibold ${getPercentTextColor(percent)}`}>
            {percent.toFixed(1)}%
          </span>
        </div>
      </div>
      <div className="h-1.5 w-full overflow-hidden rounded-full bg-slate-800">
        <div
          className={`h-full rounded-full transition-all duration-300 ${getBarColor(percent)}`}
          style={{ width: `${clamped}%` }}
        />
      </div>
    </div>
  );
}

function DeploymentStatusBadge({ status }: { status: string }) {
  const normalized = status.toLowerCase();
  if (normalized === "success" || normalized === "running") {
    return (
      <span className="inline-flex items-center gap-1 rounded-full bg-emerald-500/15 px-2 py-0.5 text-[11px] font-medium text-emerald-400 ring-1 ring-emerald-500/30">
        <CheckCircle2 className="h-3 w-3" />
        {status}
      </span>
    );
  }
  if (normalized === "failed") {
    return (
      <span className="inline-flex items-center gap-1 rounded-full bg-rose-500/15 px-2 py-0.5 text-[11px] font-medium text-rose-400 ring-1 ring-rose-500/30">
        <XCircle className="h-3 w-3" />
        {status}
      </span>
    );
  }
  return (
    <span className="inline-flex items-center gap-1 rounded-full bg-indigo-500/15 px-2 py-0.5 text-[11px] font-medium text-indigo-300 ring-1 ring-indigo-500/30">
      <Loader2 className="h-3 w-3 animate-spin" />
      {status}
    </span>
  );
}

export function OverviewPage({
  refreshTrigger = 0,
  onSelectServer,
  onOpenTerminal,
  onOpenHardening,
  onAddServer,
  onSyncOnlineStatus,
}: OverviewPageProps) {
  const [data, setData] = useState<OverviewResponse | null>(null);
  const [initialLoading, setInitialLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [alertsOpen, setAlertsOpen] = useState(false);

  const mountedRef = useRef(true);
  const inFlightRef = useRef(false);
  const alertsContainerRef = useRef<HTMLDivElement | null>(null);
  const onSyncRef = useRef(onSyncOnlineStatus);
  onSyncRef.current = onSyncOnlineStatus;

  const fetchOverview = useCallback(async (forceRefresh = false) => {
    if (inFlightRef.current && !forceRefresh) return;
    inFlightRef.current = true;
    if (forceRefresh) setRefreshing(true);

    try {
      const res = await overviewApi.get(forceRefresh);
      if (!mountedRef.current) return;
      setData(res);
      setError(null);
      onSyncRef.current(res.servers);
    } catch (err) {
      if (!mountedRef.current) return;
      setError(err instanceof Error ? err.message : "Failed to load fleet overview.");
    } finally {
      if (mountedRef.current) {
        setInitialLoading(false);
        setRefreshing(false);
      }
      inFlightRef.current = false;
    }
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    void fetchOverview(false);

    const intervalId = window.setInterval(() => {
      if (document.visibilityState === "visible") {
        void fetchOverview(false);
      }
    }, POLL_INTERVAL_MS);

    const handleVisibilityChange = () => {
      if (document.visibilityState === "visible") {
        void fetchOverview(false);
      }
    };

    document.addEventListener("visibilitychange", handleVisibilityChange);
    return () => {
      mountedRef.current = false;
      window.clearInterval(intervalId);
      document.removeEventListener("visibilitychange", handleVisibilityChange);
    };
  }, [fetchOverview]);

  useEffect(() => {
    if (refreshTrigger > 0) {
      void fetchOverview(true);
    }
  }, [refreshTrigger, fetchOverview]);

  useEffect(() => {
    if (!alertsOpen) return;

    const handleClickOutside = (e: MouseEvent) => {
      if (
        alertsContainerRef.current &&
        !alertsContainerRef.current.contains(e.target as Node)
      ) {
        setAlertsOpen(false);
      }
    };
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") setAlertsOpen(false);
    };

    document.addEventListener("mousedown", handleClickOutside);
    document.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handleClickOutside);
      document.removeEventListener("keydown", handleKeyDown);
    };
  }, [alertsOpen]);

  const summary = data?.summary;
  const servers = data?.servers ?? [];
  const recentActivity = data?.recentActivity ?? [];
  const alerts: OverviewAlert[] = summary?.alerts ?? [];
  const hasCriticalAlert = alerts.some((a) => a.severity === "critical");
  const allOnline =
    summary !== undefined &&
    summary.totalServers > 0 &&
    summary.onlineServers === summary.totalServers;
  const someOffline =
    summary !== undefined && summary.onlineServers < summary.totalServers;

  return (
    <div className="flex flex-1 flex-col overflow-hidden">
      {/* Page Header */}
      <header className="flex flex-wrap items-center justify-between gap-3 border-b border-slate-800 bg-slate-900/50 px-6 py-4">
        <div>
          <h2 className="text-lg font-semibold tracking-tight text-slate-100">
            Fleet Overview
          </h2>
          <p className="mt-0.5 text-xs text-slate-400">
            {data
              ? `Updated ${new Date(data.collectedAt).toLocaleTimeString()}`
              : "Live status, resources, and recent deployments across your servers"}
          </p>
        </div>

        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={() => void fetchOverview(true)}
            disabled={refreshing}
            className="inline-flex items-center gap-1.5 rounded-lg border border-slate-700 bg-slate-800/80 px-3 py-1.5 text-xs font-medium text-slate-200 transition hover:border-slate-600 hover:bg-slate-800 disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${refreshing ? "animate-spin text-indigo-400" : ""}`} />
            Refresh
          </button>

          <button
            type="button"
            onClick={onAddServer}
            className="inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-indigo-500 active:bg-indigo-700 cursor-pointer"
          >
            <Plus className="h-3.5 w-3.5" />
            Add Server
          </button>
        </div>
      </header>

      <div className="flex-1 overflow-y-auto p-6">
        <div className="mx-auto max-w-6xl space-y-6">
          {error && (
            <div className="flex items-center justify-between gap-3 rounded-xl border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-xs text-rose-300">
              <div className="flex items-center gap-2">
                <AlertTriangle className="h-4 w-4 shrink-0 text-rose-400" />
                <span>{error}</span>
              </div>
              <button
                type="button"
                onClick={() => void fetchOverview(true)}
                className="rounded-md bg-rose-500/20 px-2.5 py-1 font-medium text-rose-200 hover:bg-rose-500/30 cursor-pointer"
              >
                Retry
              </button>
            </div>
          )}

          {/* Layer 1 — Fleet Summary Bar */}
          {initialLoading ? (
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-4">
              {[0, 1, 2, 3].map((idx) => (
                <div
                  key={idx}
                  className="animate-pulse rounded-xl border border-slate-800 bg-slate-900/70 p-4"
                >
                  <div className="h-3 w-20 rounded bg-slate-800" />
                  <div className="mt-3 h-6 w-28 rounded bg-slate-800" />
                  <div className="mt-2 h-3 w-24 rounded bg-slate-800" />
                </div>
              ))}
            </div>
          ) : (
            <section className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-4">
              {/* 1. Servers */}
              <div className="rounded-xl border border-slate-800 bg-slate-900/70 p-4">
                <div className="flex items-center justify-between text-[11px] font-medium text-slate-400">
                  <span className="inline-flex items-center gap-1.5">
                    <ServerIcon className="h-3.5 w-3.5 text-indigo-400" />
                    Servers
                  </span>
                  <span
                    className={`h-2 w-2 rounded-full ${
                      allOnline
                        ? "bg-emerald-400 shadow-[0_0_6px_rgba(52,211,153,0.7)]"
                        : someOffline
                        ? "bg-rose-500 shadow-[0_0_6px_rgba(244,63,94,0.7)]"
                        : "bg-slate-600"
                    }`}
                  />
                </div>
                <div className="mt-2 flex items-baseline gap-1.5">
                  <span
                    className={`text-xl font-semibold tabular-nums ${
                      allOnline
                        ? "text-emerald-400"
                        : someOffline
                        ? "text-rose-400"
                        : "text-slate-200"
                    }`}
                  >
                    {summary?.onlineServers ?? 0} / {summary?.totalServers ?? 0}
                  </span>
                  <span className="text-xs font-medium text-slate-400">Online</span>
                </div>
                <p className="mt-1 text-[11px] text-slate-500">
                  {summary?.totalServers === 0
                    ? "No servers registered"
                    : allOnline
                    ? "All nodes reachable via SSH"
                    : `${(summary?.totalServers ?? 0) - (summary?.onlineServers ?? 0)} node(s) unreachable`}
                </p>
              </div>

              {/* 2. Workloads */}
              <div className="rounded-xl border border-slate-800 bg-slate-900/70 p-4">
                <div className="flex items-center justify-between text-[11px] font-medium text-slate-400">
                  <span className="inline-flex items-center gap-1.5">
                    <Layers className="h-3.5 w-3.5 text-sky-400" />
                    Workloads
                  </span>
                </div>
                <div className="mt-2 flex items-baseline gap-2 tabular-nums">
                  <span className="text-xl font-semibold text-slate-100">
                    {summary?.totalApps ?? 0}
                  </span>
                  <span className="text-xs text-slate-400">
                    {summary?.totalApps === 1 ? "App" : "Apps"}
                  </span>
                  <span className="text-slate-600">·</span>
                  <span className="text-xl font-semibold text-slate-100">
                    {summary?.totalServices ?? 0}
                  </span>
                  <span className="text-xs text-slate-400">
                    {summary?.totalServices === 1 ? "Service" : "Services"}
                  </span>
                </div>
                <p className="mt-1 text-[11px] text-slate-500">
                  Managed across all registered VMs
                </p>
              </div>

              {/* 3. Cluster Resources */}
              <div className="rounded-xl border border-slate-800 bg-slate-900/70 p-4">
                <div className="flex items-center justify-between text-[11px] font-medium text-slate-400">
                  <span className="inline-flex items-center gap-1.5">
                    <Cpu className="h-3.5 w-3.5 text-violet-400" />
                    Cluster Resources
                  </span>
                </div>
                <div className="mt-2 flex items-baseline gap-2 tabular-nums">
                  <span
                    className={`text-xl font-semibold ${
                      (summary?.onlineServers ?? 0) > 0
                        ? getPercentTextColor(summary?.avgCpuPercent ?? 0)
                        : "text-slate-400"
                    }`}
                  >
                    {(summary?.onlineServers ?? 0) > 0
                      ? `${(summary?.avgCpuPercent ?? 0).toFixed(1)}%`
                      : "—"}
                  </span>
                  <span className="text-xs text-slate-400">Avg CPU</span>
                </div>
                <p className="mt-1 font-mono text-[11px] text-slate-400 tabular-nums">
                  RAM:{" "}
                  {(summary?.totalRamTotalGb ?? 0) > 0
                    ? `${formatGb(summary!.totalRamUsedGb)} / ${formatGb(summary!.totalRamTotalGb)} GB`
                    : "—"}
                </p>
              </div>

              {/* 4. Attention / Alerts */}
              <div ref={alertsContainerRef} className="relative">
                <button
                  type="button"
                  onClick={() => alerts.length > 0 && setAlertsOpen((o) => !o)}
                  title={
                    alerts.length > 0
                      ? alerts.map((a) => `${a.serverName}: ${a.message}`).join("\n")
                      : "All systems nominal"
                  }
                  className={`flex h-full w-full flex-col justify-between rounded-xl border p-4 text-left transition ${
                    alerts.length === 0
                      ? "border-slate-800 bg-slate-900/70 cursor-default"
                      : hasCriticalAlert
                      ? "border-rose-500/40 bg-rose-500/5 hover:border-rose-500/60 cursor-pointer"
                      : "border-amber-500/40 bg-amber-500/5 hover:border-amber-500/60 cursor-pointer"
                  }`}
                >
                  <div className="flex items-center justify-between text-[11px] font-medium text-slate-400">
                    <span className="inline-flex items-center gap-1.5">
                      {alerts.length === 0 ? (
                        <CheckCircle2 className="h-3.5 w-3.5 text-emerald-400" />
                      ) : (
                        <AlertTriangle
                          className={`h-3.5 w-3.5 ${
                            hasCriticalAlert ? "text-rose-400" : "text-amber-400"
                          }`}
                        />
                      )}
                      Attention / Alerts
                    </span>
                    {alerts.length > 0 && (
                      <span className="text-[10px] text-slate-400">
                        {alertsOpen ? "Hide" : "View"}
                      </span>
                    )}
                  </div>

                  {alerts.length === 0 ? (
                    <>
                      <div className="mt-2 text-base font-semibold text-emerald-400">
                        All systems nominal
                      </div>
                      <p className="mt-1 text-[11px] text-slate-500">
                        0 active alerts across fleet
                      </p>
                    </>
                  ) : (
                    <>
                      <div className="mt-2 flex items-baseline gap-1.5">
                        <span
                          className={`text-xl font-semibold tabular-nums ${
                            hasCriticalAlert ? "text-rose-400" : "text-amber-300"
                          }`}
                        >
                          {alerts.length}
                        </span>
                        <span className="text-xs font-medium text-slate-300">
                          {alerts.length === 1 ? "Alert" : "Alerts"}
                        </span>
                      </div>
                      <p className="mt-1 truncate text-[11px] text-slate-400">
                        {alerts[0].serverName}: {alerts[0].message}
                      </p>
                    </>
                  )}
                </button>

                {alertsOpen && alerts.length > 0 && (
                  <div className="absolute right-0 top-full z-40 mt-2 w-80 rounded-xl border border-slate-700 bg-slate-900/95 p-2 shadow-2xl backdrop-blur-sm">
                    <div className="px-2.5 py-1.5 text-[11px] font-semibold uppercase tracking-wider text-slate-400">
                      Active Alerts ({alerts.length})
                    </div>
                    <div className="max-h-64 space-y-1 overflow-y-auto">
                      {alerts.map((alert, idx) => (
                        <button
                          key={`${alert.serverId}-${idx}`}
                          type="button"
                          onClick={() => {
                            setAlertsOpen(false);
                            onSelectServer(alert.serverId);
                          }}
                          className="flex w-full items-start gap-2.5 rounded-lg px-2.5 py-2 text-left transition hover:bg-slate-800 cursor-pointer"
                        >
                          <span
                            className={`mt-1 h-2 w-2 shrink-0 rounded-full ${
                              alert.severity === "critical"
                                ? "bg-rose-500"
                                : "bg-amber-400"
                            }`}
                          />
                          <div className="min-w-0 flex-1">
                            <p className="truncate text-xs font-medium text-slate-200">
                              {alert.serverName}
                            </p>
                            <p className="text-[11px] text-slate-400">
                              {alert.message}
                            </p>
                          </div>
                        </button>
                      ))}
                    </div>
                  </div>
                )}
              </div>
            </section>
          )}

          {/* Layer 2 — Server Cards Grid */}
          <section>
            <div className="mb-3 flex items-center justify-between">
              <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-400">
                Servers ({servers.length})
              </h3>
            </div>

            {initialLoading ? (
              <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
                {[0, 1].map((idx) => (
                  <div
                    key={idx}
                    className="animate-pulse rounded-xl border border-slate-800 bg-slate-900/70 p-4"
                  >
                    <div className="flex items-center justify-between">
                      <div className="h-4 w-36 rounded bg-slate-800" />
                      <div className="h-5 w-20 rounded bg-slate-800" />
                    </div>
                    <div className="mt-4 space-y-3">
                      <div className="h-3 w-full rounded bg-slate-800" />
                      <div className="h-3 w-full rounded bg-slate-800" />
                      <div className="h-3 w-full rounded bg-slate-800" />
                    </div>
                  </div>
                ))}
              </div>
            ) : servers.length === 0 ? (
              <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-slate-800 bg-slate-900/40 px-6 py-12 text-center">
                <div className="mb-3 flex h-12 w-12 items-center justify-center rounded-xl bg-slate-900 ring-1 ring-slate-800">
                  <ServerIcon className="h-6 w-6 text-indigo-400" />
                </div>
                <h4 className="text-sm font-semibold text-slate-200">
                  No servers registered yet
                </h4>
                <p className="mt-1 max-w-sm text-xs text-slate-400">
                  Add your first Linux VM via SSH key to monitor resources, deploy applications, and manage Docker containers.
                </p>
                <button
                  type="button"
                  onClick={onAddServer}
                  className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-3.5 py-2 text-xs font-medium text-white transition hover:bg-indigo-500 cursor-pointer"
                >
                  <Plus className="h-3.5 w-3.5" />
                  Add Your First Server
                </button>
              </div>
            ) : (
              <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
                {servers.map((server) => (
                  <div
                    key={server.id}
                    role="button"
                    tabIndex={0}
                    onClick={() => onSelectServer(server.id)}
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === " ") {
                        e.preventDefault();
                        onSelectServer(server.id);
                      }
                    }}
                    className="group flex flex-col justify-between rounded-xl border border-slate-800 bg-slate-900/70 p-4 transition hover:border-slate-700 hover:bg-slate-900 focus:outline-none focus:ring-2 focus:ring-indigo-500/50 cursor-pointer"
                  >
                    {/* Card Header */}
                    <div className="flex items-start justify-between gap-3">
                      <div className="min-w-0 flex-1">
                        <div className="flex items-center gap-2">
                          <span
                            title={server.isOnline ? "SSH Online" : "SSH Unreachable"}
                            className={`h-2.5 w-2.5 shrink-0 rounded-full ${
                              server.isOnline
                                ? "bg-emerald-400 shadow-[0_0_7px_rgba(52,211,153,0.75)]"
                                : "bg-rose-500 shadow-[0_0_7px_rgba(244,63,94,0.6)]"
                            }`}
                          />
                          <h4 className="truncate text-sm font-semibold text-slate-100 group-hover:text-indigo-300 transition">
                            {server.name}
                          </h4>
                        </div>
                        <div className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-1 pl-4.5 text-[11px] text-slate-400">
                          <span className="font-mono">
                            {server.host}
                            {server.port !== 22 ? `:${server.port}` : ""}
                          </span>
                          {server.isOnline && server.uptime && (
                            <span className="inline-flex items-center gap-1 text-slate-500">
                              <Clock className="h-3 w-3" />
                              up {server.uptime}
                            </span>
                          )}
                        </div>
                      </div>

                      {server.isDockerInstalled ? (
                        <span className="inline-flex shrink-0 items-center gap-1 rounded-md bg-sky-500/15 px-2 py-0.5 text-[10px] font-medium text-sky-400 ring-1 ring-sky-500/30">
                          <Container className="h-3 w-3" />
                          Docker Ready
                        </span>
                      ) : (
                        <span className="inline-flex shrink-0 items-center gap-1 rounded-md bg-amber-500/10 px-2 py-0.5 text-[10px] font-medium text-amber-400 ring-1 ring-amber-500/25">
                          No Docker
                        </span>
                      )}
                    </div>

                    {/* Resource Bars or Offline State */}
                    <div className="my-4">
                      {server.isOnline ? (
                        <div className="space-y-2.5">
                          <ResourceRow
                            icon={<Cpu className="h-3 w-3 text-indigo-400" />}
                            label="CPU"
                            percent={server.cpuPercent}
                          />
                          <ResourceRow
                            icon={<MemoryStick className="h-3 w-3 text-sky-400" />}
                            label="RAM"
                            percent={server.ramPercent}
                            detail={`${formatGb(server.ramUsedGb)} / ${formatGb(server.ramTotalGb)} GB`}
                          />
                          <ResourceRow
                            icon={<HardDrive className="h-3 w-3 text-violet-400" />}
                            label="Disk"
                            percent={server.diskPercent}
                            detail={`${formatGb(server.diskUsedGb)} / ${formatGb(server.diskTotalGb)} GB`}
                          />
                        </div>
                      ) : (
                        <div className="flex flex-col items-center justify-center rounded-lg border border-rose-500/20 bg-rose-500/5 px-4 py-6 text-center">
                          <WifiOff className="h-5 w-5 text-rose-400" />
                          <p className="mt-1.5 text-xs font-medium text-rose-300">
                            Offline / Unreachable
                          </p>
                          {server.errorMessage && (
                            <p
                              title={server.errorMessage}
                              className="mt-0.5 max-w-full truncate text-[11px] text-slate-500"
                            >
                              {server.errorMessage}
                            </p>
                          )}
                        </div>
                      )}
                    </div>

                    {/* Card Footer */}
                    <div className="flex items-center justify-between border-t border-slate-800/80 pt-3">
                      <div className="flex items-center gap-3 text-xs text-slate-400">
                        <span className="inline-flex items-center gap-1">
                          <Code2 className="h-3.5 w-3.5 text-slate-500" />
                          <span className="font-medium text-slate-200 tabular-nums">
                            {server.appsCount}
                          </span>{" "}
                          {server.appsCount === 1 ? "App" : "Apps"}
                        </span>
                        <span className="text-slate-700">·</span>
                        <span className="inline-flex items-center gap-1">
                          <Layers className="h-3.5 w-3.5 text-slate-500" />
                          <span className="font-medium text-slate-200 tabular-nums">
                            {server.servicesCount}
                          </span>{" "}
                          {server.servicesCount === 1 ? "Service" : "Services"}
                        </span>
                      </div>

                      <div className="flex items-center gap-1">
                        <button
                          type="button"
                          onClick={(e) => {
                            e.stopPropagation();
                            onOpenTerminal(server.id);
                          }}
                          title="Open Web Terminal"
                          aria-label={`Open Web Terminal for ${server.name}`}
                          className="rounded-lg border border-slate-800 bg-slate-800/60 p-1.5 text-slate-400 transition hover:border-slate-700 hover:bg-slate-800 hover:text-indigo-300 cursor-pointer"
                        >
                          <Terminal className="h-3.5 w-3.5" />
                        </button>
                        <button
                          type="button"
                          onClick={(e) => {
                            e.stopPropagation();
                            onOpenHardening(server.id);
                          }}
                          title="Server Hardening & Health"
                          aria-label={`Open Server Hardening & Health for ${server.name}`}
                          className="rounded-lg border border-slate-800 bg-slate-800/60 p-1.5 text-slate-400 transition hover:border-slate-700 hover:bg-slate-800 hover:text-emerald-300 cursor-pointer"
                        >
                          <ShieldCheck className="h-3.5 w-3.5" />
                        </button>
                      </div>
                    </div>
                  </div>
                ))}
              </div>
            )}
          </section>

          {/* Layer 3 — Recent Activity */}
          <section>
            <div className="mb-3 flex items-center gap-2">
              <Activity className="h-3.5 w-3.5 text-indigo-400" />
              <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-400">
                Recent Activity
              </h3>
            </div>

            <div className="overflow-hidden rounded-xl border border-slate-800 bg-slate-900/70">
              {initialLoading ? (
                <div className="space-y-2 p-4">
                  {[0, 1, 2].map((idx) => (
                    <div
                      key={idx}
                      className="h-9 animate-pulse rounded-lg bg-slate-800/60"
                    />
                  ))}
                </div>
              ) : recentActivity.length === 0 ? (
                <div className="px-4 py-8 text-center text-xs text-slate-500">
                  No deployments yet. Deploy an application from any server to see activity here.
                </div>
              ) : (
                <div className="overflow-x-auto">
                  <table className="w-full text-left text-xs">
                    <thead>
                      <tr className="border-b border-slate-800 bg-slate-900/90 text-[11px] font-medium uppercase tracking-wider text-slate-500">
                        <th className="px-4 py-2.5">Status</th>
                        <th className="px-4 py-2.5">Application</th>
                        <th className="px-4 py-2.5">Server</th>
                        <th className="px-4 py-2.5">Branch</th>
                        <th className="px-4 py-2.5 text-right">Time</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-slate-800/70">
                      {recentActivity.map((item) => (
                        <tr
                          key={item.id}
                          onClick={() => onSelectServer(item.serverId)}
                          className="transition hover:bg-slate-800/40 cursor-pointer"
                        >
                          <td className="whitespace-nowrap px-4 py-2.5">
                            <DeploymentStatusBadge status={item.status} />
                          </td>
                          <td className="whitespace-nowrap px-4 py-2.5 font-medium text-slate-200">
                            {item.appName}
                          </td>
                          <td className="whitespace-nowrap px-4 py-2.5 text-slate-400">
                            <span className="inline-flex items-center gap-1.5">
                              <ServerIcon className="h-3 w-3 text-slate-500" />
                              {item.serverName}
                            </span>
                          </td>
                          <td className="whitespace-nowrap px-4 py-2.5 font-mono text-[11px] text-slate-400">
                            <span className="inline-flex items-center gap-1">
                              <GitBranch className="h-3 w-3 text-slate-500" />
                              {item.branch}
                              {item.commitHash && (
                                <span className="text-slate-500">
                                  @{item.commitHash.slice(0, 7)}
                                </span>
                              )}
                            </span>
                          </td>
                          <td
                            title={new Date(item.startedAt).toLocaleString()}
                            className="whitespace-nowrap px-4 py-2.5 text-right text-slate-400 tabular-nums"
                          >
                            {formatRelativeTime(item.startedAt)}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </section>
        </div>
      </div>
    </div>
  );
}
