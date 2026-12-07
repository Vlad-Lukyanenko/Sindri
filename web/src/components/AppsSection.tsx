import { useEffect, useState } from "react";
import {
  Plus,
  Rocket,
  RotateCcw,
  Terminal,
  Settings,
  Trash2,
  GitBranch,
  ExternalLink,
  Clock,
  Loader2,
  Code2,
  History,
  X,
} from "lucide-react";
import type { Server, WebApp } from "../types";
import { useConfirm } from "./ConfirmDialog";

interface AppsSectionProps {
  server: Server;
  apps: WebApp[];
  deletingId: string | null;
  onCreateApp: () => void;
  onEditApp: (app: WebApp) => void;
  onDeployApp: (app: WebApp) => void;
  onRollbackApp: (app: WebApp) => void;
  onOpenLogs: (app: WebApp) => void;
  onOpenHistory: (app: WebApp) => void;
  onDeleteApp: (app: WebApp) => void;
}

function StatusBadge({ status }: { status: string }) {
  const s = status.toLowerCase();
  if (s === "running") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-xs font-medium text-emerald-400 ring-1 ring-emerald-500/30">
        <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" />
        Running
      </span>
    );
  }
  if (s === "building") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-sky-500/15 px-2.5 py-0.5 text-xs font-medium text-sky-400 ring-1 ring-sky-500/30">
        <Loader2 className="h-3 w-3 animate-spin" />
        Building
      </span>
    );
  }
  if (s === "failed") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-rose-500/15 px-2.5 py-0.5 text-xs font-medium text-rose-400 ring-1 ring-rose-500/30">
        <span className="h-1.5 w-1.5 rounded-full bg-rose-400" />
        Failed
      </span>
    );
  }
  return (
    <span className="inline-flex items-center gap-1.5 rounded-full bg-elevated px-2.5 py-0.5 text-xs font-medium text-secondary ring-1 ring-strong/60">
      <span className="h-1.5 w-1.5 rounded-full bg-muted" />
      Pending
    </span>
  );
}

export function AppsSection({
  server,
  apps,
  deletingId,
  onCreateApp,
  onEditApp,
  onDeployApp,
  onRollbackApp,
  onOpenLogs,
  onOpenHistory,
  onDeleteApp,
}: AppsSectionProps) {
  const confirm = useConfirm();
  const [rollbackCandidate, setRollbackCandidate] = useState<WebApp | null>(null);

  useEffect(() => {
    if (!rollbackCandidate) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") setRollbackCandidate(null);
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [rollbackCandidate]);
  if (!server.dockerInstalled) {
    return (
      <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
        <Code2 className="mb-3 h-10 w-10 text-muted" />
        <h3 className="text-sm font-medium text-primary">
          Docker is required to deploy applications
        </h3>
        <p className="mt-1 text-xs text-secondary">
          Install Docker on this VM first to build and deploy Git repositories.
        </p>
      </div>
    );
  }

  return (
    <div>
      <div className="mb-4 flex items-center justify-between">
        <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
          Git Applications ({apps.length})
        </h3>
        <button
          onClick={onCreateApp}
          className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-3 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer"
        >
          <Plus className="h-3.5 w-3.5" />
          Deploy App
        </button>
      </div>

      {apps.length === 0 ? (
        <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
          <Code2 className="mb-3 h-10 w-10 text-muted" />
          <h3 className="text-base font-medium text-primary">
            No applications deployed yet
          </h3>
          <p className="mt-1 max-w-md text-xs text-secondary">
            Connect any public or private Git repository with a Dockerfile, configure `.env` secrets, and deploy with automatic HTTPS.
          </p>
          <button
            onClick={onCreateApp}
            className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white hover:bg-accent-hover cursor-pointer"
          >
            <Plus className="h-3.5 w-3.5" />
            Deploy Your First App
          </button>
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
          {apps.map((app) => {
            const isDeleting = deletingId === app.id;
            const appUrl = app.domain
              ? `https://${app.domain}`
              : app.hostPort
              ? `http://${server.host}:${app.hostPort}`
              : null;

            return (
              <div
                key={app.id}
                className="flex flex-col justify-between rounded-xl border border-subtle bg-card/60 p-4"
              >
                <div className="space-y-2.5">
                  <div className="flex items-start justify-between gap-3">
                    <div className="min-w-0">
                      <h4 className="truncate text-base font-semibold text-primary">
                        {app.name}
                      </h4>
                      <div className="mt-1 flex flex-wrap items-center gap-2 text-xs text-secondary">
                        <span className="truncate font-mono text-[11px] text-secondary">
                          {app.repoUrl}
                        </span>
                        <span className="inline-flex items-center gap-1 rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-secondary">
                          <GitBranch className="h-3 w-3 text-accent-text" />
                          {app.branch}
                        </span>
                      </div>
                    </div>
                    <StatusBadge status={app.lastDeployStatus} />
                  </div>

                  <div className="flex flex-wrap items-center gap-x-4 gap-y-1.5 text-xs">
                    {appUrl ? (
                      <a
                        href={appUrl}
                        target="_blank"
                        rel="noreferrer"
                        className="inline-flex items-center gap-1 font-mono text-xs text-sky-400 hover:text-sky-300 hover:underline"
                      >
                        {appUrl}
                        <ExternalLink className="h-3 w-3" />
                      </a>
                    ) : (
                      <span className="font-mono text-xs text-muted">
                        Internal only (:{app.internalPort})
                      </span>
                    )}

                    {app.lastDeployedAt && (
                      <span className="inline-flex items-center gap-1 text-[11px] text-muted">
                        <Clock className="h-3 w-3" />
                        {new Date(app.lastDeployedAt).toLocaleString()}
                      </span>
                    )}
                  </div>
                </div>

                <div className="mt-4 flex flex-wrap items-center justify-end gap-1.5 border-t border-subtle/80 pt-3">
                  {isDeleting ? (
                    <span className="inline-flex items-center gap-1.5 text-xs text-secondary">
                      <Loader2 className="h-3.5 w-3.5 animate-spin text-rose-400" />
                      Deleting...
                    </span>
                  ) : (
                    <>
                      <button
                        onClick={() => onDeployApp(app)}
                        className="inline-flex items-center gap-1.5 rounded-md bg-accent px-2.5 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer"
                      >
                        <Rocket className="h-3.5 w-3.5" />
                        {app.lastDeployedAt ? "Redeploy" : "Deploy"}
                      </button>

                      <button
                        type="button"
                        disabled={!app.previousCommitHash}
                        onClick={() => setRollbackCandidate(app)}
                        title={
                          app.previousCommitHash
                            ? `Rollback to ${app.previousCommitHash}`
                            : "No previous release available"
                        }
                        className="inline-flex items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-amber-300 ring-1 ring-amber-500/20 transition hover:bg-amber-500/15 hover:text-amber-200 disabled:cursor-not-allowed disabled:text-muted disabled:ring-strong/50 disabled:hover:bg-elevated cursor-pointer"
                      >
                        <RotateCcw className="h-3.5 w-3.5" />
                        Rollback
                      </button>

                      <button
                        onClick={() => onOpenLogs(app)}
                        className="inline-flex items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                      >
                        <Terminal className="h-3.5 w-3.5" />
                        Logs
                      </button>

                      <button
                        onClick={() => onOpenHistory(app)}
                        className="inline-flex items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                      >
                        <History className="h-3.5 w-3.5" />
                        History
                      </button>

                      <button
                        onClick={() => onEditApp(app)}
                        className="inline-flex items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                      >
                        <Settings className="h-3.5 w-3.5" />
                        Settings / .env
                      </button>

                      <button
                        onClick={async () => {
                          const confirmed = await confirm({
                            title: "Delete Application",
                            description: `Delete app "${app.name}"? This stops its container, removes the built image, and deletes /opt/devopstools/apps/${app.name}.`,
                            confirmLabel: "Delete",
                            cancelLabel: "Cancel",
                            variant: "danger",
                          });
                          if (confirmed) {
                            onDeleteApp(app);
                          }
                        }}
                        title="Delete Application"
                        className="rounded-md bg-elevated p-1.5 text-secondary transition hover:bg-rose-500/20 hover:text-rose-400 cursor-pointer"
                      >
                        <Trash2 className="h-3.5 w-3.5" />
                      </button>
                    </>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      )}

      {rollbackCandidate && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs"
          onClick={(e) => {
            if (e.target === e.currentTarget) setRollbackCandidate(null);
          }}
        >
          <div className="w-full max-w-md overflow-hidden rounded-xl border border-subtle bg-card shadow-2xl">
            <div className="flex items-center justify-between border-b border-subtle px-5 py-3.5">
              <div className="flex items-center gap-2.5">
                <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-amber-500/15 text-amber-400">
                  <RotateCcw className="h-4 w-4" />
                </div>
                <h3 className="text-sm font-semibold text-primary">
                  Rollback {rollbackCandidate.name}
                </h3>
              </div>
              <button
                type="button"
                onClick={() => setRollbackCandidate(null)}
                className="rounded-md p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="px-5 py-4 space-y-2">
              <p className="text-sm text-primary">
                Roll back to previous release (
                <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-amber-300">
                  {rollbackCandidate.previousCommitHash}
                </code>
                ) without rebuilding?
              </p>
              <p className="text-xs text-secondary">
                This restores the cached previous Docker image and restarts the container immediately using the current environment settings.
              </p>
            </div>

            <div className="flex items-center justify-end gap-2 border-t border-subtle bg-card/60 px-5 py-3">
              <button
                type="button"
                onClick={() => setRollbackCandidate(null)}
                className="rounded-lg bg-elevated px-3.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={() => {
                  const target = rollbackCandidate;
                  setRollbackCandidate(null);
                  onRollbackApp(target);
                }}
                className="inline-flex items-center gap-1.5 rounded-lg bg-amber-600 px-3.5 py-1.5 text-xs font-medium text-white transition hover:bg-amber-500 cursor-pointer"
              >
                <RotateCcw className="h-3.5 w-3.5" />
                Rollback
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
