import {
  Check,
  Copy,
  ExternalLink,
  Image,
  Lock,
  RefreshCw,
  User,
} from "lucide-react";
import type { MattermostMetadata, MatrixMetadata, NextcloudMetadata } from "../../types";

type OpenContainerLogs = (containerName: string, serviceLabel?: string) => void;

function StackContainerChips({
  runningContainers,
  totalContainers,
  containers,
  onOpenContainerLogs,
}: {
  runningContainers: number;
  totalContainers: number;
  containers: { role: string; containerName: string; state: string; status: string }[];
  onOpenContainerLogs?: OpenContainerLogs;
}) {
  return (
    <div className="flex flex-wrap items-center gap-1.5">
      <span className="text-[11px] font-medium text-secondary">
        Stack ({runningContainers}/{totalContainers}):
      </span>
      {containers.map((c) => {
        const isUp = c.state.toLowerCase() === "running";
        return (
          <button
            key={c.role}
            type="button"
            onClick={() => onOpenContainerLogs?.(c.containerName, c.role)}
            title={`View logs for ${c.role}`}
            className={`inline-flex items-center gap-1 rounded border px-1.5 py-0.5 font-mono text-[10px] transition cursor-pointer ${
              isUp
                ? "border-accent/40 bg-accent/15 text-accent-text hover:border-accent/60 hover:bg-accent/25"
                : "border-strong bg-card text-muted hover:text-secondary"
            }`}
          >
            <span className={`h-1.5 w-1.5 rounded-full ${isUp ? "bg-accent-text" : "bg-muted"}`} />
            {c.role}
          </button>
        );
      })}
    </div>
  );
}

function RefreshStackButton({
  checking,
  onRefresh,
  title = "Refresh stack status",
}: {
  checking: boolean;
  onRefresh: () => void;
  title?: string;
}) {
  return (
    <button
      type="button"
      disabled={checking}
      onClick={onRefresh}
      title={title}
      aria-label={title}
      className="inline-flex h-6 w-6 shrink-0 items-center justify-center rounded border border-strong bg-card text-secondary transition hover:border-accent/50 hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
    >
      <RefreshCw className={`h-3 w-3 shrink-0 text-accent-text ${checking ? "animate-spin" : ""}`} />
    </button>
  );
}

export function NextcloudDetails({
  meta,
  copiedUrl,
  onCopy,
  checking,
  onRefresh,
  onOpenContainerLogs,
}: {
  meta: NextcloudMetadata;
  copiedUrl: string | null;
  onCopy: (url: string) => void;
  checking: boolean;
  onRefresh?: () => void;
  onOpenContainerLogs?: OpenContainerLogs;
}) {
  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
          <span className="inline-flex shrink-0 items-center gap-1 font-medium text-secondary">
            <User className="h-3 w-3 text-accent-text" />
            Admin User
          </span>
          <code className="rounded bg-card px-1.5 py-0.5 font-mono text-xs text-primary border border-subtle">
            {meta.adminUsername}
          </code>
        </div>
        <button
          type="button"
          onClick={() => void onCopy(meta.adminUsername)}
          title="Copy Admin Username"
          className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
        >
          {copiedUrl === meta.adminUsername ? (
            <>
              <Check className="h-3 w-3 text-accent-text" />
              Copied
            </>
          ) : (
            <>
              <Copy className="h-3 w-3" />
              Copy
            </>
          )}
        </button>
      </div>

      {meta.containers.length > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-2 border-t border-subtle pt-2">
          <StackContainerChips
            runningContainers={meta.runningContainers}
            totalContainers={meta.totalContainers}
            containers={meta.containers}
            onOpenContainerLogs={onOpenContainerLogs}
          />
          {onRefresh && (
            <RefreshStackButton checking={checking} onRefresh={onRefresh} />
          )}
        </div>
      )}
    </div>
  );
}

export function MattermostDetails({
  meta,
  checking,
  onRefresh,
  onOpenContainerLogs,
}: {
  meta: MattermostMetadata;
  checking: boolean;
  onRefresh?: () => void;
  onOpenContainerLogs?: OpenContainerLogs;
}) {
  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
      <p className="text-[11px] leading-relaxed text-secondary">
        Open the URL and create the first account—it automatically becomes System Admin. Share
        invite links via{" "}
        <strong className="font-medium text-primary">Invite People -&gt; Copy Invite Link</strong>.
      </p>

      {meta.containers.length > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-2 border-t border-subtle pt-2">
          <StackContainerChips
            runningContainers={meta.runningContainers}
            totalContainers={meta.totalContainers}
            containers={meta.containers}
            onOpenContainerLogs={onOpenContainerLogs}
          />
          {onRefresh && (
            <RefreshStackButton checking={checking} onRefresh={onRefresh} />
          )}
        </div>
      )}
    </div>
  );
}

export function MatrixDetails({
  meta,
  copiedUrl,
  onCopy,
  checking,
  onRefresh,
  onOpenContainerLogs,
}: {
  meta: MatrixMetadata;
  copiedUrl: string | null;
  onCopy: (url: string) => void;
  checking: boolean;
  onRefresh?: () => void;
  onOpenContainerLogs?: OpenContainerLogs;
}) {
  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
          <span className="inline-flex shrink-0 items-center gap-1 font-medium text-secondary">
            <User className="h-3 w-3 text-accent-text" />
            Admin User
          </span>
          <code className="rounded border border-subtle bg-card px-1.5 py-0.5 font-mono text-xs text-primary">
            {meta.adminMatrixId}
          </code>
        </div>
        <button
          type="button"
          onClick={() => void onCopy(meta.adminMatrixId)}
          title="Copy Matrix Admin ID"
          className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
        >
          {copiedUrl === meta.adminMatrixId ? (
            <>
              <Check className="h-3 w-3 text-accent-text" />
              Copied
            </>
          ) : (
            <>
              <Copy className="h-3 w-3" />
              Copy
            </>
          )}
        </button>
      </div>

      {meta.containers.length > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-2 border-t border-subtle pt-2">
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="text-[11px] font-medium text-secondary">
              Stack ({meta.runningContainers}/{meta.totalContainers}):
            </span>
            {meta.containers.map((c) => {
              const isUp =
                c.state.toLowerCase() === "running" &&
                !c.status.toLowerCase().includes("unhealthy");
              return (
                <button
                  key={c.role}
                  type="button"
                  onClick={() => onOpenContainerLogs?.(c.containerName, c.role)}
                  title={`View logs for ${c.role}`}
                  className={`inline-flex items-center gap-1 rounded border px-1.5 py-0.5 font-mono text-[10px] transition cursor-pointer ${
                    isUp
                      ? "border-accent/40 bg-accent/15 text-accent-text hover:border-accent/60 hover:bg-accent/25"
                      : "border-strong bg-card text-muted hover:text-secondary"
                  }`}
                >
                  <span className={`h-1.5 w-1.5 rounded-full ${isUp ? "bg-accent-text" : "bg-muted"}`} />
                  {c.role}
                </button>
              );
            })}
          </div>
          {onRefresh && (
            <RefreshStackButton checking={checking} onRefresh={onRefresh} />
          )}
        </div>
      )}
    </div>
  );
}

export function ShotShareNote() {
  return (
    <p className="rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs text-secondary">
      Open ShotShare and select Register to create your first account.
    </p>
  );
}

export function CreativeNote() {
  return (
    <div className="flex flex-wrap items-center gap-x-2 gap-y-1 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs text-secondary">
      <span className="inline-flex items-center gap-1 font-medium text-accent-text">
        <Image className="h-3 w-3" aria-hidden="true" />
        Client-Side Processing
      </span>
      <span>Your work stays in the browser. Estimated server RAM is ~20 MB per app.</span>
    </div>
  );
}

export function WgEasyInsideUrl({ url }: { url: string }) {
  return (
    <div
      title="Use this URL while connected to VPN"
      className="flex flex-wrap items-center justify-between gap-x-2 gap-y-1 rounded-lg border border-subtle bg-elevated/60 px-2.5 py-1.5 text-xs"
    >
      <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
        <span className="inline-flex shrink-0 items-center gap-1 font-medium text-secondary">
          <Lock className="h-3 w-3 text-accent-text" />
          VPN Internal UI
        </span>
        <a
          href={url}
          target="_blank"
          rel="noopener noreferrer"
          title="Use this URL while connected to VPN"
          className="inline-flex items-center gap-1 font-mono text-xs text-accent-text hover:underline"
        >
          {url}
          <ExternalLink className="h-3 w-3 shrink-0" />
        </a>
      </div>
      <span className="text-[11px] text-muted">Use this URL while connected to VPN</span>
    </div>
  );
}
