import { CheckCircle2, Loader2, XCircle } from "lucide-react";
import type { BackupOperationEvent } from "../../types";

interface BackupOperationProgressProps {
  events: BackupOperationEvent[];
  running: boolean;
}

export function BackupOperationProgress({ events, running }: BackupOperationProgressProps) {
  if (events.length === 0 && !running) {
    return null;
  }

  return (
    <div className="space-y-1.5 rounded-lg border border-subtle bg-app/40 p-3">
      {events.map((event, index) => (
        <div key={index} className="flex items-start gap-2 text-xs">
          <span className="mt-0.5 shrink-0">
            {event.state === "failed" ? (
              <XCircle className="h-3.5 w-3.5 text-danger" />
            ) : event.state === "completed" ? (
              <CheckCircle2 className="h-3.5 w-3.5 text-success" />
            ) : (
              <Loader2 className="h-3.5 w-3.5 animate-spin text-accent-text" />
            )}
          </span>
          <div className="min-w-0">
            <div className="flex flex-wrap items-baseline gap-x-2">
              <span className="font-medium text-primary">{event.step}</span>
              {event.destinationName && (
                <span className="text-[10px] text-muted">→ {event.destinationName}</span>
              )}
            </div>
            {event.message && <p className="text-secondary">{event.message}</p>}
          </div>
        </div>
      ))}
      {running && events.length === 0 && (
        <div className="flex items-center gap-2 text-xs text-secondary">
          <Loader2 className="h-3.5 w-3.5 animate-spin text-accent-text" />
          Working…
        </div>
      )}
    </div>
  );
}