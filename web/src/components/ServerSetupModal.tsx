import { useCallback, useEffect, useRef, useState } from "react";
import {
  X,
  ShieldCheck,
  ShieldAlert,
  RefreshCw,
  CheckCircle2,
  Circle,
  CircleMinus,
  XCircle,
  AlertTriangle,
  Loader2,
  HardDrive,
  KeyRound,
  Flame,
  Ban,
  Lock,
  Trash2,
  Container,
  Globe,
  ListChecks,
} from "lucide-react";
import { serversApi } from "../api";
import {
  OsCompatibilityNotice,
  UNSUPPORTED_OS_MESSAGE,
  isOsUnsupported,
  isOsUntested,
} from "./OsCompatibilityBadge";
import type {
  Server,
  ServerHardeningAudit,
  ServerInitEvent,
  ServerInitStep,
} from "../types";

interface ServerSetupModalProps {
  server: Server;
  initialAudit: ServerHardeningAudit | null;
  initialExpandSetup: boolean;
  onClose: () => void;
  onAuditUpdated: (audit: ServerHardeningAudit) => void;
  onMetricsRefresh: () => void;
  onSetupSettled: () => void;
  onRequestUninstallDocker: () => void;
}

type ActionKey = "swap" | "ssh" | "ufw" | "fail2ban";

const baseSetupSteps: [ServerInitStep, string][] = [
  ["docker", "Docker Engine"],
  ["swap", "Swap Memory"],
  ["ufw", "UFW Firewall"],
  ["caddy", "Caddy HTTPS Proxy"],
];

const stepStatuses = {
  pending: { label: "Pending", icon: Circle, style: "text-secondary" },
  running: {
    label: "Running",
    icon: Loader2,
    style: "text-accent-text motion-safe:animate-spin",
  },
  completed: { label: "Done", icon: CheckCircle2, style: "text-success" },
  skipped: { label: "Skipped", icon: CircleMinus, style: "text-secondary" },
  failed: { label: "Failed", icon: XCircle, style: "text-danger" },
};

function formatBytes(bytes: number): string {
  if (bytes <= 0) return "0 B";
  const units = ["B", "KB", "MB", "GB", "TB"];
  let value = bytes;
  let idx = 0;
  while (value >= 1024 && idx < units.length - 1) {
    value /= 1024;
    idx++;
  }
  return `${value >= 100 ? value.toFixed(0) : value.toFixed(1)} ${units[idx]}`;
}

export function ServerSetupModal({
  server,
  initialAudit,
  initialExpandSetup,
  onClose,
  onAuditUpdated,
  onMetricsRefresh,
  onSetupSettled,
  onRequestUninstallDocker,
}: ServerSetupModalProps) {
  const [audit, setAudit] = useState<ServerHardeningAudit | null>(initialAudit);
  const [loading, setLoading] = useState(!initialAudit);
  const [rechecking, setRechecking] = useState(false);
  const [runningAction, setRunningAction] = useState<ActionKey | null>(null);
  const [confirmingAction, setConfirmingAction] = useState<"ssh" | "ufw" | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [successMessage, setSuccessMessage] = useState<string | null>(null);

  const [setupPanelOpen, setSetupPanelOpen] = useState(initialExpandSetup);
  const [setupRunning, setSetupRunning] = useState(false);
  const [setupProgress, setSetupProgress] = useState<
    Partial<Record<ServerInitStep, ServerInitEvent>>
  >({});
  const [setupResult, setSetupResult] = useState<{
    failed: boolean;
    message: string;
  } | null>(null);
  const setupRequest = useRef<AbortController | null>(null);

  const onAuditUpdatedRef = useRef(onAuditUpdated);
  onAuditUpdatedRef.current = onAuditUpdated;
  const onSetupSettledRef = useRef(onSetupSettled);
  onSetupSettledRef.current = onSetupSettled;

  const isServerInitialized = server.dockerInstalled && server.caddyEnabled;
  const osUnsupported = isOsUnsupported(server.osCompatibility);

  const runAudit = useCallback(
    async (isManual = false) => {
      if (isManual) {
        setRechecking(true);
      } else {
        setLoading(true);
      }
      setError(null);

      try {
        const data = await serversApi.getHardeningAudit(server.id);
        setAudit(data);
        onAuditUpdatedRef.current(data);
      } catch (err) {
        setError(err instanceof Error ? err.message : "Failed to run security audit.");
      } finally {
        setLoading(false);
        setRechecking(false);
      }
    },
    [server.id]
  );

  useEffect(() => {
    void runAudit(Boolean(initialAudit));
  }, [runAudit]);

  // Abort any in-flight base setup stream when the component unmounts.
  useEffect(() => {
    return () => setupRequest.current?.abort();
  }, []);

  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape" && !runningAction && !setupRunning) {
        onClose();
      }
    };
    document.addEventListener("keydown", handleKeyDown);
    return () => document.removeEventListener("keydown", handleKeyDown);
  }, [onClose, runningAction, setupRunning]);

  const runSetup = async () => {
    if (setupRunning || osUnsupported) return;

    setupRequest.current?.abort();
    const controller = new AbortController();
    setupRequest.current = controller;
    setSetupProgress({});
    setSetupResult(null);
    setSetupRunning(true);
    setError(null);
    setSuccessMessage(null);

    let activeStep: ServerInitStep | undefined;
    try {
      const entry = await serversApi.init(
        server.id,
        (event) => {
          if (event.step === "result") return;

          const step = event.step;
          if (event.state === "running") activeStep = step;
          else if (activeStep === step) activeStep = undefined;
          setSetupProgress((current) => ({ ...current, [step]: event }));
        },
        controller.signal
      );
      setSetupResult({ failed: entry.state === "failed", message: entry.message });
    } catch (err) {
      if (controller.signal.aborted) return;

      const message =
        err instanceof Error ? err.message : "Server setup was interrupted.";
      const step = activeStep;
      if (step) {
        setSetupProgress((current) => ({
          ...current,
          [step]: { step, state: "failed", message },
        }));
      }
      setSetupResult({
        failed: true,
        message: step
          ? "Server setup was interrupted. You can run Base Setup again."
          : message,
      });
    } finally {
      if (!controller.signal.aborted) {
        setSetupRunning(false);
        onSetupSettledRef.current();
        // Refresh live diagnostics so every status card reflects the new state.
        await runAudit(true);
      }
    }
  };

  const executeAction = async (action: ActionKey) => {
    setConfirmingAction(null);
    setRunningAction(action);
    setError(null);
    setSuccessMessage(null);

    try {
      const res =
        action === "swap"
          ? await serversApi.createSwap(server.id, 2)
          : action === "ssh"
            ? await serversApi.disableSshPasswordAuth(server.id)
            : action === "ufw"
              ? await serversApi.enableUfw(server.id)
              : await serversApi.installFail2ban(server.id);

      setAudit(res.audit);
      onAuditUpdated(res.audit);
      setSuccessMessage(res.message);
      onMetricsRefresh();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Action failed.");
    } finally {
      setRunningAction(null);
    }
  };

  const allOk =
    server.dockerInstalled &&
    server.caddyEnabled &&
    audit !== null &&
    audit.warningsCount === 0;
  const busy = loading || rechecking || runningAction !== null || setupRunning;

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs">
      <div className="flex max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-2xl flex-col overflow-hidden rounded-xl border border-subtle bg-card shadow-2xl">
        {/* Header */}
        <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
          <div className="flex min-w-0 items-center gap-2.5">
            {allOk ? (
              <ShieldCheck className="h-5 w-5 shrink-0 text-emerald-400" />
            ) : (
              <ShieldAlert className="h-5 w-5 shrink-0 text-amber-400" />
            )}
            <div className="min-w-0">
              <h2 className="text-base font-semibold text-primary">
                Server Setup &amp; Health
              </h2>
              <p className="truncate text-xs text-secondary">
                {server.name} ·{" "}
                <span className="font-mono text-secondary">
                  {server.username}@{server.host}:{server.port}
                </span>
              </p>
            </div>
          </div>

          <div className="flex shrink-0 items-center gap-2">
            <button
              type="button"
              onClick={() => void runAudit(true)}
              disabled={busy}
              className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
            >
              <RefreshCw className={`h-3.5 w-3.5 ${rechecking ? "animate-spin" : ""}`} />
              Re-check
            </button>
            <button
              type="button"
              onClick={() => setSetupPanelOpen((open) => !open)}
              disabled={(busy && !setupPanelOpen) || osUnsupported}
              title={
                osUnsupported
                  ? UNSUPPORTED_OS_MESSAGE
                  : isServerInitialized
                  ? "Re-run the base setup steps (Docker, Swap, UFW, Caddy)"
                  : "Run the base setup steps (Docker, Swap, UFW, Caddy)"
              }
              className="inline-flex min-h-[30px] items-center gap-1.5 rounded-lg border border-accent/40 bg-accent/15 px-3 py-1.5 text-xs font-medium text-accent-text transition hover:bg-accent/25 disabled:opacity-50 cursor-pointer"
            >
              <ListChecks className="h-3.5 w-3.5" />
              {setupPanelOpen
                ? "Hide Base Setup"
                : isServerInitialized
                  ? "Re-run Base Setup"
                  : "Run Base Setup"}
            </button>
            <button
              type="button"
              onClick={onClose}
              disabled={runningAction !== null || setupRunning}
              className="rounded-lg p-1.5 text-secondary hover:bg-elevated hover:text-primary disabled:opacity-50 cursor-pointer"
            >
              <X className="h-4 w-4" />
            </button>
          </div>
        </div>

        {/* Body */}
        <div className="flex-1 space-y-3 overflow-y-auto p-5">
          {successMessage && (
            <div className="flex items-center gap-2 rounded-lg border border-emerald-500/30 bg-emerald-500/10 px-3.5 py-2.5 text-xs text-emerald-300">
              <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-400" />
              <span>{successMessage}</span>
            </div>
          )}

          {error && (
            <div className="flex items-start gap-2 rounded-lg border border-rose-500/40 bg-rose-500/10 px-3.5 py-2.5 text-xs text-rose-300">
              <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0 text-rose-400" />
              <span className="break-words">{error}</span>
            </div>
          )}

          {(isOsUntested(server.osCompatibility) || osUnsupported) && (
            <OsCompatibilityNotice osInfo={server.osInfo} value={server.osCompatibility} />
          )}

          {setupPanelOpen && (
            <div className="rounded-xl border border-accent/30 bg-app/60 p-4">
              <div className="flex flex-wrap items-center justify-between gap-3">
                <div className="flex items-center gap-2.5">
                  <ListChecks className="h-4 w-4 shrink-0 text-accent-text" />
                  <h3 className="text-sm font-semibold text-primary">Base Setup</h3>
                </div>
                <button
                  type="button"
                  onClick={() => void runSetup()}
                  disabled={setupRunning || osUnsupported}
                  title={osUnsupported ? UNSUPPORTED_OS_MESSAGE : undefined}
                  className="inline-flex items-center gap-1.5 rounded-lg border border-accent/40 bg-accent/15 px-3 py-1.5 text-xs font-medium text-accent-text transition hover:bg-accent/25 disabled:opacity-50 cursor-pointer"
                >
                  {setupRunning && (
                    <Loader2 className="h-3.5 w-3.5 motion-safe:animate-spin" />
                  )}
                  {setupRunning
                    ? "Setting up…"
                    : setupResult || Object.keys(setupProgress).length > 0
                      ? "Run again"
                      : "Start Base Setup"}
                </button>
              </div>

              {!setupRunning && !setupResult && Object.keys(setupProgress).length === 0 && (
                <p className="mt-2 text-xs text-secondary">
                  Runs Docker Engine, Swap Memory, UFW Firewall, and Caddy HTTPS Proxy.
                  UFW allows SSH, HTTP, and HTTPS first to prevent lockout.
                </p>
              )}

              {isServerInitialized && (
                <div className="mt-2 rounded-lg border border-sky-500/30 bg-sky-500/10 p-2.5 text-xs text-secondary">
                  Server is already configured (Docker &amp; HTTPS Proxy active). Re-running
                  setup safely re-verifies components without affecting running apps.
                </div>
              )}

              <ol aria-label="Base setup progress" aria-live="polite" className="mt-3 space-y-2">
                {baseSetupSteps.map(([step, label]) => {
                  const entry = setupProgress[step];
                  const status = stepStatuses[entry?.state ?? "pending"];
                  const Icon = status.icon;

                  return (
                    <li
                      key={step}
                      className="flex items-start gap-2.5 rounded-lg border border-subtle bg-elevated/50 px-3 py-2.5"
                    >
                      <Icon
                        aria-hidden="true"
                        className={`mt-0.5 h-4 w-4 shrink-0 ${status.style}`}
                      />
                      <div className="min-w-0 flex-1">
                        <div className="flex flex-wrap items-baseline justify-between gap-x-3 text-xs">
                          <span className="font-semibold">{label}</span>
                          <span className="text-secondary">{status.label}</span>
                        </div>
                        {entry && entry.state !== "pending" && (
                          <p className="mt-1 whitespace-pre-wrap break-words text-xs text-secondary">
                            {entry.message}
                          </p>
                        )}
                      </div>
                    </li>
                  );
                })}
              </ol>

              {setupResult && (
                <p
                  role="status"
                  className={`mt-3 text-sm ${setupResult.failed ? "text-danger" : "text-success"}`}
                >
                  {setupResult.message}
                </p>
              )}
            </div>
          )}

          {/* 1. Docker Engine */}
          <div className="rounded-xl border border-subtle bg-app/60 p-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex items-start gap-3">
                <div
                  className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg ${
                    server.dockerInstalled
                      ? "bg-emerald-500/15 text-emerald-400"
                      : "bg-amber-500/15 text-amber-400"
                  }`}
                >
                  <Container className="h-4 w-4" />
                </div>
                <div>
                  <div className="flex items-center gap-2">
                    <h3 className="text-sm font-medium text-primary">Docker Engine</h3>
                    {server.dockerInstalled ? (
                      <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                    ) : (
                      <AlertTriangle className="h-4 w-4 text-amber-400" />
                    )}
                  </div>
                  <p className="mt-0.5 text-xs text-secondary">
                    {server.dockerInstalled
                      ? "Docker is installed and reachable over SSH."
                      : "Docker is not installed. Run Base Setup to install it."}
                  </p>
                </div>
              </div>
              <span className="rounded-full bg-elevated px-2.5 py-0.5 text-[11px] font-medium text-secondary">
                {server.dockerInstalled ? "Installed" : "Not installed"}
              </span>
            </div>
          </div>

          {/* 2. Caddy HTTPS Proxy */}
          <div className="rounded-xl border border-subtle bg-app/60 p-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex items-start gap-3">
                <div
                  className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg ${
                    server.caddyEnabled
                      ? "bg-emerald-500/15 text-emerald-400"
                      : "bg-amber-500/15 text-amber-400"
                  }`}
                >
                  <Globe className="h-4 w-4" />
                </div>
                <div>
                  <div className="flex items-center gap-2">
                    <h3 className="text-sm font-medium text-primary">
                      Caddy HTTPS Proxy
                    </h3>
                    {server.caddyEnabled ? (
                      <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                    ) : (
                      <AlertTriangle className="h-4 w-4 text-amber-400" />
                    )}
                  </div>
                  <p className="mt-0.5 text-xs text-secondary">
                    {server.caddyEnabled
                      ? "Auto-HTTPS reverse proxy is active on ports 80/443."
                      : "HTTPS proxy is not configured yet."}
                  </p>
                </div>
              </div>
              <span className="rounded-full bg-elevated px-2.5 py-0.5 text-[11px] font-medium text-secondary">
                {server.caddyEnabled ? "Active" : "Not configured"}
              </span>
            </div>
          </div>

          {loading && !audit ? (
            <div className="flex items-center justify-center gap-2.5 py-14 text-sm text-secondary">
              <Loader2 className="h-4 w-4 animate-spin text-accent-text" />
              Running security &amp; swap audit over SSH...
            </div>
          ) : audit ? (
            <>
              {/* 3. Swap Memory */}
              <div className="rounded-xl border border-subtle bg-app/60 p-4">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div className="flex items-start gap-3">
                    <div
                      className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg ${
                        audit.swap.status === "ok"
                          ? "bg-emerald-500/15 text-emerald-400"
                          : "bg-amber-500/15 text-amber-400"
                      }`}
                    >
                      <HardDrive className="h-4 w-4" />
                    </div>
                    <div>
                      <div className="flex items-center gap-2">
                        <h3 className="text-sm font-medium text-primary">Swap Memory</h3>
                        {audit.swap.status === "ok" ? (
                          <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                        ) : (
                          <AlertTriangle className="h-4 w-4 text-amber-400" />
                        )}
                      </div>
                      <p className="mt-0.5 text-xs text-secondary">
                        {audit.swap.details} ·{" "}
                        <span className="text-muted">
                          {formatBytes(audit.swap.diskAvailableBytes)} free on /
                        </span>
                      </p>
                      {audit.swap.blockedReason && (
                        <p className="mt-1 text-[11px] text-amber-300/90">
                          {audit.swap.blockedReason}
                        </p>
                      )}
                    </div>
                  </div>

                  {audit.swap.status !== "ok" ? (
                    <button
                      type="button"
                      onClick={() => void executeAction("swap")}
                      disabled={busy || !audit.swap.canAutoFix}
                      title={audit.swap.blockedReason ?? "Create 2GB /swapfile with vm.swappiness=10"}
                      className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-3 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
                    >
                      {runningAction === "swap" && (
                        <Loader2 className="h-3.5 w-3.5 animate-spin" />
                      )}
                      {runningAction === "swap" ? "Creating Swap..." : "Create 2GB Swap"}
                    </button>
                  ) : (
                    <span className="rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-[11px] font-medium text-emerald-400">
                      Configured
                    </span>
                  )}
                </div>
              </div>

              {/* 4. SSH Key-Only Access */}
              <div className="rounded-xl border border-subtle bg-app/60 p-4">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div className="flex items-start gap-3">
                    <div
                      className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg ${
                        audit.sshPasswordAuth.status === "ok"
                          ? "bg-emerald-500/15 text-emerald-400"
                          : "bg-amber-500/15 text-amber-400"
                      }`}
                    >
                      <KeyRound className="h-4 w-4" />
                    </div>
                    <div>
                      <div className="flex items-center gap-2">
                        <h3 className="text-sm font-medium text-primary">
                          SSH Key-Only Access
                        </h3>
                        {audit.sshPasswordAuth.status === "ok" ? (
                          <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                        ) : (
                          <AlertTriangle className="h-4 w-4 text-amber-400" />
                        )}
                      </div>
                      <p className="mt-0.5 text-xs text-secondary">
                        {audit.sshPasswordAuth.details} ·{" "}
                        <span className="text-muted">
                          authorized_keys:{" "}
                          {audit.sshPasswordAuth.hasAuthorizedKeys ? "present" : "missing/empty"}
                        </span>
                      </p>
                      {audit.sshPasswordAuth.blockedReason && (
                        <p className="mt-1 inline-flex items-center gap-1 text-[11px] text-rose-300">
                          <Lock className="h-3 w-3 shrink-0" />
                          {audit.sshPasswordAuth.blockedReason}
                        </p>
                      )}
                    </div>
                  </div>

                  {audit.sshPasswordAuth.status !== "ok" ? (
                    <button
                      type="button"
                      onClick={() =>
                        setConfirmingAction((prev) => (prev === "ssh" ? null : "ssh"))
                      }
                      disabled={busy || !audit.sshPasswordAuth.canAutoFix}
                      title={
                        audit.sshPasswordAuth.blockedReason ??
                        "Disable SSH password login via /etc/ssh/sshd_config.d/00-sindri-hardening.conf"
                      }
                      className="inline-flex items-center gap-1.5 rounded-lg bg-amber-600/90 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-amber-500 disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
                    >
                      {runningAction === "ssh" && (
                        <Loader2 className="h-3.5 w-3.5 animate-spin" />
                      )}
                      {runningAction === "ssh" ? "Applying..." : "Disable Password Auth"}
                    </button>
                  ) : (
                    <span className="rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-[11px] font-medium text-emerald-400">
                      Protected
                    </span>
                  )}
                </div>

                {confirmingAction === "ssh" && (
                  <div className="mt-3 flex flex-wrap items-center justify-between gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2.5 text-xs text-amber-200">
                    <span>
                      Disable SSH password login? SindriLab verified your SSH key and{" "}
                      <code className="font-mono text-amber-100">~/.ssh/authorized_keys</code>, and will validate{" "}
                      <code className="font-mono text-amber-100">sshd -t</code> before reloading.
                    </span>
                    <div className="flex items-center gap-2">
                      <button
                        type="button"
                        onClick={() => setConfirmingAction(null)}
                        className="rounded-md border border-strong bg-elevated px-2.5 py-1 text-xs text-secondary hover:bg-card-hover cursor-pointer"
                      >
                        Cancel
                      </button>
                      <button
                        type="button"
                        onClick={() => void executeAction("ssh")}
                        className="rounded-md bg-amber-600 px-2.5 py-1 text-xs font-medium text-white hover:bg-amber-500 cursor-pointer"
                      >
                        Confirm
                      </button>
                    </div>
                  </div>
                )}
              </div>

              {/* 5. UFW Firewall */}
              <div className="rounded-xl border border-subtle bg-app/60 p-4">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div className="flex items-start gap-3">
                    <div
                      className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg ${
                        audit.ufw.status === "ok"
                          ? "bg-emerald-500/15 text-emerald-400"
                          : "bg-amber-500/15 text-amber-400"
                      }`}
                    >
                      <Flame className="h-4 w-4" />
                    </div>
                    <div>
                      <div className="flex items-center gap-2">
                        <h3 className="text-sm font-medium text-primary">UFW Firewall</h3>
                        {audit.ufw.status === "ok" ? (
                          <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                        ) : (
                          <AlertTriangle className="h-4 w-4 text-amber-400" />
                        )}
                      </div>
                      <p className="mt-0.5 text-xs text-secondary">{audit.ufw.details}</p>
                    </div>
                  </div>

                  {audit.ufw.status !== "ok" ? (
                    <button
                      type="button"
                      onClick={() =>
                        setConfirmingAction((prev) => (prev === "ufw" ? null : "ufw"))
                      }
                      disabled={busy || !audit.ufw.canAutoFix}
                      className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-3 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
                    >
                      {runningAction === "ufw" && (
                        <Loader2 className="h-3.5 w-3.5 animate-spin" />
                      )}
                      {runningAction === "ufw"
                        ? "Enabling UFW..."
                        : `Enable UFW (${audit.ufw.sshPort}, 80, 443)`}
                    </button>
                  ) : (
                    <span className="rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-[11px] font-medium text-emerald-400">
                      Active
                    </span>
                  )}
                </div>

                {audit.ufw.rules.length > 0 && (
                  <div className="mt-3 flex flex-wrap gap-1.5 pl-11">
                    {audit.ufw.rules.map((rule, idx) => (
                      <span
                        key={`${rule}-${idx}`}
                        className="rounded-md border border-subtle bg-card px-2 py-0.5 font-mono text-[11px] text-secondary"
                      >
                        {rule}
                      </span>
                    ))}
                  </div>
                )}

                {confirmingAction === "ufw" && (
                  <div className="mt-3 flex flex-wrap items-center justify-between gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2.5 text-xs text-amber-200">
                    <span>
                      Enable UFW with default deny incoming? Ports{" "}
                      <code className="font-mono text-amber-100">{audit.ufw.sshPort}/tcp</code> (SSH),{" "}
                      <code className="font-mono text-amber-100">80/tcp</code>, and{" "}
                      <code className="font-mono text-amber-100">443/tcp</code> will be allowed first to prevent lockout.
                    </span>
                    <div className="flex items-center gap-2">
                      <button
                        type="button"
                        onClick={() => setConfirmingAction(null)}
                        className="rounded-md border border-strong bg-elevated px-2.5 py-1 text-xs text-secondary hover:bg-card-hover cursor-pointer"
                      >
                        Cancel
                      </button>
                      <button
                        type="button"
                        onClick={() => void executeAction("ufw")}
                        className="rounded-md bg-accent px-2.5 py-1 text-xs font-medium text-white hover:bg-accent-hover cursor-pointer"
                      >
                        Confirm
                      </button>
                    </div>
                  </div>
                )}
              </div>

              {/* 6. Fail2ban */}
              <div className="rounded-xl border border-subtle bg-app/60 p-4">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div className="flex items-start gap-3">
                    <div
                      className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg ${
                        audit.fail2ban.status === "ok"
                          ? "bg-emerald-500/15 text-emerald-400"
                          : "bg-amber-500/15 text-amber-400"
                      }`}
                    >
                      <Ban className="h-4 w-4" />
                    </div>
                    <div>
                      <div className="flex items-center gap-2">
                        <h3 className="text-sm font-medium text-primary">
                          Fail2ban Intrusion Prevention
                        </h3>
                        {audit.fail2ban.status === "ok" ? (
                          <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                        ) : (
                          <AlertTriangle className="h-4 w-4 text-amber-400" />
                        )}
                      </div>
                      <p className="mt-0.5 text-xs text-secondary">{audit.fail2ban.details}</p>
                    </div>
                  </div>

                  {audit.fail2ban.status !== "ok" ? (
                    <button
                      type="button"
                      onClick={() => void executeAction("fail2ban")}
                      disabled={busy || !audit.fail2ban.canAutoFix}
                      className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-3 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
                    >
                      {runningAction === "fail2ban" && (
                        <Loader2 className="h-3.5 w-3.5 animate-spin" />
                      )}
                      {runningAction === "fail2ban" ? "Installing..." : "Install Fail2ban"}
                    </button>
                  ) : (
                    <span className="rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-[11px] font-medium text-emerald-400">
                      Active
                    </span>
                  )}
                </div>
              </div>
            </>
          ) : null}

          {/* Danger Zone */}
          <div className="rounded-xl border border-rose-500/30 bg-rose-950/15 p-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex items-start gap-3">
                <div className="mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-rose-500/15 text-rose-400">
                  <Trash2 className="h-4 w-4" />
                </div>
                <div>
                  <div className="flex flex-wrap items-center gap-2">
                    <h3 className="text-sm font-medium text-rose-300">
                      Danger Zone — Fresh Start
                    </h3>
                    {!server.dockerInstalled && (
                      <span className="rounded-full bg-elevated px-2.5 py-0.5 text-[11px] font-medium text-secondary">
                        Docker is not installed
                      </span>
                    )}
                  </div>
                  <p className="mt-0.5 text-xs text-secondary">
                    Uninstall Docker Engine, stop and delete all containers, images,
                    volumes, and reset this VM in SindriLab.
                  </p>
                </div>
              </div>

              <button
                type="button"
                onClick={onRequestUninstallDocker}
                disabled={busy || !server.dockerInstalled}
                title={
                  server.dockerInstalled
                    ? "Uninstall Docker from this server"
                    : "Docker is not installed on this server"
                }
                className="inline-flex items-center gap-1.5 rounded-lg border border-rose-500/40 bg-rose-600/90 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-rose-500 disabled:cursor-not-allowed disabled:opacity-40 cursor-pointer"
              >
                <Trash2 className="h-3.5 w-3.5" />
                Uninstall Docker
              </button>
            </div>
          </div>
        </div>

        {/* Footer */}
        <div className="flex items-center justify-between border-t border-subtle px-5 py-3">
          <span className="text-[11px] text-muted">
            {audit
              ? `Last checked ${new Date(audit.checkedAt).toLocaleTimeString()}`
              : "Live SSH security audit"}
          </span>
          <button
            type="button"
            onClick={onClose}
            disabled={runningAction !== null || setupRunning}
            className="rounded-lg border border-strong px-4 py-1.5 text-xs font-medium text-secondary hover:bg-elevated disabled:opacity-50 cursor-pointer"
          >
            Close
          </button>
        </div>
      </div>
    </div>
  );
}