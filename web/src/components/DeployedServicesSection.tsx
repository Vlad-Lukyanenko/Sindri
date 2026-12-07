import { useState } from "react";
import { KeyRound, Trash2, Layers, Loader2, Plus } from "lucide-react";
import type { DeployedService, Server } from "../types";

interface DeployedServicesSectionProps {
  server: Server;
  services: DeployedService[];
  removingId: string | null;
  onDeployService: () => void;
  onOpenConnection: (service: DeployedService) => void;
  onRemove: (service: DeployedService, removeVolumes: boolean) => void;
}

export function DeployedServicesSection({
  server,
  services,
  removingId,
  onDeployService,
  onOpenConnection,
  onRemove,
}: DeployedServicesSectionProps) {
  const [confirmService, setConfirmService] = useState<DeployedService | null>(null);
  const [removeVolumes, setRemoveVolumes] = useState(false);

  if (!server.dockerInstalled) {
    return (
      <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-slate-800 bg-slate-900/30 p-12 text-center">
        <Layers className="mb-3 h-10 w-10 text-slate-600" />
        <h3 className="text-sm font-medium text-slate-200">
          Docker is required to deploy services
        </h3>
        <p className="mt-1 text-xs text-slate-400">
          Install Docker on this VM first to deploy managed services like PostgreSQL, RabbitMQ, Redis, MinIO, or Seq.
        </p>
      </div>
    );
  }

  return (
    <div>
      <div className="mb-4 flex items-center justify-between">
        <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-400">
          Managed Services ({services.length})
        </h3>
        <button
          onClick={onDeployService}
          className="inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-indigo-500 cursor-pointer"
        >
          <Plus className="h-3.5 w-3.5" />
          Deploy Service
        </button>
      </div>

      {services.length === 0 ? (
        <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-slate-800 bg-slate-900/30 p-12 text-center">
          <Layers className="mb-3 h-10 w-10 text-slate-600" />
          <h3 className="text-base font-medium text-slate-200">
            No managed services deployed yet
          </h3>
          <p className="mt-1 max-w-md text-xs text-slate-400">
            Deploy PostgreSQL, RabbitMQ, Redis, MinIO, or Seq in one click with ready-to-copy connection strings.
          </p>
          <button
            onClick={onDeployService}
            className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-4 py-2 text-xs font-medium text-white hover:bg-indigo-500 cursor-pointer"
          >
            <Plus className="h-3.5 w-3.5" />
            Deploy Service
          </button>
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-3">
          {services.map((svc) => {
            const isRemoving = removingId === svc.id;
            return (
              <div
                key={svc.id}
                className="flex flex-col justify-between rounded-xl border border-slate-800 bg-slate-900/60 p-4"
              >
                <div className="flex items-start justify-between gap-2">
                  <div className="min-w-0">
                    <div className="flex items-center gap-2">
                      <Layers className="h-4 w-4 shrink-0 text-indigo-400" />
                      <span className="truncate text-sm font-semibold text-slate-100">
                        {svc.instanceName}
                      </span>
                    </div>
                    <div className="mt-1 flex items-center gap-2">
                      <span className="rounded bg-indigo-500/15 px-1.5 py-0.5 text-[10px] font-medium text-indigo-300 ring-1 ring-indigo-500/30">
                        {svc.serviceName}
                      </span>
                    </div>
                    <div className="mt-2 truncate font-mono text-[11px] text-slate-500">
                      {svc.installPath}
                    </div>
                  </div>
                </div>

                <div className="mt-4 flex items-center justify-end gap-2 border-t border-slate-800/80 pt-3">
                  {isRemoving ? (
                    <span className="inline-flex items-center gap-1.5 text-xs text-slate-400">
                      <Loader2 className="h-3.5 w-3.5 animate-spin text-rose-400" />
                      Removing...
                    </span>
                  ) : (
                    <>
                      <button
                        onClick={() => onOpenConnection(svc)}
                        className="inline-flex items-center gap-1.5 rounded-md bg-indigo-500/15 px-2.5 py-1.5 text-xs font-medium text-indigo-300 transition hover:bg-indigo-500/25 cursor-pointer"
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

      {confirmService && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs">
          <div className="w-full max-w-md rounded-xl border border-slate-800 bg-slate-900 p-5 shadow-2xl">
            <h3 className="text-base font-semibold text-slate-100">
              Remove &ldquo;{confirmService.instanceName}&rdquo;?
            </h3>
            <p className="mt-1.5 text-xs leading-relaxed text-slate-400">
              This runs <span className="font-mono text-slate-300">docker compose down</span> and deletes{" "}
              <span className="font-mono text-slate-300">{confirmService.installPath}</span> from the VM.
            </p>

            <label className="mt-4 flex items-center gap-2 rounded-lg border border-slate-800 bg-slate-950/70 p-3 text-xs text-slate-300 cursor-pointer">
              <input
                type="checkbox"
                checked={removeVolumes}
                onChange={(e) => setRemoveVolumes(e.target.checked)}
                className="rounded border-slate-700 bg-slate-900"
              />
              <span>
                Also delete persistent volumes (<span className="font-mono text-rose-300">-v</span>)
              </span>
            </label>

            <div className="mt-5 flex items-center justify-end gap-2">
              <button
                type="button"
                onClick={() => setConfirmService(null)}
                className="rounded-lg border border-slate-700 px-3.5 py-1.5 text-xs font-medium text-slate-300 hover:bg-slate-800 cursor-pointer"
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
