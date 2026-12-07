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
} from "lucide-react";
import type { Server, TestConnectionResponse } from "../types";

interface ServerHeaderProps {
  server: Server;
  testing: boolean;
  enablingCaddy: boolean;
  refreshing: boolean;
  hardeningWarningsCount: number | null;
  testResult: TestConnectionResponse | null;
  onTestConnection: () => void;
  onOpenHardening: () => void;
  onInstallDocker: () => void;
  onEnableCaddy: () => void;
  onRefresh: () => void;
  onEdit: () => void;
  onDelete: () => void;
}

export function ServerHeader({
  server,
  testing,
  enablingCaddy,
  refreshing,
  hardeningWarningsCount,
  testResult,
  onTestConnection,
  onOpenHardening,
  onInstallDocker,
  onEnableCaddy,
  onRefresh,
  onEdit,
  onDelete,
}: ServerHeaderProps) {
  return (
    <div className="border-b border-slate-800 bg-slate-900/50 px-6 py-5">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="space-y-1.5">
          <div className="flex items-center gap-3">
            <h2 className="text-xl font-semibold text-slate-100">{server.name}</h2>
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
          </div>

          <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-slate-400">
            <span className="font-mono text-slate-300">
              {server.username}@{server.host}:{server.port}
            </span>
            {server.osInfo && (
              <span className="inline-flex items-center gap-1 text-slate-400">
                <Cpu className="h-3.5 w-3.5 text-slate-500" />
                {server.osInfo}
              </span>
            )}
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <button
            onClick={onTestConnection}
            disabled={testing}
            className="inline-flex items-center gap-1.5 rounded-lg border border-slate-700 bg-slate-800 px-3 py-1.5 text-xs font-medium text-slate-200 transition hover:bg-slate-700 disabled:opacity-50 cursor-pointer"
          >
            <PlugZap className={`h-3.5 w-3.5 text-indigo-400 ${testing ? "animate-pulse" : ""}`} />
            {testing ? "Testing..." : "Test Connection"}
          </button>

          <button
            onClick={onOpenHardening}
            title="Server Hardening & Swap"
            aria-label="Server Hardening & Swap"
            className="relative inline-flex items-center rounded-lg border border-slate-700 bg-slate-800 p-1.5 text-slate-300 transition hover:bg-slate-700 hover:text-white cursor-pointer"
          >
            {hardeningWarningsCount !== null && hardeningWarningsCount > 0 ? (
              <>
                <ShieldAlert className="h-4 w-4 text-amber-400" />
                <span className="absolute -right-0.5 -top-0.5 h-2 w-2 rounded-full bg-amber-400 ring-2 ring-slate-900" />
              </>
            ) : hardeningWarningsCount === 0 ? (
              <ShieldCheck className="h-4 w-4 text-emerald-400" />
            ) : (
              <ShieldCheck className="h-4 w-4 text-slate-300" />
            )}
          </button>

          {server.dockerInstalled && !server.caddyEnabled && (
            <button
              onClick={onEnableCaddy}
              disabled={enablingCaddy}
              className="inline-flex items-center gap-1.5 rounded-lg border border-emerald-500/40 bg-emerald-500/15 px-3 py-1.5 text-xs font-medium text-emerald-300 transition hover:bg-emerald-500/25 disabled:opacity-50 cursor-pointer"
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
              className="inline-flex items-center gap-1.5 rounded-lg bg-sky-600 px-3 py-1.5 text-xs font-medium text-white transition hover:bg-sky-500 cursor-pointer"
            >
              <Download className="h-3.5 w-3.5" />
              Install Docker
            </button>
          )}

          <button
            onClick={onRefresh}
            disabled={refreshing}
            className="inline-flex items-center gap-1.5 rounded-lg border border-slate-700 bg-slate-800 px-3 py-1.5 text-xs font-medium text-slate-200 transition hover:bg-slate-700 disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${refreshing ? "animate-spin" : ""}`} />
            Refresh
          </button>

          <button
            onClick={onEdit}
            title="Edit Server"
            className="inline-flex items-center rounded-lg border border-slate-700 bg-slate-800 p-1.5 text-slate-300 transition hover:bg-slate-700 hover:text-white cursor-pointer"
          >
            <Pencil className="h-3.5 w-3.5" />
          </button>

          <button
            onClick={onDelete}
            title="Delete Server"
            className="inline-flex items-center rounded-lg border border-slate-700 bg-slate-800 p-1.5 text-slate-400 transition hover:border-rose-500/40 hover:bg-rose-500/15 hover:text-rose-400 cursor-pointer"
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
