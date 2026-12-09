import { useEffect, useRef, useState } from "react";
import { AlertTriangle, ArrowUpCircle, Check, Circle, Loader2, X } from "lucide-react";
import { appsApi } from "../api";
import type { AppImageUpdateEvent, AppUpdateStatus, WebApp } from "../types";

const steps = [
  ["snapshot", "Recording current images"],
  ["pull", "Pulling new images"],
  ["recreate", "Recreating containers"],
  ["verify", "Verifying container health"],
  ["cleanup", "Cleaning old images"],
] as const;

export function AppImageUpdateModal({ app, onClose, onStatus }: {
  app: WebApp;
  onClose: () => void;
  onStatus: (status: AppUpdateStatus) => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [running, setRunning] = useState(false);
  const [progress, setProgress] = useState<Partial<Record<AppImageUpdateEvent["step"], AppImageUpdateEvent>>>({});
  const [result, setResult] = useState<{ success: boolean; message: string | null } | null>(null);

  useEffect(() => {
    const element = dialog.current;
    element?.showModal();
    return () => element?.close();
  }, []);

  const runUpdate = async () => {
    setRunning(true);
    try {
      const entry = await appsApi.updateImage(app.serverId, app.name, (step) => {
        setProgress((current) => ({ ...current, [step.step]: step }));
      });
      if (entry.updateStatus) onStatus(entry.updateStatus);
      setResult({ success: entry.state === "completed", message: entry.message });
    } catch (error) {
      setResult({
        success: false,
        message: error instanceof Error ? error.message : "The image update could not be completed.",
      });
    } finally {
      setRunning(false);
    }
  };

  return (
    <dialog
      ref={dialog}
      aria-labelledby="app-image-update-title"
      onCancel={(event) => {
        event.preventDefault();
        if (!running) onClose();
      }}
      className="fixed inset-0 m-auto max-h-[90dvh] w-[calc(100%-2rem)] max-w-lg overflow-y-auto rounded-xl border border-subtle bg-card text-primary shadow-2xl backdrop:bg-[var(--overlay-backdrop)]"
    >
      <div className="flex items-center justify-between gap-3 border-b border-subtle px-5 py-3.5">
        <h3 id="app-image-update-title" className="flex min-w-0 items-center gap-2 text-sm font-semibold">
          <ArrowUpCircle aria-hidden="true" className="h-5 w-5 shrink-0 text-accent-text" />
          <span className="break-all">Update {app.name}</span>
        </h3>
        <button
          type="button"
          aria-label="Close update dialog"
          onClick={onClose}
          disabled={running}
          className="rounded-md p-1.5 text-secondary transition hover:bg-elevated hover:text-primary disabled:opacity-40"
        >
          <X className="h-4 w-4" />
        </button>
      </div>

      <div className="space-y-3 px-5 py-4">
        {!running && !result ? (
          <p className="text-sm leading-relaxed text-secondary">
            The application will restart briefly, typically for 5–15 seconds. The update preserves
            its configuration and persistent data, including any data in{" "}
            <code className="break-all text-primary">/opt/devopstools/apps/{app.name}/data</code>.
          </p>
        ) : (
          <ol aria-label="Update progress" aria-live="polite" className="space-y-2.5">
            {steps.map(([key, label]) => {
              const entry = progress[key];
              const icon = entry?.state === "running" ? (
                <Loader2 className="h-4 w-4 animate-spin text-accent-text" />
              ) : entry?.state === "completed" ? (
                <Check className="h-4 w-4 text-emerald-300" />
              ) : entry?.state === "warning" || entry?.state === "failed" ? (
                <AlertTriangle className="h-4 w-4 text-amber-300" />
              ) : (
                <Circle className="h-3.5 w-3.5 text-muted" />
              );
              return (
                <li key={key} className="text-sm">
                  <div className="flex items-center gap-2">
                    <span aria-hidden="true" className="flex w-4 shrink-0 justify-center">{icon}</span>
                    <span className={entry ? "text-primary" : "text-secondary"}>{label}</span>
                    <span className="sr-only">{entry?.state ?? "Pending"}</span>
                  </div>
                  {entry?.message && (
                    <details className="ml-6 mt-1 text-xs text-secondary" open={entry.state === "failed" || entry.state === "warning"}>
                      <summary className="cursor-pointer">Details</summary>
                      <pre className="mt-1 max-h-40 overflow-auto whitespace-pre-wrap break-words rounded-md bg-elevated p-2 text-primary">
                        {entry.message}
                      </pre>
                    </details>
                  )}
                </li>
              );
            })}
          </ol>
        )}
        {result && (
          <p role="status" className={result.success ? "text-sm text-emerald-300" : "text-sm text-rose-300"}>
            {result.success ? "Application updated." : "Update failed."}
            {result.message && ` ${result.message}`}
          </p>
        )}
      </div>

      <div className="flex justify-end gap-2 border-t border-subtle px-5 py-3">
        {!running && (
          <button type="button" onClick={onClose} className="rounded-lg border border-strong bg-elevated px-3.5 py-1.5 text-sm text-primary hover:bg-card-hover">
            {result ? "Close" : "Cancel"}
          </button>
        )}
        {!result && (
          <button
            type="button"
            onClick={() => void runUpdate()}
            disabled={running}
            className="inline-flex items-center gap-2 rounded-lg bg-accent px-3.5 py-1.5 text-sm font-medium text-white hover:bg-accent-hover disabled:opacity-60"
          >
            {running ? "Updating…" : "Update application"}
          </button>
        )}
      </div>
    </dialog>
  );
}
