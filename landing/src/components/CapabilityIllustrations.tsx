import { Check, CloudUpload, GitBranch, KeyRound, Link2 } from "lucide-react";

function Panel({ children, className = "" }: { children: React.ReactNode; className?: string }) {
  return (
    <div aria-hidden="true" className={`rounded-lg border border-subtle bg-elevated p-3 ${className}`}>
      {children}
    </div>
  );
}

function Bar({ width, tone = "bg-accent" }: { width: string; tone?: string }) {
  return (
    <div className="h-1.5 flex-1 overflow-hidden rounded-full border border-code-border bg-code">
      <div className={`h-full rounded-full ${tone}`} style={{ width }} />
    </div>
  );
}

export function BootstrapIllustration() {
  const tasks = ["System updates", "Docker Engine", "UFW + Fail2Ban"];
  return (
    <Panel>
      <p className="mb-2 text-[10px] font-semibold uppercase tracking-wider text-muted">
        Base Setup
      </p>
      <div className="space-y-1.5">
        {tasks.map((task) => (
          <div key={task} className="flex items-center gap-2">
            <span className="flex size-4 items-center justify-center rounded-full bg-success/15 text-success">
              <Check className="size-3" />
            </span>
            <span className="text-xs text-primary">{task}</span>
          </div>
        ))}
      </div>
      <div className="mt-2.5 flex items-center gap-2">
        <Bar width="100%" tone="bg-success" />
        <span className="font-mono text-[10px] text-success">done</span>
      </div>
    </Panel>
  );
}

export function FleetIllustration() {
  const nodes = [
    { name: "Production-EU", width: "62%", tone: "bg-success" },
    { name: "VPN-Node", width: "22%", tone: "bg-success" },
    { name: "Backup-FRA", width: "78%", tone: "bg-warning" },
  ];
  return (
    <Panel className="space-y-2">
      {nodes.map((node) => (
        <div key={node.name} className="flex items-center gap-2">
          <span
            className={`size-1.5 shrink-0 rounded-full ${
              node.tone === "bg-success" ? "bg-success" : "bg-warning"
            }`}
          />
          <span className="w-[104px] shrink-0 truncate text-xs text-primary">{node.name}</span>
          <Bar width={node.width} tone={node.tone} />
        </div>
      ))}
    </Panel>
  );
}

export function CatalogIllustration() {
  const chip =
    "shrink-0 rounded-md border border-subtle bg-card px-2 py-1 text-[10px] font-medium text-primary";
  return (
    <Panel>
      <div className="flex items-center gap-1.5">
        <span className={chip}>Forgejo</span>
        <div className="flex min-w-0 flex-1 items-center gap-1">
          <span className="h-px min-w-1 flex-1 bg-accent/40" />
          <span className="inline-flex min-w-0 items-center gap-1 rounded bg-accent/10 px-1.5 py-0.5 font-mono text-[9px] text-accent-text">
            <Link2 className="size-2.5 shrink-0" />
            <span className="truncate">DATABASE_URL</span>
          </span>
          <span className="h-px min-w-1 flex-1 bg-accent/40" />
        </div>
        <span className={chip}>PostgreSQL</span>
      </div>
      <p className="mt-2 font-mono text-[10px] leading-relaxed text-code-muted">
        <span className="text-success">✓</span> connection injected automatically
      </p>
    </Panel>
  );
}

export function GitIllustration() {
  const stages = ["Commit", "Build", "Deploy"];
  return (
    <Panel>
      <div className="flex items-center gap-1.5">
        {stages.map((stage, index) => (
          <div key={stage} className="flex min-w-0 flex-1 items-center gap-1.5">
            <div className="flex min-w-0 flex-1 items-center gap-1 rounded-md border border-subtle bg-card px-2 py-1">
              {index === 0 && <GitBranch className="size-3 shrink-0 text-accent-text" />}
              <span className="truncate text-[10px] font-medium text-primary">{stage}</span>
            </div>
            {index < stages.length - 1 && (
              <span className="text-[10px] text-muted">→</span>
            )}
          </div>
        ))}
      </div>
      <p className="mt-2 font-mono text-[10px] leading-relaxed text-code-muted">
        <span className="text-success">✓</span> container healthy
      </p>
    </Panel>
  );
}

export function TerminalIllustration() {
  return (
    <div
      aria-hidden="true"
      className="terminal-surface overflow-hidden rounded-lg border border-code-border bg-code p-3 font-mono text-[10px] leading-relaxed"
    >
      <p className="text-code-muted">
        <span className="text-[var(--terminal-green)]">$</span> docker ps
      </p>
      <p className="text-code-muted">CONTAINER ID  STATUS</p>
      <p className="text-code-text">
        <span className="text-[var(--terminal-cyan)]">4f2a91b0</span>{"  "}
        <span className="text-[var(--terminal-green)]">Up 3 days</span>
      </p>
      <p className="text-code-text">
        <span className="text-[var(--terminal-cyan)]">d81c30e7</span>{"  "}
        <span className="text-[var(--terminal-green)]">Up 12 minutes</span>
      </p>
      <span className="mt-1 inline-block h-3 w-2 animate-pulse bg-[var(--terminal-cursor)]" />
    </div>
  );
}

export function BackupIllustration() {
  return (
    <Panel className="space-y-1.5">
      <div className="flex items-center gap-2 text-xs text-primary">
        <KeyRound className="size-3.5 shrink-0 text-accent-text" />
        <span>ed25519</span>
        <span className="text-muted">••••</span>
      </div>
      <div className="flex items-center gap-2 text-xs text-primary">
        <CloudUpload className="size-3.5 shrink-0 text-accent-text" />
        <span className="rounded bg-accent/10 px-1.5 py-0.5 text-[10px] text-accent-text">
          Google Drive / S3
        </span>
      </div>
      <p className="pt-0.5 font-mono text-[10px] text-code-muted">
        admin · app.deployed · 12:42 UTC
      </p>
    </Panel>
  );
}