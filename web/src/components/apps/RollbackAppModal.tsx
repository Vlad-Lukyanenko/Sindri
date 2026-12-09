import { RotateCcw, X } from "lucide-react";
import type { WebApp } from "../../types";

interface RollbackAppModalProps {
  app: WebApp;
  onClose: () => void;
  onConfirm: (app: WebApp) => void;
}

export function RollbackAppModal({ app, onClose, onConfirm }: RollbackAppModalProps) {
  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div className="w-[calc(100%-1.5rem)] max-w-md max-h-[90dvh] overflow-y-auto rounded-xl border border-subtle bg-card shadow-2xl">
        <div className="flex items-center justify-between border-b border-subtle px-5 py-3.5">
          <div className="flex items-center gap-2.5">
            <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-amber-500/15 text-amber-400">
              <RotateCcw className="h-4 w-4" />
            </div>
            <h3 className="text-sm font-semibold text-primary">Rollback {app.name}</h3>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="px-5 py-4 space-y-2">
          <p className="text-sm text-primary">
            Roll back to previous release (
            <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-amber-300">
              {app.previousCommitHash}
            </code>
            ) without rebuilding?
          </p>
          <p className="text-xs text-secondary">
            This restores the cached previous Docker image and restarts the container immediately
            using the current environment settings.
          </p>
        </div>

        <div className="flex items-center justify-end gap-2 border-t border-subtle bg-card/60 px-5 py-3">
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg bg-elevated px-3.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
          >
            Cancel
          </button>
          <button
            type="button"
            onClick={() => onConfirm(app)}
            className="inline-flex items-center gap-1.5 rounded-lg bg-amber-600 px-3.5 py-1.5 text-xs font-medium text-white transition hover:bg-amber-500 cursor-pointer"
          >
            <RotateCcw className="h-3.5 w-3.5" />
            Rollback
          </button>
        </div>
      </div>
    </div>
  );
}
