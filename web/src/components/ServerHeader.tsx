import { useEffect, useRef, useState } from "react";
import {
  PlugZap,
  Download,
  RefreshCw,
  Pencil,
  Trash2,
  CheckCircle2,
  XCircle,
  Container,
  Cpu,
  ShieldCheck,
  ShieldAlert,
  Loader2,
  Rocket,
  ListChecks,
  RotateCcw,
  ChevronDown,
  ChevronUp,
  Bell,
  BellOff,
} from "lucide-react";
import type { Server, TestConnectionResponse } from "../types";

interface ServerHeaderProps {
  server: Server;
  testing: boolean;
  enablingCaddy: boolean;
  togglingMonitoring?: boolean;
  refreshing: boolean;
  hardeningWarningsCount: number | null;
  testResult: TestConnectionResponse | null;
  mobileSpecsCollapsed: boolean;
  onToggleMobileSpecs: () => void;
  onToggleMonitoring: () => void;
  onTestConnection: () => void;
  onOpenHardening: () => void;
  onOpenInit: () => void;
  onInstallDocker: () => void;
  onEnableCaddy: () => void;
  onOpenSelfHost: () => void;
  onRefresh: () => void;
  onEdit: () => void;
  onDelete: () => void;
}

export function ServerHeader({
  server,
  testing,
  enablingCaddy,
  togglingMonitoring = false,
  refreshing,
  hardeningWarningsCount,
  testResult,
  mobileSpecsCollapsed,
  onToggleMobileSpecs,
  onToggleMonitoring,
  onTestConnection,
  onOpenHardening,
  onOpenInit,
  onInstallDocker,
  onEnableCaddy,
  onOpenSelfHost,
  onRefresh,
  onEdit,
  onDelete,
}: ServerHeaderProps) {
  const [actionsMenuOpen, setActionsMenuOpen] = useState(false);
  const actionsMenuRef = useRef<HTMLDivElement | null>(null);
  const actionsBtnRef = useRef<HTMLButtonElement | null>(null);

  useEffect(() => {
    setActionsMenuOpen(false);
  }, [server.id]);

  useEffect(() => {
    if (!actionsMenuOpen) return;

    const handlePointerDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (
        actionsMenuRef.current?.contains(target) ||
        actionsBtnRef.current?.contains(target)
      ) {
        return;
      }
      setActionsMenuOpen(false);
    };

    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setActionsMenuOpen(false);
      }
    };

    document.addEventListener("mousedown", handlePointerDown);
    document.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handlePointerDown);
      document.removeEventListener("keydown", handleKeyDown);
    };
  }, [actionsMenuOpen]);

  const hasHardeningWarnings =
    hardeningWarningsCount !== null && hardeningWarningsCount > 0;

  const isServerInitialized = server.dockerInstalled && server.caddyEnabled;

  return (
    <div
      className={`shrink-0 border-b border-subtle bg-card/50 px-4 sm:px-6 lg:py-5 ${
        mobileSpecsCollapsed ? "py-2.5" : "py-3 sm:py-4"
      }`}
    >
      <div className="flex flex-col gap-2.5 lg:flex-row lg:flex-wrap lg:items-start lg:justify-between lg:gap-4">
        <div className="min-w-0 space-y-1.5">
          <div className="flex flex-wrap items-center gap-2 sm:gap-3">
            <h2 className="break-words text-base font-semibold text-primary sm:text-xl">
              {server.name}
            </h2>
            {server.architecture && (
              <span className="inline-flex items-center gap-1.5 rounded-full bg-elevated px-2.5 py-0.5 font-mono text-xs font-medium text-secondary ring-1 ring-subtle">
                <Cpu aria-hidden="true" className="h-3.5 w-3.5" />
                {server.architecture}
              </span>
            )}
            {server.dockerInstalled ? (
              <span className="inline-flex items-center gap-1.5 rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-xs font-medium text-emerald-400 ring-1 ring-emerald-500/30">
                <Container className="h-3.5 w-3.5" />
                Docker Ready
              </span>
            ) : (
              <span className="inline-flex items-center gap-1.5 rounded-full bg-amber-500/15 px-2.5 py-0.5 text-xs font-medium text-amber-300 ring-1 ring-amber-500/30">
                Docker Not Installed
              </span>
            )}
            {server.dockerInstalled && server.caddyEnabled && (
              <span className="inline-flex items-center gap-1.5 rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-xs font-medium text-emerald-400 ring-1 ring-emerald-500/30">
                <ShieldCheck className="h-3.5 w-3.5" />
                HTTPS Proxy Active
              </span>
            )}
            <button
              type="button"
              onClick={onToggleMonitoring}
              disabled={togglingMonitoring}
              aria-pressed={server.isMonitoringEnabled}
              title={
                server.isMonitoringEnabled
                  ? "Monitor this VM is enabled — click to disable background monitoring for this server"
                  : "Monitor this VM is off — click to opt in this server to background monitoring"
              }
              className={`inline-flex items-center gap-1.5 rounded-full px-2.5 py-0.5 text-xs font-medium transition disabled:opacity-50 cursor-pointer ${
                server.isMonitoringEnabled
                  ? "bg-accent/15 text-accent-text ring-1 ring-accent/35 hover:bg-accent/25"
                  : "bg-elevated text-muted ring-1 ring-subtle hover:bg-card-hover hover:text-secondary"
              }`}
            >
              {togglingMonitoring ? (
                <Loader2 className="h-3 w-3 animate-spin" />
              ) : server.isMonitoringEnabled ? (
                <Bell className="h-3 w-3" />
              ) : (
                <BellOff className="h-3 w-3" />
              )}
              <span>
                {server.isMonitoringEnabled ? "Monitored" : "Monitor this VM"}
              </span>
            </button>
          </div>

          <div
            className={`${
              mobileSpecsCollapsed ? "hidden lg:flex" : "flex"
            } flex-wrap items-center gap-x-4 gap-y-1 text-xs text-secondary`}
          >
            <span className="break-all font-mono text-secondary">
              {server.username}@{server.host}:{server.port}
            </span>
            {server.osInfo && (
              <span className="inline-flex min-w-0 items-center gap-1 text-secondary">
                <Cpu className="h-3.5 w-3.5 shrink-0 text-muted" />
                <span className="truncate">{server.osInfo}</span>
              </span>
            )}
          </div>
        </div>

        {/* Mobile Compact Actions Row (< lg) */}
        <div className="flex flex-wrap items-center gap-1.5 lg:hidden">
          <button
            type="button"
            onClick={onOpenInit}
            className={
              isServerInitialized
                ? "inline-flex min-h-[36px] shrink-0 items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
                : "inline-flex min-h-[36px] shrink-0 items-center gap-1.5 rounded-lg border border-accent/40 bg-accent/15 px-2.5 py-1.5 text-xs font-medium text-accent-text transition hover:bg-accent/25 cursor-pointer"
            }
          >
            {isServerInitialized ? (
              <RotateCcw aria-hidden="true" className="h-3.5 w-3.5" />
            ) : (
              <ListChecks aria-hidden="true" className="h-3.5 w-3.5" />
            )}
            {isServerInitialized ? "Re-run Setup" : "Init Server"}
          </button>
          <button
            type="button"
            onClick={onRefresh}
            disabled={refreshing}
            className="inline-flex min-h-[34px] shrink-0 items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${refreshing ? "animate-spin" : ""}`} />
            Refresh
          </button>

          <button
            type="button"
            onClick={onToggleMobileSpecs}
            aria-expanded={!mobileSpecsCollapsed}
            title={
              mobileSpecsCollapsed
                ? "Expand server specs and metrics"
                : "Collapse server specs and metrics"
            }
            className="inline-flex min-h-[34px] shrink-0 items-center gap-1 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
          >
            <span>Specs</span>
            {mobileSpecsCollapsed ? (
              <ChevronDown className="h-3.5 w-3.5 text-muted" />
            ) : (
              <ChevronUp className="h-3.5 w-3.5 text-muted" />
            )}
          </button>

          <div className="relative ml-auto">
            <button
              ref={actionsBtnRef}
              type="button"
              onClick={() => setActionsMenuOpen((open) => !open)}
              aria-haspopup="menu"
              aria-expanded={actionsMenuOpen}
              className="relative inline-flex min-h-[34px] shrink-0 items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
            >
              <span>Actions</span>
              <ChevronDown
                className={`h-3.5 w-3.5 text-secondary transition-transform ${
                  actionsMenuOpen ? "rotate-180" : ""
                }`}
              />
              {hasHardeningWarnings && (
                <span
                  aria-hidden="true"
                  className="absolute -right-0.5 -top-0.5 h-2 w-2 rounded-full bg-amber-400 ring-2 ring-card"
                />
              )}
            </button>

            {actionsMenuOpen && (
              <div
                ref={actionsMenuRef}
                role="menu"
                aria-label="Server actions"
                className="absolute right-0 top-full z-30 mt-1.5 w-56 rounded-xl border border-strong bg-card p-1.5 shadow-2xl"
              >
                <button
                  type="button"
                  role="menuitem"
                  disabled={testing}
                  onClick={() => {
                    setActionsMenuOpen(false);
                    onTestConnection();
                  }}
                  className="flex w-full items-center gap-2 rounded-lg px-2.5 py-2 text-left text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
                >
                  <PlugZap
                    className={`h-3.5 w-3.5 shrink-0 text-accent-text ${
                      testing ? "animate-pulse" : ""
                    }`}
                  />
                  <span>{testing ? "Testing..." : "Test Connection"}</span>
                </button>

                <button
                  type="button"
                  role="menuitem"
                  onClick={() => {
                    setActionsMenuOpen(false);
                    onOpenHardening();
                  }}
                  className="flex w-full items-center justify-between gap-2 rounded-lg px-2.5 py-2 text-left text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
                >
                  <span className="inline-flex min-w-0 items-center gap-2">
                    {hasHardeningWarnings ? (
                      <ShieldAlert className="h-3.5 w-3.5 shrink-0 text-amber-400" />
                    ) : hardeningWarningsCount === 0 ? (
                      <ShieldCheck className="h-3.5 w-3.5 shrink-0 text-emerald-400" />
                    ) : (
                      <ShieldCheck className="h-3.5 w-3.5 shrink-0 text-secondary" />
                    )}
                    <span className="truncate">Firewall &amp; Hardening</span>
                  </span>
                  {hasHardeningWarnings && (
                    <span className="shrink-0 rounded-full bg-amber-500/15 px-1.5 py-0.5 text-[10px] font-semibold text-amber-300">
                      {hardeningWarningsCount}
                    </span>
                  )}
                </button>

                {server.dockerInstalled && (
                  <button
                    type="button"
                    role="menuitem"
                    onClick={() => {
                      setActionsMenuOpen(false);
                      onOpenSelfHost();
                    }}
                    className="flex w-full items-center gap-2 rounded-lg px-2.5 py-2 text-left text-xs font-medium text-accent-text transition hover:bg-accent/15 cursor-pointer"
                  >
                    <Rocket className="h-3.5 w-3.5 shrink-0" />
                    <span>Self-Host Panel</span>
                  </button>
                )}

                {server.dockerInstalled && !server.caddyEnabled && (
                  <button
                    type="button"
                    role="menuitem"
                    disabled={enablingCaddy}
                    onClick={() => {
                      setActionsMenuOpen(false);
                      onEnableCaddy();
                    }}
                    className="flex w-full items-center gap-2 rounded-lg px-2.5 py-2 text-left text-xs font-medium text-emerald-300 transition hover:bg-emerald-500/15 disabled:opacity-50 cursor-pointer"
                  >
                    {enablingCaddy ? (
                      <Loader2 className="h-3.5 w-3.5 shrink-0 animate-spin" />
                    ) : (
                      <ShieldCheck className="h-3.5 w-3.5 shrink-0" />
                    )}
                    <span>{enablingCaddy ? "Enabling HTTPS..." : "Enable Auto-HTTPS"}</span>
                  </button>
                )}

                {!server.dockerInstalled && (
                  <button
                    type="button"
                    role="menuitem"
                    onClick={() => {
                      setActionsMenuOpen(false);
                      onInstallDocker();
                    }}
                    className="flex w-full items-center gap-2 rounded-lg px-2.5 py-2 text-left text-xs font-medium text-sky-400 transition hover:bg-sky-500/15 cursor-pointer"
                  >
                    <Download className="h-3.5 w-3.5 shrink-0" />
                    <span>Install Docker</span>
                  </button>
                )}

                <div className="my-1 border-t border-subtle" />

                <button
                  type="button"
                  role="menuitem"
                  disabled={togglingMonitoring}
                  onClick={() => {
                    setActionsMenuOpen(false);
                    onToggleMonitoring();
                  }}
                  className="flex w-full items-center justify-between gap-2 rounded-lg px-2.5 py-2 text-left text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
                >
                  <span className="inline-flex min-w-0 items-center gap-2">
                    {server.isMonitoringEnabled ? (
                      <Bell className="h-3.5 w-3.5 shrink-0 text-accent-text" />
                    ) : (
                      <BellOff className="h-3.5 w-3.5 shrink-0 text-secondary" />
                    )}
                    <span className="truncate">Monitor this VM</span>
                  </span>
                  <span
                    className={`shrink-0 rounded-full px-1.5 py-0.5 text-[10px] font-semibold ${
                      server.isMonitoringEnabled
                        ? "bg-accent/15 text-accent-text"
                        : "bg-elevated text-muted"
                    }`}
                  >
                    {server.isMonitoringEnabled ? "On" : "Off"}
                  </span>
                </button>

                <button
                  type="button"
                  role="menuitem"
                  onClick={() => {
                    setActionsMenuOpen(false);
                    onEdit();
                  }}
                  className="flex w-full items-center gap-2 rounded-lg px-2.5 py-2 text-left text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
                >
                  <Pencil className="h-3.5 w-3.5 shrink-0 text-secondary" />
                  <span>Edit Server</span>
                </button>

                <button
                  type="button"
                  role="menuitem"
                  onClick={() => {
                    setActionsMenuOpen(false);
                    onDelete();
                  }}
                  className="flex w-full items-center gap-2 rounded-lg px-2.5 py-2 text-left text-xs font-medium text-rose-400 transition hover:bg-rose-500/15 cursor-pointer"
                >
                  <Trash2 className="h-3.5 w-3.5 shrink-0" />
                  <span>Delete Server</span>
                </button>
              </div>
            )}
          </div>
        </div>

        {/* Desktop Actions Row (lg+) */}
        <div className="hidden lg:flex lg:flex-wrap lg:items-center lg:gap-2">
          <button
            type="button"
            onClick={onOpenInit}
            className={
              isServerInitialized
                ? "inline-flex min-h-[36px] shrink-0 items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
                : "inline-flex min-h-[36px] shrink-0 items-center gap-1.5 rounded-lg border border-accent/40 bg-accent/15 px-2.5 py-1.5 text-xs font-medium text-accent-text transition hover:bg-accent/25 cursor-pointer"
            }
          >
            {isServerInitialized ? (
              <RotateCcw aria-hidden="true" className="h-3.5 w-3.5" />
            ) : (
              <ListChecks aria-hidden="true" className="h-3.5 w-3.5" />
            )}
            {isServerInitialized ? "Re-run Setup" : "Init Server"}
          </button>
          <button
            onClick={onTestConnection}
            disabled={testing}
            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
          >
            <PlugZap className={`h-3.5 w-3.5 text-accent-text ${testing ? "animate-pulse" : ""}`} />
            {testing ? "Testing..." : "Test Connection"}
          </button>

          <button
            onClick={onOpenHardening}
            title="Server Hardening & Swap"
            aria-label="Server Hardening & Swap"
            className="relative inline-flex min-h-[36px] min-w-[36px] items-center justify-center rounded-lg border border-strong bg-elevated p-1.5 text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
          >
            {hardeningWarningsCount !== null && hardeningWarningsCount > 0 ? (
              <>
                <ShieldAlert className="h-4 w-4 text-amber-400" />
                <span className="absolute -right-0.5 -top-0.5 h-2 w-2 rounded-full bg-amber-400 ring-2 ring-card" />
              </>
            ) : hardeningWarningsCount === 0 ? (
              <ShieldCheck className="h-4 w-4 text-emerald-400" />
            ) : (
              <ShieldCheck className="h-4 w-4 text-secondary" />
            )}
          </button>

          {server.dockerInstalled && (
            <button
              onClick={onOpenSelfHost}
              title="Deploy or update SindriLab Panel on this server"
              className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg border border-accent/40 bg-accent/15 px-3 py-1.5 text-xs font-medium text-accent-text transition hover:bg-accent/25 cursor-pointer"
            >
              <Rocket className="h-3.5 w-3.5" />
              Self-Host Panel
            </button>
          )}

          {server.dockerInstalled && !server.caddyEnabled && (
            <button
              onClick={onEnableCaddy}
              disabled={enablingCaddy}
              className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg border border-emerald-500/40 bg-emerald-500/15 px-3 py-1.5 text-xs font-medium text-emerald-300 transition hover:bg-emerald-500/25 disabled:opacity-50 cursor-pointer"
            >
              {enablingCaddy ? (
                <Loader2 className="h-3.5 w-3.5 animate-spin" />
              ) : (
                <ShieldCheck className="h-3.5 w-3.5" />
              )}
              {enablingCaddy ? "Enabling HTTPS..." : "Enable Auto-HTTPS"}
            </button>
          )}

          {!server.dockerInstalled && (
            <button
              onClick={onInstallDocker}
              className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg bg-sky-600 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-sky-500 cursor-pointer"
            >
              <Download className="h-3.5 w-3.5" />
              Install Docker
            </button>
          )}

          <button
            onClick={onRefresh}
            disabled={refreshing}
            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${refreshing ? "animate-spin" : ""}`} />
            Refresh
          </button>

          <button
            onClick={onEdit}
            title="Edit Server"
            className="inline-flex min-h-[36px] min-w-[36px] items-center justify-center rounded-lg border border-strong bg-elevated p-1.5 text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
          >
            <Pencil className="h-3.5 w-3.5" />
          </button>

          <button
            onClick={onDelete}
            title="Delete Server"
            className="inline-flex min-h-[36px] min-w-[36px] items-center justify-center rounded-lg border border-strong bg-elevated p-1.5 text-secondary transition hover:border-rose-500/40 hover:bg-rose-500/15 hover:text-rose-400 cursor-pointer"
          >
            <Trash2 className="h-3.5 w-3.5" />
          </button>
        </div>
      </div>

      {testResult && (
        <div
          className={`mt-4 flex items-center gap-2 rounded-lg border px-3 py-2 text-xs ${
            testResult.success
              ? "border-emerald-500/30 bg-emerald-500/10 text-emerald-300"
              : "border-rose-500/30 bg-rose-500/10 text-rose-300"
          }`}
        >
          {testResult.success ? (
            <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-400" />
          ) : (
            <XCircle className="h-4 w-4 shrink-0 text-rose-400" />
          )}
          <span className="break-all">{testResult.message}</span>
        </div>
      )}
    </div>
  );
}
