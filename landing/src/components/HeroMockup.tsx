const BADGES = ["x86_64", "Docker Ready", "HTTPS Proxy Active"] as const;

function Badge({ label }: { label: string }) {
  return (
    <span className="whitespace-nowrap rounded-md border border-success/20 bg-success/10 px-1.5 py-0.5 text-[10px] font-medium leading-none text-success">
      {label}
    </span>
  );
}

function StatusDot() {
  return (
    <span className="relative flex size-2 shrink-0">
      <span className="absolute inline-flex size-2 animate-ping rounded-full bg-emerald-400 opacity-40" />
      <span className="relative inline-flex size-2 rounded-full bg-emerald-400" />
    </span>
  );
}

function ServerRow({ name, ip }: { name: string; ip: string }) {
  return (
    <div className="flex items-center gap-3 rounded-lg border border-subtle bg-elevated px-3 py-2.5">
      <StatusDot />
      <div className="min-w-0 flex-1">
        <p className="truncate text-xs font-semibold text-primary">{name}</p>
        <p className="truncate text-[10px] text-muted">{ip}</p>
      </div>
      <div className="hidden shrink-0 items-center gap-1 sm:flex">
        {BADGES.map((badge) => (
          <Badge key={badge} label={badge} />
        ))}
      </div>
    </div>
  );
}

function Metric({
  label,
  value,
  width,
}: {
  label: string;
  value: string;
  width: string;
}) {
  return (
    <div className="rounded-lg border border-subtle bg-elevated p-3">
      <div className="flex items-center justify-between gap-2">
        <span className="text-[10px] font-medium uppercase tracking-wider text-muted">
          {label}
        </span>
        <span className="font-mono text-xs font-semibold text-primary">{value}</span>
      </div>
      <div className="mt-2 h-1.5 overflow-hidden rounded-full bg-code border border-code-border">
        <div
          className="h-full rounded-full bg-accent"
          style={{ width }}
        />
      </div>
    </div>
  );
}

const LOG_LINES = [
  { prefix: "$", style: "text-code-muted", text: " git push origin main" },
  { prefix: "[12:42:18]", style: "text-code-muted", text: " Build completed in 38s" },
  { prefix: "[12:42:21]", style: "text-code-muted", text: " Container web-app is healthy" },
  { prefix: "✓", style: "text-emerald-400", text: " Deployment successful" },
];

export function HeroMockup() {
  return (
    <div
      role="img"
      aria-label="SindriLab fleet overview showing two online servers, live CPU and memory metrics, and a successful deployment log"
      className="relative overflow-hidden rounded-2xl border border-subtle bg-card shadow-[0_24px_80px_-40px_rgba(15,23,42,0.55)]"
    >
      <div
        aria-hidden="true"
        className="pointer-events-none absolute inset-x-0 top-0 h-32 bg-gradient-to-b from-accent/10 to-transparent"
      />

      <div className="flex items-center justify-between border-b border-subtle px-4 py-3 sm:px-5">
        <div className="flex items-center gap-2">
          <div className="flex items-center gap-1.5" aria-hidden="true">
            <span className="size-2.5 rounded-full bg-rose-400/70" />
            <span className="size-2.5 rounded-full bg-amber-400/70" />
            <span className="size-2.5 rounded-full bg-emerald-400/70" />
          </div>
          <span className="ml-2 text-xs font-semibold text-primary">Fleet Overview</span>
        </div>
        <span className="inline-flex items-center gap-1.5 rounded-full border border-success/20 bg-success/10 px-2 py-0.5 text-[10px] font-medium text-success">
          <StatusDot />
          Live
        </span>
      </div>

      <div className="grid gap-4 p-4 sm:grid-cols-2 sm:p-5">
        <div className="space-y-2">
          <ServerRow name="Production-EU" ip="185.199.108.44" />
          <ServerRow name="VPN-Node" ip="142.250.186.9" />
          <div className="flex items-center gap-1 sm:hidden" aria-hidden="true">
            {BADGES.map((badge) => (
              <Badge key={badge} label={badge} />
            ))}
          </div>
        </div>

        <div className="space-y-2">
          <div className="grid grid-cols-2 gap-2">
            <Metric label="CPU" value="4.2%" width="62%" />
            <Metric label="RAM" value="220 MB / 2 GB" width="22%" />
          </div>

          <div className="terminal-surface rounded-lg border border-code-border bg-code p-3 font-mono text-[11px] leading-relaxed">
            {LOG_LINES.map((line) => (
              <div key={line.text} className="flex gap-2">
                <span className={`shrink-0 ${line.style}`}>{line.prefix}</span>
                <span className="text-code-text">{line.text}</span>
              </div>
            ))}
            <div className="mt-1 flex items-center gap-1 text-code-muted">
              <span className="inline-block h-3.5 w-2 animate-pulse bg-[var(--terminal-cursor)]" />
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}