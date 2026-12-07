import {
  Plus,
  Rocket,
  Terminal,
  Settings,
  Trash2,
  GitBranch,
  ExternalLink,
  Clock,
  Loader2,
  Code2,
} from "lucide-react";
import type { Server, WebApp } from "../types";

interface AppsSectionProps {
  server: Server;
  apps: WebApp[];
  deletingId: string | null;
  onCreateApp: () => void;
  onEditApp: (app: WebApp) => void;
  onDeployApp: (app: WebApp) => void;
  onOpenLogs: (app: WebApp) => void;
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
    <span className="inline-flex items-center gap-1.5 rounded-full bg-slate-700/50 px-2.5 py-0.5 text-xs font-medium text-slate-300 ring-1 ring-slate-600/50">
      <span className="h-1.5 w-1.5 rounded-full bg-slate-400" />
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
  onOpenLogs,
  onDeleteApp,
}: AppsSectionProps) {
  if (!server.dockerInstalled) {
    return (
      <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-slate-800 bg-slate-900/30 p-12 text-center">
        <Code2 className="mb-3 h-10 w-10 text-slate-600" />
        <h3 className="text-sm font-medium text-slate-200">
          Docker is required to deploy applications
        </h3>
        <p className="mt-1 text-xs text-slate-400">
          Install Docker on this VM first to build and deploy Git repositories.
        </p>
      </div>
    );
  }

  return (
    <div>
      <div className="mb-4 flex items-center justify-between">
        <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-400">
          Git Applications ({apps.length})
        </h3>
        <button
          onClick={onCreateApp}
          className="inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-indigo-500 cursor-pointer"
        >
          <Plus className="h-3.5 w-3.5" />
          Deploy App
        </button>
      </div>

      {apps.length === 0 ? (
        <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-slate-800 bg-slate-900/30 p-12 text-center">
          <Code2 className="mb-3 h-10 w-10 text-slate-600" />
          <h3 className="text-base font-medium text-slate-200">
            No applications deployed yet
          </h3>
          <p className="mt-1 max-w-md text-xs text-slate-400">
            Connect any public or private Git repository with a Dockerfile, configure `.env` secrets, and deploy with automatic HTTPS.
          </p>
          <button
            onClick={onCreateApp}
            className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-4 py-2 text-xs font-medium text-white hover:bg-indigo-500 cursor-pointer"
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
                className="flex flex-col justify-between rounded-xl border border-slate-800 bg-slate-900/60 p-4"
              >
                <div className="space-y-2.5">
                  <div className="flex items-start justify-between gap-3">
                    <div className="min-w-0">
                      <h4 className="truncate text-base font-semibold text-slate-100">
                        {app.name}
                      </h4>
                      <div className="mt-1 flex flex-wrap items-center gap-2 text-xs text-slate-400">
                        <span className="truncate font-mono text-[11px] text-slate-400">
                          {app.repoUrl}
                        </span>
                        <span className="inline-flex items-center gap-1 rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[11px] text-slate-300">
                          <GitBranch className="h-3 w-3 text-indigo-400" />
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
                      <span className="font-mono text-xs text-slate-500">
                        Internal only (:{app.internalPort})
                      </span>
                    )}

                    {app.lastDeployedAt && (
                      <span className="inline-flex items-center gap-1 text-[11px] text-slate-500">
                        <Clock className="h-3 w-3" />
                        {new Date(app.lastDeployedAt).toLocaleString()}
                      </span>
                    )}
                  </div>
                </div>

                <div className="mt-4 flex flex-wrap items-center justify-end gap-1.5 border-t border-slate-800/80 pt-3">
                  {isDeleting ? (
                    <span className="inline-flex items-center gap-1.5 text-xs text-slate-400">
                      <Loader2 className="h-3.5 w-3.5 animate-spin text-rose-400" />
                      Deleting...
                    </span>
                  ) : (
                    <>
                      <button
                        onClick={() => onDeployApp(app)}
                        className="inline-flex items-center gap-1.5 rounded-md bg-indigo-600 px-2.5 py-1.5 text-xs font-medium text-white transition hover:bg-indigo-500 cursor-pointer"
                      >
                        <Rocket className="h-3.5 w-3.5" />
                        {app.lastDeployedAt ? "Redeploy" : "Deploy"}
                      </button>

                      <button
                        onClick={() => onOpenLogs(app)}
                        className="inline-flex items-center gap-1 rounded-md bg-slate-800 px-2.5 py-1.5 text-xs font-medium text-slate-300 transition hover:bg-slate-700 hover:text-white cursor-pointer"
                      >
                        <Terminal className="h-3.5 w-3.5" />
                        Logs
                      </button>

                      <button
                        onClick={() => onEditApp(app)}
                        className="inline-flex items-center gap-1 rounded-md bg-slate-800 px-2.5 py-1.5 text-xs font-medium text-slate-300 transition hover:bg-slate-700 hover:text-white cursor-pointer"
                      >
                        <Settings className="h-3.5 w-3.5" />
                        Settings / .env
                      </button>

                      <button
                        onClick={() => {
                          if (
                            window.confirm(
                              `Delete app "${app.name}"? This stops its container, removes the built image, and deletes /opt/devopstools/apps/${app.name}.`
                            )
                          ) {
                            onDeleteApp(app);
                          }
                        }}
                        title="Delete Application"
                        className="rounded-md bg-slate-800 p-1.5 text-slate-400 transition hover:bg-rose-500/20 hover:text-rose-400 cursor-pointer"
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
    </div>
  );
}
