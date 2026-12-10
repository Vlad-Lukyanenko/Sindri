import { useCallback, useEffect, useMemo, useRef, useState } from "react";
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
  Package,
  Plus,
  RefreshCw,
  Server as ServerIcon,
  ShieldCheck,
  SlidersHorizontal,
  Terminal,
  UserPlus,
  Video,
  WifiOff,
  XCircle,
} from "lucide-react";
import { overviewApi } from "../api";
import type { OverviewAlert, OverviewResponse, OverviewServer } from "../types";

interface OverviewPageProps {
  refreshTrigger?: number;
  orderedServerIds?: string[];
  onSelectServer: (serverId: string) => void;
  onOpenTerminal: (serverId: string) => void;
  onOpenHardening: (serverId: string) => void;
  onAddServer: () => void;
  onSyncOnlineStatus: (servers: OverviewServer[]) => void;
}

const POLL_INTERVAL_MS = 15_000;
const AUTO_REFRESH_STORAGE_KEY = "sindri.fleet.autoRefresh";

type RefreshMode = "none" | "auto" | "all";

function readAutoRefresh(): boolean {
  try {
    return localStorage.getItem(AUTO_REFRESH_STORAGE_KEY) === "true";
  } catch {
    return false;
  }
}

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
        <span className="inline-flex items-center gap-1.5 font-medium text-secondary">
          {icon}
          {label}
        </span>
        <div className="flex items-center gap-2 font-mono tabular-nums">
          {detail && <span className="text-muted">{detail}</span>}
          <span className={`font-semibold ${getPercentTextColor(percent)}`}>
            {percent.toFixed(1)}%
          </span>
        </div>
      </div>
      <div className="h-1.5 w-full overflow-hidden rounded-full bg-elevated">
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
  if (normalized === "uninstalled") {
    return (
      <span className="inline-flex items-center gap-1 rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60">
        <Package className="h-3 w-3 text-muted" />
        {status}
      </span>
    );
  }
  return (
    <span className="inline-flex items-center gap-1 rounded-full bg-accent/15 px-2 py-0.5 text-[11px] font-medium text-indigo-300 ring-1 ring-accent/30">
      <Loader2 className="h-3 w-3 animate-spin" />
      {status}
    </span>
  );
}

export function OverviewPage({
  refreshTrigger = 0,
  orderedServerIds,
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

  const [autoRefresh, setAutoRefresh] = useState(readAutoRefresh);
  const firstRunRef = useRef(true);

  const fetchOverview = useCallback(async (mode: RefreshMode) => {
    if (inFlightRef.current && mode !== "all") return;
    inFlightRef.current = true;
    if (mode === "all") setRefreshing(true);

    try {
      const res = await overviewApi.get(mode);
      if (!mountedRef.current) return;
      setData(res);
      setError(null);
      // Cached entries have no live SSH status; don't overwrite the sidebar with them.
      onSyncRef.current(res.servers.filter((s) => s.statusKnown));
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
    const isFirstRun = firstRunRef.current;
    firstRunRef.current = false;

    if (!autoRefresh) {
      // Cache-first render on open; turning the toggle off only stops the timer.
      if (isFirstRun) void fetchOverview("none");
      return () => {
        mountedRef.current = false;
      };
    }

    void fetchOverview("auto");

    const intervalId = window.setInterval(() => {
      if (document.visibilityState === "visible") {
        void fetchOverview("auto");
      }
    }, POLL_INTERVAL_MS);

    const handleVisibilityChange = () => {
      if (document.visibilityState === "visible") {
        void fetchOverview("auto");
      }
    };

    document.addEventListener("visibilitychange", handleVisibilityChange);
    return () => {
      mountedRef.current = false;
      window.clearInterval(intervalId);
      document.removeEventListener("visibilitychange", handleVisibilityChange);
    };
  }, [autoRefresh, fetchOverview]);

  const handleToggleAutoRefresh = () => {
    const next = !autoRefresh;
    try {
      localStorage.setItem(AUTO_REFRESH_STORAGE_KEY, String(next));
    } catch {
      // Storage unavailable: keep the in-memory value only.
    }
    setAutoRefresh(next);
  };

  useEffect(() => {
    if (refreshTrigger > 0) {
      void fetchOverview("all");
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
  const servers = useMemo(() => {
    const rawServers = data?.servers ?? [];
    if (!orderedServerIds || orderedServerIds.length === 0) {
      return rawServers;
    }
    const orderMap = new Map(orderedServerIds.map((id, idx) => [id, idx]));
    return [...rawServers].sort((a, b) => {
      const idxA = orderMap.get(a.id) ?? Number.MAX_SAFE_INTEGER;
      const idxB = orderMap.get(b.id) ?? Number.MAX_SAFE_INTEGER;
      return idxA - idxB;
    });
  }, [data?.servers, orderedServerIds]);
  const recentActivity = data?.recentActivity ?? [];
  const alerts: OverviewAlert[] = summary?.alerts ?? [];
  const hasCriticalAlert = alerts.some((a) => a.severity === "critical");
  const unreachableCount = (data?.servers ?? []).filter(
    (s) => s.statusKnown && !s.isOnline
  ).length;
  const uncheckedCount = (data?.servers ?? []).filter((s) => !s.statusKnown).length;
  const allOnline =
    summary !== undefined &&
    summary.totalServers > 0 &&
    unreachableCount === 0 &&
    uncheckedCount === 0;
  const someOffline = unreachableCount > 0;

  return (
    <div className="flex flex-1 flex-col overflow-hidden">
      {/* Page Header */}
      <header className="flex shrink-0 flex-wrap items-center justify-between gap-3 border-b border-subtle bg-card/50 px-4 py-4 sm:px-6">
        <div>
          <h2 className="text-lg font-semibold tracking-tight text-primary">
            Fleet Overview
          </h2>
          <p className="mt-0.5 text-xs text-secondary">
            {data
              ? `Updated ${new Date(data.collectedAt).toLocaleTimeString()}${
                  uncheckedCount > 0 ? " · some servers show cached metrics" : ""
                }`
              : "Live status, resources, and recent deployments across your servers"}
          </p>
        </div>

        <div className="flex items-center gap-2">
          <button
            type="button"
            role="switch"
            aria-checked={autoRefresh}
            onClick={handleToggleAutoRefresh}
            title="Poll servers over SSH every 15 seconds. When off, cached metrics are shown."
            className="inline-flex min-h-[36px] items-center gap-1.5 px-1 text-[11px] font-medium text-secondary transition hover:text-primary cursor-pointer"
          >
            <span
              className={`relative inline-flex h-4 w-7 shrink-0 items-center rounded-full transition ${
                autoRefresh ? "bg-accent" : "bg-elevated ring-1 ring-strong"
              }`}
            >
              <span
                className={`inline-block h-3 w-3 rounded-full bg-white shadow transition-transform ${
                  autoRefresh ? "translate-x-3.5" : "translate-x-0.5"
                }`}
              />
            </span>
            Auto-refresh
          </button>

          <button
            type="button"
            onClick={() => void fetchOverview("all")}
            disabled={refreshing}
            title="Refresh all servers"
            aria-label="Refresh all servers"
            className="inline-flex min-h-[36px] min-w-[36px] items-center justify-center rounded-lg border border-strong bg-elevated p-1.5 text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw className={`h-3.5 w-3.5 shrink-0 ${refreshing ? "animate-spin text-accent-text" : ""}`} />
          </button>

          <button
            type="button"
            onClick={onAddServer}
            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg bg-accent px-3 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover active:bg-accent cursor-pointer"
          >
            <Plus className="h-3.5 w-3.5" />
            Add Server
          </button>
        </div>
      </header>

      <div className="flex-1 overflow-y-auto p-4 sm:p-6 pb-[max(1.5rem,env(safe-area-inset-bottom))]">
        <div className="mx-auto max-w-6xl space-y-6">
          {error && (
            <div className="flex items-center justify-between gap-3 rounded-xl border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-xs text-rose-300">
              <div className="flex items-center gap-2">
                <AlertTriangle className="h-4 w-4 shrink-0 text-rose-400" />
                <span>{error}</span>
              </div>
              <button
                type="button"
                onClick={() => void fetchOverview("all")}
                className="rounded-md bg-rose-500/20 px-2.5 py-1 font-medium text-rose-200 hover:bg-rose-500/30 cursor-pointer"
              >
                Retry
              </button>
            </div>
          )}

          {/* Layer 1 — Fleet Summary Bar */}
          {initialLoading ? (
            <div className="grid grid-cols-2 gap-2.5 sm:gap-3 xl:grid-cols-4">
              {[0, 1, 2, 3].map((idx) => (
                <div
                  key={idx}
                  className="animate-pulse rounded-xl border border-subtle bg-card/70 p-3.5 sm:p-4"
                >
                  <div className="h-3 w-20 rounded bg-elevated" />
                  <div className="mt-3 h-6 w-28 rounded bg-elevated" />
                  <div className="mt-2 h-3 w-24 rounded bg-elevated" />
                </div>
              ))}
            </div>
          ) : (
            <section className="grid grid-cols-2 gap-2.5 sm:gap-3 xl:grid-cols-4">
              {/* 1. Servers */}
              <div className="rounded-xl border border-subtle bg-card/70 p-4">
                <div className="flex items-center justify-between text-[11px] font-medium text-secondary">
                  <span className="inline-flex items-center gap-1.5">
                    <ServerIcon className="h-3.5 w-3.5 text-accent-text" />
                    Servers
                  </span>
                  <span
                    className={`h-2 w-2 rounded-full ${
                      allOnline
                        ? "bg-emerald-400 shadow-[0_0_6px] shadow-emerald-400/70"
                        : someOffline
                        ? "bg-rose-500 shadow-[0_0_6px] shadow-rose-500/70"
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
                        : "text-primary"
                    }`}
                  >
                    {summary?.onlineServers ?? 0} / {summary?.totalServers ?? 0}
                  </span>
                  <span className="text-xs font-medium text-secondary">Online</span>
                </div>
                <p className="mt-1 text-[11px] text-muted">
                  {summary?.totalServers === 0
                    ? "No servers registered"
                    : allOnline
                    ? "All nodes reachable via SSH"
                    : unreachableCount === 0
                    ? `Last known state · ${uncheckedCount} not checked`
                    : `${unreachableCount} node(s) unreachable`}
                </p>
              </div>

              {/* 2. Workloads */}
              <div className="rounded-xl border border-subtle bg-card/70 p-4">
                <div className="flex items-center justify-between text-[11px] font-medium text-secondary">
                  <span className="inline-flex items-center gap-1.5">
                    <Layers className="h-3.5 w-3.5 text-sky-400" />
                    Workloads
                  </span>
                </div>
                <div className="mt-2 flex items-baseline gap-2 tabular-nums">
                  <span className="text-xl font-semibold text-primary">
                    {summary?.totalApps ?? 0}
                  </span>
                  <span className="text-xs text-secondary">
                    {summary?.totalApps === 1 ? "App" : "Apps"}
                  </span>
                  <span className="text-muted">·</span>
                  <span className="text-xl font-semibold text-primary">
                    {summary?.totalServices ?? 0}
                  </span>
                  <span className="text-xs text-secondary">
                    {summary?.totalServices === 1 ? "Service" : "Services"}
                  </span>
                </div>
                <p className="mt-1 text-[11px] text-muted">
                  Managed across all registered VMs
                </p>
              </div>

              {/* 3. Cluster Resources */}
              <div className="rounded-xl border border-subtle bg-card/70 p-4">
                <div className="flex items-center justify-between text-[11px] font-medium text-secondary">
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
                        : "text-secondary"
                    }`}
                  >
                    {(summary?.onlineServers ?? 0) > 0
                      ? `${(summary?.avgCpuPercent ?? 0).toFixed(1)}%`
                      : "—"}
                  </span>
                  <span className="text-xs text-secondary">Avg CPU</span>
                </div>
                <p className="mt-1 font-mono text-[11px] text-secondary tabular-nums">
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
                      ? "border-subtle bg-card/70 cursor-default"
                      : hasCriticalAlert
                      ? "border-rose-500/40 bg-rose-500/5 hover:border-rose-500/60 cursor-pointer"
                      : "border-amber-500/40 bg-amber-500/5 hover:border-amber-500/60 cursor-pointer"
                  }`}
                >
                  <div className="flex items-center justify-between text-[11px] font-medium text-secondary">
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
                      <span className="text-[10px] text-secondary">
                        {alertsOpen ? "Hide" : "View"}
                      </span>
                    )}
                  </div>

                  {alerts.length === 0 ? (
                    <>
                      <div className="mt-2 text-base font-semibold text-emerald-400">
                        All systems nominal
                      </div>
                      <p className="mt-1 text-[11px] text-muted">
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
                        <span className="text-xs font-medium text-secondary">
                          {alerts.length === 1 ? "Alert" : "Alerts"}
                        </span>
                      </div>
                      <p className="mt-1 truncate text-[11px] text-secondary">
                        {alerts[0].serverName}: {alerts[0].message}
                      </p>
                    </>
                  )}
                </button>

                {alertsOpen && alerts.length > 0 && (
                  <div className="absolute right-0 top-full z-40 mt-2 w-[min(20rem,calc(100vw-2rem))] rounded-xl border border-strong bg-card/95 p-2 shadow-2xl backdrop-blur-sm">
                    <div className="px-2.5 py-1.5 text-[11px] font-semibold uppercase tracking-wider text-secondary">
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
                          className="flex w-full items-start gap-2.5 rounded-lg px-2.5 py-2 text-left transition hover:bg-elevated cursor-pointer"
                        >
                          <span
                            className={`mt-1 h-2 w-2 shrink-0 rounded-full ${
                              alert.severity === "critical"
                                ? "bg-rose-500"
                                : "bg-amber-400"
                            }`}
                          />
                          <div className="min-w-0 flex-1">
                            <p className="truncate text-xs font-medium text-primary">
                              {alert.serverName}
                            </p>
                            <p className="text-[11px] text-secondary">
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
              <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
                Servers ({servers.length})
              </h3>
            </div>

            {initialLoading ? (
              <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
                {[0, 1].map((idx) => (
                  <div
                    key={idx}
                    className="animate-pulse rounded-xl border border-subtle bg-card/70 p-4"
                  >
                    <div className="flex items-center justify-between">
                      <div className="h-4 w-36 rounded bg-elevated" />
                      <div className="h-5 w-20 rounded bg-elevated" />
                    </div>
                    <div className="mt-4 space-y-3">
                      <div className="h-3 w-full rounded bg-elevated" />
                      <div className="h-3 w-full rounded bg-elevated" />
                      <div className="h-3 w-full rounded bg-elevated" />
                    </div>
                  </div>
                ))}
              </div>
            ) : servers.length === 0 ? (
              <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/40 px-6 py-12 text-center">
                <div className="mb-3 flex h-12 w-12 items-center justify-center rounded-xl bg-card ring-1 ring-subtle">
                  <ServerIcon className="h-6 w-6 text-accent-text" />
                </div>
                <h4 className="text-sm font-semibold text-primary">
                  No servers registered yet
                </h4>
                <p className="mt-1 max-w-sm text-xs text-secondary">
                  Add your first Linux VM via SSH key to monitor resources, deploy applications, and manage Docker containers.
                </p>
                <button
                  type="button"
                  onClick={onAddServer}
                  className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-accent px-3.5 py-2 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer"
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
                    className="group flex flex-col justify-between rounded-xl border border-subtle bg-card/70 p-4 transition hover:border-strong hover:bg-card focus:outline-none focus:ring-2 focus:ring-accent/50 cursor-pointer"
                  >
                    {/* Card Header */}
                    <div className="flex items-start justify-between gap-3">
                      <div className="min-w-0 flex-1">
                        <div className="flex items-center gap-2">
                          <span
                            title={
                              !server.statusKnown
                                ? "Not checked over SSH (cached)"
                                : server.isOnline
                                ? "SSH Online"
                                : "SSH Unreachable"
                            }
                            className={`h-2.5 w-2.5 shrink-0 rounded-full ${
                              !server.statusKnown
                                ? "bg-elevated ring-1 ring-strong"
                                : server.isOnline
                                ? "bg-emerald-400 shadow-[0_0_7px] shadow-emerald-400/75"
                                : "bg-rose-500 shadow-[0_0_7px] shadow-rose-500/60"
                            }`}
                          />
                          <h4 className="truncate text-sm font-semibold text-primary group-hover:text-indigo-300 transition">
                            {server.name}
                          </h4>
                        </div>
                        <div className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-1 pl-4.5 text-[11px] text-secondary">
                          <span className="font-mono">
                            {server.host}
                            {server.port !== 22 ? `:${server.port}` : ""}
                          </span>
                          {server.isOnline && server.statusKnown && server.uptime && (
                            <span className="inline-flex items-center gap-1 text-muted">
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
                      {server.hasMetrics && server.isOnline ? (
                        <div className="space-y-2.5">
                          {!server.statusKnown && (
                            <p
                              title={
                                server.metricsUpdatedAt
                                  ? `Last measured ${new Date(server.metricsUpdatedAt).toLocaleString()}`
                                  : undefined
                              }
                              className="text-[10px] text-muted"
                            >
                              cached
                              {server.metricsUpdatedAt
                                ? ` · ${formatRelativeTime(server.metricsUpdatedAt)}`
                                : ""}
                            </p>
                          )}
                          <ResourceRow
                            icon={<Cpu className="h-3 w-3 text-accent-text" />}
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
                      ) : !server.statusKnown ? (
                        <div className="flex flex-col items-center justify-center rounded-lg border border-subtle bg-elevated/30 px-4 py-6 text-center">
                          <Clock className="h-5 w-5 text-muted" />
                          <p className="mt-1.5 text-xs font-medium text-secondary">
                            No metrics yet
                          </p>
                          <p className="mt-0.5 text-[11px] text-muted">
                            Press Refresh to measure over SSH
                          </p>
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
                              className="mt-0.5 max-w-full truncate text-[11px] text-muted"
                            >
                              {server.errorMessage}
                            </p>
                          )}
                        </div>
                      )}
                    </div>

                    {/* Card Footer */}
                    <div className="flex items-center justify-between border-t border-subtle/80 pt-3">
                      <div className="flex items-center gap-3 text-xs text-secondary">
                        <span className="inline-flex items-center gap-1">
                          <Code2 className="h-3.5 w-3.5 text-muted" />
                          <span className="font-medium text-primary tabular-nums">
                            {server.appsCount}
                          </span>{" "}
                          {server.appsCount === 1 ? "App" : "Apps"}
                        </span>
                        <span className="text-muted">·</span>
                        <span className="inline-flex items-center gap-1">
                          <Layers className="h-3.5 w-3.5 text-muted" />
                          <span className="font-medium text-primary tabular-nums">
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
                          className="rounded-lg border border-subtle bg-elevated/60 p-1.5 text-secondary transition hover:border-strong hover:bg-elevated hover:text-indigo-300 cursor-pointer"
                        >
                          <Terminal className="h-3.5 w-3.5" />
                        </button>
                        <button
                          type="button"
                          onClick={(e) => {
                            e.stopPropagation();
                            onOpenHardening(server.id);
                          }}
                          title="Server Setup & Health"
                          aria-label={`Open Server Setup & Health for ${server.name}`}
                          className="rounded-lg border border-subtle bg-elevated/60 p-1.5 text-secondary transition hover:border-strong hover:bg-elevated hover:text-emerald-300 cursor-pointer"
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
              <Activity className="h-3.5 w-3.5 text-accent-text" />
              <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
                Recent Activity
              </h3>
            </div>

            <div className="overflow-hidden rounded-xl border border-subtle bg-card/70">
              {initialLoading ? (
                <div className="space-y-2 p-4">
                  {[0, 1, 2].map((idx) => (
                    <div
                      key={idx}
                      className="h-9 animate-pulse rounded-lg bg-elevated/60"
                    />
                  ))}
                </div>
              ) : recentActivity.length === 0 ? (
                <div className="px-4 py-8 text-center text-xs text-muted">
                  No deployments yet. Deploy an application from any server to see activity here.
                </div>
              ) : (
                <div className="overflow-x-auto">
                  <table className="w-full text-left text-xs">
                    <thead>
                      <tr className="border-b border-subtle bg-card/90 text-[11px] font-medium uppercase tracking-wider text-muted">
                        <th className="px-4 py-2.5">Status</th>
                        <th className="px-4 py-2.5">Application</th>
                        <th className="px-4 py-2.5">Server</th>
                        <th className="px-4 py-2.5">Source / Branch</th>
                        <th className="px-4 py-2.5 text-right">Time</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-subtle/70">
                      {recentActivity.map((item) => (
                        <tr
                          key={item.id}
                          onClick={() => onSelectServer(item.serverId)}
                          className="transition hover:bg-elevated/40 cursor-pointer"
                        >
                          <td className="whitespace-nowrap px-4 py-2.5">
                            <DeploymentStatusBadge status={item.status} />
                          </td>
                          <td className="whitespace-nowrap px-4 py-2.5 font-medium text-primary">
                            {item.appName}
                          </td>
                          <td className="whitespace-nowrap px-4 py-2.5 text-secondary">
                            <span className="inline-flex items-center gap-1.5">
                              <ServerIcon className="h-3 w-3 text-muted" />
                              {item.serverName}
                            </span>
                          </td>
                          <td className="whitespace-nowrap px-4 py-2.5 font-mono text-[11px] text-secondary">
                            {item.sourceType?.toLowerCase() === "matrixuser" ? (
                              <span
                                title={item.message ?? "Matrix user created"}
                                className="inline-flex items-center gap-1.5 rounded-md border border-subtle bg-elevated px-2 py-0.5 font-sans text-[11px] font-medium text-secondary"
                              >
                                <UserPlus className="h-3 w-3 shrink-0 text-accent-text" />
                                {item.message || "Matrix User Created"}
                              </span>
                            ) : item.sourceType?.toLowerCase() === "matrixconfig" ? (
                              <span
                                title={item.message ?? "Matrix config updated"}
                                className="inline-flex items-center gap-1.5 rounded-md border border-subtle bg-elevated px-2 py-0.5 font-sans text-[11px] font-medium text-secondary"
                              >
                                <SlidersHorizontal className="h-3 w-3 shrink-0 text-accent-text" />
                                {item.message || "Matrix Config Updated"}
                              </span>
                            ) : item.sourceType?.toLowerCase() === "matrixcalls" ? (
                              <span
                                title={item.message ?? "Matrix voice & video calls updated"}
                                className="inline-flex items-center gap-1.5 rounded-md border border-subtle bg-elevated px-2 py-0.5 font-sans text-[11px] font-medium text-secondary"
                              >
                                <Video className="h-3 w-3 shrink-0 text-accent-text" />
                                {item.message || "Matrix Calls Updated"}
                              </span>
                            ) : item.sourceType?.toLowerCase() === "catalog" ? (
                              <span
                                title={item.catalogImage ?? "Installed from App Catalog"}
                                className="inline-flex items-center gap-1.5 rounded-md border border-subtle bg-elevated px-2 py-0.5 font-sans text-[11px] font-medium text-secondary"
                              >
                                <Package className="h-3 w-3 shrink-0 text-accent-text" />
                                App Catalog
                              </span>
                            ) : (
                              <span className="inline-flex items-center gap-1">
                                <GitBranch className="h-3 w-3 text-muted" />
                                {item.branch || "main"}
                                {item.commitHash && (
                                  <span className="text-muted">
                                    @{item.commitHash.slice(0, 7)}
                                  </span>
                                )}
                              </span>
                            )}
                          </td>
                          <td
                            title={new Date(item.startedAt).toLocaleString()}
                            className="whitespace-nowrap px-4 py-2.5 text-right text-secondary tabular-nums"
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
