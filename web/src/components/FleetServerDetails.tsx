import { Container, ExternalLink, ShieldCheck, Terminal } from "lucide-react";
import type { OverviewServer } from "../types";

export type ConnectionStatus = "online" | "offline" | "unknown";

export interface ServerActions {
  onSelectServer: (id: string) => void;
  onOpenTerminal: (id: string) => void;
  onOpenHardening: (id: string) => void;
}

export const WARNING_USAGE = 80;

export function usageTone(percent: number) {
  if (percent >= 90) return { text: "text-danger", bar: "bg-danger" };
  if (percent >= WARNING_USAGE) return { text: "text-warning", bar: "bg-warning" };
  return { text: "text-success", bar: "bg-success" };
}

export function formatGb(gb: number): string {
  return gb.toFixed(gb >= 100 ? 0 : 1);
}

export function formatServerAddress(host: string, port: number): string {
  const address = host.includes(":") && !host.startsWith("[") ? `[${host}]` : host;
  return `${address}:${port}`;
}

export function getConnectionStatus(
  snapshot?: OverviewServer,
  lastKnown: ConnectionStatus = "unknown"
): ConnectionStatus {
  if (!snapshot?.statusKnown) return lastKnown;
  return snapshot.isOnline ? "online" : "offline";
}

const connectionLabels = {
  online: { label: "Online", color: "text-success", dot: "bg-success" },
  offline: { label: "Offline", color: "text-danger", dot: "bg-danger" },
  unknown: { label: "Not checked", color: "text-muted", dot: "bg-muted" },
};

export function ServerConnection({ status, error }: { status: ConnectionStatus; error?: string | null }) {
  const { label, color, dot } = connectionLabels[status];
  return (
    <span title={error ?? undefined} className={`inline-flex items-center gap-1.5 whitespace-nowrap text-[11px] font-medium ${color}`}>
      <span className={`size-1.5 shrink-0 rounded-full ${dot}`} aria-hidden="true" />
      {label}
    </span>
  );
}

export function DockerStatus({ ready }: { ready: boolean }) {
  return (
    <span className={`inline-flex w-fit items-center gap-1 whitespace-nowrap rounded-md px-2 py-0.5 text-[10px] font-medium ring-1 ring-inset ${ready
      ? "bg-info/10 text-info ring-info/25"
      : "bg-warning/10 text-warning ring-warning/25"
    }`}>
      {ready && <Container className="size-3" aria-hidden="true" />}
      {ready ? "Docker Ready" : "No Docker"}
    </span>
  );
}

export function ServerQuickActions({
  server,
  onSelectServer,
  onOpenTerminal,
  onOpenHardening,
}: Omit<ServerActions, "onSelectServer"> & {
  server: { id: string; name: string };
  onSelectServer?: ServerActions["onSelectServer"];
}) {
  const actions = [
    { label: "Open server", icon: ExternalLink, run: onSelectServer },
    { label: "Open Web Terminal", icon: Terminal, run: onOpenTerminal },
    { label: "Open Server Setup & Health", icon: ShieldCheck, run: onOpenHardening },
  ];

  return (
    <div className="flex shrink-0 items-center gap-1">
      {actions.map(({ label, icon: Icon, run }) => run && (
        <button
          key={label}
          type="button"
          onClick={() => run(server.id)}
          title={label}
          aria-label={`${label} for ${server.name}`}
          className="inline-flex size-9 items-center justify-center rounded-lg border border-subtle bg-elevated/60 text-secondary transition hover:border-strong hover:bg-elevated hover:text-accent-text focus-visible:outline-2 focus-visible:outline-accent cursor-pointer"
        >
          <Icon className="size-4" aria-hidden="true" />
        </button>
      ))}
    </div>
  );
}
