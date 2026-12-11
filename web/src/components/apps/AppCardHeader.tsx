import {
  Activity,
  ArrowUpCircle,
  Cloud,
  ExternalLink,
  Globe,
  GitBranch,
  Image,
  Layers,
  Link2,
  Loader2,
  Lock,
  MessageCircle,
  MessageSquare,
  Package,
  Shield,
  ShieldCheck,
  Clock,
} from "lucide-react";
import type { WebApp } from "../../types";
import type { AppCardModel } from "./appCardModel";

export function StatusBadge({ status, syncing = false }: { status: string; syncing?: boolean }) {
  const s = status.toLowerCase();
  const pulse = syncing ? " animate-pulse" : "";
  if (s === "running") {
    return (
      <span className={`inline-flex items-center gap-1.5 rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-xs font-medium text-emerald-400 ring-1 ring-emerald-500/30${pulse}`}>
        <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" />
        Running
      </span>
    );
  }
  if (s === "building" || s === "queued") {
    return (
      <span className={`inline-flex items-center gap-1.5 rounded-full bg-sky-500/15 px-2.5 py-0.5 text-xs font-medium text-sky-400 ring-1 ring-sky-500/30${pulse}`}>
        <Loader2 className="h-3 w-3 animate-spin" />
        {s === "queued" ? "Queued" : "Building"}
      </span>
    );
  }
  if (s === "failed" || s === "stopped") {
    return (
      <span className={`inline-flex items-center gap-1.5 rounded-full bg-rose-500/15 px-2.5 py-0.5 text-xs font-medium text-rose-400 ring-1 ring-rose-500/30${pulse}`}>
        <span className="h-1.5 w-1.5 rounded-full bg-rose-400" />
        {s === "failed" ? "Failed" : "Stopped"}
      </span>
    );
  }
  if (s === "partial") {
    return (
      <span className={`inline-flex items-center gap-1.5 rounded-full bg-amber-500/15 px-2.5 py-0.5 text-xs font-medium text-amber-400 ring-1 ring-amber-500/30${pulse}`}>
        <span className="h-1.5 w-1.5 rounded-full bg-amber-400" />
        Partial
      </span>
    );
  }
  if (s === "unknown") {
    return (
      <span className={`inline-flex items-center gap-1.5 rounded-full bg-elevated px-2.5 py-0.5 text-xs font-medium text-muted ring-1 ring-strong/60${pulse}`}>
        <span className="h-1.5 w-1.5 rounded-full bg-muted" />
        Unknown
      </span>
    );
  }
  return (
    <span className={`inline-flex items-center gap-1.5 rounded-full bg-elevated px-2.5 py-0.5 text-xs font-medium text-secondary ring-1 ring-strong/60${pulse}`}>
      <span className="h-1.5 w-1.5 rounded-full bg-muted" />
      Pending
    </span>
  );
}

interface AppCardHeaderProps {
  app: WebApp;
  model: AppCardModel;
  hasImageUpdate: boolean;
  hasWgEasyOnServer: boolean;
  syncingStatus?: boolean;
}

export function AppCardHeader({ app, model, hasImageUpdate, hasWgEasyOnServer, syncingStatus = false }: AppCardHeaderProps) {
  const { template, adGuardMeta } = model;

  const isDeploymentState =
    app.lastDeployStatus === "Queued" ||
    app.lastDeployStatus === "Building" ||
    app.lastDeployStatus === "Failed";
  const displayStatus = isDeploymentState
    ? app.lastDeployStatus
    : app.lastKnownStatus || app.lastDeployStatus;

  return (
    <>
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <h4 className="truncate text-base font-semibold text-primary">{app.name}</h4>
            {model.isCatalog ? (
              <span
                className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[11px] font-medium ring-1 ${
                  model.isNextcloud || model.isMattermost || model.isMatrix
                    ? "bg-accent/15 text-accent-text ring-accent/30"
                    : "bg-emerald-500/15 text-emerald-400 ring-emerald-500/30"
                }`}
              >
                {template?.icon === "shield" ? (
                  <Shield className="h-3 w-3" />
                ) : template?.icon === "shield-check" ? (
                  <ShieldCheck className="h-3 w-3" />
                ) : template?.icon === "cloud" ? (
                  <Cloud className="h-3 w-3" />
                ) : template?.icon === "message-square" ? (
                  <MessageSquare className="h-3 w-3" />
                ) : template?.icon === "message-circle" ? (
                  <MessageCircle className="h-3 w-3" />
                ) : template?.icon === "activity" ? (
                  <Activity className="h-3 w-3" />
                ) : template?.icon === "image" ? (
                  <Image className="h-3 w-3" />
                ) : (
                  <Package className="h-3 w-3" />
                )}
                {template?.name ?? "Catalog"}
              </span>
            ) : (
              <span className="inline-flex items-center gap-1 rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60">
                {model.isCompose ? (
                  <Layers className="h-3 w-3 text-accent-text" />
                ) : (
                  <GitBranch className="h-3 w-3 text-accent-text" />
                )}
                {model.isInlineCompose
                  ? "Compose · Pasted YAML"
                  : model.isCompose
                  ? "Compose · Git"
                  : "Git"}
              </span>
            )}
            {model.isDeveloperTool && (
              (model.isForgejo
                ? ["Private Registration", "Docker Registry Enabled"]
                : ["Multi-Service Stack"]
              ).map((label) => (
                <span
                  key={label}
                  className="rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60"
                >
                  {label}
                </span>
              ))
            )}
            {model.isNextcloud && (
              <span className="inline-flex items-center gap-1 rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60">
                <Layers className="h-3 w-3 text-accent-text" />
                Nextcloud · MariaDB · Redis
              </span>
            )}
            {model.isMattermost && (
              <>
                <span className="inline-flex items-center gap-1 rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60">
                  <Layers className="h-3 w-3 text-accent-text" />
                  Mattermost · PostgreSQL
                </span>
                {model.mattermostMeta?.inviteOnly && (
                  <span className="inline-flex items-center gap-1 rounded-full bg-accent/15 px-2 py-0.5 text-[11px] font-medium text-accent-text ring-1 ring-accent/30">
                    <Lock className="h-3 w-3" />
                    Invite-Only Mode
                  </span>
                )}
              </>
            )}
            {model.isMatrix && (
              <>
                <span className="inline-flex items-center gap-1 rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60">
                  <Layers className="h-3 w-3 text-accent-text" />
                  Matrix Synapse · Element X
                </span>
                {model.matrixMeta?.privateMode && (
                  <span className="inline-flex items-center gap-1 rounded-full bg-accent/15 px-2 py-0.5 text-[11px] font-medium text-accent-text ring-1 ring-accent/30">
                    <Lock className="h-3 w-3" />
                    Invite-Only
                  </span>
                )}
              </>
            )}
            {adGuardMeta && (
              <span
                className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[11px] font-medium ring-1 ${
                  adGuardMeta.isWgEasyLinked
                    ? "bg-emerald-500/15 text-emerald-400 ring-emerald-500/30"
                    : !adGuardMeta.isConfigured
                    ? "bg-amber-500/15 text-amber-300 ring-amber-500/30"
                    : hasWgEasyOnServer
                    ? "bg-sky-500/15 text-sky-300 ring-sky-500/30"
                    : "bg-elevated text-secondary ring-strong/60"
                }`}
              >
                <Link2 className="h-3 w-3" />
                {adGuardMeta.isWgEasyLinked
                  ? `Linked to wg-easy (${adGuardMeta.vpnDnsIp})`
                  : !adGuardMeta.isConfigured
                  ? `Setup required (${adGuardMeta.vpnDnsIp})`
                  : hasWgEasyOnServer
                  ? `Ready to link (${adGuardMeta.vpnDnsIp})`
                  : `Standalone VPN DNS (${adGuardMeta.vpnDnsIp})`}
              </span>
            )}
          </div>

          {model.isCatalog ? (
            <div className="mt-1 flex min-w-0 flex-wrap items-center gap-2 text-xs text-secondary">
              {app.dockerImage && (
                <span className="max-w-full break-all font-mono text-[11px] text-secondary">
                  {app.dockerImage}
                </span>
              )}
              {app.extraPorts.map((ep) => (
                <span
                  key={`${ep.protocol}-${ep.hostPort}`}
                  className="inline-flex items-center rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-secondary"
                >
                  {ep.protocol.toUpperCase()} :{ep.hostPort}
                </span>
              ))}
            </div>
          ) : (
            <div className="mt-1 flex min-w-0 flex-wrap items-center gap-2 text-xs text-secondary">
              {!model.isInlineCompose && (
                <>
                  <span className="max-w-full break-all font-mono text-[11px] text-secondary">
                    {app.repoUrl}
                  </span>
                  <span className="inline-flex items-center gap-1 rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-secondary">
                    <GitBranch className="h-3 w-3 text-accent-text" />
                    {app.branch}
                  </span>
                </>
              )}
            </div>
          )}
        </div>
        <div className="flex max-w-[55%] shrink-0 flex-wrap items-center justify-end gap-2">
          <StatusBadge status={displayStatus} syncing={syncingStatus} />
          {hasImageUpdate && (
            <span className="inline-flex items-center gap-1 whitespace-nowrap rounded-full bg-amber-500/15 px-2.5 py-0.5 text-xs font-medium text-amber-200 ring-1 ring-amber-500/30">
              <ArrowUpCircle aria-hidden="true" className="h-3 w-3" />
              Update Available
            </span>
          )}
        </div>
      </div>

      <div className="flex min-w-0 flex-wrap items-center gap-x-4 gap-y-1.5 text-xs">
        {model.appUrl ? (
          <div className="inline-flex min-w-0 max-w-full items-center gap-x-2 rounded-lg border border-subtle bg-elevated/60 px-2.5 py-1.5">
            <span className="inline-flex shrink-0 items-center gap-1 font-medium text-secondary">
              <Globe className="h-3 w-3 text-accent-text" />
              Public URL
            </span>
            <a
              href={model.appUrl}
              target="_blank"
              rel="noopener noreferrer"
              className="inline-flex min-w-0 items-center gap-1 font-mono text-xs text-accent-text hover:underline"
            >
              <span className="truncate">{model.appUrl}</span>
              <ExternalLink className="h-3 w-3 shrink-0" />
            </a>
          </div>
        ) : (
          <span className="font-mono text-xs text-muted">
            {model.isAdGuardHome
              ? "Private VPN only (sindri-vpn-net)"
              : `Internal only (:${app.internalPort})`}
          </span>
        )}

        {app.lastDeployedAt && (
          <span className="inline-flex items-center gap-1 text-[11px] text-muted">
            <Clock className="h-3 w-3" />
            {new Date(app.lastDeployedAt).toLocaleString()}
          </span>
        )}
      </div>
    </>
  );
}
