import { useEffect, useRef, useState } from "react";
import {
  X,
  Rocket,
  Globe,
  GitBranch,
  GitFork,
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
import type { SelfHostPanelResponse, Server } from "../types";

const DEFAULT_GIT_REPO_URL = "https://github.com/Vlad-Lukyanenko/Sindri.git";
const DEFAULT_BRANCH = "main";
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

export function resolveInitialSelfHostForm(
  server: Pick<Server, "panelDomain" | "panelRepoUrl" | "panelBranch">,
  browserHostname: string
): { domain: string; gitRepoUrl: string; branch: string } {
  const savedDomain = server.panelDomain?.trim() ?? "";
  const domain = savedDomain || getBrowserDomainFallback(browserHostname);

  const savedRepoUrl = server.panelRepoUrl?.trim() ?? "";
  const gitRepoUrl = savedRepoUrl || DEFAULT_GIT_REPO_URL;

  const savedBranch = server.panelBranch?.trim() ?? "";
  const branch = savedBranch || DEFAULT_BRANCH;

  return { domain, gitRepoUrl, branch };
}

interface SelfHostModalProps {
  servers: Server[];
  initialServerId?: string | null;
  open: boolean;
  onClose: () => void;
  onDeployed: (serverId: string, result: SelfHostPanelResponse) => void;
  onDeploymentError: (message: string) => void;
}

export function SelfHostModal({
  servers,
  initialServerId = null,
  open,
  onClose,
  onDeployed,
  onDeploymentError,
}: SelfHostModalProps) {
  const [targetId, setTargetId] = useState<string | null>(null);
  const [domain, setDomain] = useState("");
  const [gitRepoUrl, setGitRepoUrl] = useState(DEFAULT_GIT_REPO_URL);
  const [branch, setBranch] = useState(DEFAULT_BRANCH);
  const [deploying, setDeploying] = useState(false);
  const [restarting, setRestarting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [errorLogs, setErrorLogs] = useState<string | null>(null);
  const [result, setResult] = useState<SelfHostPanelResponse | null>(null);
  const [showLogs, setShowLogs] = useState(false);
  const pollTimerRef = useRef<number | null>(null);
  const mountedRef = useRef(false);
  const prevOpenRef = useRef(open);
  const lastFormTargetIdRef = useRef<string | null>(null);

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

  // Re-resolve the configuration fields whenever the target server changes.
  useEffect(() => {
    if (!target) return;
    if (lastFormTargetIdRef.current === target.id) return;
    lastFormTargetIdRef.current = target.id;
    const resolved = resolveInitialSelfHostForm(
      target,
      typeof window !== "undefined" ? window.location.hostname : ""
    );
    setDomain(resolved.domain);
    setGitRepoUrl(resolved.gitRepoUrl);
    setBranch(resolved.branch);
  }, [target]);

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
    if (deploying || restarting) return;
    const cleanedDomain = domain
      .trim()
      .replace(/^https?:\/\//i, "")
      .replace(/\/+$/, "");

    if (!cleanedDomain) {
      setError("Panel domain is required (e.g. panel.sindrilab.com).");
      return;
    }

    if (!gitRepoUrl.trim()) {
      setError("Git repository URL is required.");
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
        gitRepoUrl: gitRepoUrl.trim(),
        branch: branch.trim() || DEFAULT_BRANCH,
      });
      if (!mountedRef.current) return;
      setDomain(response.domain);
      setGitRepoUrl(response.gitRepoUrl);
      setBranch(response.branch);
      setResult(response);
      onDeployed(target.id, response);
      if (response.selfRestarting || isSelfTarget) {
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
      if (mountedRef.current) setDeploying(false);
    }
  };

  if (!open) return null;

  const activeLogs = result?.logs ?? errorLogs;
  const busy = deploying || restarting;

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
              Target Server <span className="text-rose-400">*</span>
            </label>
            <select
              id="self-host-target"
              required
              disabled={busy}
              value={target.id}
              onChange={(e) => setTargetId(e.target.value)}
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none disabled:opacity-60"
            >
              {servers.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name} ({s.host})
                </option>
              ))}
            </select>
          </div>

          <div className="rounded-xl border border-subtle bg-elevated/50 px-3.5 py-2.5 text-xs leading-relaxed text-secondary">
            Clones or updates SindriLab in{" "}
            <code className="rounded bg-elevated px-1 py-0.5 font-mono text-[11px] text-primary">
              /opt/sindrilab
            </code>
            , allows Docker bridge SSH in UFW if active, builds{" "}
            <code className="rounded bg-elevated px-1 py-0.5 font-mono text-[11px] text-primary">
              sindrilab-panel
            </code>{" "}
            with persistent SQLite storage, and configures Caddy Auto-HTTPS.
          </div>

          <div>
            <label
              htmlFor="self-host-domain"
              className="mb-1.5 flex items-center gap-1.5 text-xs font-medium text-primary"
            >
              <Globe className="h-3.5 w-3.5 text-accent-text" />
              Panel Domain <span className="text-rose-400">*</span>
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

          <div>
            <label
              htmlFor="self-host-repo"
              className="mb-1.5 flex items-center gap-1.5 text-xs font-medium text-primary"
            >
              <GitFork className="h-3.5 w-3.5 text-accent-text" />
              Git Repository URL <span className="text-rose-400">*</span>
            </label>
            <input
              id="self-host-repo"
              type="text"
              required
              disabled={busy}
              value={gitRepoUrl}
              onChange={(e) => setGitRepoUrl(e.target.value)}
              placeholder={DEFAULT_GIT_REPO_URL}
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder:text-muted focus:border-accent focus:outline-none disabled:opacity-60"
            />
          </div>

          <div>
            <label
              htmlFor="self-host-branch"
              className="mb-1.5 flex items-center gap-1.5 text-xs font-medium text-primary"
            >
              <GitBranch className="h-3.5 w-3.5 text-accent-text" />
              Branch
            </label>
            <input
              id="self-host-branch"
              type="text"
              disabled={busy}
              value={branch}
              onChange={(e) => setBranch(e.target.value)}
              placeholder="main"
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder:text-muted focus:border-accent focus:outline-none disabled:opacity-60"
            />
          </div>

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
            <div className="flex items-start gap-2.5 rounded-xl border border-rose-500/30 bg-rose-500/10 px-3.5 py-3 text-xs text-rose-300">
              <XCircle className="mt-0.5 h-4 w-4 shrink-0 text-rose-400" />
              <div className="min-w-0 flex-1 break-words">
                <div className="font-medium text-rose-200">
                  Deployment failed
                </div>
                <p className="mt-0.5 font-mono text-[11px]">{error}</p>
              </div>
            </div>
          )}

          {result && (
            <div className="space-y-2.5 rounded-xl border border-emerald-500/30 bg-emerald-500/10 px-3.5 py-3 text-xs">
              <div className="flex items-start gap-2.5">
                <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-emerald-400" />
                <div className="min-w-0 flex-1">
                  <div className="font-medium text-emerald-300">
                    {result.action === "updated"
                      ? "SindriLab Panel Updated"
                      : "SindriLab Panel Deployed"}
                  </div>
                  <p className="mt-0.5 text-secondary">
                    {result.message}
                    {result.commitHash && (
                      <span className="ml-1.5 font-mono text-[11px] text-muted">
                        ({result.branch}@{result.commitHash})
                      </span>
                    )}
                  </p>
                </div>
              </div>

              <div className="flex flex-wrap items-center justify-between gap-2 border-t border-emerald-500/20 pt-2.5">
                <a
                  href={result.url}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="inline-flex items-center gap-1.5 rounded-lg bg-emerald-600 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-emerald-500"
                >
                  Open {result.url}
                  <ExternalLink className="h-3.5 w-3.5" />
                </a>

                <span className="inline-flex items-center gap-1 text-[11px] text-emerald-400">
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
              className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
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
                  {result ? "Redeploy / Update" : "Deploy / Update Panel"}
                </>
              )}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
