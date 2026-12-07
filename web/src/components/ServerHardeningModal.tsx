import { useCallback, useEffect, useRef, useState } from "react";
import {
  X,
  ShieldCheck,
  ShieldAlert,
  RefreshCw,
  CheckCircle2,
  AlertTriangle,
  Loader2,
  HardDrive,
  KeyRound,
  Flame,
  Ban,
  Lock,
  Trash2,
} from "lucide-react";
import { serversApi } from "../api";
import type { Server, ServerHardeningAudit } from "../types";

interface ServerHardeningModalProps {
  server: Server;
  initialAudit: ServerHardeningAudit | null;
  onClose: () => void;
  onAuditUpdated: (audit: ServerHardeningAudit) => void;
  onMetricsRefresh: () => void;
  onRequestUninstallDocker: () => void;
}

type ActionKey = "swap" | "ssh" | "ufw" | "fail2ban";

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

export function ServerHardeningModal({
  server,
  initialAudit,
  onClose,
  onAuditUpdated,
  onMetricsRefresh,
  onRequestUninstallDocker,
}: ServerHardeningModalProps) {
  const [audit, setAudit] = useState<ServerHardeningAudit | null>(initialAudit);
  const [loading, setLoading] = useState(!initialAudit);
  const [rechecking, setRechecking] = useState(false);
  const [runningAction, setRunningAction] = useState<ActionKey | null>(null);
  const [confirmingAction, setConfirmingAction] = useState<"ssh" | "ufw" | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [successMessage, setSuccessMessage] = useState<string | null>(null);
  const onAuditUpdatedRef = useRef(onAuditUpdated);
  onAuditUpdatedRef.current = onAuditUpdated;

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

  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape" && !runningAction) {
        onClose();
      }
    };
    document.addEventListener("keydown", handleKeyDown);
    return () => document.removeEventListener("keydown", handleKeyDown);
  }, [onClose, runningAction]);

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

  const allOk = audit ? audit.warningsCount === 0 : false;
  const busy = loading || rechecking || runningAction !== null;

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs">
      <div className="flex max-h-[88vh] w-full max-w-2xl flex-col overflow-hidden rounded-xl border border-slate-800 bg-slate-900 shadow-2xl">
        {/* Header */}
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4">
          <div className="flex items-center gap-2.5">
            {allOk ? (
              <ShieldCheck className="h-5 w-5 text-emerald-400" />
            ) : (
              <ShieldAlert className="h-5 w-5 text-amber-400" />
            )}
            <div>
              <h2 className="text-base font-semibold text-slate-100">
                Server Hardening &amp; Health
              </h2>
              <p className="text-xs text-slate-400">
                {server.name} ·{" "}
                <span className="font-mono text-slate-300">
                  {server.username}@{server.host}:{server.port}
                </span>
              </p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => void runAudit(true)}
              disabled={busy}
              className="inline-flex items-center gap-1.5 rounded-lg border border-slate-700 bg-slate-800 px-3 py-1.5 text-xs font-medium text-slate-200 transition hover:bg-slate-700 disabled:opacity-50 cursor-pointer"
            >
              <RefreshCw className={`h-3.5 w-3.5 ${rechecking ? "animate-spin" : ""}`} />
              Re-check
            </button>
            <button
              type="button"
              onClick={onClose}
              disabled={runningAction !== null}
              className="rounded-lg p-1.5 text-slate-400 hover:bg-slate-800 hover:text-slate-200 disabled:opacity-50 cursor-pointer"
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

          {loading && !audit ? (
            <div className="flex items-center justify-center gap-2.5 py-14 text-sm text-slate-400">
              <Loader2 className="h-4 w-4 animate-spin text-indigo-400" />
              Running security &amp; swap audit over SSH...
            </div>
          ) : audit ? (
            <>
              {/* 1. Swap Memory */}
              <div className="rounded-xl border border-slate-800 bg-slate-950/60 p-4">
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
                        <h3 className="text-sm font-medium text-slate-100">Swap Memory</h3>
                        {audit.swap.status === "ok" ? (
                          <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                        ) : (
                          <AlertTriangle className="h-4 w-4 text-amber-400" />
                        )}
                      </div>
                      <p className="mt-0.5 text-xs text-slate-400">
                        {audit.swap.details} ·{" "}
                        <span className="text-slate-500">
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
                      className="inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-indigo-500 disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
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

              {/* 2. SSH Key-Only Access */}
              <div className="rounded-xl border border-slate-800 bg-slate-950/60 p-4">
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
                        <h3 className="text-sm font-medium text-slate-100">
                          SSH Key-Only Access
                        </h3>
                        {audit.sshPasswordAuth.status === "ok" ? (
                          <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                        ) : (
                          <AlertTriangle className="h-4 w-4 text-amber-400" />
                        )}
                      </div>
                      <p className="mt-0.5 text-xs text-slate-400">
                        {audit.sshPasswordAuth.details} ·{" "}
                        <span className="text-slate-500">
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
                        "Disable SSH password login via /etc/ssh/sshd_config.d/99-sindri-hardening.conf"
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
                      Disable SSH password login? Sindri verified your SSH key and{" "}
                      <code className="font-mono text-amber-100">~/.ssh/authorized_keys</code>, and will validate{" "}
                      <code className="font-mono text-amber-100">sshd -t</code> before reloading.
                    </span>
                    <div className="flex items-center gap-2">
                      <button
                        type="button"
                        onClick={() => setConfirmingAction(null)}
                        className="rounded-md border border-slate-700 bg-slate-800 px-2.5 py-1 text-xs text-slate-300 hover:bg-slate-700 cursor-pointer"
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

              {/* 3. UFW Firewall */}
              <div className="rounded-xl border border-slate-800 bg-slate-950/60 p-4">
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
                        <h3 className="text-sm font-medium text-slate-100">UFW Firewall</h3>
                        {audit.ufw.status === "ok" ? (
                          <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                        ) : (
                          <AlertTriangle className="h-4 w-4 text-amber-400" />
                        )}
                      </div>
                      <p className="mt-0.5 text-xs text-slate-400">{audit.ufw.details}</p>
                    </div>
                  </div>

                  {audit.ufw.status !== "ok" ? (
                    <button
                      type="button"
                      onClick={() =>
                        setConfirmingAction((prev) => (prev === "ufw" ? null : "ufw"))
                      }
                      disabled={busy || !audit.ufw.canAutoFix}
                      className="inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-indigo-500 disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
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
                        className="rounded-md border border-slate-800 bg-slate-900 px-2 py-0.5 font-mono text-[11px] text-slate-300"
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
                        className="rounded-md border border-slate-700 bg-slate-800 px-2.5 py-1 text-xs text-slate-300 hover:bg-slate-700 cursor-pointer"
                      >
                        Cancel
                      </button>
                      <button
                        type="button"
                        onClick={() => void executeAction("ufw")}
                        className="rounded-md bg-indigo-600 px-2.5 py-1 text-xs font-medium text-white hover:bg-indigo-500 cursor-pointer"
                      >
                        Confirm
                      </button>
                    </div>
                  </div>
                )}
              </div>

              {/* 4. Fail2ban */}
              <div className="rounded-xl border border-slate-800 bg-slate-950/60 p-4">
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
                        <h3 className="text-sm font-medium text-slate-100">
                          Fail2ban Intrusion Prevention
                        </h3>
                        {audit.fail2ban.status === "ok" ? (
                          <CheckCircle2 className="h-4 w-4 text-emerald-400" />
                        ) : (
                          <AlertTriangle className="h-4 w-4 text-amber-400" />
                        )}
                      </div>
                      <p className="mt-0.5 text-xs text-slate-400">{audit.fail2ban.details}</p>
                    </div>
                  </div>

                  {audit.fail2ban.status !== "ok" ? (
                    <button
                      type="button"
                      onClick={() => void executeAction("fail2ban")}
                      disabled={busy || !audit.fail2ban.canAutoFix}
                      className="inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-indigo-500 disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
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
                      <span className="rounded-full bg-slate-800 px-2.5 py-0.5 text-[11px] font-medium text-slate-400">
                        Docker is not installed
                      </span>
                    )}
                  </div>
                  <p className="mt-0.5 text-xs text-slate-400">
                    Uninstall Docker Engine, stop and delete all containers, images,
                    volumes, and reset this VM in Sindri.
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
        <div className="flex items-center justify-between border-t border-slate-800 px-5 py-3">
          <span className="text-[11px] text-slate-500">
            {audit
              ? `Last checked ${new Date(audit.checkedAt).toLocaleTimeString()}`
              : "Live SSH security audit"}
          </span>
          <button
            type="button"
            onClick={onClose}
            disabled={runningAction !== null}
            className="rounded-lg border border-slate-700 px-4 py-1.5 text-xs font-medium text-slate-300 hover:bg-slate-800 disabled:opacity-50 cursor-pointer"
          >
            Close
          </button>
        </div>
      </div>
    </div>
  );
}
