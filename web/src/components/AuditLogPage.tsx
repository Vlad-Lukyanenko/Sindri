import { useCallback, useEffect, useState } from "react";
import {
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  Loader2,
  RefreshCw,
  ScrollText,
  Search,
  SlidersHorizontal,
  X,
} from "lucide-react";
import { auditApi } from "../api";
import type { AuditLogEntry } from "../types";

interface Filters {
  search: string;
  category: string;
  status: string;
  from: string;
  to: string;
}

const EMPTY_FILTERS: Filters = {
  search: "",
  category: "",
  status: "",
  from: "",
  to: "",
};

const CATEGORY_OPTIONS = [
  { value: "", label: "All Categories" },
  { value: "Auth", label: "Authentication" },
  { value: "App", label: "Apps & Services" },
  { value: "Config", label: "Config / .env" },
  { value: "Firewall", label: "Firewall (UFW)" },
  { value: "Server", label: "Servers" },
] as const;

const STATUS_OPTIONS = [
  { value: "", label: "All Statuses" },
  { value: "Success", label: "Success" },
  { value: "Failed", label: "Failed" },
] as const;

const PAGE_SIZES = [10, 25, 50, 100];

type ActionTone = "success" | "info" | "warning" | "danger" | "neutral";

function actionTone(action: string): ActionTone {
  const a = action.toLowerCase();
  if (/(delete|uninstall|remove|disable)/.test(a)) return "danger";
  if (/\bstop\b/.test(a)) return "warning";
  if (/(create|install|enable|register)/.test(a)) return "success";
  if (/(update|deploy|config|start|restart|env_update|login|link)/.test(a)) return "info";
  return "neutral";
}

const TONE_CLASSES: Record<ActionTone, string> = {
  success: "bg-success/15 text-success ring-success/30",
  info: "bg-info/15 text-info ring-info/30",
  warning: "bg-warning/15 text-warning ring-warning/30",
  danger: "bg-danger/15 text-danger ring-danger/30",
  neutral: "bg-elevated text-secondary ring-strong/60",
};

function ActionBadge({ action }: { action: string }) {
  const tone = actionTone(action);
  return (
    <span
      title={action}
      className={`inline-flex max-w-[13rem] items-center gap-1.5 truncate rounded-full px-2.5 py-0.5 font-mono text-xs font-medium ring-1 ${TONE_CLASSES[tone]}`}
    >
      {action}
    </span>
  );
}

function StatusBadge({ status }: { status: string }) {
  const failed = status.toLowerCase() === "failed";
  return (
    <span
      className={`inline-flex items-center gap-1.5 rounded-full px-2.5 py-0.5 text-xs font-medium ring-1 ${
        failed
          ? "bg-danger/15 text-danger ring-danger/30"
          : "bg-success/15 text-success ring-success/30"
      }`}
    >
      <span className={`h-1.5 w-1.5 rounded-full ${failed ? "bg-danger" : "bg-success"}`} />
      {status}
    </span>
  );
}

function formatTimestamp(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return "—";
  return d.toLocaleString(undefined, {
    year: "numeric",
    month: "short",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
  });
}

function fullTimestamp(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return `${d.toLocaleString()} · ${d.toISOString()} (UTC)`;
}

function compactTimestamp(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return "—";
  return d.toLocaleString(undefined, {
    month: "short",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
  });
}

const controlClass =
  "h-9 rounded-lg border border-strong bg-input text-sm text-primary placeholder:text-muted transition focus:border-accent focus:outline-none";

function AuditLogCard({
  entry,
  expanded,
  onToggle,
}: {
  entry: AuditLogEntry;
  expanded: boolean;
  onToggle: () => void;
}) {
  const tone = actionTone(entry.action);
  return (
    <article className="rounded-xl border border-subtle bg-card/60">
      <button
        type="button"
        onClick={onToggle}
        aria-expanded={expanded}
        aria-controls={`audit-details-${entry.id}`}
        className="block w-full min-w-0 cursor-pointer p-3 text-left"
      >
        <div className="flex min-w-0 items-center gap-2">
          <StatusBadge status={entry.status} />
          <span
            title={entry.action}
            className={`inline-flex min-w-0 flex-1 items-center gap-1.5 truncate rounded-full px-2.5 py-0.5 font-mono text-xs font-medium ring-1 ${TONE_CLASSES[tone]}`}
          >
            {entry.action}
          </span>
          <time
            dateTime={entry.createdAt}
            className="shrink-0 whitespace-nowrap text-right text-[11px] text-muted"
          >
            {compactTimestamp(entry.createdAt)}
          </time>
        </div>

        <div className="mt-2 flex min-w-0 items-center gap-2 text-xs">
          <span
            title={entry.targetName ?? "—"}
            className="min-w-0 flex-1 truncate font-medium text-primary"
          >
            {entry.targetName ?? "—"}
          </span>
          <span
            title={entry.userEmail ?? entry.userId ?? "Unknown user"}
            className="min-w-0 flex-1 truncate text-right text-secondary"
          >
            {entry.userEmail ?? (entry.userId ? entry.userId.slice(0, 8) : "—")}
          </span>
        </div>
      </button>

      {expanded && (
        <div
          id={`audit-details-${entry.id}`}
          className="space-y-2 border-t border-subtle p-3 text-xs"
        >
          <div>
            <div className="text-[10px] font-semibold uppercase tracking-wider text-secondary">
              Details
            </div>
            <div className="mt-0.5 whitespace-pre-wrap break-words text-primary">
              {entry.details ?? "—"}
            </div>
          </div>
          <div>
            <div className="text-[10px] font-semibold uppercase tracking-wider text-secondary">
              IP Address
            </div>
            <div className="mt-0.5 font-mono text-secondary">{entry.ipAddress ?? "—"}</div>
          </div>
          <div>
            <div className="text-[10px] font-semibold uppercase tracking-wider text-secondary">
              Date
            </div>
            <div className="mt-0.5 whitespace-pre-wrap break-words text-secondary">
              {fullTimestamp(entry.createdAt)}
            </div>
          </div>
        </div>
      )}
    </article>
  );
}

export function AuditLogPage() {
  const [filters, setFilters] = useState<Filters>(EMPTY_FILTERS);
  const [searchInput, setSearchInput] = useState("");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const [items, setItems] = useState<AuditLogEntry[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [refreshToken, setRefreshToken] = useState(0);
  const [filtersOpen, setFiltersOpen] = useState(false);
  const [expandedEntryId, setExpandedEntryId] = useState<AuditLogEntry["id"] | null>(null);

  const load = useCallback(
    (signal?: AbortSignal) => {
      const fromUtc = filters.from ? new Date(filters.from).toISOString() : undefined;
      const toUtc = filters.to ? new Date(filters.to).toISOString() : undefined;

      return auditApi
        .list(
          {
            search: filters.search || undefined,
            category: filters.category || undefined,
            status: filters.status || undefined,
            from: fromUtc,
            to: toUtc,
            page,
            pageSize,
          },
          signal
        )
        .then((res) => {
          setItems(res.items);
          setTotalCount(res.totalCount);
          setTotalPages(res.totalPages);
          if (res.page !== page) setPage(res.page);
        })
        .catch((err: unknown) => {
          if (err instanceof DOMException && err.name === "AbortError") return;
          setError(err instanceof Error ? err.message : "Failed to load the audit log.");
        });
    },
    [filters, page, pageSize]
  );

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);
    load(controller.signal).finally(() => {
      if (!controller.signal.aborted) setLoading(false);
    });
    return () => controller.abort();
  }, [load, refreshToken]);

  // Debounce the search field so we don't hit the API on every keystroke.
  useEffect(() => {
    const trimmed = searchInput.trim();
    const handler = setTimeout(() => {
      setFilters((prev) => (prev.search === trimmed ? prev : { ...prev, search: trimmed }));
      setPage(1);
    }, 300);
    return () => clearTimeout(handler);
  }, [searchInput]);

  const hasActiveFilters =
    Boolean(searchInput.trim()) ||
    Boolean(filters.search) ||
    Boolean(filters.category) ||
    Boolean(filters.status) ||
    Boolean(filters.from) ||
    Boolean(filters.to);

  const activeFilterCount = [
    filters.category,
    filters.status,
    filters.from,
    filters.to,
  ].filter(Boolean).length;

  const updateFilter = (patch: Partial<Filters>) => {
    setFilters((prev) => ({ ...prev, ...patch }));
    setPage(1);
  };

  const applySearchNow = () => {
    const trimmed = searchInput.trim();
    setFilters((prev) => (prev.search === trimmed ? prev : { ...prev, search: trimmed }));
    setPage(1);
  };

  const clearFilters = () => {
    setSearchInput("");
    setFilters(EMPTY_FILTERS);
    setPage(1);
  };

  const firstShown = totalCount === 0 ? 0 : (page - 1) * pageSize + 1;
  const lastShown = Math.min(page * pageSize, totalCount);

  const dateInputClass = `w-full min-w-0 px-3 md:w-auto [&::-webkit-calendar-picker-indicator]:cursor-pointer [&::-webkit-calendar-picker-indicator]:opacity-70 hover:[&::-webkit-calendar-picker-indicator]:opacity-100 ${controlClass}`;
  const dateLabelClass =
    "flex min-w-0 flex-col gap-1 text-xs font-medium text-secondary md:flex-row md:items-center md:gap-1.5";

  const categoryControl = (
    <div className="relative w-full sm:w-44">
      <select
        value={filters.category}
        onChange={(e) => updateFilter({ category: e.target.value })}
        aria-label="Category"
        className={`w-full appearance-none pl-3 pr-8 ${controlClass}`}
      >
        {CATEGORY_OPTIONS.map((opt) => (
          <option key={opt.value} value={opt.value}>
            {opt.label}
          </option>
        ))}
      </select>
      <ChevronDown className="pointer-events-none absolute right-2.5 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
    </div>
  );

  const statusControl = (
    <div className="relative w-full sm:w-40">
      <select
        value={filters.status}
        onChange={(e) => updateFilter({ status: e.target.value })}
        aria-label="Status"
        className={`w-full appearance-none pl-3 pr-8 ${controlClass}`}
      >
        {STATUS_OPTIONS.map((opt) => (
          <option key={opt.value} value={opt.value}>
            {opt.label}
          </option>
        ))}
      </select>
      <ChevronDown className="pointer-events-none absolute right-2.5 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
    </div>
  );

  const fromControl = (
    <label className={dateLabelClass}>
      <span className="shrink-0">From</span>
      <input
        type="datetime-local"
        value={filters.from}
        onChange={(e) => updateFilter({ from: e.target.value })}
        title="From (local time)"
        aria-label="From date and time"
        className={dateInputClass}
      />
    </label>
  );

  const toControl = (
    <label className={dateLabelClass}>
      <span className="shrink-0">To</span>
      <input
        type="datetime-local"
        value={filters.to}
        onChange={(e) => updateFilter({ to: e.target.value })}
        title="To (local time)"
        aria-label="To date and time"
        className={dateInputClass}
      />
    </label>
  );

  const clearControl = hasActiveFilters ? (
    <button
      type="button"
      onClick={clearFilters}
      className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
    >
      <X className="h-3.5 w-3.5" />
      Clear
    </button>
  ) : null;

  const pageSizeControl = (
    <>
      <span className="text-xs text-secondary">Page size</span>
      <div className="relative">
        <select
          value={pageSize}
          onChange={(e) => {
            setPageSize(Number(e.target.value));
            setPage(1);
          }}
          aria-label="Page size"
          className={`appearance-none pl-2.5 pr-8 ${controlClass}`}
        >
          {PAGE_SIZES.map((size) => (
            <option key={size} value={size}>
              {size}
            </option>
          ))}
        </select>
        <ChevronDown className="pointer-events-none absolute right-2.5 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
      </div>
    </>
  );

  return (
    <div className="flex flex-1 flex-col overflow-visible md:min-h-0 md:overflow-hidden">
      {/* Top Bar */}
      <header className="flex shrink-0 flex-wrap items-center justify-between gap-3 border-b border-subtle bg-card/50 px-4 py-4 sm:px-6">
        <div className="flex min-w-0 items-center gap-3">
          <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-accent/15 text-accent-text ring-1 ring-accent/30">
            <ScrollText className="h-4.5 w-4.5" />
          </div>
          <div className="min-w-0">
            <h2 className="text-lg font-semibold tracking-tight text-primary">Audit Log</h2>
            <p className="mt-0.5 text-xs text-secondary">
              Administrative and infrastructure actions across servers, apps, services, and the UFW firewall
            </p>
          </div>
        </div>

        <div className="flex shrink-0 items-center gap-2">
          <button
            type="button"
            onClick={() => setFiltersOpen((open) => !open)}
            aria-expanded={filtersOpen}
            aria-controls="audit-filter-panel"
            className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer md:hidden"
          >
            <SlidersHorizontal className="h-3.5 w-3.5" />
            Filters
            {activeFilterCount > 0 && (
              <span className="inline-flex h-4 min-w-4 items-center justify-center rounded-full bg-accent px-1 text-[10px] font-semibold leading-none text-accent-foreground">
                {activeFilterCount}
              </span>
            )}
            <ChevronDown
              className={`h-3.5 w-3.5 transition-transform ${filtersOpen ? "rotate-180" : ""}`}
            />
          </button>

          <button
            type="button"
            onClick={() => setRefreshToken((n) => n + 1)}
            disabled={loading}
            className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-2 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${loading ? "animate-spin" : ""}`} />
            Refresh
          </button>
        </div>
      </header>

      {/* Filter Bar */}
      <div className="shrink-0 border-b border-subtle bg-card/30 px-4 py-3 sm:px-6">
        {/* Search: always visible */}
        <div className="relative min-w-0">
          <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
          <input
            type="text"
            value={searchInput}
            onChange={(e) => setSearchInput(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === "Enter") applySearchNow();
            }}
            placeholder="Search user, action, target, IP, or details…"
            title="Search the audit log"
            className={`w-full pl-9 pr-3 ${controlClass}`}
          />
        </div>

        {/* Desktop controls: expanded in one/two rows */}
        <div className="mt-2 hidden flex-wrap items-center gap-2 md:flex">
          {categoryControl}
          {statusControl}
          {fromControl}
          {toControl}
          {clearControl}
          <div className="ml-auto flex items-center gap-1.5">{pageSizeControl}</div>
        </div>

        {/* Mobile collapsible filter panel */}
        {filtersOpen && (
          <div id="audit-filter-panel" className="mt-3 grid grid-cols-1 gap-3 md:hidden">
            {categoryControl}
            {statusControl}
            {fromControl}
            {toControl}
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5">{pageSizeControl}</div>
              {clearControl}
            </div>
          </div>
        )}
      </div>

      {/* Results */}
      <div className="flex-1 overflow-visible p-4 pb-[max(1.5rem,env(safe-area-inset-bottom))] sm:p-6 md:min-h-0 md:overflow-y-auto">
        {error ? (
          <div className="rounded-xl border border-danger/30 bg-danger/10 p-4 text-sm text-danger">
            <div className="font-medium">Failed to load audit log</div>
            <div className="mt-1 font-mono text-xs">{error}</div>
            <button
              type="button"
              onClick={() => setRefreshToken((n) => n + 1)}
              className="mt-3 inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
            >
              <RefreshCw className="h-3.5 w-3.5" />
              Retry
            </button>
          </div>
        ) : loading && items.length === 0 ? (
          <div className="flex items-center justify-center gap-2 rounded-xl border border-subtle bg-card/40 p-12 text-sm text-secondary">
            <Loader2 className="h-4 w-4 animate-spin text-accent-text" />
            Loading audit events…
          </div>
        ) : items.length === 0 ? (
          <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
            <ScrollText className="mb-3 h-10 w-10 text-muted" />
            <h3 className="text-sm font-medium text-secondary">
              {hasActiveFilters ? "No events match these filters" : "No audit events yet"}
            </h3>
            <p className="mt-1 max-w-md text-xs text-muted">
              {hasActiveFilters
                ? "Try adjusting or clearing the filters above."
                : "Actions such as server setup, app deployments, and firewall changes will appear here."}
            </p>
          </div>
        ) : (
          <>
            <div className={`hidden overflow-hidden rounded-xl border border-subtle bg-card/60 md:block ${loading ? "opacity-60" : ""}`}>
              <div className="overflow-x-auto">
                <table className="w-full border-collapse text-left text-sm">
                  <thead>
                    <tr className="border-b border-subtle bg-card text-[11px] font-semibold uppercase tracking-wider text-secondary">
                      <th className="px-4 py-3">Timestamp</th>
                      <th className="px-4 py-3">User</th>
                      <th className="px-4 py-3">Action</th>
                      <th className="px-4 py-3">Target</th>
                      <th className="px-4 py-3">IP Address</th>
                      <th className="px-4 py-3">Status</th>
                      <th className="px-4 py-3">Details</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-subtle/80">
                    {items.map((entry) => (
                      <tr key={entry.id} className="align-top transition hover:bg-elevated/40">
                        <td
                          className="whitespace-nowrap px-4 py-3 text-xs text-secondary"
                          title={fullTimestamp(entry.createdAt)}
                        >
                          {formatTimestamp(entry.createdAt)}
                        </td>
                        <td
                          className="max-w-[12rem] truncate px-4 py-3 text-xs text-primary"
                          title={entry.userEmail ?? entry.userId ?? "Unknown user"}
                        >
                          {entry.userEmail ?? (entry.userId ? entry.userId.slice(0, 8) : "—")}
                        </td>
                        <td className="px-4 py-3">
                          <ActionBadge action={entry.action} />
                        </td>
                        <td className="max-w-[16rem] px-4 py-3">
                          <div className="truncate font-medium text-primary">
                            {entry.targetName ?? "—"}
                          </div>
                          <div className="font-mono text-[11px] text-muted">
                            {entry.targetType}
                            {entry.targetId ? ` · ${entry.targetId.slice(0, 12)}` : ""}
                          </div>
                        </td>
                        <td className="px-4 py-3 font-mono text-xs text-secondary">
                          {entry.ipAddress ?? "—"}
                        </td>
                        <td className="px-4 py-3">
                          <StatusBadge status={entry.status} />
                        </td>
                        <td
                          className="max-w-[20rem] px-4 py-3 text-xs text-secondary"
                          title={entry.details ?? undefined}
                        >
                          <span className="line-clamp-2">{entry.details ?? "—"}</span>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>

            <div className={`space-y-3 md:hidden ${loading ? "opacity-60" : ""}`}>
              {items.map((entry) => (
                <AuditLogCard
                  key={entry.id}
                  entry={entry}
                  expanded={expandedEntryId === entry.id}
                  onToggle={() =>
                    setExpandedEntryId((current) => (current === entry.id ? null : entry.id))
                  }
                />
              ))}
            </div>
          </>
        )}

        {/* Pagination */}
        {items.length > 0 && (
          <div className="mt-3 flex flex-wrap items-center justify-between gap-3">
            <p className="text-xs text-secondary">
              Showing <span className="font-medium text-primary">{firstShown}–{lastShown}</span> of{" "}
              <span className="font-medium text-primary">{totalCount}</span> events
            </p>
            <div className="flex items-center gap-2">
              <span className="text-xs text-secondary">
                Page {page} of {totalPages}
              </span>
              <button
                type="button"
                onClick={() => setPage((p) => Math.max(1, p - 1))}
                disabled={page <= 1 || loading}
                className="inline-flex items-center gap-1 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
              >
                <ChevronLeft className="h-3.5 w-3.5" />
                Prev
              </button>
              <button
                type="button"
                onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
                disabled={page >= totalPages || loading}
                className="inline-flex items-center gap-1 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
              >
                Next
                <ChevronRight className="h-3.5 w-3.5" />
              </button>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}