import { useState, type FormEvent } from "react";
import { AlertTriangle, Trash2, X } from "lucide-react";
import type { Server } from "../types";

interface UninstallDockerModalProps {
  server: Server;
  onClose: () => void;
  onConfirm: (wipeData: boolean) => void;
}

export function UninstallDockerModal({
  server,
  onClose,
  onConfirm,
}: UninstallDockerModalProps) {
  const [wipeData, setWipeData] = useState(true);
  const [confirmName, setConfirmName] = useState("");

  const isConfirmed = confirmName === server.name;

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    if (!isConfirmed) return;
    onConfirm(wipeData);
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 p-4 backdrop-blur-xs">
      <div className="w-full max-w-lg rounded-xl border border-rose-500/40 bg-slate-900 shadow-2xl">
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4">
          <div className="flex items-center gap-2.5">
            <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-rose-500/15 text-rose-400">
              <AlertTriangle className="h-4 w-4" />
            </div>
            <div>
              <h2 className="text-base font-semibold text-slate-100">
                Uninstall Docker
              </h2>
              <p className="text-xs text-slate-400">
                Fresh Start on <span className="font-mono text-slate-300">{server.name}</span>
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg p-1 text-slate-400 hover:bg-slate-800 hover:text-slate-200 cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="space-y-4 p-5">
          <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 p-3.5 text-xs leading-relaxed text-rose-200">
            <p className="font-semibold text-rose-300">
              Warning: This action is destructive and irreversible.
            </p>
            <p className="mt-1 text-rose-200/90">
              All running and stopped containers, Docker images, volumes, networks,
              and Docker Engine itself will be stopped and permanently removed from{" "}
              <span className="font-mono font-medium text-rose-100">{server.host}</span>.
              All applications, deployment history, and managed services registered
              for this server in Sindri will also be cleared.
            </p>
          </div>

          <label className="flex cursor-pointer items-start gap-2.5 rounded-lg border border-slate-800 bg-slate-950/70 p-3 text-xs text-slate-300">
            <input
              type="checkbox"
              checked={wipeData}
              onChange={(e) => setWipeData(e.target.checked)}
              className="mt-0.5 rounded border-slate-700 bg-slate-950 accent-rose-500"
            />
            <div>
              <span className="font-medium text-slate-100">
                Also wipe all app &amp; database files (/opt/devopstools)
              </span>
              <p className="mt-0.5 text-[11px] text-slate-400">
                Permanently deletes deployed source repositories, compose configs,
                Caddy proxy files, and bind-mounted database data under{" "}
                <span className="font-mono text-slate-300">/opt/devopstools</span>.
              </p>
            </div>
          </label>

          <div>
            <label className="mb-1.5 block text-xs text-slate-300">
              Type{" "}
              <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono font-semibold text-rose-300">
                {server.name}
              </span>{" "}
              to confirm
            </label>
            <input
              type="text"
              autoFocus
              value={confirmName}
              onChange={(e) => setConfirmName(e.target.value)}
              placeholder={server.name}
              className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-600 focus:border-rose-500 focus:outline-none focus:ring-1 focus:ring-rose-500"
            />
          </div>

          <div className="flex items-center justify-end gap-2 pt-2">
            <button
              type="button"
              onClick={onClose}
              className="rounded-lg border border-slate-700 px-4 py-2 text-sm font-medium text-slate-300 hover:bg-slate-800 cursor-pointer"
            >
              Cancel
            </button>
            <button
              type="submit"
              disabled={!isConfirmed}
              className="inline-flex items-center gap-1.5 rounded-lg bg-rose-600 px-4 py-2 text-sm font-medium text-white transition hover:bg-rose-500 disabled:cursor-not-allowed disabled:opacity-40 cursor-pointer"
            >
              <Trash2 className="h-4 w-4" />
              Uninstall Docker
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
