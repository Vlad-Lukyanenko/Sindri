import { useCallback, useEffect, useState } from "react";
import {
  AlertTriangle,
  CheckCircle2,
  Database,
  Download,
  FileJson,
  Loader2,
  Pencil,
  Plus,
  RefreshCw,
  ShieldAlert,
  TestTube,
  Trash2,
  Upload,
  XCircle,
} from "lucide-react";
import { backupsApi } from "../../api";
import type { BackupDestination, FullBackupJobStatus } from "../../types";
import { BackupDestinationModal } from "./BackupDestinationModal";
import { BlueprintImportModal } from "./BlueprintImportModal";

function ProviderBadge({ providerType }: { providerType: string }) {
  return (
    <span className="rounded-full border border-subtle bg-elevated px-2 py-0.5 text-[10px] font-medium text-secondary">
      {providerType}
    </span>
  );
}

function formatBytes(bytes: number | null): string {
  if (bytes === null || bytes === undefined) return "";
  if (bytes < 1024) return `${bytes} B`;
  const units = ["KB", "MB", "GB", "TB"];
  let value = bytes;
  let unit = -1;
  do {
    value /= 1024;
    unit++;
  } while (value >= 1024 && unit < units.length - 1);
  return `${value.toFixed(1)} ${units[unit]}`;
}

function ItemStatusIcon({ status }: { status: string }) {
  if (status === "Done") return <CheckCircle2 className="h-3.5 w-3.5 shrink-0 text-success" />;
  if (status === "Failed") return <XCircle className="h-3.5 w-3.5 shrink-0 text-danger" />;
  if (status === "Running") return <Loader2 className="h-3.5 w-3.5 shrink-0 animate-spin text-accent-text" />;
  return <span className="h-3.5 w-3.5 shrink-0 rounded-full border border-subtle" />;
}

const TERMINAL_STATUSES = ["Success", "PartialSuccess", "Failed"];

export function BackupDestinationsSection() {
  const [destinations, setDestinations] = useState<BackupDestination[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState<BackupDestination | null>(null);
  const [adding, setAdding] = useState(false);
  const [testingId, setTestingId] = useState<string | null>(null);
  const [showImport, setShowImport] = useState(false);

  // Blueprint form state
  const [passphrase, setPassphrase] = useState("");
  const [exportDestination, setExportDestination] = useState<string | null>(null);
  const [includeAppData, setIncludeAppData] = useState(false);
  const [exporting, setExporting] = useState(false);
  const [fullJob, setFullJob] = useState<FullBackupJobStatus | null>(null);
  const [exportFeedback, setExportFeedback] = useState<{ type: "success" | "error"; message: string } | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setDestinations(await backupsApi.listDestinations());
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to load destinations.");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  // Poll the full-backup job every two seconds until it reaches a terminal state.
  useEffect(() => {
    if (!fullJob?.jobId || TERMINAL_STATUSES.includes(fullJob.status)) return;
    let cancelled = false;
    const id = window.setInterval(() => {
      backupsApi
        .getFullBackupJob(fullJob.jobId)
        .then((status) => {
          if (!cancelled) setFullJob(status);
        })
        .catch((err) => {
          if (!cancelled) {
            setExportFeedback({ type: "error", message: err instanceof Error ? err.message : "Failed to fetch progress." });
          }
        });
    }, 2000);
    return () => {
      cancelled = true;
      window.clearInterval(id);
    };
  }, [fullJob?.jobId, fullJob?.status]);

  const handleTest = async (id: string) => {
    setTestingId(id);
    try {
      const result = await backupsApi.testDestination(id);
      const message = result.success ? "Connection test succeeded." : `Connection test failed: ${result.message}`;
      setExportFeedback({ type: result.success ? "success" : "error", message });
      await load();
    } catch (err) {
      setExportFeedback({ type: "error", message: err instanceof Error ? err.message : "Test failed." });
    } finally {
      setTestingId(null);
    }
  };

  const handleDelete = async (id: string) => {
    try {
      await backupsApi.deleteDestination(id);
      setDestinations((prev) => prev.filter((d) => d.id !== id));
    } catch (err) {
      setExportFeedback({ type: "error", message: err instanceof Error ? err.message : "Delete failed." });
    }
  };

  const minPassphraseLength = 12;
  const passphraseValid = passphrase.trim().length >= minPassphraseLength;

  const handleDownload = async () => {
    if (!passphraseValid) {
      setExportFeedback({ type: "error", message: `Enter an encryption passphrase (at least ${minPassphraseLength} characters).` });
      return;
    }
    setExportFeedback(null);
    setExporting(true);
    try {
      const blob = await backupsApi.exportDownload({ passphrase: passphrase.trim() });
      const url = URL.createObjectURL(blob);
      const a = document.createElement("a");
      a.href = url;
      a.download = "sindri-blueprint.json";
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
      setExportFeedback({ type: "success", message: "Blueprint downloaded." });
    } catch (err) {
      setExportFeedback({ type: "error", message: err instanceof Error ? err.message : "Export failed." });
    } finally {
      setExporting(false);
    }
  };

  const handleExportToDestination = async () => {
    if (!exportDestination) {
      setExportFeedback({ type: "error", message: "Select a destination first." });
      return;
    }
    if (!passphraseValid) {
      setExportFeedback({ type: "error", message: `Enter an encryption passphrase (at least ${minPassphraseLength} characters).` });
      return;
    }
    setExportFeedback(null);
    setExporting(true);
    try {
      const result = await backupsApi.exportToDestination({
        passphrase: passphrase.trim(),
        destinationId: exportDestination,
      });
      setExportFeedback({
        type: "success",
        message: `Blueprint uploaded to ${result.destinationName} (${result.serverCount} servers, ${result.appCount} apps).`,
      });
    } catch (err) {
      setExportFeedback({ type: "error", message: err instanceof Error ? err.message : "Export failed." });
    } finally {
      setExporting(false);
    }
  };

  const handleFullBackup = async () => {
    if (!exportDestination) {
      setExportFeedback({ type: "error", message: "Select a destination for the full backup." });
      return;
    }
    if (!passphraseValid) {
      setExportFeedback({ type: "error", message: `Enter an encryption passphrase (at least ${minPassphraseLength} characters).` });
      return;
    }
    setExportFeedback(null);
    setExporting(true);
    setFullJob(null);
    try {
      const { jobId } = await backupsApi.startFullBackup({
        destinationId: exportDestination,
        encryptBlueprint: true,
        passphrase: passphrase.trim(),
        includeDatabaseDumps: true,
        includeVolumes: true,
      });
      const status = await backupsApi.getFullBackupJob(jobId);
      setFullJob(status);
    } catch (err) {
      setExportFeedback({ type: "error", message: err instanceof Error ? err.message : "Full backup failed to start." });
    } finally {
      setExporting(false);
    }
  };

  const handleExport = () => {
    if (includeAppData) {
      void handleFullBackup();
    } else if (exportDestination) {
      void handleExportToDestination();
    } else {
      void handleDownload();
    }
  };

  const jobItemsByServer = fullJob
    ? fullJob.items.reduce<Record<string, typeof fullJob.items>>((acc, item) => {
        const key = item.serverId;
        if (!acc[key]) acc[key] = [];
        acc[key].push(item);
        return acc;
      }, {})
    : {};

  return (
    <div className="space-y-5">
      {/* Destinations */}
      <div className="space-y-3">
        <div className="flex items-center justify-between">
          <h4 className="text-xs font-semibold uppercase tracking-wider text-muted">Backup Destinations</h4>
          <button onClick={() => setAdding(true)} className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-3 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer">
            <Plus className="h-3.5 w-3.5" /> Add
          </button>
        </div>

        {loading ? (
          <div className="flex items-center justify-center py-8 text-xs text-secondary">
            <Loader2 className="mr-2 h-4 w-4 animate-spin text-accent-text" /> Loading…
          </div>
        ) : error ? (
          <div className="space-y-2 rounded-xl border border-danger/30 bg-danger/10 p-4 text-xs text-danger">
            <div className="flex items-center gap-2 font-medium"><AlertTriangle className="h-4 w-4" />{error}</div>
            <button onClick={() => void load()} className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs text-primary hover:bg-card-hover cursor-pointer"><RefreshCw className="h-3.5 w-3.5" /> Retry</button>
          </div>
        ) : destinations.length === 0 ? (
          <p className="text-xs text-muted">No backup destinations yet. Add Google Drive, S3, SFTP or WebDAV.</p>
        ) : (
          <div className="space-y-2">
            {destinations.map((d) => (
              <div key={d.id} className="flex items-center gap-3 rounded-lg border border-subtle bg-app/50 px-3 py-2.5">
                <div className="min-w-0 flex-1">
                  <div className="flex items-center gap-2">
                    <span className="truncate text-xs font-medium text-primary">{d.name}</span>
                    <ProviderBadge providerType={d.providerType} />
                    <span className={`rounded-full px-1.5 py-0.5 text-[9px] font-semibold uppercase ${d.lastTestStatus === "Success" ? "bg-success/15 text-success" : d.lastTestStatus === "Failed" ? "bg-danger/15 text-danger" : "bg-elevated text-muted"}`}>
                      {d.lastTestStatus}
                    </span>
                  </div>
                  {d.basePath && <p className="truncate text-[10px] text-muted">/{d.basePath}</p>}
                </div>
                <button onClick={() => void handleTest(d.id)} disabled={testingId === d.id} title="Test connection" className="inline-flex items-center gap-1 rounded-md bg-elevated px-2 py-1 text-[11px] font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer">
                  {testingId === d.id ? <Loader2 className="h-3 w-3 animate-spin" /> : <TestTube className="h-3 w-3" />} Test
                </button>
                <button onClick={() => setEditing(d)} title="Edit" className="rounded-md bg-elevated p-1.5 text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer">
                  <Pencil className="h-3.5 w-3.5" />
                </button>
                <button onClick={() => void handleDelete(d.id)} title="Delete" className="rounded-md bg-elevated p-1.5 text-secondary transition hover:bg-danger/20 hover:text-danger cursor-pointer">
                  <Trash2 className="h-3.5 w-3.5" />
                </button>
              </div>
            ))}
          </div>
        )}
      </div>

      {/* Blueprint */}
      <div className="rounded-xl border border-subtle bg-app/40 p-4">
        <div className="flex items-start gap-3">
          <div className="mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
            <FileJson className="h-4 w-4" />
          </div>
          <div className="min-w-0">
            <h4 className="text-xs font-semibold uppercase tracking-wider text-muted">Infrastructure Blueprint</h4>
            <p className="mt-0.5 text-[11px] leading-relaxed text-secondary">
              Export all your servers, apps, docker-compose files, .env, proxy routes and backup schedules to a
              portable <code className="rounded bg-elevated px-1 py-0.5 font-mono text-[10px]">sindri-blueprint.json</code> for
              a fast migration or full-panel restore.
            </p>
          </div>
        </div>

        <div className="mt-3 space-y-3">
          <div>
            <label className="mb-1 block text-[11px] font-medium text-secondary">Encryption passphrase (required, min 12 chars, AES-256-GCM)</label>
            <input type="password" value={passphrase} onChange={(e) => setPassphrase(e.target.value)} placeholder="Enter passphrase (min 12 characters)" className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none" />
          </div>

          <label className="inline-flex items-center gap-2 text-xs text-secondary cursor-pointer">
            <input
              type="checkbox"
              checked={includeAppData}
              onChange={(e) => {
                setIncludeAppData(e.target.checked);
                setFullJob(null);
              }}
              className="rounded border-strong bg-input"
            />
            <Database className="h-3.5 w-3.5 text-accent-text" />
            Include data &amp; databases of all installed apps
          </label>

          {includeAppData && (
            <div className="flex items-start gap-2 rounded-lg border border-accent/30 bg-accent/10 px-3 py-2 text-[11px] leading-relaxed text-secondary">
              <Upload className="mt-0.5 h-3.5 w-3.5 shrink-0 text-accent-text" />
              Full backups stream every app's volumes and database dumps directly from each VM into the selected
              destination. Large archives are not downloaded through your browser.
            </div>
          )}

          <div>
            <label className="mb-1 block text-[11px] font-medium text-secondary">
              {includeAppData ? "Destination (required)" : "Destination (optional)"}
            </label>
            <select
              value={exportDestination ?? ""}
              onChange={(e) => setExportDestination(e.target.value || null)}
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none"
            >
              {!includeAppData && <option value="">Download to browser</option>}
              <option value="" disabled={includeAppData}>
                {includeAppData ? "Select a destination…" : ""}
              </option>
              {destinations.map((d) => (
                <option key={d.id} value={d.id}>{d.name}</option>
              ))}
            </select>
          </div>

          {!passphraseValid && (
            <div className="flex items-start gap-2 rounded-lg border border-warning/30 bg-warning/10 px-3 py-2 text-[11px] leading-relaxed text-warning">
              <ShieldAlert className="mt-0.5 h-3.5 w-3.5 shrink-0" />
              <span>
                Blueprint exports contain private SSH keys, Git tokens, and <code className="font-mono">.env</code> secrets.
                An encryption passphrase of at least {minPassphraseLength} characters is required and cannot be recovered if lost.
                {includeAppData && (
                  <> The passphrase encrypts <code className="font-mono">sindri-blueprint.json</code> and each app's{" "}
                  <code className="font-mono">manifest.json</code> (including <code className="font-mono">.env</code>).</>
                )}
              </span>
            </div>
          )}

          {exportFeedback && (
            <div className={`flex items-center gap-2 rounded-lg border px-3 py-2 text-xs ${exportFeedback.type === "success" ? "border-success/30 bg-success/10 text-success" : "border-danger/30 bg-danger/10 text-danger"}`}>
              {exportFeedback.type === "success" ? <CheckCircle2 className="h-3.5 w-3.5 shrink-0" /> : <AlertTriangle className="h-3.5 w-3.5 shrink-0" />}
              <span className="break-words">{exportFeedback.message}</span>
            </div>
          )}

          {fullJob && !TERMINAL_STATUSES.includes(fullJob.status) && (
            <div className="space-y-2 rounded-lg border border-subtle bg-app/40 p-3">
              <div className="flex items-center gap-2 text-xs text-secondary">
                <Loader2 className="h-3.5 w-3.5 animate-spin text-accent-text" />
                Building photo snapshot… (<span className="font-medium text-primary">{fullJob.blueprint.status}</span>)
              </div>
              <div className="space-y-1">
                {Object.entries(jobItemsByServer).map(([serverId, items]) => (
                  <div key={serverId} className="rounded-md border border-subtle bg-card/60 px-3 py-2">
                    <div className="text-[10px] font-medium uppercase tracking-wide text-muted">{items[0]?.serverName}</div>
                    <div className="mt-1 space-y-0.5">
                      {items.map((item) => (
                        <div key={item.appId} className="flex items-center gap-2 text-xs">
                          <ItemStatusIcon status={item.status} />
                          <span className="text-primary">{item.appName}</span>
                          {item.status === "Done" && item.sizeBytes !== null && (
                            <span className="text-muted">· {formatBytes(item.sizeBytes)}</span>
                          )}
                          {item.status === "Failed" && item.errorMessage && (
                            <span className="truncate text-danger" title={item.errorMessage}>{item.errorMessage}</span>
                          )}
                        </div>
                      ))}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}

          {fullJob && TERMINAL_STATUSES.includes(fullJob.status) && (
            <div className={`space-y-2 rounded-lg border p-3 text-xs ${fullJob.status === "Success" ? "border-success/30 bg-success/10" : fullJob.status === "PartialSuccess" ? "border-warning/30 bg-warning/10" : "border-danger/30 bg-danger/10"}`}>
              <div className={`flex items-center gap-2 font-medium ${fullJob.status === "Success" ? "text-success" : fullJob.status === "PartialSuccess" ? "text-warning" : "text-danger"}`}>
                {fullJob.status === "Success" ? <CheckCircle2 className="h-4 w-4" /> : <AlertTriangle className="h-4 w-4" />}
                {fullJob.status === "Success" ? "Full backup complete." : fullJob.status === "PartialSuccess" ? "Full backup finished with some failures." : "Full backup failed."}
              </div>
              {fullJob.packagePath && <p className="text-secondary">Package: <code className="font-mono">{fullJob.packagePath}</code></p>}
              {fullJob.errorMessage && <p className="break-words text-secondary">{fullJob.errorMessage}</p>}
              <div className="space-y-1">
                {Object.entries(jobItemsByServer).map(([serverId, items]) => (
                  <div key={serverId} className="rounded-md border border-subtle bg-card/60 px-3 py-2">
                    <div className="text-[10px] font-medium uppercase tracking-wide text-muted">{items[0]?.serverName}</div>
                    <div className="mt-1 space-y-0.5">
                      {items.map((item) => (
                        <div key={item.appId} className="flex items-center gap-2 text-xs">
                          <ItemStatusIcon status={item.status} />
                          <span className="text-primary">{item.appName}</span>
                          {item.status === "Done" && item.sizeBytes !== null && (
                            <span className="text-muted">· {formatBytes(item.sizeBytes)}</span>
                          )}
                          {item.status === "Failed" && item.errorMessage && (
                            <span className="truncate text-danger" title={item.errorMessage}>{item.errorMessage}</span>
                          )}
                        </div>
                      ))}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}

          <div className="flex flex-wrap gap-2">
            <button
              onClick={handleExport}
              disabled={exporting || !passphraseValid || (includeAppData && !exportDestination)}
              className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-3.5 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
            >
              {exporting ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : includeAppData ? <Database className="h-3.5 w-3.5" /> : exportDestination ? <Upload className="h-3.5 w-3.5" /> : <Download className="h-3.5 w-3.5" />}
              {includeAppData ? "Start Full Backup" : exportDestination ? "Export to Destination" : "Export Full Config"}
            </button>
            <button onClick={() => setShowImport(true)} className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer">
              <Upload className="h-3.5 w-3.5 text-accent-text" />
              Import / Restore Config
            </button>
          </div>
        </div>
      </div>

      {(adding || editing) && (
        <BackupDestinationModal
          destination={editing}
          onClose={() => { setAdding(false); setEditing(null); }}
          onSaved={(d) => {
            setAdding(false);
            setEditing(null);
            setDestinations((prev) => {
              const idx = prev.findIndex((x) => x.id === d.id);
              if (idx >= 0) {
                const next = [...prev];
                next[idx] = d;
                return next;
              }
              return [...prev, d];
            });
          }}
        />
      )}

      {showImport && <BlueprintImportModal onClose={() => setShowImport(false)} destinations={destinations} />}
    </div>
  );
}