import {
  Play,
  Square,
  RotateCw,
  Trash2,
  Terminal,
  SquareTerminal,
  Box,
  Loader2,
  ShieldCheck,
} from "lucide-react";
import type { ContainerAction, ContainerItem } from "../types";
import { useConfirm } from "./ConfirmDialog";

interface ContainersTableProps {
  containers: ContainerItem[];
  loading: boolean;
  dockerInstalled: boolean;
  error: string | null;
  busyContainerId: string | null;
  linkedAdGuardContainerNames?: string[];
  onAction: (containerId: string, action: ContainerAction) => void;
  onOpenLogs: (container: ContainerItem) => void;
  onOpenShell: (container: ContainerItem) => void;
  onInstallDocker: () => void;
}

function StateBadge({ state }: { state: string }) {
  const normalized = state.toLowerCase();

  if (normalized === "running") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-xs font-medium text-emerald-400 ring-1 ring-emerald-500/30">
        <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" />
        running
      </span>
    );
  }

  if (normalized === "restarting" || normalized === "paused") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-amber-500/15 px-2.5 py-0.5 text-xs font-medium text-amber-300 ring-1 ring-amber-500/30">
        <span className="h-1.5 w-1.5 rounded-full bg-amber-400" />
        {normalized}
      </span>
    );
  }

  if (normalized === "dead") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-rose-500/15 px-2.5 py-0.5 text-xs font-medium text-rose-400 ring-1 ring-rose-500/30">
        <span className="h-1.5 w-1.5 rounded-full bg-rose-400" />
        dead
      </span>
    );
  }

  return (
    <span className="inline-flex items-center gap-1.5 rounded-full bg-elevated px-2.5 py-0.5 text-xs font-medium text-secondary ring-1 ring-strong/60">
      <span className="h-1.5 w-1.5 rounded-full bg-muted" />
      {normalized || "exited"}
    </span>
  );
}

export function ContainersTable({
  containers,
  loading,
  dockerInstalled,
  error,
  busyContainerId,
  linkedAdGuardContainerNames = [],
  onAction,
  onOpenLogs,
  onOpenShell,
  onInstallDocker,
}: ContainersTableProps) {
  const confirm = useConfirm();
  const linkedAdGuardSet = new Set(
    linkedAdGuardContainerNames.map((n) => n.trim().toLowerCase())
  );

  if (!dockerInstalled) {
    return (
      <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
        <Box className="mb-3 h-10 w-10 text-muted" />
        <h3 className="text-base font-medium text-primary">
          Docker is not installed on this VM
        </h3>
        <p className="mt-1 max-w-md text-xs text-secondary">
          Run &ldquo;Test Connection&rdquo; if Docker is already installed, or click below to install Docker with one click over SSH.
        </p>
        <button
          onClick={onInstallDocker}
          className="mt-4 rounded-lg bg-sky-600 px-4 py-2 text-xs font-medium text-white hover:bg-sky-500 cursor-pointer"
        >
          Install Docker Now
        </button>
      </div>
    );
  }

  if (error) {
    return (
      <div className="rounded-xl border border-rose-500/30 bg-rose-500/10 p-4 text-sm text-rose-300">
        <div className="font-medium text-rose-200">Failed to load containers</div>
        <div className="mt-1 font-mono text-xs">{error}</div>
      </div>
    );
  }

  if (loading && containers.length === 0) {
    return (
      <div className="flex items-center justify-center gap-2 rounded-xl border border-subtle bg-card/40 p-12 text-sm text-secondary">
        <Loader2 className="h-4 w-4 animate-spin text-accent-text" />
        Fetching containers over SSH...
      </div>
    );
  }

  if (containers.length === 0) {
    return (
      <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
        <Box className="mb-3 h-10 w-10 text-muted" />
        <h3 className="text-sm font-medium text-secondary">No containers found</h3>
        <p className="mt-1 text-xs text-muted">
          Docker is installed and reachable, but there are no running or stopped containers on this host.
        </p>
      </div>
    );
  }

  return (
    <div className="overflow-hidden rounded-xl border border-subtle bg-card/60">
      <div className="overflow-x-auto">
        <table className="w-full border-collapse text-left text-sm">
          <thead>
            <tr className="border-b border-subtle bg-card text-[11px] font-semibold uppercase tracking-wider text-secondary">
              <th className="px-4 py-3">Container</th>
              <th className="px-4 py-3">Image</th>
              <th className="px-4 py-3">State</th>
              <th className="px-4 py-3">Status</th>
              <th className="px-4 py-3">Ports</th>
              <th className="px-4 py-3 text-right">Actions</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-subtle/80">
            {containers.map((c) => {
              const isRunning = c.state.toLowerCase() === "running";
              const isBusy = busyContainerId === c.id;
              const isProtected =
                Boolean(c.isProtected) ||
                c.names
                  .split(",")
                  .some(
                    (n) =>
                      n.replace(/^\/+/, "").trim().toLowerCase() ===
                      "sindrilab-panel"
                  );

              return (
                <tr key={c.id} className="transition hover:bg-elevated/40">
                  <td className="px-4 py-3">
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="font-medium text-primary">{c.names}</span>
                      {isProtected && (
                        <span
                          title="Core control panel container protected from stop/remove actions"
                          className="inline-flex items-center gap-1 rounded-full bg-accent/15 px-2 py-0.5 text-[11px] font-medium text-accent-text ring-1 ring-accent/30"
                        >
                          <ShieldCheck className="h-3 w-3" />
                          Core · Protected
                        </span>
                      )}
                    </div>
                    <div className="font-mono text-[11px] text-muted">
                      {c.id.slice(0, 12)}
                    </div>
                  </td>
                  <td className="max-w-xs truncate px-4 py-3 font-mono text-xs text-secondary">
                    {c.image}
                  </td>
                  <td className="px-4 py-3">
                    <StateBadge state={c.state} />
                  </td>
                  <td className="px-4 py-3 text-xs text-secondary">{c.status}</td>
                  <td className="max-w-xs truncate px-4 py-3 font-mono text-xs text-secondary">
                    {c.ports || "—"}
                  </td>
                  <td className="px-4 py-3">
                    <div className="flex items-center justify-end gap-1.5">
                      {isBusy ? (
                        <Loader2 className="h-4 w-4 animate-spin text-accent-text" />
                      ) : (
                        <>
                          {!isRunning ? (
                            <button
                              onClick={() => onAction(c.id, "start")}
                              title="Start"
                              className="rounded-md bg-emerald-500/15 p-1.5 text-emerald-400 transition hover:bg-emerald-500/25 cursor-pointer"
                            >
                              <Play className="h-3.5 w-3.5" />
                            </button>
                          ) : !isProtected ? (
                            <button
                              onClick={async () => {
                                const normalizedName = c.names
                                  .replace(/^\/+/, "")
                                  .trim()
                                  .toLowerCase();
                                if (linkedAdGuardSet.has(normalizedName)) {
                                  const confirmed = await confirm({
                                    title: "Stop AdGuard Home?",
                                    description: `Stopping "${c.names}" completely will interrupt DNS resolution for WireGuard VPN clients configured with 172.28.0.10. For temporary pauses, use "Disable protection" inside AdGuard (http://172.28.0.10) instead.`,
                                    confirmLabel: "Stop Container",
                                    cancelLabel: "Cancel",
                                    variant: "danger",
                                  });
                                  if (!confirmed) return;
                                }
                                onAction(c.id, "stop");
                              }}
                              title="Stop"
                              className="rounded-md bg-amber-500/15 p-1.5 text-amber-400 transition hover:bg-amber-500/25 cursor-pointer"
                            >
                              <Square className="h-3.5 w-3.5" />
                            </button>
                          ) : null}

                          <button
                            onClick={() => onAction(c.id, "restart")}
                            title="Restart"
                            className="rounded-md bg-elevated p-1.5 text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                          >
                            <RotateCw className="h-3.5 w-3.5" />
                          </button>

                          {isRunning && (
                            <button
                              type="button"
                              onClick={() => onOpenShell(c)}
                              title="Shell"
                              className="inline-flex items-center gap-1 rounded-md bg-accent/15 px-2 py-1.5 text-xs font-medium text-info transition hover:bg-accent/25 cursor-pointer"
                            >
                              <SquareTerminal className="h-3.5 w-3.5" />
                              Shell
                            </button>
                          )}

                          <button
                            onClick={() => onOpenLogs(c)}
                            title="Live Logs"
                            className="inline-flex items-center gap-1 rounded-md bg-accent/15 px-2 py-1.5 text-xs font-medium text-indigo-300 transition hover:bg-accent-hover/25 cursor-pointer"
                          >
                            <Terminal className="h-3.5 w-3.5" />
                            Logs
                          </button>

                          {!isProtected && (
                            <button
                              onClick={async () => {
                                const confirmed = await confirm({
                                  title: "Remove Container",
                                  description: `Force remove container "${c.names}" (${c.id.slice(0, 12)})? This action cannot be undone.`,
                                  confirmLabel: "Remove",
                                  cancelLabel: "Cancel",
                                  variant: "danger",
                                });
                                if (confirmed) {
                                  onAction(c.id, "remove");
                                }
                              }}
                              title="Force Remove"
                              className="rounded-md bg-elevated p-1.5 text-secondary transition hover:bg-rose-500/20 hover:text-rose-400 cursor-pointer"
                            >
                              <Trash2 className="h-3.5 w-3.5" />
                            </button>
                          )}
                        </>
                      )}
                    </div>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );
}
