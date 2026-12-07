import { useEffect, useState } from "react";
import { X, KeyRound, Copy, Check, Eye, EyeOff, ExternalLink, Loader2 } from "lucide-react";
import { servicesApi } from "../api";
import type { ConnectionEntry, DeployedService, ServiceConnectionInfo } from "../types";

interface ConnectionInfoModalProps {
  serverId: string;
  service: DeployedService;
  onClose: () => void;
}

function EntryRow({ entry }: { entry: ConnectionEntry }) {
  const [copied, setCopied] = useState(false);
  const [revealed, setRevealed] = useState(!entry.isSecret);

  const handleCopy = async () => {
    try {
      await navigator.clipboard.writeText(entry.value);
      setCopied(true);
      setTimeout(() => setCopied(false), 1500);
    } catch {
      // ignore clipboard errors
    }
  };

  return (
    <div className="rounded-lg border border-slate-800 bg-slate-950/70 p-3">
      <div className="mb-1.5 flex items-center justify-between gap-2">
        <span className="text-[11px] font-medium text-slate-400">{entry.label}</span>
        <div className="flex items-center gap-1.5">
          {entry.isSecret && (
            <button
              type="button"
              onClick={() => setRevealed((v) => !v)}
              className="rounded p-1 text-slate-400 hover:bg-slate-800 hover:text-slate-200 cursor-pointer"
              title={revealed ? "Hide" : "Reveal"}
            >
              {revealed ? <EyeOff className="h-3.5 w-3.5" /> : <Eye className="h-3.5 w-3.5" />}
            </button>
          )}
          {entry.isUrl && (
            <a
              href={entry.value}
              target="_blank"
              rel="noreferrer"
              className="inline-flex items-center gap-1 rounded bg-slate-800 px-2 py-1 text-[11px] font-medium text-sky-400 hover:bg-slate-700"
            >
              Open
              <ExternalLink className="h-3 w-3" />
            </a>
          )}
          <button
            type="button"
            onClick={() => void handleCopy()}
            className={`inline-flex items-center gap-1 rounded px-2 py-1 text-[11px] font-medium transition cursor-pointer ${
              copied
                ? "bg-emerald-500/20 text-emerald-300"
                : "bg-slate-800 text-slate-300 hover:bg-slate-700"
            }`}
          >
            {copied ? <Check className="h-3 w-3" /> : <Copy className="h-3 w-3" />}
            {copied ? "Copied" : "Copy"}
          </button>
        </div>
      </div>

      <div className="break-all font-mono text-xs text-slate-100">
        {revealed ? entry.value : "••••••••••••••••••••••••"}
      </div>
    </div>
  );
}

export function ConnectionInfoModal({
  serverId,
  service,
  onClose,
}: ConnectionInfoModalProps) {
  const [info, setInfo] = useState<ServiceConnectionInfo | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    setLoading(true);
    setError(null);

    servicesApi
      .getConnection(serverId, service.id)
      .then((data) => {
        if (active) setInfo(data);
      })
      .catch((err) => {
        if (active) {
          setError(err instanceof Error ? err.message : "Failed to load connection info.");
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [serverId, service.id]);

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs">
      <div className="flex max-h-[85vh] w-full max-w-xl flex-col overflow-hidden rounded-xl border border-slate-800 bg-slate-900 shadow-2xl">
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4">
          <div className="flex items-center gap-2.5">
            <KeyRound className="h-4 w-4 text-indigo-400" />
            <div>
              <h2 className="text-base font-semibold text-slate-100">
                Connection Info — {service.instanceName}
              </h2>
              <p className="text-xs text-slate-400">{service.serviceName}</p>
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

        <div className="flex-1 space-y-5 overflow-y-auto p-5">
          {loading ? (
            <div className="flex items-center justify-center gap-2 py-10 text-sm text-slate-400">
              <Loader2 className="h-4 w-4 animate-spin text-indigo-400" />
              Decrypting connection details...
            </div>
          ) : error ? (
            <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 p-3 text-xs text-rose-300">
              {error}
            </div>
          ) : info ? (
            <>
              {info.connectionStrings.length > 0 && (
                <section className="space-y-2">
                  <h3 className="text-[11px] font-semibold uppercase tracking-wider text-slate-400">
                    Connection Strings
                  </h3>
                  {info.connectionStrings.map((entry, idx) => (
                    <EntryRow key={`cs-${idx}`} entry={entry} />
                  ))}
                </section>
              )}

              {info.urls.length > 0 && (
                <section className="space-y-2">
                  <h3 className="text-[11px] font-semibold uppercase tracking-wider text-slate-400">
                    Web UI & Endpoints
                  </h3>
                  {info.urls.map((entry, idx) => (
                    <EntryRow key={`url-${idx}`} entry={entry} />
                  ))}
                </section>
              )}

              {info.credentials.length > 0 && (
                <section className="space-y-2">
                  <h3 className="text-[11px] font-semibold uppercase tracking-wider text-slate-400">
                    Credentials
                  </h3>
                  <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
                    {info.credentials.map((entry, idx) => (
                      <EntryRow key={`cred-${idx}`} entry={entry} />
                    ))}
                  </div>
                </section>
              )}
            </>
          ) : null}
        </div>

        <div className="flex justify-end border-t border-slate-800 px-5 py-3">
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg border border-slate-700 px-4 py-1.5 text-xs font-medium text-slate-300 hover:bg-slate-800 cursor-pointer"
          >
            Close
          </button>
        </div>
      </div>
    </div>
  );
}
