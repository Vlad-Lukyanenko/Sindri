import { useEffect, useRef, useState } from "react";
import { CheckCircle2, Circle, CircleMinus, ListChecks, Loader2, X, XCircle } from "lucide-react";
import { serversApi } from "../api";
import type { Server, ServerInitEvent, ServerInitStep } from "../types";

const steps: [ServerInitStep, string][] = [
  ["docker", "Docker"],
  ["swap", "Swap"],
  ["ufw", "UFW"],
  ["caddy", "Caddy"],
];

const statuses = {
  pending: { label: "Pending", icon: Circle, style: "text-secondary" },
  running: { label: "Running", icon: Loader2, style: "text-accent-text motion-safe:animate-spin" },
  completed: { label: "Completed", icon: CheckCircle2, style: "text-success" },
  skipped: { label: "Skipped", icon: CircleMinus, style: "text-secondary" },
  failed: { label: "Failed", icon: XCircle, style: "text-danger" },
};

interface ServerInitModalProps {
  server: Server;
  onClose: () => void;
  onSettled: (signal: AbortSignal) => void;
}

export function ServerInitModal({ server, onClose, onSettled }: ServerInitModalProps) {
  const dialog = useRef<HTMLDialogElement>(null);
  const request = useRef<AbortController | null>(null);
  const [running, setRunning] = useState(false);
  const [progress, setProgress] = useState<Partial<Record<ServerInitStep, ServerInitEvent>>>({});
  const [result, setResult] = useState<{ failed: boolean; message: string } | null>(null);

  useEffect(() => {
    const element = dialog.current;
    element?.showModal();
    return () => {
      request.current?.abort();
      element?.close();
    };
  }, []);

  const run = async () => {
    if (running) return;

    request.current?.abort();
    const controller = new AbortController();
    request.current = controller;
    setProgress({});
    setResult(null);
    setRunning(true);

    let activeStep: ServerInitStep | undefined;
    try {
      const entry = await serversApi.init(server.id, (event) => {
        if (event.step === "result") return;

        const step = event.step;
        if (event.state === "running") activeStep = step;
        else if (activeStep === step) activeStep = undefined;
        setProgress((current) => ({ ...current, [step]: event }));
      }, controller.signal);
      setResult({ failed: entry.state === "failed", message: entry.message });
    } catch (error) {
      if (controller.signal.aborted) return;

      const message = error instanceof Error ? error.message : "Server setup was interrupted.";
      const step = activeStep;
      if (step) setProgress((current) => ({ ...current, [step]: { step, state: "failed", message } }));
      setResult({
        failed: true,
        message: step ? "Server setup was interrupted. You can run Init Server again." : message,
      });
    } finally {
      if (!controller.signal.aborted) {
        setRunning(false);
        onSettled(controller.signal);
      }
    }
  };

  return (
    <dialog
      ref={dialog}
      aria-labelledby="server-init-title"
      onCancel={(event) => {
        event.preventDefault();
        if (!running) onClose();
      }}
      className="fixed inset-0 m-auto max-h-[90dvh] w-[calc(100%-2rem)] max-w-lg overflow-y-auto rounded-xl border border-subtle bg-card text-primary shadow-2xl backdrop:bg-[var(--overlay-backdrop)]"
    >
      <div className="flex items-center justify-between gap-3 border-b border-subtle px-5 py-3.5">
        <h3 id="server-init-title" className="flex min-w-0 items-center gap-2 text-sm font-semibold">
          <ListChecks aria-hidden="true" className="h-5 w-5 shrink-0 text-accent-text" />
          <span className="break-all">Init Server · {server.name}</span>
        </h3>
        <button
          type="button"
          aria-label="Close setup dialog"
          onClick={onClose}
          disabled={running}
          className="rounded-md p-1.5 text-secondary transition hover:bg-elevated hover:text-primary disabled:opacity-40"
        >
          <X className="h-4 w-4" />
        </button>
      </div>

      <div className="space-y-3 px-5 py-4">
        {!running && !result && (
          <p className="text-sm text-secondary">
            Setup enables UFW with SSH, HTTP, and HTTPS allowed and configures swap on servers with less than 4 GB of RAM.
          </p>
        )}
        <ol aria-label="Server setup progress" aria-live="polite" className="space-y-2">
          {steps.map(([step, label]) => {
            const entry = progress[step];
            const status = statuses[entry?.state ?? "pending"];
            const Icon = status.icon;

            return (
              <li key={step} className="flex items-start gap-2.5 rounded-lg border border-subtle bg-elevated/50 px-3 py-2.5">
                <Icon aria-hidden="true" className={`mt-0.5 h-4 w-4 shrink-0 ${status.style}`} />
                <div className="min-w-0 flex-1">
                  <div className="flex flex-wrap items-baseline justify-between gap-x-3 text-xs">
                    <span className="font-semibold">{label}</span>
                    <span className="text-secondary">{status.label}</span>
                  </div>
                  {entry && entry.state !== "pending" && (
                    <p className="mt-1 whitespace-pre-wrap break-words text-xs text-secondary">{entry.message}</p>
                  )}
                </div>
              </li>
            );
          })}
        </ol>
        {result && (
          <p role="status" className={`text-sm ${result.failed ? "text-danger" : "text-success"}`}>
            {result.message}
          </p>
        )}
      </div>

      <div className="flex justify-end gap-2 border-t border-subtle px-5 py-3.5">
        <button
          type="button"
          onClick={onClose}
          disabled={running}
          className="rounded-lg border border-strong px-4 py-2 text-xs font-medium text-secondary transition hover:bg-elevated disabled:opacity-40"
        >
          Close
        </button>
        <button
          type="button"
          onClick={() => void run()}
          disabled={running}
          className="inline-flex items-center gap-1.5 rounded-lg border border-accent/40 bg-accent/15 px-4 py-2 text-xs font-medium text-accent-text transition hover:bg-accent/25 disabled:opacity-50"
        >
          {running && <Loader2 aria-hidden="true" className="h-3.5 w-3.5 motion-safe:animate-spin" />}
          {running ? "Setting up…" : result ? "Run again" : "Init Server"}
        </button>
      </div>
    </dialog>
  );
}
