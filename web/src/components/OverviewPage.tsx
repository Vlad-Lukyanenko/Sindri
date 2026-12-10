import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Activity,
  ArrowRight,
  AlertTriangle,
  CheckCircle2,
  Clock,
  Code2,
  Cpu,
  GitBranch,
  Layers,
  Loader2,
  Package,
  Plus,
  RefreshCw,
  Server as ServerIcon,
  SlidersHorizontal,
  UserPlus,
  Video,
  XCircle,
} from "lucide-react";
import { overviewApi } from "../api";
import type { OverviewAlert, OverviewResponse, OverviewServer, Server } from "../types";
import { AllServersPage } from "./AllServersPage";
import {
  DockerStatus,
  formatGb,
  formatServerAddress,
  getConnectionStatus,
  ServerConnection,
  ServerQuickActions,
  usageTone,
  WARNING_USAGE,
  type ConnectionStatus,
  type ServerActions,
} from "./FleetServerDetails";

interface OverviewPageProps extends ServerActions {
  data: OverviewResponse | null;
  onDataChange: (data: OverviewResponse) => void;
  refreshTrigger?: number;
  showAllServers: boolean;
  registeredServers: Server[];
  onlineStatus: Record<string, ConnectionStatus>;
  onViewAll: () => void;
  onBackToOverview: () => void;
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

function DeploymentStatusBadge({ status }: { status: string }) {
  const normalized = status.toLowerCase();
  if (normalized === "success" || normalized === "running") {
    return (
      <span className="inline-flex items-center gap-1 rounded-full bg-success/15 px-2 py-0.5 text-[11px] font-medium text-success ring-1 ring-success/30">
        <CheckCircle2 className="h-3 w-3" />
        {status}
      </span>
    );
  }
  if (normalized === "failed") {
    return (
      <span className="inline-flex items-center gap-1 rounded-full bg-danger/15 px-2 py-0.5 text-[11px] font-medium text-danger ring-1 ring-danger/30">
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
    <span className="inline-flex items-center gap-1 rounded-full bg-accent/15 px-2 py-0.5 text-[11px] font-medium text-accent-text ring-1 ring-accent/30">
      <Loader2 className="h-3 w-3 animate-spin" />
      {status}
    </span>
  );
}

export function OverviewPage({
  data,
  onDataChange,
  refreshTrigger = 0,
  showAllServers,
  registeredServers,
  onlineStatus,
  onViewAll,
  onBackToOverview,
  onSelectServer,
  onOpenTerminal,
  onOpenHardening,
  onAddServer,
  onSyncOnlineStatus,
}: OverviewPageProps) {
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [alertsOpen, setAlertsOpen] = useState(false);
  const initialLoading = data === null && error === null;

  const hasSnapshotRef = useRef(data !== null);
  const requestRef = useRef<AbortController | null>(null);
  const alertsContainerRef = useRef<HTMLDivElement | null>(null);

  const [autoRefresh, setAutoRefresh] = useState(readAutoRefresh);
  const firstRunRef = useRef(true);
  const previousRefreshTrigger = useRef(0);

  const fetchOverview = useCallback(async (mode: RefreshMode) => {
    if (requestRef.current && mode !== "all") return;
    requestRef.current?.abort();
    const request = new AbortController();
    requestRef.current = request;
    if (mode === "all") setRefreshing(true);

    try {
      if (!hasSnapshotRef.current && mode !== "none") {
        const cached = await overviewApi.get("none", request.signal).catch(() => null);
        if (request.signal.aborted) return;
        if (cached) {
          hasSnapshotRef.current = true;
          onDataChange(cached);
          setError(null);
        }
      }

      const res = await overviewApi.get(mode, request.signal);
      if (request.signal.aborted) return;
      hasSnapshotRef.current = true;
      onDataChange(res);
      setError(null);
      // Cached entries have no live SSH status; don't overwrite the sidebar with them.
      const checkedServers = res.servers.filter((server) => server.statusKnown);
      if (checkedServers.length > 0) onSyncOnlineStatus(checkedServers);
    } catch (err) {
      if (request.signal.aborted) return;
      setError(err instanceof Error ? err.message : "Failed to load fleet overview.");
    } finally {
      if (requestRef.current === request) {
        requestRef.current = null;
        setRefreshing(false);
      }
    }
  }, [onDataChange, onSyncOnlineStatus]);

  useEffect(() => () => {
    requestRef.current?.abort();
    requestRef.current = null;
    firstRunRef.current = true;
    previousRefreshTrigger.current = 0;
  }, []);

  useEffect(() => {
    const isFirstRun = firstRunRef.current;
    firstRunRef.current = false;
    if (refreshTrigger !== previousRefreshTrigger.current) {
      previousRefreshTrigger.current = refreshTrigger;
      void fetchOverview("all");
    } else if (autoRefresh) {
      void fetchOverview("auto");
    } else if (isFirstRun) {
      void fetchOverview("none");
    }
  }, [autoRefresh, refreshTrigger, fetchOverview]);

  useEffect(() => {
    if (!autoRefresh) return;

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
  const recentActivity = data?.recentActivity ?? [];
  const alerts: OverviewAlert[] = summary?.alerts ?? [];
  const overviewServers = data?.servers;
  const visibleServers = useMemo(() => {
    const order = new Map(registeredServers.map((server) => [server.id, server.sortOrder]));
    const attention = new Set(summary?.alerts.map((alert) => alert.serverId));
    const rows = (overviewServers ?? []).map((server) => {
      const status = getConnectionStatus(server, onlineStatus[server.id]);
      const needsAttention = status === "offline" || attention.has(server.id) ||
        (server.hasMetrics && Math.max(server.cpuPercent, server.ramPercent, server.diskPercent) >= WARNING_USAGE);
      return { server, status, needsAttention };
    });
    const sortOrder = (id: string) => order.get(id) ?? Number.MAX_SAFE_INTEGER;
    return rows.sort((a, b) => Number(b.needsAttention) - Number(a.needsAttention) ||
      sortOrder(a.server.id) - sortOrder(b.server.id)).slice(0, 6);
  }, [overviewServers, onlineStatus, registeredServers, summary?.alerts]);
  const serverCount = summary?.totalServers ?? registeredServers.length;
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

  if (showAllServers) {
    return (
      <AllServersPage
        registeredServers={registeredServers}
        snapshots={overviewServers ?? []}
        onlineStatus={onlineStatus}
        initialLoading={initialLoading}
        refreshing={refreshing}
        error={error}
        onRefresh={() => void fetchOverview("all")}
        onBack={onBackToOverview}
        onSelectServer={onSelectServer}
        onOpenTerminal={onOpenTerminal}
        onOpenHardening={onOpenHardening}
      />
    );
  }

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
                className={`inline-block h-3 w-3 rounded-full shadow transition-transform ${
                  autoRefresh ? "translate-x-3.5 bg-accent-foreground" : "translate-x-0.5 bg-primary"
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
            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg bg-accent px-3 py-1.5 text-xs font-medium text-accent-foreground transition hover:bg-accent-hover active:bg-accent cursor-pointer"
          >
            <Plus className="h-3.5 w-3.5" />
            Add Server
          </button>
        </div>
      </header>

      <div className="flex-1 overflow-y-auto p-4 sm:p-6 pb-[max(1.5rem,env(safe-area-inset-bottom))]">
        <div className="mx-auto max-w-6xl space-y-6">
          {error && (
            <div className="flex items-center justify-between gap-3 rounded-xl border border-danger/30 bg-danger/10 px-4 py-3 text-xs text-danger">
              <div className="flex items-center gap-2">
                <AlertTriangle className="h-4 w-4 shrink-0 text-danger" />
                <span>{error}</span>
              </div>
              <button
                type="button"
                onClick={() => void fetchOverview("all")}
                className="rounded-md bg-danger/20 px-2.5 py-1 font-medium text-danger hover:bg-danger/30 cursor-pointer"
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
                        ? "bg-success shadow-[0_0_6px] shadow-success/70"
                        : someOffline
                        ? "bg-danger shadow-[0_0_6px] shadow-danger/70"
                        : "bg-muted"
                    }`}
                  />
                </div>
                <div className="mt-2 flex items-baseline gap-1.5">
                  <span
                    className={`text-xl font-semibold tabular-nums ${
                      allOnline
                        ? "text-success"
                        : someOffline
                        ? "text-danger"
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
                    <Layers className="h-3.5 w-3.5 text-info" />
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
                    <Cpu className="h-3.5 w-3.5 text-accent-text" />
                    Cluster Resources
                  </span>
                </div>
                <div className="mt-2 flex items-baseline gap-2 tabular-nums">
                  <span
                    className={`text-xl font-semibold ${
                      (summary?.onlineServers ?? 0) > 0
                        ? usageTone(summary?.avgCpuPercent ?? 0).text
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
                      ? "border-danger/40 bg-danger/5 hover:border-danger/60 cursor-pointer"
                      : "border-warning/40 bg-warning/5 hover:border-warning/60 cursor-pointer"
                  }`}
                >
                  <div className="flex items-center justify-between text-[11px] font-medium text-secondary">
                    <span className="inline-flex items-center gap-1.5">
                      {alerts.length === 0 ? (
                        <CheckCircle2 className="h-3.5 w-3.5 text-success" />
                      ) : (
                        <AlertTriangle
                          className={`h-3.5 w-3.5 ${
                            hasCriticalAlert ? "text-danger" : "text-warning"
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
                      <div className="mt-2 text-base font-semibold text-success">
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
                            hasCriticalAlert ? "text-danger" : "text-warning"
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
                                ? "bg-danger"
                                : "bg-warning"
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
                Servers ({serverCount})
              </h3>
              <button
                type="button"
                onClick={() => {
                  setAlertsOpen(false);
                  onViewAll();
                }}
                className="inline-flex min-h-9 items-center gap-1.5 rounded-lg border border-subtle bg-elevated/60 px-3 text-xs font-medium text-secondary transition hover:border-strong hover:text-primary cursor-pointer"
              >
                View all ({serverCount})
                <ArrowRight className="size-3.5" aria-hidden="true" />
              </button>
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
                    <div className="mt-3 h-3 w-48 max-w-full rounded bg-elevated" />
                    <div className="mt-4 h-6 w-full rounded bg-elevated" />
                  </div>
                ))}
              </div>
            ) : visibleServers.length === 0 ? (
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
                  className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-accent px-3.5 py-2 text-xs font-medium text-accent-foreground transition hover:bg-accent-hover cursor-pointer"
                >
                  <Plus className="h-3.5 w-3.5" />
                  Add Your First Server
                </button>
              </div>
            ) : (
              <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
                {visibleServers.map(({ server, status }) => (
                  <article
                    key={server.id}
                    className="relative flex min-w-0 flex-col justify-between rounded-xl border border-subtle bg-card/70 p-3.5 transition hover:border-strong hover:bg-card"
                  >
                    <button
                      type="button"
                      onClick={() => onSelectServer(server.id)}
                      className="group min-w-0 rounded-md text-left after:absolute after:inset-0 after:rounded-xl focus-visible:outline-none focus-visible:after:outline-2 focus-visible:after:outline-accent cursor-pointer"
                    >
                      <span className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1">
                        <span className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
                          <span className="min-w-0 truncate text-sm font-semibold text-primary group-hover:text-accent-text">
                            {server.name}
                          </span>
                          <ServerConnection status={status} error={server.errorMessage} />
                        </span>
                        <DockerStatus ready={server.isDockerInstalled} />
                      </span>
                      <span className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-0.5 text-[11px] text-secondary">
                        <span className="break-all font-mono">
                          {server.port === 22 ? server.host : formatServerAddress(server.host, server.port)}
                        </span>
                        {server.uptime && (
                          <span className="inline-flex items-center gap-1 text-muted">
                            <Clock className="size-3" aria-hidden="true" />
                            up {server.uptime}
                          </span>
                        )}
                      </span>
                      {server.hasMetrics ? (
                        <span className="mt-2 flex flex-wrap items-baseline gap-x-1.5 gap-y-0.5 text-xs text-secondary tabular-nums">
                          <span className="whitespace-nowrap">CPU <strong className={usageTone(server.cpuPercent).text}>{server.cpuPercent.toFixed(1)}%</strong></span>
                          <span aria-hidden="true" className="text-muted">·</span>
                          <span className="whitespace-nowrap">RAM <strong className={usageTone(server.ramPercent).text}>{server.ramPercent.toFixed(1)}%</strong></span>
                          <span aria-hidden="true" className="text-muted">·</span>
                          <span className="whitespace-nowrap">Disk <strong className={usageTone(server.diskPercent).text}>{server.diskPercent.toFixed(1)}%</strong></span>
                          {!server.statusKnown && (
                            <span
                              title={server.metricsUpdatedAt ? `Last measured ${new Date(server.metricsUpdatedAt).toLocaleString()}` : undefined}
                              className="text-[10px] text-muted"
                            >
                              · Cached
                            </span>
                          )}
                        </span>
                      ) : (
                        <span className="mt-2 block text-xs text-muted">
                          {status === "offline" ? "SSH unreachable" : "No metrics yet"}
                        </span>
                      )}
                    </button>

                    <div className="mt-2 flex flex-wrap items-center justify-between gap-2 border-t border-subtle/80 pt-2">
                      <div className="flex items-center gap-2 text-xs text-secondary tabular-nums">
                        <span className="inline-flex items-center gap-1">
                          <Code2 className="size-3.5 text-muted" aria-hidden="true" />
                          <span className="font-medium text-primary">{server.appsCount}</span>
                          {server.appsCount === 1 ? "App" : "Apps"}
                        </span>
                        <span className="text-muted" aria-hidden="true">·</span>
                        <span className="inline-flex items-center gap-1">
                          <Layers className="size-3.5 text-muted" aria-hidden="true" />
                          <span className="font-medium text-primary">{server.servicesCount}</span>
                          {server.servicesCount === 1 ? "Service" : "Services"}
                        </span>
                      </div>
                      <div className="relative">
                        <ServerQuickActions
                          server={server}
                          onOpenTerminal={onOpenTerminal}
                          onOpenHardening={onOpenHardening}
                        />
                      </div>
                    </div>
                  </article>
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
                            ) : item.sourceType === "PanelOfficial" || item.sourceType === "PanelCustom" ? (
                              <span className="inline-flex items-center gap-1">
                                <span className="font-sans font-medium text-primary">
                                  {item.sourceType === "PanelOfficial" ? "Official" : "Custom"}
                                </span>
                                <span aria-hidden="true">·</span>
                                {item.branch}
                                {item.commitHash && <span className="text-muted">@{item.commitHash.slice(0, 7)}</span>}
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
