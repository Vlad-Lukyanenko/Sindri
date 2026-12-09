import { AlertTriangle, Trash2, X } from "lucide-react";
import type { WebApp } from "../../types";

interface UninstallAppModalProps {
  app: WebApp;
  removeVolumes: boolean;
  onRemoveVolumesChange: (value: boolean) => void;
  onClose: () => void;
  onConfirm: (app: WebApp, removeVolumes: boolean) => void;
}

export function UninstallAppModal({
  app,
  removeVolumes,
  onRemoveVolumesChange,
  onClose,
  onConfirm,
}: UninstallAppModalProps) {
  const isComposeProject = ["GitCompose", "InlineCompose"].includes(app.deploymentMode);
  const isDevTool = ["forgejo", "plane"].includes(app.templateId ?? "");
  const isMatrix = app.templateId?.toLowerCase() === "matrix";
  const isMattermost = app.templateId?.toLowerCase() === "mattermost";

  return (
    <div
      role="dialog"
      aria-modal="true"
      className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div className="w-[calc(100%-1.5rem)] max-w-md max-h-[90dvh] overflow-y-auto rounded-xl border border-subtle bg-card shadow-2xl">
        <div className="flex items-center justify-between border-b border-subtle px-5 py-3.5">
          <div className="flex items-center gap-2.5">
            <div className="flex h-8 w-8 items-center justify-center rounded-lg border border-strong bg-elevated text-accent-text">
              <AlertTriangle className="h-4 w-4" />
            </div>
            <h3 className="text-sm font-semibold text-primary">Uninstall {app.name}?</h3>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="px-5 py-4 space-y-3">
          {isComposeProject ? (
            <p className="text-xs leading-relaxed text-secondary">
              This will stop and remove the containers in this Compose project.
            </p>
          ) : isDevTool ? (
            <p className="text-xs leading-relaxed text-secondary">
              This will remove the application’s Docker Compose containers, network, and HTTPS route.
              Any Git SSH firewall rule added for Forgejo will also be removed.
            </p>
          ) : app.templateId === "openclaw" ? (
            <p className="text-xs leading-relaxed text-secondary">
              This will remove the OpenClaw container, its isolated network, and its HTTPS route.
            </p>
          ) : isMatrix ? (
            <p className="text-xs leading-relaxed text-secondary">
              This will stop and remove the Matrix (Synapse) container (
              <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">{app.name}</code>
              ) and disconnect its Caddy HTTPS route.
            </p>
          ) : isMattermost ? (
            <p className="text-xs leading-relaxed text-secondary">
              This will stop and remove the Mattermost stack containers (
              <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">
                mattermost
              </code>
              ,{" "}
              <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">postgres</code>)
              and the isolated{" "}
              <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">
                mattermost-net
              </code>{" "}
              network.
            </p>
          ) : (
            <p className="text-xs leading-relaxed text-secondary">
              This will stop and remove the Nextcloud stack containers (
              <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">app</code>,{" "}
              <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">db</code>,{" "}
              <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">redis</code>,{" "}
              <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">cron</code>) and
              the isolated{" "}
              <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">
                nextcloud-net
              </code>{" "}
              network.
            </p>
          )}

          <label className="flex items-start gap-2.5 rounded-lg border border-strong bg-elevated/60 p-3 text-xs text-secondary cursor-pointer">
            <input
              type="checkbox"
              checked={removeVolumes}
              onChange={(e) => onRemoveVolumesChange(e.target.checked)}
              className="mt-0.5 rounded border-strong bg-input accent-accent"
            />
            <span className="space-y-1">
              <span className="block font-medium text-primary">
                Also permanently delete persistent data volumes
              </span>
              <span className="block text-[11px] leading-relaxed text-secondary">
                {isComposeProject ? (
                  removeVolumes
                    ? "Compose-managed volumes and the project directory will be permanently deleted."
                    : "The project's data volumes and files will stay on the VM."
                ) : isDevTool ? (
                  removeVolumes
                    ? "Application data and stored deployment credentials will be permanently deleted."
                    : "Application data and deployment credentials will stay on the VM."
                ) : app.templateId === "openclaw" ? (
                  removeVolumes
                    ? "OpenClaw configuration, workspace, and conversations will be permanently deleted."
                    : "The OpenClaw configuration, workspace, and conversations will stay on the VM."
                ) : isMatrix ? (
                  removeVolumes ? (
                    <>
                      Warning: All persistent Matrix signing keys, database,{" "}
                      <code className="font-mono text-primary">homeserver.yaml</code>, and uploaded
                      media in <code className="font-mono text-primary">./data</code> under{" "}
                      <code className="font-mono text-primary">
                        /opt/devopstools/apps/{app.name}
                      </code>{" "}
                      will be permanently deleted.
                    </>
                  ) : (
                    <>
                      Persistent server signing keys, database, and media in{" "}
                      <code className="font-mono text-primary">./data</code> under{" "}
                      <code className="font-mono text-primary">
                        /opt/devopstools/apps/{app.name}
                      </code>{" "}
                      will be preserved on the server so your Matrix homeserver identity and history
                      are not deleted accidentally.
                    </>
                  )
                ) : isMattermost ? (
                  removeVolumes ? (
                    <>
                      Warning: All persistent chat history, uploaded files, and configuration in{" "}
                      <code className="font-mono text-primary">./mattermost</code> and PostgreSQL
                      database files in <code className="font-mono text-primary">./postgres</code>{" "}
                      under{" "}
                      <code className="font-mono text-primary">
                        /opt/devopstools/apps/{app.name}
                      </code>{" "}
                      will be permanently deleted.
                    </>
                  ) : (
                    <>
                      Persistent chat data, uploaded files (
                      <code className="font-mono text-primary">./mattermost</code>), and PostgreSQL
                      data (<code className="font-mono text-primary">./postgres</code>) will be
                      preserved on the server so your messages and files are not deleted accidentally.
                    </>
                  )
                ) : removeVolumes ? (
                  <>
                    Warning: All cloud files in{" "}
                    <code className="font-mono text-primary">./html</code>, MariaDB data in{" "}
                    <code className="font-mono text-primary">./db</code>, and Redis data in{" "}
                    <code className="font-mono text-primary">./redis</code> under{" "}
                    <code className="font-mono text-primary">
                      /opt/devopstools/apps/{app.name}
                    </code>{" "}
                    will be permanently deleted.
                  </>
                ) : (
                  <>
                    Persistent data volumes (<code className="font-mono text-primary">./html</code>,{" "}
                    <code className="font-mono text-primary">./db</code>,{" "}
                    <code className="font-mono text-primary">./redis</code>) will be preserved on the
                    server so your cloud files are not deleted accidentally.
                  </>
                )}
              </span>
            </span>
          </label>
        </div>

        <div className="flex items-center justify-end gap-2 border-t border-subtle bg-card/60 px-5 py-3">
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg border border-strong bg-elevated px-3.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
          >
            Cancel
          </button>
          <button
            type="button"
            onClick={() => onConfirm(app, removeVolumes)}
            className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-3.5 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer"
          >
            <Trash2 className="h-3.5 w-3.5" />
            {removeVolumes ? "Uninstall & Delete Volumes" : "Uninstall (Keep Data)"}
          </button>
        </div>
      </div>
    </div>
  );
}
