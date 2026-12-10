import { useState } from "react";
import { ArrowDown, ArrowLeft, ArrowUp, Clock, RefreshCw, Search } from "lucide-react";
import type { OverviewServer, Server } from "../types";
import {
  DockerStatus,
  formatGb,
  formatServerAddress,
  getConnectionStatus,
  ServerConnection,
  ServerQuickActions,
  usageTone,
  type ConnectionStatus,
  type ServerActions,
} from "./FleetServerDetails";

const filters = [
  { value: "all", label: "All" },
  { value: "online", label: "Online" },
  { value: "offline", label: "Offline" },
  { value: "docker", label: "Docker Ready" },
] as const;

const sortLabels = {
  name: "Name",
  status: "Status",
  cpuPercent: "CPU",
  ramPercent: "RAM",
  diskPercent: "Disk",
  appsCount: "Apps",
};

const statusOrder: Record<ConnectionStatus, number> = { offline: 0, online: 1, unknown: 2 };
const byName = new Intl.Collator("en", { sensitivity: "base", numeric: true });

interface AllServersPageProps extends ServerActions {
  registeredServers: Server[];
  snapshots: OverviewServer[];
  onlineStatus: Record<string, ConnectionStatus>;
  initialLoading: boolean;
  refreshing: boolean;
  error: string | null;
  onRefresh: () => void;
  onBack: () => void;
}

function ResourceMeter({
  label,
  percent,
  used,
  total,
}: {
  label: string;
  percent?: number;
  used?: number;
  total?: number;
}) {
  const tone = percent === undefined ? null : usageTone(percent);

  return (
    <div>
      <div className="flex items-baseline justify-between gap-2 text-[11px]">
        <span className="font-medium text-secondary">{label}</span>
        <span className="flex items-baseline gap-2 whitespace-nowrap tabular-nums">
          {used !== undefined && total !== undefined && (
            <span className="text-muted">{formatGb(used)} / {formatGb(total)} GB</span>
          )}
          <span className={`font-semibold ${tone?.text ?? "text-muted"}`}>
            {percent === undefined ? "—" : `${percent.toFixed(1)}%`}
          </span>
        </span>
      </div>
      {percent !== undefined && (
        <div className="mt-1 h-1 overflow-hidden rounded-full bg-elevated" aria-hidden="true">
          <div
            className={`h-full rounded-full ${tone?.bar}`}
            style={{ width: `${Math.min(100, Math.max(0, percent))}%` }}
          />
        </div>
      )}
    </div>
  );
}

export function AllServersPage({
  registeredServers,
  snapshots,
  onlineStatus,
  initialLoading,
  refreshing,
  error,
  onRefresh,
  onBack,
  ...actions
}: AllServersPageProps) {
  const [query, setQuery] = useState("");
  const [filter, setFilter] = useState<(typeof filters)[number]["value"]>("all");
  const [sort, setSort] = useState<keyof typeof sortLabels>("name");
  const [descending, setDescending] = useState(false);

  const snapshotById = new Map(snapshots.map((server) => [server.id, server]));
  const serversById = new Map<string, Server | OverviewServer>(snapshotById);
  for (const server of registeredServers) serversById.set(server.id, server);

  const search = query.trim().toLowerCase();
  const rows = [...serversById.values()].map((server) => {
    const snapshot = snapshotById.get(server.id);
    const details = "osInfo" in server ? server : undefined;
    return {
      server,
      snapshot,
      details,
      address: formatServerAddress(server.host, server.port),
      status: getConnectionStatus(snapshot, onlineStatus[server.id]),
      dockerReady: snapshot?.isDockerInstalled ?? details?.dockerInstalled ?? false,
    };
  });
  const uncheckedCount = rows.filter(({ status }) => status === "unknown").length;
  const visibleRows = rows.filter(({ server, details, status, dockerReady, address }) => {
    if (filter === "docker" && !dockerReady) return false;
    if ((filter === "online" || filter === "offline") && status !== filter) return false;
    return [server.name, server.host, address, details?.osInfo, details?.architecture].some(
      (field) => field?.toLowerCase().includes(search)
    );
  });

  const direction = descending ? -1 : 1;
  visibleRows.sort((a, b) => {
    const nameOrder = byName.compare(a.server.name, b.server.name);
    if (sort === "name") return nameOrder * direction;
    if (sort === "status") return (statusOrder[a.status] - statusOrder[b.status]) * direction || nameOrder;

    const valueA = sort === "appsCount" || a.snapshot?.hasMetrics ? a.snapshot?.[sort] : undefined;
    const valueB = sort === "appsCount" || b.snapshot?.hasMetrics ? b.snapshot?.[sort] : undefined;
    if (valueA === undefined) return valueB === undefined ? nameOrder : 1;
    if (valueB === undefined) return -1;
    return (valueA - valueB) * direction || nameOrder;
  });

  return (
    <div className="flex min-h-0 flex-1 flex-col">
      <header className="flex shrink-0 flex-wrap items-center justify-between gap-3 border-b border-subtle bg-card/50 px-4 py-4 sm:px-6">
        <div className="flex items-center gap-3">
          <button
            type="button"
            onClick={onBack}
            className="inline-flex min-h-9 items-center gap-1.5 rounded-lg border border-subtle bg-elevated px-2.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
          >
            <ArrowLeft className="size-4" aria-hidden="true" />
            Overview
          </button>
          <h2 className="text-lg font-semibold tracking-tight text-primary">All Servers</h2>
        </div>
        <button
          type="button"
          onClick={onRefresh}
          disabled={refreshing}
          className="inline-flex min-h-9 items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
        >
          <RefreshCw className={`size-3.5 ${refreshing ? "animate-spin text-accent-text" : ""}`} aria-hidden="true" />
          {refreshing ? "Refreshing…" : "Refresh"}
        </button>
      </header>

      <div className="min-h-0 flex-1 overflow-y-auto p-4 pb-[max(1rem,env(safe-area-inset-bottom))] sm:p-6">
        <div className="mx-auto max-w-7xl space-y-4">
          <div className="flex flex-wrap items-end gap-3 rounded-xl border border-subtle bg-card/70 p-3">
            <label className="min-w-0 flex-[1_1_15rem] space-y-1">
              <span className="block text-xs font-medium text-secondary">Search servers</span>
              <span className="flex items-center gap-2 rounded-lg border border-strong bg-input px-3 focus-within:border-accent">
                <Search className="size-4 shrink-0 text-muted" aria-hidden="true" />
                <input
                  type="search"
                  value={query}
                  onChange={(e) => setQuery(e.target.value)}
                  placeholder="Name, IP address or OS"
                  className="h-9 min-w-0 flex-1 bg-transparent text-sm text-primary placeholder:text-muted focus:outline-none"
                />
              </span>
            </label>
            <div className="flex flex-wrap gap-1.5" role="group" aria-label="Filter servers">
              {filters.map(({ value, label }) => (
                <button
                  key={value}
                  type="button"
                  aria-pressed={filter === value}
                  onClick={() => setFilter(value)}
                  className={`min-h-9 rounded-full border px-3 text-xs font-medium transition cursor-pointer ${filter === value
                    ? "border-accent/40 bg-accent/10 text-accent-text"
                    : "border-subtle bg-elevated/60 text-secondary hover:border-strong hover:text-primary"
                  }`}
                >
                  {label}
                </button>
              ))}
            </div>
            <div className="flex items-end gap-1.5">
              <label className="space-y-1">
                <span className="block text-xs font-medium text-secondary">Sort by</span>
                <select
                  value={sort}
                  onChange={(e) => setSort(e.target.value as keyof typeof sortLabels)}
                  className="h-9 rounded-lg border border-strong bg-input px-2 text-xs text-primary focus-visible:outline-2 focus-visible:outline-accent"
                >
                  {Object.entries(sortLabels).map(([value, label]) => (
                    <option key={value} value={value}>{label}</option>
                  ))}
                </select>
              </label>
              <button
                type="button"
                onClick={() => setDescending((value) => !value)}
                aria-label={descending ? "Sort ascending" : "Sort descending"}
                title={descending ? "Sort ascending" : "Sort descending"}
                className="inline-flex size-9 items-center justify-center rounded-lg border border-strong bg-input text-secondary hover:text-primary cursor-pointer"
              >
                {descending ? <ArrowDown className="size-4" /> : <ArrowUp className="size-4" />}
              </button>
            </div>
          </div>

          {error && (
            <p role="alert" className="rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">{error}</p>
          )}

          <p role="status" className="text-xs text-secondary">
            {initialLoading ? "Loading server metrics…" : `${visibleRows.length} of ${rows.length} servers`}
            {!initialLoading && uncheckedCount > 0 && (
              <span className="text-muted"> · {uncheckedCount} not checked over SSH</span>
            )}
          </p>

          {visibleRows.length > 0 ? (
            <ul className="divide-y divide-subtle rounded-xl border border-subtle bg-card/70">
              {visibleRows.map(({ server, snapshot, details, address, status, dockerReady }) => {
                const metrics = snapshot?.hasMetrics ? snapshot : undefined;
                const platform = [details?.osInfo, details?.architecture].filter(Boolean).join(" · ");
                const appsCount = snapshot?.appsCount;
                const servicesCount = snapshot?.servicesCount;

                return (
                  <li
                    key={server.id}
                    className="grid grid-cols-2 gap-3 p-3.5 sm:gap-4 xl:grid-cols-[minmax(0,1.2fr)_minmax(0,1fr)_minmax(12rem,1.3fr)_minmax(0,1fr)_auto] xl:items-center"
                  >
                    <div className="min-w-0">
                      <div className="flex flex-wrap items-center gap-x-2 gap-y-0.5">
                        <button
                          type="button"
                          onClick={() => actions.onSelectServer(server.id)}
                          className="min-w-0 break-all text-left text-sm font-semibold text-primary hover:text-accent-text hover:underline cursor-pointer"
                        >
                          {server.name}
                        </button>
                        <ServerConnection status={status} error={snapshot?.errorMessage} />
                      </div>
                      <p className="mt-1 break-all font-mono text-xs text-secondary">{address}</p>
                    </div>

                    <div className="min-w-0 text-xs text-secondary">
                      <p className="wrap-anywhere">{platform || "OS details unavailable"}</p>
                      <p className="mt-1 flex items-center gap-1.5 text-muted">
                        <Clock className="size-3.5 shrink-0" aria-hidden="true" />
                        Uptime {metrics?.uptime ?? "—"}
                      </p>
                    </div>

                    <div className="col-span-2 space-y-1.5 sm:col-span-1">
                      <ResourceMeter label="CPU" percent={metrics?.cpuPercent} />
                      <ResourceMeter label="RAM" percent={metrics?.ramPercent} used={metrics?.ramUsedGb} total={metrics?.ramTotalGb} />
                      <ResourceMeter label="Disk" percent={metrics?.diskPercent} used={metrics?.diskUsedGb} total={metrics?.diskTotalGb} />
                      {metrics && !metrics.statusKnown && (
                        <p
                          title={metrics.metricsUpdatedAt ? new Date(metrics.metricsUpdatedAt).toLocaleString() : undefined}
                          className="text-[10px] text-muted"
                        >
                          Cached metrics
                        </p>
                      )}
                    </div>

                    <div className="min-w-0 space-y-1.5">
                      <div className="flex flex-wrap items-center gap-1.5">
                        <DockerStatus ready={dockerReady} />
                        {details && (
                          <span className={`whitespace-nowrap rounded-md px-2 py-0.5 text-[10px] font-medium ring-1 ring-inset ${details.caddyEnabled
                            ? "bg-success/10 text-success ring-success/25"
                            : "bg-elevated text-muted ring-subtle"
                          }`}>
                            {details.caddyEnabled ? "Caddy Enabled" : "Caddy Disabled"}
                          </span>
                        )}
                      </div>
                      <p className="text-xs text-secondary tabular-nums">
                        {appsCount ?? "—"} {appsCount === 1 ? "App" : "Apps"} ·{" "}
                        {servicesCount ?? "—"} {servicesCount === 1 ? "Service" : "Services"}
                      </p>
                      <p className={`text-[11px] ${details?.isMonitoringEnabled ? "text-success" : "text-muted"}`}>
                        Monitoring {details ? (details.isMonitoringEnabled ? "enabled" : "disabled") : "unknown"}
                      </p>
                    </div>

                    <div className="flex justify-end self-end sm:col-span-2 xl:col-span-1 xl:self-auto">
                      <ServerQuickActions server={server} {...actions} />
                    </div>
                  </li>
                );
              })}
            </ul>
          ) : !initialLoading && (
            <p className="rounded-xl border border-dashed border-subtle bg-card/40 p-8 text-center text-sm text-secondary">
              {rows.length ? "No servers match your search and filters." : "No servers registered."}
            </p>
          )}
        </div>
      </div>
    </div>
  );
}
