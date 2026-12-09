import { useState } from "react";
import { KeyRound, Trash2, Layers, Loader2, Settings } from "lucide-react";
import type { DeployedService, Server } from "../types";
import { CatalogInstallButton } from "./CatalogInstallButton";

interface DeployedServicesSectionProps {
  server: Server;
  services: DeployedService[];
  removingId: string | null;
  onDeployService: () => void;
  onOpenConnection: (service: DeployedService) => void;
  onEditService: (service: DeployedService) => void;
  onRemove: (service: DeployedService, removeVolumes: boolean) => void;
}

export function DeployedServicesSection({
  server,
  services,
  removingId,
  onDeployService,
  onOpenConnection,
  onEditService,
  onRemove,
}: DeployedServicesSectionProps) {
  const [confirmService, setConfirmService] = useState<DeployedService | null>(null);
  const [removeVolumes, setRemoveVolumes] = useState(false);

  if (!server.dockerInstalled) {
    return (
      <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
        <Layers className="mb-3 h-10 w-10 text-muted" />
        <h3 className="text-sm font-medium text-primary">
          Docker is required to deploy services
        </h3>
        <p className="mt-1 text-xs text-secondary">
          Install Docker on this VM first to deploy managed services like PostgreSQL, RabbitMQ, Redis, MinIO, or Seq.
        </p>
      </div>
    );
  }

  return (
    <div>
      <div className="mb-4 flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
          Managed Services ({services.length})
        </h3>
        <div className="ml-auto">
          <CatalogInstallButton label="Install Service" onClick={onDeployService} />
        </div>
      </div>

      {services.length === 0 ? (
        <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
          <Layers className="mb-3 h-10 w-10 text-muted" />
          <h3 className="text-base font-medium text-primary">
            No managed services deployed yet
          </h3>
          <p className="mt-1 max-w-md text-xs text-secondary">
            Deploy PostgreSQL, RabbitMQ, Redis, MinIO, or Seq in one click with ready-to-copy connection strings.
          </p>
          <div className="mt-4 flex items-center justify-center">
            <CatalogInstallButton label="Install Service" onClick={onDeployService} />
          </div>
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-3">
          {services.map((svc) => {
            const isRemoving = removingId === svc.id;
            return (
              <div
                key={svc.id}
                className="flex flex-col justify-between rounded-xl border border-subtle bg-card/60 p-4"
              >
                <div className="flex items-start justify-between gap-2">
                  <div className="min-w-0">
                    <div className="flex items-center gap-2">
                      <Layers className="h-4 w-4 shrink-0 text-accent-text" />
                      <span className="truncate text-sm font-semibold text-primary">
                        {svc.instanceName}
                      </span>
                    </div>
                    <div className="mt-1 flex items-center gap-2">
                      <span className="rounded bg-accent/15 px-1.5 py-0.5 text-[10px] font-medium text-indigo-300 ring-1 ring-accent/30">
                        {svc.serviceName}
                      </span>
                    </div>
                    <div className="mt-2 truncate font-mono text-[11px] text-muted">
                      {svc.installPath}
                    </div>
                  </div>
                </div>

                <div className="mt-4 flex flex-wrap items-center justify-end gap-2 border-t border-subtle/80 pt-3">
                  {isRemoving ? (
                    <span className="inline-flex items-center gap-1.5 text-xs text-secondary">
                      <Loader2 className="h-3.5 w-3.5 animate-spin text-rose-400" />
                      Removing...
                    </span>
                  ) : (
                    <>
                      <button
                        onClick={() => onEditService(svc)}
                        className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                      >
                        <Settings className="h-3.5 w-3.5" />
                        Settings / .env
                      </button>
                      <button
                        onClick={() => onOpenConnection(svc)}
                        className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-accent/15 px-2.5 py-1.5 text-xs font-medium text-indigo-300 transition hover:bg-accent-hover/25 cursor-pointer"
                      >
                        <KeyRound className="h-3.5 w-3.5" />
                        Connection
                      </button>
                      <button
                        onClick={() => {
                          setRemoveVolumes(false);
                          setConfirmService(svc);
                        }}
                        title="Remove Service"
                        className="inline-flex min-h-[36px] min-w-[36px] items-center justify-center rounded-md bg-elevated p-1.5 text-secondary transition hover:bg-rose-500/20 hover:text-rose-400 cursor-pointer"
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

      {confirmService && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs">
          <div className="w-[calc(100%-1.5rem)] max-w-md max-h-[90dvh] overflow-y-auto rounded-xl border border-subtle bg-card p-5 shadow-2xl">
            <h3 className="text-base font-semibold text-primary">
              Remove &ldquo;{confirmService.instanceName}&rdquo;?
            </h3>
            <p className="mt-1.5 text-xs leading-relaxed text-secondary">
              This runs <span className="font-mono text-secondary">docker compose down</span> and deletes{" "}
              <span className="font-mono text-secondary">{confirmService.installPath}</span> from the VM.
            </p>

            <label className="mt-4 flex items-center gap-2 rounded-lg border border-subtle bg-app/70 p-3 text-xs text-secondary cursor-pointer">
              <input
                type="checkbox"
                checked={removeVolumes}
                onChange={(e) => setRemoveVolumes(e.target.checked)}
                className="rounded border-strong bg-card"
              />
              <span>
                Also delete persistent volumes (<span className="font-mono text-rose-300">-v</span>)
              </span>
            </label>

            <div className="mt-5 flex items-center justify-end gap-2">
              <button
                type="button"
                onClick={() => setConfirmService(null)}
                className="rounded-lg border border-strong px-3.5 py-1.5 text-xs font-medium text-secondary hover:bg-elevated cursor-pointer"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={() => {
                  const target = confirmService;
                  setConfirmService(null);
                  onRemove(target, removeVolumes);
                }}
                className="rounded-lg bg-rose-600 px-3.5 py-1.5 text-xs font-medium text-white hover:bg-rose-500 cursor-pointer"
              >
                Remove Service
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
