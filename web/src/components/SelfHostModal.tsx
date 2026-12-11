import { useEffect, useRef, useState } from "react";
import {
  X,
  Rocket,
  Globe,
  Github,
  Loader2,
  CheckCircle2,
  XCircle,
  ExternalLink,
  ChevronDown,
  ChevronUp,
  ShieldCheck,
  Server as ServerIcon,
} from "lucide-react";
import { ApiError, serversApi } from "../api";
import type { PanelSource, SelfHostPanelResponse, Server } from "../types";

const DOMAIN_LABEL_REGEX = /^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$/;
const IPV4_REGEX = /^\d{1,3}(\.\d{1,3}){3}$/;

export function getBrowserDomainFallback(hostname: string): string {
  const normalized = hostname.trim().toLowerCase().replace(/\.$/, "");
  if (!normalized) {
    return "";
  }

  if (normalized === "localhost" || normalized.endsWith(".localhost")) {
    return "";
  }

  if (
    normalized.includes(":") ||
    normalized.startsWith("[") ||
    normalized.endsWith("]")
  ) {
    return "";
  }

  if (IPV4_REGEX.test(normalized)) {
    return "";
  }

  const labels = normalized.split(".");
  if (labels.length < 2) {
    return "";
  }

  if (!labels.every((label) => DOMAIN_LABEL_REGEX.test(label))) {
    return "";
  }

  const tld = labels[labels.length - 1];
  if (/^\d+$/.test(tld) || tld.length < 2) {
    return "";
  }

  return normalized;
}

function repositoryWebUrl(repoUrl: string): string {
  return repoUrl.replace(/^git@([^:]+):\/?/, "https://$1/").replace(/\.git\/?$/, "");
}

function repositoryPath(repoUrl: string): string {
  return repositoryWebUrl(repoUrl).replace(/^https?:\/\/[^/]+\//i, "").replace(/\/$/, "");
}

interface SelfHostModalProps {
  servers: Server[];
  initialServerId?: string | null;
  open: boolean;
  onClose: () => void;
  onDeployed: (serverId: string, result: SelfHostPanelResponse) => void;
  onDeploymentError: (message: string) => void;
  onActivityChanged: () => void;
  onSourceSaved: (serverId: string, source: PanelSource) => void;
}

export function SelfHostModal({
  servers,
  initialServerId = null,
  open,
  onClose,
  onDeployed,
  onDeploymentError,
  onActivityChanged,
  onSourceSaved,
}: SelfHostModalProps) {
  const [targetId, setTargetId] = useState<string | null>(null);
  const [domain, setDomain] = useState("");
  const [repoUrl, setRepoUrl] = useState("");
  const [branch, setBranch] = useState("");
  const [savingSource, setSavingSource] = useState(false);
  const [sourceError, setSourceError] = useState<string | null>(null);
  const [deploying, setDeploying] = useState(false);
  const [restarting, setRestarting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [errorLogs, setErrorLogs] = useState<string | null>(null);
  const [result, setResult] = useState<SelfHostPanelResponse | null>(null);
  const [showLogs, setShowLogs] = useState(false);
  const pollTimerRef = useRef<number | null>(null);
  const mountedRef = useRef(false);
  const prevOpenRef = useRef(open);
  const lastDomainTargetIdRef = useRef<string | null>(null);

  const target = targetId
    ? servers.find((s) => s.id === targetId) ?? servers[0] ?? null
    : servers[0] ?? null;

  // Preselect the deployment target whenever the dialog is (re)opened: prefer
  // the active workspace server, then the last choice, then the first VM.
  useEffect(() => {
    const wasOpen = prevOpenRef.current;
    prevOpenRef.current = open;
    if (!open || wasOpen) return;
    setTargetId((currentId) => {
      if (initialServerId && servers.some((s) => s.id === initialServerId)) {
        return initialServerId;
      }
      if (currentId && servers.some((s) => s.id === currentId)) {
        return currentId;
      }
      return servers[0]?.id ?? null;
    });
  }, [open, initialServerId, servers]);

  useEffect(() => {
    if (!target || lastDomainTargetIdRef.current === target.id) return;
    lastDomainTargetIdRef.current = target.id;
    setDomain(target.panelDomain?.trim() || getBrowserDomainFallback(window.location.hostname));
    setError(null);
    setErrorLogs(null);
    setResult(null);
  }, [target]);

  useEffect(() => {
    setRepoUrl(target?.customRepoUrl ?? "");
    setBranch(target?.customRepoUrl ? target.branch : "");
    setSourceError(null);
  }, [target?.id, target?.customRepoUrl, target?.branch]);

  const saveSource = async (reset: boolean) => {
    if (!target || savingSource || deploying || restarting) return;
    const url = repoUrl.trim();
    if (!reset && !url) {
      setSourceError("Enter a repository URL or reset to the official source.");
      return;
    }

    setSavingSource(true);
    setSourceError(null);
    try {
      const source = await serversApi.savePanelSource(target.id, reset ? null : url, reset ? null : branch.trim());
      setRepoUrl(source.customRepoUrl ?? "");
      setBranch(source.customRepoUrl ? source.branch : "");
      onSourceSaved(target.id, source);
    } catch (err) {
      setSourceError(err instanceof Error ? err.message : "Could not save the panel source.");
    } finally {
      setSavingSource(false);
    }
  };

  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
      if (pollTimerRef.current !== null) {
        window.clearTimeout(pollTimerRef.current);
      }
    };
  }, []);

  useEffect(() => {
    if (!open) return;
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") onClose();
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [open, onClose]);

  const waitForRestartAndReload = (previousBootId: string | null) => {
    setRestarting(true);
    let attempts = 0;
    let sawRestarting = false;
    const maxAttempts = 45;

    const poll = async () => {
      attempts += 1;
      try {
        const res = await fetch("/health", {
          cache: "no-store",
        });
        if (res.ok) {
          let currentBootId: string | null = null;
          try {
            const data = (await res.json()) as { bootId?: string };
            if (typeof data?.bootId === "string" && data.bootId.length > 0) {
              currentBootId = data.bootId;
            }
          } catch {
            // Older health payload without bootId
          }

          const isNewInstance =
            previousBootId && currentBootId
              ? currentBootId !== previousBootId
              : sawRestarting || attempts >= 4;

          if (mountedRef.current && isNewInstance) {
            window.location.reload();
            return;
          }
        } else {
          sawRestarting = true;
        }
      } catch {
        // Container is restarting
        sawRestarting = true;
      }

      if (!mountedRef.current) return;
      if (attempts >= maxAttempts) {
        const message = "The panel is taking longer than expected to come back online. Please refresh the page manually.";
        setRestarting(false);
        setError(message);
        onDeploymentError(message);
        return;
      }

      pollTimerRef.current = window.setTimeout(() => {
        void poll();
      }, 2000);
    };

    // Wait for the detached 2s container swap to begin before polling
    pollTimerRef.current = window.setTimeout(() => {
      void poll();
    }, 2500);
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!target) return;
    if (deploying || restarting || savingSource) return;
    const cleanedDomain = domain
      .trim()
      .replace(/^https?:\/\//i, "")
      .replace(/\/+$/, "");

    if (!cleanedDomain) {
      setError("Panel domain is required (e.g. panel.sindrilab.com).");
      return;
    }

    const isSelfTarget =
      cleanedDomain.toLowerCase() === window.location.hostname.toLowerCase();

    setError(null);
    setErrorLogs(null);
    setResult(null);
    setRestarting(false);
    setDeploying(true);

    let previousBootId: string | null = null;
    try {
      const healthRes = await fetch("/health", { cache: "no-store" });
      if (healthRes.ok) {
        const healthData = (await healthRes.json()) as { bootId?: string };
        if (typeof healthData?.bootId === "string") {
          previousBootId = healthData.bootId;
        }
      }
    } catch {
      // Ignore pre-flight health check errors
    }

    if (!mountedRef.current) return;
    try {
      const response = await serversApi.selfHost(target.id, {
        domain: cleanedDomain,
      });
      if (!mountedRef.current) return;
      setDomain(response.domain);
      setResult(response);
      onDeployed(target.id, response);
      if (response.selfRestarting) {
        waitForRestartAndReload(previousBootId);
      }
    } catch (err) {
      if (!mountedRef.current) return;
      const isProxyRestartDrop =
        isSelfTarget &&
        ((err instanceof ApiError &&
          (err.status === 502 || err.status === 503 || err.status === 504) &&
          !err.logs) ||
          err instanceof TypeError);

      if (isProxyRestartDrop) {
        waitForRestartAndReload(previousBootId);
      } else if (err instanceof ApiError) {
        setError(err.message);
        onDeploymentError(err.message);
        if (err.logs) {
          setErrorLogs(err.logs);
          setShowLogs(true);
        }
      } else {
        const message = err instanceof Error ? err.message : "Failed to deploy SindriLab panel.";
        setError(message);
        onDeploymentError(message);
      }
    } finally {
      if (mountedRef.current) {
        setDeploying(false);
        onActivityChanged();
      }
    }
  };

  if (!open) return null;

  const activeLogs = result?.logs ?? errorLogs;
  const busy = deploying || restarting || savingSource;

  if (!target) {
    return (
      <div className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs">
        <div role="dialog" aria-modal="true" aria-labelledby="self-host-title" className="flex max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-lg flex-col overflow-hidden rounded-2xl border border-subtle bg-card shadow-2xl">
          <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
            <div className="flex items-center gap-2.5">
              <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <Rocket className="h-4 w-4" />
              </div>
              <h2 id="self-host-title" className="text-sm font-semibold text-primary">
                Deploy / Update SindriLab Panel
              </h2>
            </div>
            <button
              type="button"
              onClick={onClose}
              aria-label="Close panel deployment"
              className="rounded-lg p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
            >
              <X className="h-4 w-4" />
            </button>
          </div>
          <div className="px-5 py-6 text-center text-xs leading-relaxed text-secondary">
            No registered VMs yet. Add a server before deploying the SindriLab panel.
          </div>
        </div>
      </div>
    );
  }

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
      onClick={(e) => {
        if (e.target === e.currentTarget) {
          onClose();
        }
      }}
    >
      <div role="dialog" aria-modal="true" aria-labelledby="self-host-title" className="flex max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-lg flex-col overflow-hidden rounded-2xl border border-subtle bg-card shadow-2xl">
        <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
          <div className="flex items-center gap-2.5">
            <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
              <Rocket className="h-4 w-4" />
            </div>
            <div>
              <h2 id="self-host-title" className="text-sm font-semibold text-primary">
                Deploy / Update SindriLab Panel
              </h2>
              <p className="text-xs text-secondary">
                {target.name} ({target.host})
              </p>
            </div>
          </div>

          <button
            type="button"
            onClick={onClose}
            aria-label={busy ? "Hide panel deployment" : "Close panel deployment"}
            className="rounded-lg p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <form
          onSubmit={handleSubmit}
          className="flex-1 space-y-4 overflow-y-auto px-5 py-4"
        >
          <div>
            <label
              htmlFor="self-host-target"
              className="mb-1.5 flex items-center gap-1.5 text-xs font-medium text-primary"
            >
              <ServerIcon className="h-3.5 w-3.5 text-accent-text" />
              Target Server <span className="text-danger">*</span>
            </label>
            <div className="relative">
            <select
              id="self-host-target"
              required
              disabled={busy}
              value={target.id}
              onChange={(e) => setTargetId(e.target.value)}
              className="w-full appearance-none rounded-lg border border-strong bg-input py-2 pl-3 pr-9 text-xs text-primary focus:border-accent focus:outline-none disabled:opacity-60"
            >
              {servers.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name} ({s.host})
                </option>
              ))}
            </select>
            <ChevronDown className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
            </div>
          </div>

          <div className="rounded-xl border border-subtle bg-elevated/50 px-3.5 py-2.5 text-xs leading-relaxed text-secondary">
            Builds the new image before restarting the panel in{" "}
            <code className="rounded bg-elevated px-1 py-0.5 font-mono text-[11px] text-primary">
              /opt/sindrilab
            </code>
            . The deployment uses{" "}
            <code className="rounded bg-elevated px-1 py-0.5 font-mono text-[11px] text-primary">
              sindrilab-panel
            </code>{" "}
            with persistent PostgreSQL storage and Caddy Auto-HTTPS.
          </div>

          <div>
            <label
              htmlFor="self-host-domain"
              className="mb-1.5 flex items-center gap-1.5 text-xs font-medium text-primary"
            >
              <Globe className="h-3.5 w-3.5 text-accent-text" />
              Panel Domain <span className="text-danger">*</span>
            </label>
            <input
              id="self-host-domain"
              type="text"
              required
              disabled={busy}
              value={domain}
              onChange={(e) => setDomain(e.target.value)}
              placeholder="panel.sindrilab.com"
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder:text-muted focus:border-accent focus:outline-none disabled:opacity-60"
            />
            <p className="mt-1 text-[11px] text-muted">
              Point an A record for this domain to{" "}
              <span className="font-mono text-secondary">{target.host}</span>{" "}
              for automatic HTTPS certificate issuance.
            </p>
          </div>

          <div className="flex flex-wrap items-center gap-x-3 gap-y-2 rounded-xl border border-subtle bg-elevated/50 px-3.5 py-2.5 text-xs">
            {target.isOfficialRepo && (
              <a
                href={repositoryWebUrl(target.officialRepoUrl)}
                target="_blank"
                rel="noopener noreferrer"
                aria-label="Open the official repository"
                className="rounded p-1 text-secondary transition hover:bg-card-hover hover:text-primary"
              >
                <Github className="h-4 w-4" />
              </a>
            )}
            <span className={target.isOfficialRepo
              ? "rounded-md bg-success/10 px-2 py-0.5 font-medium text-success"
              : "rounded-md bg-warning/10 px-2 py-0.5 font-medium text-warning"}>
              {target.isOfficialRepo ? "Official" : "Custom Fork"}
            </span>
            <span className="min-w-0 break-all font-mono text-secondary">
              {target.customRepoUrl && `${repositoryPath(target.customRepoUrl)} · `}
              {target.branch}
              {target.currentCommitHash && <span className="text-muted"> @{target.currentCommitHash.slice(0, 7)}</span>}
            </span>
            {!target.isOfficialRepo && (
              <button
                type="button"
                disabled={busy}
                onClick={() => void saveSource(true)}
                className="ml-auto font-medium text-accent-text hover:underline disabled:opacity-50"
              >
                Reset to Official
              </button>
            )}
          </div>

          <details key={target.id} className="group rounded-xl border border-subtle">
            <summary className="flex cursor-pointer list-none items-center justify-between px-3.5 py-2.5 text-xs font-medium text-secondary hover:text-primary">
              Custom Source (Advanced)
              <ChevronDown className="h-3.5 w-3.5 transition-transform group-open:rotate-180" />
            </summary>
            <div className="space-y-3 border-t border-subtle px-3.5 py-3">
              <label className="block space-y-1.5 text-xs font-medium text-primary">
                <span>Repository URL</span>
                <input
                  value={repoUrl}
                  onChange={(e) => setRepoUrl(e.target.value)}
                  onKeyDown={(e) => { if (e.key === "Enter") e.preventDefault(); }}
                  disabled={busy}
                  maxLength={500}
                  placeholder="https://github.com/your-org/Sindri.git"
                  className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder:text-muted focus:border-accent focus:outline-none disabled:opacity-60"
                />
              </label>
              <label className="block space-y-1.5 text-xs font-medium text-primary">
                <span>Branch</span>
                <input
                  value={branch}
                  onChange={(e) => setBranch(e.target.value)}
                  onKeyDown={(e) => { if (e.key === "Enter") e.preventDefault(); }}
                  disabled={busy}
                  maxLength={120}
                  placeholder={target.isOfficialRepo ? target.branch : "main"}
                  className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder:text-muted focus:border-accent focus:outline-none disabled:opacity-60"
                />
              </label>
              <p className="text-[11px] leading-relaxed text-warning">
                Custom forks are not officially supported. Failed builds will not stop the running panel.
              </p>
              <div className="flex flex-wrap items-center gap-3 text-xs">
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => void saveSource(false)}
                  className="rounded-lg border border-strong bg-elevated px-3 py-1.5 font-medium text-primary hover:bg-card-hover disabled:opacity-50"
                >
                  {savingSource ? "Saving…" : "Save Source"}
                </button>
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => void saveSource(true)}
                  className="font-medium text-accent-text hover:underline disabled:opacity-50"
                >
                  Reset to Official
                </button>
              </div>
            </div>
          </details>
          {sourceError && <p role="alert" className="text-xs text-danger">{sourceError}</p>}

          {deploying && (
            <div className="flex items-start gap-2.5 rounded-xl border border-accent/30 bg-accent/10 px-3.5 py-3 text-xs text-accent-text">
              <Loader2 className="mt-0.5 h-4 w-4 shrink-0 animate-spin" />
              <div>
                <div className="font-medium text-primary">
                  Deploying SindriLab Panel on {target.name}...
                </div>
                <p className="mt-0.5 text-[11px] text-secondary">
                  Building the multi-stage Docker image (.NET 10 + React) and
                  configuring Caddy HTTPS. You can hide this window and reopen
                  it from Self-Host Panel to check progress.
                </p>
              </div>
            </div>
          )}

          {restarting && (
            <div className="flex items-start gap-2.5 rounded-xl border border-accent/30 bg-accent/10 px-3.5 py-3 text-xs text-accent-text">
              <Loader2 className="mt-0.5 h-4 w-4 shrink-0 animate-spin" />
              <div>
                <div className="font-medium text-primary">
                  Restarting SindriLab Panel...
                </div>
                <p className="mt-0.5 text-[11px] text-secondary">
                  Waiting for the new container to come online. This page will
                  reload automatically once ready.
                </p>
              </div>
            </div>
          )}

          {error && (
            <div className="flex items-start gap-2.5 rounded-xl border border-danger/30 bg-danger/10 px-3.5 py-3 text-xs text-danger">
              <XCircle className="mt-0.5 h-4 w-4 shrink-0 text-danger" />
              <div className="min-w-0 flex-1 break-words">
                <div className="font-medium text-danger">
                  Deployment failed
                </div>
                <p className="mt-0.5 font-mono text-[11px]">{error}</p>
              </div>
            </div>
          )}

          {result && (
            <div className="space-y-2.5 rounded-xl border border-success/30 bg-success/10 px-3.5 py-3 text-xs">
              <div className="flex items-start gap-2.5">
                <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-success" />
                <div className="min-w-0 flex-1">
                  <div className="font-medium text-success">
                    {result.selfRestarting
                      ? "SindriLab Panel Restart Scheduled"
                      : result.action === "updated"
                      ? "SindriLab Panel Updated"
                      : "SindriLab Panel Deployed"}
                  </div>
                  <p className="mt-0.5 text-secondary">
                    {result.message}
                    {!result.selfRestarting && result.currentCommitHash && (
                      <span className="ml-1.5 font-mono text-[11px] text-muted">
                        ({result.branch}@{result.currentCommitHash})
                      </span>
                    )}
                  </p>
                </div>
              </div>

              <div className="flex flex-wrap items-center justify-between gap-2 border-t border-success/20 pt-2.5">
                <a
                  href={result.url}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="inline-flex items-center gap-1.5 rounded-lg border border-success/30 bg-success/10 px-3 py-1.5 text-xs font-medium text-success transition hover:bg-success/20"
                >
                  Open {result.url}
                  <ExternalLink className="h-3.5 w-3.5" />
                </a>

                <span className="inline-flex items-center gap-1 text-[11px] text-success">
                  <ShieldCheck className="h-3.5 w-3.5" />
                  Core · Protected
                </span>
              </div>
            </div>
          )}

          {activeLogs && (
            <div className="rounded-xl border border-subtle bg-elevated/40">
              <button
                type="button"
                onClick={() => setShowLogs((prev) => !prev)}
                className="flex w-full items-center justify-between px-3 py-2 text-xs font-medium text-secondary transition hover:text-primary cursor-pointer"
              >
                <span>Deployment Output Log</span>
                {showLogs ? (
                  <ChevronUp className="h-3.5 w-3.5" />
                ) : (
                  <ChevronDown className="h-3.5 w-3.5" />
                )}
              </button>
              {showLogs && (
                <pre className="max-h-56 overflow-auto border-t border-code-border bg-code p-3 font-mono text-[11px] leading-relaxed text-code-text">
                  {activeLogs}
                </pre>
              )}
            </div>
          )}

          <div className="flex items-center justify-end gap-2 border-t border-subtle pt-4">
            <button
              type="button"
              onClick={onClose}
              className="rounded-lg border border-strong bg-elevated px-4 py-2 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
            >
              {busy ? "Hide" : result ? "Close" : "Cancel"}
            </button>
            <button
              type="submit"
              disabled={busy}
              className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-accent-foreground transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
            >
              {deploying ? (
                <>
                  <Loader2 className="h-3.5 w-3.5 animate-spin" />
                  Deploying...
                </>
              ) : restarting ? (
                <>
                  <Loader2 className="h-3.5 w-3.5 animate-spin" />
                  Restarting...
                </>
              ) : (
                <>
                  <Rocket className="h-3.5 w-3.5" />
                  {target.panelDomain ? "Redeploy / Update" : "Deploy Panel"}
                </>
              )}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
