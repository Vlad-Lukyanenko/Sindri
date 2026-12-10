import { useRef, useState } from "react";
import { AlertTriangle, CheckCircle2, Loader2, Upload, X } from "lucide-react";
import { backupsApi } from "../../api";
import type { BlueprintImportResult, BlueprintPreviewDto } from "../../types";

interface BlueprintImportModalProps {
  onClose: () => void;
}

export function BlueprintImportModal({ onClose }: BlueprintImportModalProps) {
  const fileRef = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<File | null>(null);
  const [passphrase, setPassphrase] = useState("");
  const [loading, setLoading] = useState(false);
  const [preview, setPreview] = useState<BlueprintPreviewDto | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [deploy, setDeploy] = useState(false);
  const [result, setResult] = useState<BlueprintImportResult | null>(null);

  const handlePreview = async () => {
    if (!file) return;
    setLoading(true);
    setError(null);
    setResult(null);
    try {
      setPreview(await backupsApi.previewBlueprint(file, passphrase.trim() || undefined));
    } catch (err) {
      setError(err instanceof Error ? err.message : "Preview failed.");
    } finally {
      setLoading(false);
    }
  };

  const handleImport = async () => {
    if (!file || !preview) return;
    setLoading(true);
    setError(null);
    try {
      const r = await backupsApi.importBlueprint(file, {
        passphrase: passphrase.trim() || undefined,
        deploy,
      });
      setResult(r);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Import failed.");
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="fixed inset-0 z-[60] flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 backdrop-blur-xs">
      <div className="flex max-h-[92dvh] w-[calc(100%-1.5rem)] max-w-lg flex-col overflow-hidden rounded-2xl border border-subtle bg-card shadow-2xl">
        <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
          <h2 className="text-sm font-semibold text-primary">Import Blueprint</h2>
          <button onClick={onClose} className="rounded-lg p-1.5 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer">
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="min-h-0 flex-1 space-y-4 overflow-y-auto p-5">
          <div>
            <label className="mb-1 block text-[11px] font-medium text-secondary">Blueprint file</label>
            <input
              ref={fileRef}
              type="file"
              accept="application/json,.json"
              onChange={(e) => {
                setFile(e.target.files?.[0] ?? null);
                setPreview(null);
                setResult(null);
              }}
              className="w-full text-xs text-secondary file:mr-3 file:rounded-md file:border-0 file:bg-elevated file:px-3 file:py-1.5 file:text-xs file:font-medium file:text-primary"
            />
          </div>
          <div>
            <label className="mb-1 block text-[11px] font-medium text-secondary">Passphrase (if encrypted)</label>
            <input type="password" value={passphrase} onChange={(e) => setPassphrase(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary focus:border-accent focus:outline-none" />
          </div>

          {!preview && (
            <button onClick={() => void handlePreview()} disabled={!file || loading} className="inline-flex items-center gap-2 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer">
              {loading ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Upload className="h-3.5 w-3.5" />}
              Preview
            </button>
          )}

          {error && (
            <div className="flex items-center gap-2 rounded-lg border border-danger/30 bg-danger/10 px-3 py-2 text-xs text-danger">
              <AlertTriangle className="h-3.5 w-3.5 shrink-0" /> {error}
            </div>
          )}

          {preview && !result && (
            <>
              <div className="max-h-60 space-y-2 overflow-y-auto rounded-lg border border-subtle bg-app/40 p-3">
                {preview.servers.map((server) => (
                  <div key={server.key} className="rounded-md border border-subtle bg-card/60 px-3 py-2">
                    <div className="flex items-center justify-between gap-2">
                      <span className="text-xs font-medium text-primary">{server.name} <span className="text-muted">({server.host})</span></span>
                      <span className={`rounded-full px-1.5 py-0.5 text-[9px] font-semibold uppercase ${server.status === "Exists" ? "bg-elevated text-muted" : "bg-success/15 text-success"}`}>
                        {server.status}
                      </span>
                    </div>
                    <div className="mt-1 space-y-0.5 text-[10px] text-secondary">
                      {server.apps.map((a) => (
                        <div key={a.key} className="flex justify-between">
                          <span>{a.name}</span>
                          <span className={a.conflict ? "text-warning" : "text-muted"}>{a.status}{a.conflict ? ` · ${a.conflict}` : ""}</span>
                        </div>
                      ))}
                    </div>
                  </div>
                ))}
              </div>

              <label className="inline-flex items-center gap-2 text-xs text-secondary cursor-pointer">
                <input type="checkbox" checked={deploy} onChange={(e) => setDeploy(e.target.checked)} className="rounded border-strong bg-input" />
                Deploy imported apps (where possible)
              </label>

              <button onClick={() => void handleImport()} disabled={loading} className="inline-flex items-center gap-2 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer">
                {loading ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Upload className="h-3.5 w-3.5" />}
                Apply Import
              </button>
            </>
          )}

          {result && (
            <div className="rounded-lg border border-success/30 bg-success/10 p-4 text-xs text-success">
              <div className="flex items-center gap-2 font-medium"><CheckCircle2 className="h-4 w-4" /> Import complete</div>
              <p className="mt-2">
                Created {result.createdServers} server(s), {result.createdApps} app(s); matched{" "}
                {result.existingServers} existing server(s); skipped {result.skippedApps} app(s); deployed{" "}
                {result.deployedApps}.
              </p>
              {result.warnings.length > 0 && (
                <ul className="mt-2 space-y-1 text-warning">
                  {result.warnings.map((w, i) => <li key={i}>• {w}</li>)}
                </ul>
              )}
              <button onClick={onClose} className="mt-3 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary hover:bg-card-hover cursor-pointer">Close</button>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}