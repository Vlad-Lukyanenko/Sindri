import { useCallback, useEffect, useState } from "react";
import {
  AlertTriangle,
  CheckCircle2,
  DatabaseBackup,
  Loader2,
  Play,
  RefreshCw,
  RotateCcw,
  Trash2,
  X,
} from "lucide-react";
import { backupsApi } from "../../api";
import type {
  BackupDestination,
  BackupOperationEvent,
  BackupSnapshot,
  WebApp,
} from "../../types";
import { BackupOperationProgress } from "./BackupOperationProgress";

const PRESETS: { label: string; value: string }[] = [
  { label: "Daily (02:00 UTC)", value: "0 2 * * *" },
  { label: "Every 6 hours", value: "0 */6 * * *" },
  { label: "Weekly (Sun 03:00)", value: "0 3 * * 0" },
];

interface AppBackupsModalProps {
  app: WebApp;
  onClose: () => void;
  onRestored?: () => void;
}

function formatBytes(bytes: number | null): string {
  if (bytes == null) return "—";
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  if (bytes < 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GB`;
}

function formatDate(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return d.toLocaleString(undefined, {
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  });
}

export function AppBackupsModal({ app, onClose, onRestored }: AppBackupsModalProps) {
  const [destinations, setDestinations] = useState<BackupDestination[]>([]);
  const [snapshots, setSnapshots] = useState<BackupSnapshot[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saveFeedback, setSaveFeedback] = useState<{ type: "success" | "error"; message: string } | null>(null);

  const [enabled, setEnabled] = useState(false);
  const [cron, setCron] = useState("0 2 * * *");
  const [selectedDestinations, setSelectedDestinations] = useState<string[]>([]);
  const [retention, setRetention] = useState("7");
  const [includeDb, setIncludeDb] = useState(true);
  const [includeVolumes, setIncludeVolumes] = useState(true);

  const [backupEvents, setBackupEvents] = useState<BackupOperationEvent[]>([]);
  const [backupRunning, setBackupRunning] = useState(false);

  const [restoreCandidate, setRestoreCandidate] = useState<BackupSnapshot | null>(null);
  const [restoreEvents, setRestoreEvents] = useState<BackupOperationEvent[]>([]);
  const [restoreRunning, setRestoreRunning] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [p, s, d] = await Promise.all([
        backupsApi.getPolicy(app.id),
        backupsApi.listSnapshots(app.id),
        backupsApi.listDestinations(),
      ]);
      setSnapshots(s);
      setDestinations(d);
      setEnabled(p.enabled);
      setCron(p.cronExpression);
      setSelectedDestinations(p.destinationIds);
      setRetention(String(p.retentionCount));
      setIncludeDb(p.includeDatabaseDump);
      setIncludeVolumes(p.includeVolumes);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to load backups.");
    } finally {
      setLoading(false);
    }
  }, [app.id]);

  useEffect(() => {
    void load();
  }, [load]);

  const handleSave = async () => {
    setSaveFeedback(null);
    const parsedRetention = Number(retention);
    if (!Number.isInteger(parsedRetention) || parsedRetention < 1 || parsedRetention > 500) {
      setSaveFeedback({ type: "error", message: "Keep last N backups must be between 1 and 500." });
      return;
    }
    setSaving(true);
    try {
      await backupsApi.savePolicy(app.id, {
        enabled,
        cronExpression: cron.trim() || "0 2 * * *",
        destinationIds: selectedDestinations,
        retentionCount: parsedRetention,
        includeDatabaseDump: includeDb,
        includeVolumes: includeVolumes,
      });
      setSaveFeedback({ type: "success", message: "Backup schedule saved." });
    } catch (err) {
      setSaveFeedback({ type: "error", message: err instanceof Error ? err.message : "Failed to save." });
    } finally {
      setSaving(false);
    }
  };

  const handleBackupNow = async () => {
    if (selectedDestinations.length === 0) {
      setSaveFeedback({ type: "error", message: "Select at least one destination first." });
      return;
    }
    setBackupRunning(true);
    setBackupEvents([]);
    try {
      await backupsApi.runBackup(
        app.id,
        (event) => setBackupEvents((prev) => [...prev, event]),
        { destinationIds: selectedDestinations }
      );
      await load();
    } catch (err) {
      setBackupEvents((prev) => [
        ...prev,
        { step: "result", state: "failed", message: err instanceof Error ? err.message : "Backup failed." },
      ]);
    } finally {
      setBackupRunning(false);
    }
  };

  const handleRestore = async (snapshot: BackupSnapshot) => {
    setRestoreCandidate(snapshot);
    setRestoreRunning(true);
    setRestoreEvents([]);
    try {
      await backupsApi.restoreSnapshot(app.id, snapshot.id, (event) =>
        setRestoreEvents((prev) => [...prev, event])
      );
      await load();
      onRestored?.();
    } catch (err) {
      setRestoreEvents((prev) => [
        ...prev,
        { step: "result", state: "failed", message: err instanceof Error ? err.message : "Restore failed." },
      ]);
    } finally {
      setRestoreRunning(false);
    }
  };

  const handleDelete = async (snapshot: BackupSnapshot) => {
    try {
      await backupsApi.deleteSnapshot(app.id, snapshot.id);
      setSnapshots((prev) => prev.filter((s) => s.id !== snapshot.id));
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to delete snapshot.");
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 backdrop-blur-xs">
      <div className="flex max-h-[92dvh] w-[calc(100%-1.5rem)] max-w-2xl flex-col overflow-hidden rounded-2xl border border-subtle bg-card shadow-2xl">
        <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
          <div className="flex items-center gap-2.5">
            <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
              <DatabaseBackup className="h-4 w-4" />
            </div>
            <div>
              <h2 className="text-sm font-semibold text-primary">Backups — {app.name}</h2>
              <p className="text-xs text-muted">Scheduled snapshots, history and restore.</p>
            </div>
          </div>
          <button onClick={onClose} className="rounded-lg p-1.5 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer">
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="min-h-0 flex-1 space-y-5 overflow-y-auto p-5">
          {loading ? (
            <div className="flex items-center justify-center py-12 text-xs text-secondary">
              <Loader2 className="mr-2 h-4 w-4 animate-spin text-accent-text" /> Loading backups…
            </div>
          ) : error && snapshots.length === 0 ? (
            <div className="space-y-3 rounded-xl border border-danger/30 bg-danger/10 p-4 text-xs text-danger">
              <div className="flex items-center gap-2 font-medium">
                <AlertTriangle className="h-4 w-4" /> {error}
              </div>
              <button onClick={() => void load()} className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary hover:bg-card-hover cursor-pointer">
                <RefreshCw className="h-3.5 w-3.5" /> Retry
              </button>
            </div>
          ) : (
            <>
              {/* Schedule */}
              <div className="space-y-3 rounded-xl border border-subtle bg-app/40 p-4">
                <div className="flex items-center justify-between gap-3">
                  <div>
                    <h4 className="text-xs font-semibold uppercase tracking-wider text-muted">Schedule</h4>
                    <p className="mt-0.5 text-[11px] text-secondary">Cron runs in UTC.</p>
                  </div>
                  <button
                    type="button"
                    role="switch"
                    aria-checked={enabled}
                    onClick={() => setEnabled((v) => !v)}
                    className={`relative inline-flex h-6 w-11 shrink-0 items-center rounded-full border transition cursor-pointer ${enabled ? "border-accent bg-accent" : "border-strong bg-elevated"}`}
                  >
                    <span className={`inline-block h-4 w-4 rounded-full shadow-xs transition-transform ${enabled ? "translate-x-[23px] bg-white" : "translate-x-[3px] bg-secondary"}`} />
                  </button>
                </div>

                <div className="flex flex-wrap items-center gap-2">
                  {PRESETS.map((preset) => (
                    <button
                      key={preset.value}
                      type="button"
                      onClick={() => setCron(preset.value)}
                      className={`rounded-md border px-2.5 py-1 text-[11px] font-medium transition cursor-pointer ${cron === preset.value ? "border-accent/40 bg-accent/10 text-accent-text" : "border-strong bg-elevated text-secondary hover:bg-card-hover"}`}
                    >
                      {preset.label}
                    </button>
                  ))}
                </div>
                <div>
                  <label className="mb-1 block text-[11px] font-medium text-secondary">Custom cron</label>
                  <input
                    value={cron}
                    onChange={(e) => setCron(e.target.value)}
                    className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary focus:border-accent focus:outline-none"
                  />
                </div>

                <div>
                  <label className="mb-1 block text-[11px] font-medium text-secondary">Destinations</label>
                  {destinations.length === 0 ? (
                    <p className="text-[11px] text-muted">No backup destinations yet. Add one under Settings → Backup Destinations.</p>
                  ) : (
                    <div className="flex flex-wrap gap-2">
                      {destinations.map((d) => (
                        <label key={d.id} className="inline-flex items-center gap-1.5 rounded-md border border-strong bg-elevated px-2.5 py-1.5 text-[11px] text-secondary cursor-pointer">
                          <input
                            type="checkbox"
                            checked={selectedDestinations.includes(d.id)}
                            onChange={() =>
                              setSelectedDestinations((prev) =>
                                prev.includes(d.id) ? prev.filter((x) => x !== d.id) : [...prev, d.id]
                              )
                            }
                            className="rounded border-strong bg-input"
                          />
                          {d.name}
                        </label>
                      ))}
                    </div>
                  )}
                </div>

                <div className="grid grid-cols-2 gap-3 sm:grid-cols-3">
                  <div>
                    <label className="mb-1 block text-[11px] font-medium text-secondary">Keep last N</label>
                    <input type="number" min={1} max={500} value={retention} onChange={(e) => setRetention(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none" />
                  </div>
                  <label className="inline-flex items-center gap-1.5 text-[11px] text-secondary cursor-pointer self-end pb-2">
                    <input type="checkbox" checked={includeDb} onChange={(e) => setIncludeDb(e.target.checked)} className="rounded border-strong bg-input" />
                    DB dump
                  </label>
                  <label className="inline-flex items-center gap-1.5 text-[11px] text-secondary cursor-pointer self-end pb-2">
                    <input type="checkbox" checked={includeVolumes} onChange={(e) => setIncludeVolumes(e.target.checked)} className="rounded border-strong bg-input" />
                    Volumes
                  </label>
                </div>

                {saveFeedback && (
                  <div className={`flex items-center gap-2 rounded-lg border px-3 py-2 text-xs ${saveFeedback.type === "success" ? "border-success/30 bg-success/10 text-success" : "border-danger/30 bg-danger/10 text-danger"}`}>
                    {saveFeedback.type === "success" ? <CheckCircle2 className="h-3.5 w-3.5 shrink-0" /> : <AlertTriangle className="h-3.5 w-3.5 shrink-0" />}
                    {saveFeedback.message}
                  </div>
                )}

                <div className="flex items-center justify-between gap-2">
                  <button onClick={handleBackupNow} disabled={backupRunning || restoreRunning} className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-3.5 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer">
                    {backupRunning ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Play className="h-3.5 w-3.5" />}
                    Backup Now
                  </button>
                  <button onClick={() => void handleSave()} disabled={saving} className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer">
                    {saving && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                    Save Schedule
                  </button>
                </div>

                <BackupOperationProgress events={backupEvents} running={backupRunning} />
              </div>

              {/* History */}
              <div className="overflow-hidden rounded-xl border border-subtle bg-app/40">
                <div className="border-b border-subtle px-4 py-2.5 text-xs font-semibold uppercase tracking-wider text-muted">
                  Snapshot History
                </div>
                {snapshots.length === 0 ? (
                  <p className="px-4 py-4 text-xs text-muted">No snapshots yet.</p>
                ) : (
                  <div className="divide-y divide-subtle">
                    {snapshots.map((s) => (
                      <div key={s.id} className="flex items-center gap-3 px-4 py-2.5 text-xs">
                        <div className="min-w-0 flex-1">
                          <div className="flex items-center gap-2">
                            <span className="font-medium text-primary">{formatDate(s.startedAt)}</span>
                            <span className={`rounded-full px-1.5 py-0.5 text-[9px] font-semibold uppercase ${s.status === "Success" ? "bg-success/15 text-success" : s.status === "Failed" ? "bg-danger/15 text-danger" : "bg-warning/15 text-warning"}`}>
                              {s.status}
                            </span>
                            <span className="text-[10px] text-muted">{s.triggerType}</span>
                          </div>
                          <p className="mt-0.5 truncate text-[10px] text-muted">
                            {s.destinationName} · {formatBytes(s.sizeBytes)}
                            {s.errorMessage && <span className="text-danger"> · {s.errorMessage}</span>}
                          </p>
                        </div>
                        <button
                          disabled={s.status !== "Success" || restoreRunning}
                          onClick={() => void handleRestore(s)}
                          title="Restore this snapshot"
                          className="inline-flex items-center gap-1 rounded-md bg-elevated px-2 py-1 text-[11px] font-medium text-accent-text transition hover:bg-card-hover disabled:opacity-40 cursor-pointer"
                        >
                          <RotateCcw className="h-3 w-3" />
                          Restore
                        </button>
                        <button
                          disabled={s.status === "Running"}
                          onClick={() => void handleDelete(s)}
                          title="Delete snapshot"
                          className="inline-flex items-center rounded-md bg-elevated p-1.5 text-secondary transition hover:bg-danger/20 hover:text-danger disabled:opacity-40 cursor-pointer"
                        >
                          <Trash2 className="h-3.5 w-3.5" />
                        </button>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </>
          )}
        </div>
      </div>

      {restoreCandidate && (
        <div className="fixed inset-0 z-[60] flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 backdrop-blur-xs">
          <div className="w-[calc(100%-1.5rem)] max-w-md rounded-2xl border border-subtle bg-card p-5 shadow-2xl">
            <h3 className="text-sm font-semibold text-primary">Restore snapshot?</h3>
            <p className="mt-2 text-xs leading-relaxed text-secondary">
              This stops <span className="font-medium text-primary">{app.name}</span>, overwrites its data and
              volumes from <span className="font-medium text-primary">{formatDate(restoreCandidate.startedAt)}</span>,
              and restarts it at the images recorded in the snapshot. Downtime is expected.
            </p>
            <BackupOperationProgress events={restoreEvents} running={restoreRunning} />
            <div className="mt-4 flex justify-end gap-2">
              <button disabled={restoreRunning} onClick={() => setRestoreCandidate(null)} className="rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary hover:bg-card-hover disabled:opacity-50 cursor-pointer">
                Cancel
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}