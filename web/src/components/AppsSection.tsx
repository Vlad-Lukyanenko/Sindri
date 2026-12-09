import { useEffect, useState } from "react";
import {
  Package,
  Activity,
  Shield,
  ShieldCheck,
  Cloud,
  MessageSquare,
  MessageCircle,
  Image,
  User,
  SlidersHorizontal,
  Layers,
  AlertTriangle,
  ArrowUpCircle,
  Rocket,
  RotateCcw,
  RefreshCw,
  Square,
  Terminal,
  Settings,
  Trash2,
  GitBranch,
  ExternalLink,
  Clock,
  Loader2,
  Lock,
  Link2,
  Unlink,
  Copy,
  Check,
  Code2,
  KeyRound,
  History,
  BookOpen,
  X,
} from "lucide-react";
import type { AppUpdateStatus, CatalogAppTemplate, Server, WebApp } from "../types";
import {
  ADGUARD_DOC_ID,
  CREATIVE_TOOLS_DOC_ID,
  DEVELOPER_TOOLS_DOC_ID,
  MATRIX_DOC_ID,
  OPENCLAW_DOC_ID,
  SCREENSHOT_SHARING_DOC_ID,
  UPTIME_KUMA_DOC_ID,
  WIREGUARD_DOC_ID,
} from "../docs/docsRegistry";
import { useConfirm } from "./ConfirmDialog";
import { CatalogInstallButton } from "./CatalogInstallButton";
import { AppImageUpdateModal } from "./AppImageUpdateModal";
import { appsApi } from "../api";

interface AppsSectionProps {
  server: Server;
  apps: WebApp[];
  appCatalog: CatalogAppTemplate[];
  deletingId: string | null;
  restartingId: string | null;
  stoppingId?: string | null;
  linkingAdGuardId?: string | null;
  checkingAdGuardStatus?: boolean;
  onCreateApp: () => void;
  onInstallCatalogApp: () => void;
  onEditApp: (app: WebApp) => void;
  onDeployApp: (app: WebApp) => void;
  onRestartApp: (app: WebApp) => void;
  onStopApp?: (app: WebApp) => void;
  onLinkAdGuardToWireGuard?: (app: WebApp) => void;
  onUnlinkAdGuardFromWireGuard?: (app: WebApp) => void;
  onRefreshApps?: () => void;
  onRollbackApp: (app: WebApp) => void;
  onOpenLogs: (app: WebApp) => void;
  onOpenHistory: (app: WebApp) => void;
  onOpenMatrixUsers?: (app: WebApp) => void;
  onOpenDocs: (docId: string) => void;
  onDeleteApp: (app: WebApp, removeVolumes?: boolean) => void;
}

const credentialButtonClass = "inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary disabled:opacity-50 cursor-pointer";

function PicoShareCredentials({ app }: { app: WebApp }) {
  const [passphrase, setPassphrase] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState("");

  async function accessPassphrase(copy: boolean) {
    setBusy(true);
    setStatus("");
    try {
      const value = passphrase ?? (await appsApi.getPicoSharePassphrase(app.serverId, app.id)).passphrase;
      if (copy) {
        await navigator.clipboard.writeText(value);
        setStatus("Copied");
      } else {
        setPassphrase(value);
      }
    } catch (error) {
      setStatus(error instanceof Error ? error.message : "Could not access the passphrase.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-2">
          <span className="inline-flex items-center gap-1 font-medium text-secondary">
            <KeyRound className="h-3 w-3 text-accent-text" />
            Admin Passphrase
          </span>
          <code className="min-w-0 break-all rounded border border-subtle bg-card px-1.5 py-0.5 font-mono text-primary">
            {passphrase ?? "••••••••"}
          </code>
        </div>
        <div className="flex gap-1">
          <button type="button" className={credentialButtonClass} disabled={busy} onClick={() => {
            if (passphrase !== null) setPassphrase(null);
            else void accessPassphrase(false);
          }}>
            {passphrase === null ? "Show" : "Hide"}
          </button>
          <button type="button" className={credentialButtonClass} disabled={busy} onClick={() => void accessPassphrase(true)}>
            <Copy className="h-3 w-3" />
            Copy
          </button>
        </div>
      </div>
      {status && <p role="status" className="text-secondary">{status}</p>}
    </div>
  );
}

function CredentialRow({
  label,
  value,
  getValue,
}: {
  label: string;
  value: string;
  getValue?: () => Promise<string>;
}) {
  const [status, setStatus] = useState("");
  const [busy, setBusy] = useState(false);

  async function copy() {
    setBusy(true);
    setStatus("");
    try {
      await navigator.clipboard.writeText(getValue ? await getValue() : value);
      setStatus("Copied");
    } catch (error) {
      setStatus(error instanceof Error ? error.message : "Could not copy the value.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-2">
          <span className="font-medium text-secondary">{label}</span>
          <code className="min-w-0 break-all rounded border border-subtle bg-card px-1.5 py-0.5 font-mono text-primary">
            {value}
          </code>
        </div>
        <button type="button" className={credentialButtonClass} disabled={busy}
          aria-label={`Copy ${label}`} onClick={() => void copy()}>
          <Copy className="h-3 w-3" />
          Copy
        </button>
      </div>
      {status && <p role="status" className="mt-1 text-secondary">{status}</p>}
    </div>
  );
}

function DeveloperToolCredentials({ app }: { app: WebApp }) {
  const sshPort = app.extraPorts.find((port) => port.internalPort === 22 && port.protocol === "tcp")?.hostPort;
  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
      {app.templateId === "forgejo" ? (
        <>
          {app.forgejoAdminUsername && <CredentialRow label="Admin Username" value={app.forgejoAdminUsername} />}
          <CredentialRow
            label="Admin Password"
            value="••••••••"
            getValue={async () => (await appsApi.getForgejoAdminPassword(app.serverId, app.id)).password}
          />
          {app.domain && sshPort && <CredentialRow label="SSH Clone Base" value={`ssh://git@${app.domain}:${sshPort}/`} />}
        </>
      ) : app.domain && (
        <>
          <CredentialRow label="Instance Admin Setup" value={`https://${app.domain}/god-mode/`} />
          <p className="text-secondary">Create your first instance admin at this address, then disable public signups in God Mode → Authentication.</p>
        </>
      )}
    </div>
  );
}

function DeployAppButton({ onClick }: { onClick: () => void }) {
  return (
    <button
      type="button"
      onClick={onClick}
      className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent cursor-pointer"
    >
      <GitBranch aria-hidden="true" className="h-3.5 w-3.5 shrink-0 text-accent-text" />
      Deploy App
    </button>
  );
}

function StatusBadge({ status }: { status: string }) {
  const s = status.toLowerCase();
  if (s === "running") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-xs font-medium text-emerald-400 ring-1 ring-emerald-500/30">
        <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" />
        Running
      </span>
    );
  }
  if (s === "building" || s === "queued") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-sky-500/15 px-2.5 py-0.5 text-xs font-medium text-sky-400 ring-1 ring-sky-500/30">
        <Loader2 className="h-3 w-3 animate-spin" />
        {s === "queued" ? "Queued" : "Building"}
      </span>
    );
  }
  if (s === "failed") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-rose-500/15 px-2.5 py-0.5 text-xs font-medium text-rose-400 ring-1 ring-rose-500/30">
        <span className="h-1.5 w-1.5 rounded-full bg-rose-400" />
        Failed
      </span>
    );
  }
  return (
    <span className="inline-flex items-center gap-1.5 rounded-full bg-elevated px-2.5 py-0.5 text-xs font-medium text-secondary ring-1 ring-strong/60">
      <span className="h-1.5 w-1.5 rounded-full bg-muted" />
      Pending
    </span>
  );
}

function formatLastChecked(isoDate: string): string {
  const minutes = Math.max(0, Math.floor((Date.now() - Date.parse(isoDate)) / 60_000));
  if (minutes === 0) return "just now";
  if (minutes < 60) return `${minutes}m ago`;
  if (minutes < 1440) return `${Math.floor(minutes / 60)}h ago`;
  return `${Math.floor(minutes / 1440)}d ago`;
}

export function AppsSection({
  server,
  apps,
  appCatalog,
  deletingId,
  restartingId,
  stoppingId = null,
  linkingAdGuardId = null,
  checkingAdGuardStatus = false,
  onCreateApp,
  onInstallCatalogApp,
  onEditApp,
  onDeployApp,
  onRestartApp,
  onStopApp,
  onLinkAdGuardToWireGuard,
  onUnlinkAdGuardFromWireGuard,
  onRefreshApps,
  onRollbackApp,
  onOpenLogs,
  onOpenHistory,
  onOpenMatrixUsers,
  onOpenDocs,
  onDeleteApp,
}: AppsSectionProps) {
  const confirm = useConfirm();
  const [rollbackCandidate, setRollbackCandidate] = useState<WebApp | null>(null);
  const [uninstallCandidate, setUninstallCandidate] = useState<WebApp | null>(null);
  const [removeVolumes, setRemoveVolumes] = useState(false);
  const [copiedUrl, setCopiedUrl] = useState<string | null>(null);
  const [gatewayTokenStatus, setGatewayTokenStatus] = useState<Record<string, string>>({});
  const [updates, setUpdates] = useState<AppUpdateStatus[]>([]);
  const [updateCandidate, setUpdateCandidate] = useState<WebApp | null>(null);
  const [checkingUpdates, setCheckingUpdates] = useState(false);
  const [checkError, setCheckError] = useState<string | null>(null);
  const [cacheError, setCacheError] = useState<string | null>(null);

  useEffect(() => {
    if (!server.dockerInstalled || checkingUpdates || updateCandidate) return;
    const controller = new AbortController();
    const loadUpdates = async () => {
      try {
        const records = await appsApi.listUpdates(server.id, controller.signal);
        if (controller.signal.aborted) return;
        setUpdates(records);
        setCacheError(null);
      } catch {
        if (!controller.signal.aborted) setCacheError("Could not load cached image updates.");
      }
    };
    void loadUpdates();
    const timer = window.setInterval(() => void loadUpdates(), 60_000);
    return () => {
      controller.abort();
      window.clearInterval(timer);
    };
  }, [server.id, server.dockerInstalled, checkingUpdates, updateCandidate]);

  const checkUpdates = async () => {
    setCheckingUpdates(true);
    setCheckError(null);
    try {
      setUpdates(await appsApi.checkUpdates(server.id));
    } catch (error) {
      setCheckError(error instanceof Error ? error.message : "Could not check for image updates.");
    } finally {
      setCheckingUpdates(false);
    }
  };

  const appNames = new Set(apps.map((app) => app.name));
  const currentUpdates = updates.filter((item) => appNames.has(item.appName));
  const updatesByName = new Map(currentUpdates.map((item) => [item.appName, item]));
  const lastChecked = currentUpdates.reduce<string | null>((latest, item) => {
    const checked = item.lastCheckedAtUtc;
    return checked && (!latest || Date.parse(checked) > Date.parse(latest)) ? checked : latest;
  }, null);
  const updateErrors = currentUpdates.filter((item) => item.lastError);

  const copyGatewayToken = async (app: WebApp) => {
    setGatewayTokenStatus((status) => ({ ...status, [app.id]: "Copying…" }));
    try {
      if (!navigator.clipboard) throw new Error("Open SindriLab over HTTPS to copy the token.");
      const { token } = await appsApi.getOpenClawToken(app.serverId, app.id);
      await navigator.clipboard.writeText(token);
      setGatewayTokenStatus((status) => ({ ...status, [app.id]: "Copied" }));
    } catch (error) {
      setGatewayTokenStatus((status) => ({ ...status, [app.id]: error instanceof Error ? error.message : "Could not copy the token." }));
    }
  };

  const handleCopyUrl = async (url: string) => {
    try {
      await navigator.clipboard.writeText(url);
      setCopiedUrl(url);
      setTimeout(() => {
        setCopiedUrl((prev) => (prev === url ? null : prev));
      }, 1800);
    } catch {
      // Ignore clipboard permission errors
    }
  };

  useEffect(() => {
    if (!rollbackCandidate && !uninstallCandidate) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setRollbackCandidate(null);
        setUninstallCandidate(null);
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [rollbackCandidate, uninstallCandidate]);
  const hasWgEasyOnServer = apps.some(
    (a) =>
      a.sourceType === "Catalog" &&
      a.templateId?.toLowerCase() === "wg-easy"
  );

  if (!server.dockerInstalled) {
    return (
      <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
        <Code2 className="mb-3 h-10 w-10 text-muted" />
        <h3 className="text-sm font-medium text-primary">
          Docker is required to deploy applications
        </h3>
        <p className="mt-1 text-xs text-secondary">
          Install Docker on this VM first to build and deploy Git repositories.
        </p>
      </div>
    );
  }

  return (
    <div>
      <div className="mb-4 flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
          Applications ({apps.length})
        </h3>
        <div className="ml-auto flex flex-wrap items-center justify-end gap-2">
          <span className="text-xs text-secondary" role="status" title={lastChecked ? new Date(lastChecked).toLocaleString() : undefined}>
            {lastChecked ? `Checked ${formatLastChecked(lastChecked)}` : "Not checked yet"}
          </span>
          <button
            type="button"
            disabled={checkingUpdates || apps.length === 0}
            onClick={() => void checkUpdates()}
            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw aria-hidden="true" className={`h-3.5 w-3.5 text-accent-text ${checkingUpdates ? "animate-spin" : ""}`} />
            {checkingUpdates ? "Checking Updates…" : "Check Updates"}
          </button>
          <DeployAppButton onClick={onCreateApp} />
          <CatalogInstallButton label="Install App" onClick={onInstallCatalogApp} />
        </div>
      </div>

      {(checkError || cacheError) && (
        <p role="alert" className="mb-3 text-xs text-rose-300">{checkError || cacheError}</p>
      )}
      {updateErrors.length > 0 && (
        <details className="mb-3 text-xs text-amber-300">
          <summary className="cursor-pointer">Image errors for {updateErrors.length} {updateErrors.length === 1 ? "app" : "apps"}</summary>
          <ul className="mt-1 list-disc space-y-1 pl-5 text-secondary">
            {updateErrors.map((item) => (
              <li key={item.appName} className="whitespace-pre-line break-words"><strong>{item.appName}</strong> — {item.lastError}</li>
            ))}
          </ul>
        </details>
      )}

      {apps.length === 0 ? (
        <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
          <Code2 className="mb-3 h-10 w-10 text-muted" />
          <h3 className="text-base font-medium text-primary">
            No applications deployed yet
          </h3>
          <p className="mt-1 max-w-md text-xs text-secondary">
            Install a ready-to-run app from the catalog (like WireGuard VPN) in 1 click, or connect any Git repository with a Dockerfile.
          </p>
          <div className="mt-4 flex flex-wrap items-center justify-center gap-2">
            <DeployAppButton onClick={onCreateApp} />
            <CatalogInstallButton label="Install App" onClick={onInstallCatalogApp} />
          </div>
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
          {apps.map((app) => {
            const hasImageUpdate = updatesByName.get(app.name)?.hasUpdate;
            const isCatalog = app.sourceType === "Catalog";
            const isInlineCompose = app.deploymentMode === "InlineCompose";
            const isCompose = isInlineCompose || app.deploymentMode === "GitCompose";
            const isOpenClaw = isCatalog && app.templateId === "openclaw";
            const isForgejo = isCatalog && app.templateId === "forgejo";
            const isPlane = isCatalog && app.templateId === "plane";
            const isDeveloperTool = isForgejo || isPlane;
            const isZipline = isCatalog && app.templateId === "zipline";
            const isPicoShare = isCatalog && app.templateId === "picoshare";
            const isShotShare = isCatalog && app.templateId === "shotshare";
            const isSharing = isZipline || isPicoShare || isShotShare;
            const isCreative = isCatalog && (app.templateId === "minipaint" || app.templateId === "excalidraw");
            const isWgEasy = isCatalog && app.templateId?.toLowerCase() === "wg-easy";
            const isAdGuardHome = isCatalog && app.templateId?.toLowerCase() === "adguard-home";
            const isNextcloud = isCatalog && app.templateId?.toLowerCase() === "nextcloud";
            const isMattermost = isCatalog && app.templateId?.toLowerCase() === "mattermost";
            const isMatrix =
              (isCatalog && app.templateId?.toLowerCase() === "matrix") ||
              (app.dockerImage?.toLowerCase().includes("matrixdotorg/synapse") ?? false);
            const isUptimeKuma =
              (isCatalog && app.templateId?.toLowerCase() === "uptime-kuma") ||
              (app.dockerImage?.toLowerCase().includes("louislam/uptime-kuma") ?? false);
            const template = isCatalog
              ? appCatalog.find((t) => t.id === app.templateId) ?? null
              : null;
            const nextcloudMeta = isNextcloud
              ? app.nextcloud ?? {
                  adminUsername: "admin",
                  healthStatus: "Unknown",
                  runningContainers: 0,
                  totalContainers: 4,
                  containers: [],
                }
              : null;
            const mattermostMeta = isMattermost
              ? app.mattermost ?? {
                  siteName: "Private Chat",
                  inviteOnly: true,
                  healthStatus: "Unknown",
                  runningContainers: 0,
                  totalContainers: 2,
                  containers: [],
                }
              : null;
            const matrixMeta = isMatrix
              ? app.matrix ?? {
                  adminUsername: "admin",
                  adminMatrixId: app.domain ? `@admin:${app.domain}` : "@admin",
                  privateMode: true,
                  healthStatus: "Unknown",
                  runningContainers: 0,
                  totalContainers: 1,
                  containers: [],
                }
              : null;
            const isDeleting = deletingId === app.id;
            const isRestarting = restartingId === app.id;
            const isDeploying = app.lastDeployStatus === "Queued" || app.lastDeployStatus === "Building";
            const isStopping = stoppingId === app.id;
            const isLinkingAdGuard = linkingAdGuardId === app.id;
            const appUrl = isOpenClaw ? app.openClawUrl : app.domain
              ? `https://${app.domain}`
              : app.hostPort
              ? `http://${server.host}:${app.hostPort}`
              : null;
            const wgInternalUrl = isWgEasy
              ? `http://10.8.0.1:${app.internalPort || 51821}`
              : null;
            const adGuardMeta = isAdGuardHome
              ? app.adGuard ?? {
                  setupUrl: "http://172.28.0.10:3000",
                  adminUrl: "http://172.28.0.10",
                  vpnDnsIp: "172.28.0.10",
                  isConfigured: false,
                  isWgEasyLinked: false,
                  linkedWgEasyAppName: null,
                }
              : null;

            return (
              <div
                key={app.id}
                className="flex min-w-0 flex-col justify-between rounded-xl border border-subtle bg-card/60 p-4"
              >
                <div className="space-y-2.5">
                  <div className="flex items-start justify-between gap-3">
                    <div className="min-w-0">
                      <div className="flex flex-wrap items-center gap-2">
                        <h4 className="truncate text-base font-semibold text-primary">
                          {app.name}
                        </h4>
                        {isCatalog ? (
                          <span
                            className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[11px] font-medium ring-1 ${
                              isNextcloud || isMattermost || isMatrix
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
                            {isCompose ? <Layers className="h-3 w-3 text-accent-text" /> : <GitBranch className="h-3 w-3 text-accent-text" />}
                            {isInlineCompose ? "Compose · Pasted YAML" : isCompose ? "Compose · Git" : "Git"}
                          </span>
                        )}
                        {isDeveloperTool && (
                          (isForgejo ? ["Private Registration", "Docker Registry Enabled"] : ["Multi-Service Stack"]).map((label) => (
                            <span key={label} className="rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60">
                              {label}
                            </span>
                          ))
                        )}
                        {isNextcloud && (
                          <span className="inline-flex items-center gap-1 rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60">
                            <Layers className="h-3 w-3 text-accent-text" />
                            Nextcloud · MariaDB · Redis
                          </span>
                        )}
                        {isMattermost && (
                          <>
                            <span className="inline-flex items-center gap-1 rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60">
                              <Layers className="h-3 w-3 text-accent-text" />
                              Mattermost · PostgreSQL
                            </span>
                            {mattermostMeta?.inviteOnly && (
                              <span className="inline-flex items-center gap-1 rounded-full bg-accent/15 px-2 py-0.5 text-[11px] font-medium text-accent-text ring-1 ring-accent/30">
                                <Lock className="h-3 w-3" />
                                Invite-Only Mode
                              </span>
                            )}
                          </>
                        )}
                        {isMatrix && (
                          <>
                            <span className="inline-flex items-center gap-1 rounded-full bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary ring-1 ring-strong/60">
                              <Layers className="h-3 w-3 text-accent-text" />
                              Matrix Synapse · Element X
                            </span>
                            {matrixMeta?.privateMode && (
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

                      {isCatalog ? (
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
                          {!isInlineCompose && (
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
                      <StatusBadge status={app.lastDeployStatus} />
                      {hasImageUpdate && (
                        <span className="inline-flex items-center gap-1 whitespace-nowrap rounded-full bg-amber-500/15 px-2.5 py-0.5 text-xs font-medium text-amber-200 ring-1 ring-amber-500/30">
                          <ArrowUpCircle aria-hidden="true" className="h-3 w-3" />
                          Update Available
                        </span>
                      )}
                    </div>
                  </div>

                  <div className="flex min-w-0 flex-wrap items-center gap-x-4 gap-y-1.5 text-xs">
                    {appUrl ? (
                      <a
                        href={appUrl}
                        target="_blank"
                        rel="noopener noreferrer"
                        className="inline-flex max-w-full items-center gap-1 break-all font-mono text-xs text-sky-400 hover:text-sky-300 hover:underline"
                      >
                        <span className="truncate">{appUrl}</span>
                        <ExternalLink className="h-3 w-3 shrink-0" />
                      </a>
                    ) : (
                      <span className="font-mono text-xs text-muted">
                        {isAdGuardHome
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

                  {nextcloudMeta && (
                    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
                      <div className="flex flex-wrap items-center justify-between gap-2">
                        <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
                          <span className="inline-flex shrink-0 items-center gap-1 font-medium text-secondary">
                            <User className="h-3 w-3 text-accent-text" />
                            Admin User
                          </span>
                          <code className="rounded bg-card px-1.5 py-0.5 font-mono text-xs text-primary border border-subtle">
                            {nextcloudMeta.adminUsername}
                          </code>
                        </div>
                        <button
                          type="button"
                          onClick={() => void handleCopyUrl(nextcloudMeta.adminUsername)}
                          title="Copy Admin Username"
                          className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
                        >
                          {copiedUrl === nextcloudMeta.adminUsername ? (
                            <>
                              <Check className="h-3 w-3 text-accent-text" />
                              Copied
                            </>
                          ) : (
                            <>
                              <Copy className="h-3 w-3" />
                              Copy
                            </>
                          )}
                        </button>
                      </div>

                      {nextcloudMeta.containers.length > 0 && (
                        <div className="flex flex-wrap items-center justify-between gap-2 border-t border-subtle pt-2">
                          <div className="flex flex-wrap items-center gap-1.5">
                            <span className="text-[11px] font-medium text-secondary">
                              Stack ({nextcloudMeta.runningContainers}/{nextcloudMeta.totalContainers}):
                            </span>
                            {nextcloudMeta.containers.map((c) => {
                              const isUp = c.state.toLowerCase() === "running";
                              return (
                                <span
                                  key={c.role}
                                  title={`${c.containerName}: ${c.status}`}
                                  className={`inline-flex items-center gap-1 rounded border px-1.5 py-0.5 font-mono text-[10px] ${
                                    isUp
                                      ? "border-accent/40 bg-accent/15 text-accent-text"
                                      : "border-strong bg-card text-muted"
                                  }`}
                                >
                                  <span
                                    className={`h-1.5 w-1.5 rounded-full ${
                                      isUp ? "bg-accent-text" : "bg-muted"
                                    }`}
                                  />
                                  {c.role}
                                </span>
                              );
                            })}
                          </div>
                          {onRefreshApps && (
                            <button
                              type="button"
                              disabled={checkingAdGuardStatus}
                              onClick={() => onRefreshApps()}
                              title="Refresh stack health"
                              className="inline-flex shrink-0 items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:border-accent/50 hover:text-primary disabled:opacity-50 cursor-pointer"
                            >
                              <RefreshCw
                                className={`h-3 w-3 text-accent-text ${
                                  checkingAdGuardStatus ? "animate-spin" : ""
                                }`}
                              />
                              Refresh
                            </button>
                          )}
                        </div>
                      )}
                    </div>
                  )}

                  {mattermostMeta && (
                    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
                      <p className="text-[11px] leading-relaxed text-secondary">
                        Open the URL and create the first account—it automatically becomes System
                        Admin. Share invite links via{" "}
                        <strong className="font-medium text-primary">
                          Invite People -&gt; Copy Invite Link
                        </strong>
                        .
                      </p>

                      {mattermostMeta.containers.length > 0 && (
                        <div className="flex flex-wrap items-center justify-between gap-2 border-t border-subtle pt-2">
                          <div className="flex flex-wrap items-center gap-1.5">
                            <span className="text-[11px] font-medium text-secondary">
                              Stack ({mattermostMeta.runningContainers}/{mattermostMeta.totalContainers}):
                            </span>
                            {mattermostMeta.containers.map((c) => {
                              const isUp = c.state.toLowerCase() === "running";
                              return (
                                <span
                                  key={c.role}
                                  title={`${c.containerName}: ${c.status}`}
                                  className={`inline-flex items-center gap-1 rounded border px-1.5 py-0.5 font-mono text-[10px] ${
                                    isUp
                                      ? "border-accent/40 bg-accent/15 text-accent-text"
                                      : "border-strong bg-card text-muted"
                                  }`}
                                >
                                  <span
                                    className={`h-1.5 w-1.5 rounded-full ${
                                      isUp ? "bg-accent-text" : "bg-muted"
                                    }`}
                                  />
                                  {c.role}
                                </span>
                              );
                            })}
                          </div>
                          {onRefreshApps && (
                            <button
                              type="button"
                              disabled={checkingAdGuardStatus}
                              onClick={() => onRefreshApps()}
                              title="Refresh stack health"
                              className="inline-flex shrink-0 items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:border-accent/50 hover:text-primary disabled:opacity-50 cursor-pointer"
                            >
                              <RefreshCw
                                className={`h-3 w-3 text-accent-text ${
                                  checkingAdGuardStatus ? "animate-spin" : ""
                                }`}
                              />
                              Refresh
                            </button>
                          )}
                        </div>
                      )}
                    </div>
                  )}

                  {isOpenClaw && (
                    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
                      <div className="flex flex-wrap gap-2">
                        <span className="inline-flex items-center gap-1 rounded-full bg-accent/15 px-2 py-0.5 text-accent-text">
                          <ShieldCheck className="h-3 w-3" /> Sandboxed Network
                        </span>
                        <span className="inline-flex items-center gap-1 rounded-full border border-subtle px-2 py-0.5 text-secondary">
                          <Lock className="h-3 w-3" /> No Docker Socket
                        </span>
                      </div>
                      <div className="flex flex-wrap items-center justify-between gap-2 border-t border-subtle pt-2">
                        <span className="inline-flex items-center gap-1 font-medium text-secondary">
                          <KeyRound className="h-3 w-3 text-accent-text" />
                          Gateway Token
                          <code aria-hidden="true" className="rounded border border-subtle bg-card px-1.5 py-0.5 font-mono text-primary">••••••••</code>
                        </span>
                        <button
                          type="button"
                          disabled={gatewayTokenStatus[app.id] === "Copying…"}
                          onClick={() => void copyGatewayToken(app)}
                          aria-label="Copy OpenClaw Gateway Token"
                          className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary disabled:opacity-50 cursor-pointer"
                        >
                          {gatewayTokenStatus[app.id] === "Copied" ? <Check className="h-3 w-3 text-accent-text" /> : <Copy className="h-3 w-3" />}
                          {gatewayTokenStatus[app.id] === "Copied" ? "Copied" : "Copy"}
                        </button>
                      </div>
                      {gatewayTokenStatus[app.id] && gatewayTokenStatus[app.id] !== "Copied" && (
                        <p role="status" className="text-secondary">{gatewayTokenStatus[app.id]}</p>
                      )}
                    </div>
                  )}

                  {isZipline && (
                    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs text-secondary">
                      <p>Create your administrator account on the Zipline setup screen on first visit.</p>
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="font-medium">Zipline v3 initial login</span>
                        {[
                          { label: "username", value: "administrator" },
                          { label: "password", value: "password" },
                        ].map(({ label, value }) => (
                          <button
                            key={label}
                            type="button"
                            aria-label={`Copy Zipline v3 ${label}`}
                            className={credentialButtonClass}
                            onClick={() => void handleCopyUrl(value)}
                          >
                            <code className="text-primary">{value}</code>
                            {copiedUrl === value ? <Check className="h-3 w-3 text-accent-text" /> : <Copy className="h-3 w-3" />}
                          </button>
                        ))}
                      </div>
                      <p>If you sign in with the v3 default password, change it immediately.</p>
                    </div>
                  )}

                  {isPicoShare && <PicoShareCredentials app={app} />}
                  {isDeveloperTool && <DeveloperToolCredentials app={app} />}

                  {isShotShare && (
                    <p className="rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs text-secondary">
                      Open ShotShare and select Register to create your first account.
                    </p>
                  )}

                  {isCreative && (
                    <div className="flex flex-wrap items-center gap-x-2 gap-y-1 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs text-secondary">
                      <span className="inline-flex items-center gap-1 font-medium text-accent-text">
                        <Image className="h-3 w-3" aria-hidden="true" />
                        Client-Side Processing
                      </span>
                      <span>Your work stays in the browser. Estimated server RAM is ~20 MB per app.</span>
                    </div>
                  )}

                  {matrixMeta && (
                    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
                      <div className="flex flex-wrap items-center justify-between gap-2">
                        <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
                          <span className="inline-flex shrink-0 items-center gap-1 font-medium text-secondary">
                            <User className="h-3 w-3 text-accent-text" />
                            Admin User
                          </span>
                          <code className="rounded border border-subtle bg-card px-1.5 py-0.5 font-mono text-xs text-primary">
                            {matrixMeta.adminMatrixId}
                          </code>
                        </div>
                        <button
                          type="button"
                          onClick={() => void handleCopyUrl(matrixMeta.adminMatrixId)}
                          title="Copy Matrix Admin ID"
                          className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
                        >
                          {copiedUrl === matrixMeta.adminMatrixId ? (
                            <>
                              <Check className="h-3 w-3 text-accent-text" />
                              Copied
                            </>
                          ) : (
                            <>
                              <Copy className="h-3 w-3" />
                              Copy
                            </>
                          )}
                        </button>
                      </div>

                      {matrixMeta.containers.length > 0 && (
                        <div className="flex flex-wrap items-center justify-between gap-2 border-t border-subtle pt-2">
                          <div className="flex flex-wrap items-center gap-1.5">
                            <span className="text-[11px] font-medium text-secondary">
                              Stack ({matrixMeta.runningContainers}/{matrixMeta.totalContainers}):
                            </span>
                            {matrixMeta.containers.map((c) => {
                              const isUp =
                                c.state.toLowerCase() === "running" &&
                                !c.status.toLowerCase().includes("unhealthy");
                              return (
                                <span
                                  key={c.role}
                                  title={`${c.containerName}: ${c.status}`}
                                  className={`inline-flex items-center gap-1 rounded border px-1.5 py-0.5 font-mono text-[10px] ${
                                    isUp
                                      ? "border-accent/40 bg-accent/15 text-accent-text"
                                      : "border-strong bg-card text-muted"
                                  }`}
                                >
                                  <span
                                    className={`h-1.5 w-1.5 rounded-full ${
                                      isUp ? "bg-accent-text" : "bg-muted"
                                    }`}
                                  />
                                  {c.role}
                                </span>
                              );
                            })}
                          </div>
                          {onRefreshApps && (
                            <button
                              type="button"
                              disabled={checkingAdGuardStatus}
                              onClick={() => onRefreshApps()}
                              title="Refresh container health"
                              className="inline-flex shrink-0 items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:border-accent/50 hover:text-primary disabled:opacity-50 cursor-pointer"
                            >
                              <RefreshCw
                                className={`h-3 w-3 text-accent-text ${
                                  checkingAdGuardStatus ? "animate-spin" : ""
                                }`}
                              />
                              Refresh
                            </button>
                          )}
                        </div>
                      )}
                    </div>
                  )}

                  {wgInternalUrl && (
                    <div
                      title="Use this URL while connected to VPN"
                      className="flex flex-wrap items-center justify-between gap-x-2 gap-y-1 rounded-lg border border-subtle bg-elevated/60 px-2.5 py-1.5 text-xs"
                    >
                      <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
                        <span className="inline-flex shrink-0 items-center gap-1 font-medium text-secondary">
                          <Lock className="h-3 w-3 text-accent-text" />
                          VPN Internal UI
                        </span>
                        <a
                          href={wgInternalUrl}
                          target="_blank"
                          rel="noopener noreferrer"
                          title="Use this URL while connected to VPN"
                          className="inline-flex items-center gap-1 font-mono text-xs text-accent-text hover:underline"
                        >
                          {wgInternalUrl}
                          <ExternalLink className="h-3 w-3 shrink-0" />
                        </a>
                      </div>
                      <span className="text-[11px] text-muted">
                        Use this URL while connected to VPN
                      </span>
                    </div>
                  )}

                  {adGuardMeta && (
                    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
                      <div className="space-y-1.5">
                        {!adGuardMeta.isConfigured ? (
                          <>
                            <div className="flex flex-wrap items-center justify-between gap-2">
                              <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
                                <span className="inline-flex shrink-0 items-center gap-1 font-medium text-primary">
                                  <Lock className="h-3 w-3 text-emerald-400" />
                                  Setup Wizard
                                </span>
                                <a
                                  href={adGuardMeta.setupUrl}
                                  target="_blank"
                                  rel="noopener noreferrer"
                                  className="inline-flex items-center gap-1 font-mono text-xs text-accent-text hover:underline"
                                >
                                  {adGuardMeta.setupUrl}
                                  <ExternalLink className="h-3 w-3 shrink-0" />
                                </a>
                              </div>
                              <button
                                type="button"
                                onClick={() => void handleCopyUrl(adGuardMeta.setupUrl)}
                                title="Copy Setup Wizard URL"
                                className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
                              >
                                {copiedUrl === adGuardMeta.setupUrl ? (
                                  <>
                                    <Check className="h-3 w-3 text-emerald-400" />
                                    Copied
                                  </>
                                ) : (
                                  <>
                                    <Copy className="h-3 w-3" />
                                    Copy
                                  </>
                                )}
                              </button>
                            </div>
                            <div className="flex flex-wrap items-center justify-between gap-2">
                              <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
                                <span className="inline-flex shrink-0 items-center gap-1 font-medium text-secondary">
                                  Admin Dashboard (after setup)
                                </span>
                                <a
                                  href={adGuardMeta.adminUrl}
                                  target="_blank"
                                  rel="noopener noreferrer"
                                  className="inline-flex items-center gap-1 font-mono text-xs text-secondary hover:text-primary hover:underline"
                                >
                                  {adGuardMeta.adminUrl}
                                  <ExternalLink className="h-3 w-3 shrink-0" />
                                </a>
                              </div>
                              <button
                                type="button"
                                onClick={() => void handleCopyUrl(adGuardMeta.adminUrl)}
                                title="Copy Admin Dashboard URL"
                                className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
                              >
                                {copiedUrl === adGuardMeta.adminUrl ? (
                                  <>
                                    <Check className="h-3 w-3 text-emerald-400" />
                                    Copied
                                  </>
                                ) : (
                                  <>
                                    <Copy className="h-3 w-3" />
                                    Copy
                                  </>
                                )}
                              </button>
                            </div>
                          </>
                        ) : (
                          <div className="flex flex-wrap items-center justify-between gap-2">
                            <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
                              <span className="inline-flex shrink-0 items-center gap-1 font-medium text-primary">
                                <Lock className="h-3 w-3 text-emerald-400" />
                                Admin Dashboard
                              </span>
                              <a
                                href={adGuardMeta.adminUrl}
                                target="_blank"
                                rel="noopener noreferrer"
                                className="inline-flex items-center gap-1 font-mono text-xs text-accent-text hover:underline"
                              >
                                {adGuardMeta.adminUrl}
                                <ExternalLink className="h-3 w-3 shrink-0" />
                              </a>
                            </div>
                            <button
                              type="button"
                              onClick={() => void handleCopyUrl(adGuardMeta.adminUrl)}
                              title="Copy Admin Dashboard URL"
                              className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
                            >
                              {copiedUrl === adGuardMeta.adminUrl ? (
                                <>
                                  <Check className="h-3 w-3 text-emerald-400" />
                                  Copied
                                </>
                              ) : (
                                <>
                                  <Copy className="h-3 w-3" />
                                  Copy
                                </>
                              )}
                            </button>
                          </div>
                        )}
                      </div>

                      <div className="space-y-2 border-t border-subtle pt-2 text-[11px] leading-relaxed text-secondary">
                        {!adGuardMeta.isConfigured ? (
                          <div className="flex flex-wrap items-center justify-between gap-2">
                            <p className="min-w-0 flex-1">
                              Complete the setup wizard at{" "}
                              <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                                {adGuardMeta.setupUrl}
                              </code>{" "}
                              over VPN first so port 53 becomes active (WireGuard stays untouched so your internet does not drop).
                            </p>
                            {onRefreshApps && (
                              <button
                                type="button"
                                disabled={checkingAdGuardStatus}
                                onClick={() => onRefreshApps()}
                                className="inline-flex shrink-0 items-center gap-1 rounded-md border border-strong bg-card px-2 py-1 text-[11px] font-medium text-primary transition hover:border-accent/50 hover:bg-card-hover disabled:opacity-50 cursor-pointer"
                              >
                                <RefreshCw
                                  className={`h-3 w-3 text-accent-text ${
                                    checkingAdGuardStatus ? "animate-spin" : ""
                                  }`}
                                />
                                {checkingAdGuardStatus ? "Checking..." : "Check Status"}
                              </button>
                            )}
                          </div>
                        ) : !adGuardMeta.isWgEasyLinked ? (
                          <div className="flex flex-wrap items-center justify-between gap-2">
                            <p className="min-w-0 flex-1">
                              AdGuard Home is configured and ready.
                              {hasWgEasyOnServer
                                ? " Link it to WireGuard so new VPN clients automatically receive "
                                : " Point WireGuard clients to "}
                              <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                                DNS = {adGuardMeta.vpnDnsIp}
                              </code>
                              .
                            </p>
                            {hasWgEasyOnServer && onLinkAdGuardToWireGuard && (
                              <button
                                type="button"
                                disabled={isLinkingAdGuard || isRestarting || isStopping}
                                onClick={async () => {
                                  const confirmed = await confirm({
                                    title: "Link WireGuard DNS to AdGuard Home?",
                                    description: `This sets WG_DEFAULT_DNS=${adGuardMeta.vpnDnsIp} and recreates the WireGuard container without losing existing peers or keys. Active VPN sessions will briefly disconnect — if you are connected via this VPN right now, toggle your VPN off and back on afterward.`,
                                    confirmLabel: "Link WireGuard DNS",
                                    cancelLabel: "Cancel",
                                  });
                                  if (confirmed) {
                                    onLinkAdGuardToWireGuard(app);
                                  }
                                }}
                                className="inline-flex shrink-0 items-center gap-1.5 rounded-md bg-emerald-600 px-2.5 py-1 text-[11px] font-medium text-white transition hover:bg-emerald-500 disabled:opacity-50 cursor-pointer"
                              >
                                {isLinkingAdGuard ? (
                                  <Loader2 className="h-3 w-3 animate-spin" />
                                ) : (
                                  <Link2 className="h-3 w-3" />
                                )}
                                {isLinkingAdGuard ? "Linking..." : "Link WireGuard DNS"}
                              </button>
                            )}
                          </div>
                        ) : (
                          <>
                            <div className="flex flex-wrap items-center justify-between gap-2">
                              <p className="min-w-0 flex-1">
                                New WireGuard peers automatically use{" "}
                                <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                                  DNS = {adGuardMeta.vpnDnsIp}
                                </code>
                                . Update existing peers manually if needed.
                              </p>
                              {onUnlinkAdGuardFromWireGuard && (
                                <button
                                  type="button"
                                  disabled={isLinkingAdGuard || isRestarting || isStopping}
                                  onClick={async () => {
                                    const confirmed = await confirm({
                                      title: "Unlink WireGuard DNS?",
                                      description: `This reverts WG_DEFAULT_DNS back to 1.1.1.1 and recreates the WireGuard container without losing peers or keys. If you are connected via this VPN right now, toggle your VPN off and back on afterward.`,
                                      confirmLabel: "Unlink DNS",
                                      cancelLabel: "Cancel",
                                    });
                                    if (confirmed) {
                                      onUnlinkAdGuardFromWireGuard(app);
                                    }
                                  }}
                                  className="inline-flex shrink-0 items-center gap-1 rounded-md border border-strong bg-card px-2 py-1 text-[11px] font-medium text-secondary transition hover:border-amber-500/40 hover:text-amber-300 disabled:opacity-50 cursor-pointer"
                                >
                                  {isLinkingAdGuard ? (
                                    <Loader2 className="h-3 w-3 animate-spin" />
                                  ) : (
                                    <Unlink className="h-3 w-3" />
                                  )}
                                  {isLinkingAdGuard ? "Updating..." : "Unlink DNS"}
                                </button>
                              )}
                            </div>
                            <p>
                              To pause filtering without breaking VPN DNS, use{" "}
                              <strong className="font-medium text-primary">
                                Disable protection
                              </strong>{" "}
                              inside AdGuard (
                              <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                                {adGuardMeta.adminUrl}
                              </code>
                              ) or set{" "}
                              <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                                DNS = 1.1.1.1
                              </code>{" "}
                              on a specific client.
                            </p>
                          </>
                        )}
                      </div>
                    </div>
                  )}
                </div>

                <div className="mt-4 flex flex-wrap items-center justify-end gap-2 border-t border-subtle/80 pt-3">
                  {hasImageUpdate && !isDeleting && (
                    <button
                      type="button"
                      disabled={checkingUpdates || isRestarting || isStopping}
                      onClick={() => setUpdateCandidate(app)}
                      className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
                    >
                      <ArrowUpCircle aria-hidden="true" className="h-3.5 w-3.5 text-amber-300" />
                      Update
                    </button>
                  )}
                  {isDeleting ? (
                    <span className="inline-flex items-center gap-1.5 text-xs text-secondary">
                      <Loader2 className="h-3.5 w-3.5 animate-spin text-rose-400" />
                      Deleting...
                    </span>
                  ) : (
                    <>
                      {isCatalog ? (
                        <>
                          <button
                            type="button"
                            disabled={isRestarting || isStopping}
                            onClick={() => onRestartApp(app)}
                            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
                          >
                            {isRestarting ? (
                              <Loader2 className="h-3.5 w-3.5 animate-spin text-accent-text" />
                            ) : (
                              <RefreshCw className="h-3.5 w-3.5 text-accent-text" />
                            )}
                            {isRestarting ? "Restarting..." : "Restart"}
                          </button>

                          {isAdGuardHome && onStopApp && (
                            <button
                              type="button"
                              disabled={isStopping || isRestarting}
                              onClick={async () => {
                                if (adGuardMeta?.isWgEasyLinked) {
                                  const confirmed = await confirm({
                                    title: "Stop AdGuard Home?",
                                    description: `Stopping "${app.name}" completely will interrupt DNS resolution for WireGuard VPN clients configured with ${adGuardMeta.vpnDnsIp}. For temporary pauses, use "Disable protection" inside AdGuard (${adGuardMeta.adminUrl}) instead.`,
                                    confirmLabel: "Stop Container",
                                    cancelLabel: "Cancel",
                                    variant: "danger",
                                  });
                                  if (!confirmed) return;
                                }
                                onStopApp(app);
                              }}
                              className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-amber-400 transition hover:bg-amber-500/15 disabled:opacity-50 cursor-pointer"
                            >
                              {isStopping ? (
                                <Loader2 className="h-3.5 w-3.5 animate-spin" />
                              ) : (
                                <Square className="h-3.5 w-3.5" />
                              )}
                              {isStopping ? "Stopping..." : "Stop"}
                            </button>
                          )}
                        </>
                      ) : (
                        <>
                          <button
                            onClick={() => isDeploying ? onOpenHistory(app) : onDeployApp(app)}
                            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-accent px-2.5 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer"
                          >
                            <Rocket className="h-3.5 w-3.5" />
                            {isDeploying ? "View deployment" : app.lastDeployedAt ? "Redeploy" : "Deploy"}
                          </button>

                          {!isCompose && (
                            <button
                              type="button"
                              disabled={isDeploying || !app.previousCommitHash}
                              onClick={() => setRollbackCandidate(app)}
                              title={
                                app.previousCommitHash
                                  ? `Rollback to ${app.previousCommitHash}`
                                  : "No previous release available"
                              }
                              className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-amber-300 ring-1 ring-amber-500/20 transition hover:bg-amber-500/15 hover:text-amber-200 disabled:cursor-not-allowed disabled:text-muted disabled:ring-strong/50 disabled:hover:bg-elevated cursor-pointer"
                            >
                              <RotateCcw className="h-3.5 w-3.5" />
                              Rollback
                            </button>
                          )}
                        </>
                      )}

                      {isMatrix && onOpenMatrixUsers && (
                        <button
                          type="button"
                          onClick={() => onOpenMatrixUsers(app)}
                          className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-accent/15 px-2.5 py-1.5 text-xs font-medium text-accent-text ring-1 ring-accent/30 transition hover:bg-accent/25 cursor-pointer"
                        >
                          <SlidersHorizontal className="h-3.5 w-3.5" />
                          Settings
                        </button>
                      )}

                      {(isWgEasy || isAdGuardHome || isMatrix || isUptimeKuma || isOpenClaw || isSharing || isCreative || isDeveloperTool) && (
                        <button
                          type="button"
                          onClick={() =>
                            onOpenDocs(
                              isDeveloperTool
                                ? DEVELOPER_TOOLS_DOC_ID
                                : isMatrix
                                ? MATRIX_DOC_ID
                                : isAdGuardHome
                                ? ADGUARD_DOC_ID
                                : isUptimeKuma
                                ? UPTIME_KUMA_DOC_ID
                                : isOpenClaw
                                ? OPENCLAW_DOC_ID
                                : isSharing
                                ? SCREENSHOT_SHARING_DOC_ID
                                : isCreative
                                ? CREATIVE_TOOLS_DOC_ID
                                : WIREGUARD_DOC_ID
                            )
                          }
                          className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-accent/15 px-2.5 py-1.5 text-xs font-medium text-accent-text ring-1 ring-accent/30 transition hover:bg-accent/25 cursor-pointer"
                        >
                          <BookOpen className="h-3.5 w-3.5" />
                          Setup Guide
                        </button>
                      )}

                      {!isCompose && (
                        <button
                          onClick={() => onOpenLogs(app)}
                          className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                        >
                          <Terminal className="h-3.5 w-3.5" />
                          Logs
                        </button>
                      )}

                      {!isCatalog && (
                        <button
                          onClick={() => onOpenHistory(app)}
                          className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                        >
                          <History className="h-3.5 w-3.5" />
                          History
                        </button>
                      )}

                      {!isOpenClaw && !isDeveloperTool && <button
                        disabled={isDeploying}
                        onClick={() => onEditApp(app)}
                        className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
                      >
                        <Settings className="h-3.5 w-3.5" />
                        Settings / .env
                      </button>}

                      <button
                        disabled={isDeploying}
                        onClick={async () => {
                          if (isCompose || isNextcloud || isMattermost || isMatrix || isOpenClaw || isDeveloperTool) {
                            setRemoveVolumes(false);
                            setUninstallCandidate(app);
                            return;
                          }
                          const extraUfwNote =
                            isCatalog && app.extraPorts.length > 0
                              ? ` Any matching UFW rules (${app.extraPorts
                                  .map((p) => `${p.hostPort}/${p.protocol}`)
                                  .join(", ")}) will also be removed.`
                              : "";
                          const wgRevertNote =
                            adGuardMeta?.isWgEasyLinked
                              ? ` Linked WireGuard (${adGuardMeta.linkedWgEasyAppName ?? "wg-easy"}) will automatically revert WG_DEFAULT_DNS to 1.1.1.1 without touching existing peers.`
                              : "";
                          const confirmed = await confirm({
                            title: "Delete Application",
                            description: isCatalog
                              ? `Delete app "${app.name}"? This stops and removes its container and deletes /opt/devopstools/apps/${app.name}.${extraUfwNote}${wgRevertNote}`
                              : `Delete app "${app.name}"? This stops its container, removes the built image, and deletes /opt/devopstools/apps/${app.name}.`,
                            confirmLabel: "Delete",
                            cancelLabel: "Cancel",
                            variant: "danger",
                          });
                          if (confirmed) {
                            onDeleteApp(app, true);
                          }
                        }}
                        title="Delete Application"
                        className="inline-flex min-h-[36px] min-w-[36px] items-center justify-center rounded-md bg-elevated p-1.5 text-secondary transition hover:bg-rose-500/20 hover:text-rose-400 disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
                      >
                        <Trash2 className="h-3.5 w-3.5" />
                      </button>
                    </>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      )}

      {updateCandidate && (
        <AppImageUpdateModal
          app={updateCandidate}
          onClose={() => setUpdateCandidate(null)}
          onStatus={(status) => setUpdates((current) => [...current.filter((item) => item.appName !== status.appName), status])}
        />
      )}

      {uninstallCandidate && (
        <div
          role="dialog"
          aria-modal="true"
          className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
          onClick={(e) => {
            if (e.target === e.currentTarget) setUninstallCandidate(null);
          }}
        >
          <div className="w-[calc(100%-1.5rem)] max-w-md max-h-[90dvh] overflow-y-auto rounded-xl border border-subtle bg-card shadow-2xl">
            <div className="flex items-center justify-between border-b border-subtle px-5 py-3.5">
              <div className="flex items-center gap-2.5">
                <div className="flex h-8 w-8 items-center justify-center rounded-lg border border-strong bg-elevated text-accent-text">
                  <AlertTriangle className="h-4 w-4" />
                </div>
                <h3 className="text-sm font-semibold text-primary">
                  Uninstall {uninstallCandidate.name}?
                </h3>
              </div>
              <button
                type="button"
                onClick={() => setUninstallCandidate(null)}
                className="rounded-md p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="px-5 py-4 space-y-3">
              {["GitCompose", "InlineCompose"].includes(uninstallCandidate.deploymentMode) ? (
                <p className="text-xs leading-relaxed text-secondary">
                  This will stop and remove the containers in this Compose project.
                </p>
              ) : ["forgejo", "plane"].includes(uninstallCandidate.templateId ?? "") ? (
                <p className="text-xs leading-relaxed text-secondary">
                  This will remove the application’s Docker Compose containers, network, and HTTPS route.
                  Any Git SSH firewall rule added for Forgejo will also be removed.
                </p>
              ) : uninstallCandidate.templateId === "openclaw" ? (
                <p className="text-xs leading-relaxed text-secondary">
                  This will remove the OpenClaw container, its isolated network, and its HTTPS route.
                </p>
              ) : uninstallCandidate.templateId?.toLowerCase() === "matrix" ? (
                <p className="text-xs leading-relaxed text-secondary">
                  This will stop and remove the Matrix (Synapse) container (
                  <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">
                    {uninstallCandidate.name}
                  </code>
                  ) and disconnect its Caddy HTTPS route.
                </p>
              ) : uninstallCandidate.templateId?.toLowerCase() === "mattermost" ? (
                <p className="text-xs leading-relaxed text-secondary">
                  This will stop and remove the Mattermost stack containers (
                  <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">
                    mattermost
                  </code>
                  ,{" "}
                  <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">
                    postgres
                  </code>
                  ) and the isolated{" "}
                  <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">
                    mattermost-net
                  </code>{" "}
                  network.
                </p>
              ) : (
                <p className="text-xs leading-relaxed text-secondary">
                  This will stop and remove the Nextcloud stack containers (
                  <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">app</code>,{" "}
                  <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">db</code>,{" "}
                  <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">redis</code>,{" "}
                  <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">cron</code>) and the
                  isolated <code className="rounded bg-elevated px-1 py-0.5 font-mono text-primary">nextcloud-net</code>{" "}
                  network.
                </p>
              )}

              <label className="flex items-start gap-2.5 rounded-lg border border-strong bg-elevated/60 p-3 text-xs text-secondary cursor-pointer">
                <input
                  type="checkbox"
                  checked={removeVolumes}
                  onChange={(e) => setRemoveVolumes(e.target.checked)}
                  className="mt-0.5 rounded border-strong bg-input accent-accent"
                />
                <span className="space-y-1">
                  <span className="block font-medium text-primary">
                    Also permanently delete persistent data volumes
                  </span>
                  <span className="block text-[11px] leading-relaxed text-secondary">
                    {["GitCompose", "InlineCompose"].includes(uninstallCandidate.deploymentMode) ? (
                      removeVolumes
                        ? "Compose-managed volumes and the project directory will be permanently deleted."
                        : "The project's data volumes and files will stay on the VM."
                    ) : ["forgejo", "plane"].includes(uninstallCandidate.templateId ?? "") ? (
                      removeVolumes
                        ? "Application data and stored deployment credentials will be permanently deleted."
                        : "Application data and deployment credentials will stay on the VM."
                    ) : uninstallCandidate.templateId === "openclaw" ? (
                      removeVolumes
                        ? "OpenClaw configuration, workspace, and conversations will be permanently deleted."
                        : "The OpenClaw configuration, workspace, and conversations will stay on the VM."
                    ) : uninstallCandidate.templateId?.toLowerCase() === "matrix" ? (
                      removeVolumes ? (
                        <>
                          Warning: All persistent Matrix signing keys, database,{" "}
                          <code className="font-mono text-primary">homeserver.yaml</code>, and
                          uploaded media in{" "}
                          <code className="font-mono text-primary">./data</code> under{" "}
                          <code className="font-mono text-primary">
                            /opt/devopstools/apps/{uninstallCandidate.name}
                          </code>{" "}
                          will be permanently deleted.
                        </>
                      ) : (
                        <>
                          Persistent server signing keys, database, and media in{" "}
                          <code className="font-mono text-primary">./data</code> under{" "}
                          <code className="font-mono text-primary">
                            /opt/devopstools/apps/{uninstallCandidate.name}
                          </code>{" "}
                          will be preserved on the server so your Matrix homeserver identity and
                          history are not deleted accidentally.
                        </>
                      )
                    ) : uninstallCandidate.templateId?.toLowerCase() === "mattermost" ? (
                      removeVolumes ? (
                        <>
                          Warning: All persistent chat history, uploaded files, and configuration in{" "}
                          <code className="font-mono text-primary">./mattermost</code> and
                          PostgreSQL database files in{" "}
                          <code className="font-mono text-primary">./postgres</code> under{" "}
                          <code className="font-mono text-primary">
                            /opt/devopstools/apps/{uninstallCandidate.name}
                          </code>{" "}
                          will be permanently deleted.
                        </>
                      ) : (
                        <>
                          Persistent chat data, uploaded files (
                          <code className="font-mono text-primary">./mattermost</code>), and
                          PostgreSQL data (
                          <code className="font-mono text-primary">./postgres</code>) will be
                          preserved on the server so your messages and files are not deleted
                          accidentally.
                        </>
                      )
                    ) : removeVolumes ? (
                      <>
                        Warning: All cloud files in{" "}
                        <code className="font-mono text-primary">./html</code>, MariaDB data in{" "}
                        <code className="font-mono text-primary">./db</code>, and Redis data in{" "}
                        <code className="font-mono text-primary">./redis</code> under{" "}
                        <code className="font-mono text-primary">
                          /opt/devopstools/apps/{uninstallCandidate.name}
                        </code>{" "}
                        will be permanently deleted.
                      </>
                    ) : (
                      <>
                        Persistent data volumes (<code className="font-mono text-primary">./html</code>,{" "}
                        <code className="font-mono text-primary">./db</code>,{" "}
                        <code className="font-mono text-primary">./redis</code>) will be preserved on the
                        server so your cloud files are not deleted accidentally.
                      </>
                    )}
                  </span>
                </span>
              </label>
            </div>

            <div className="flex items-center justify-end gap-2 border-t border-subtle bg-card/60 px-5 py-3">
              <button
                type="button"
                onClick={() => setUninstallCandidate(null)}
                className="rounded-lg border border-strong bg-elevated px-3.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={() => {
                  const target = uninstallCandidate;
                  const shouldRemoveVolumes = removeVolumes;
                  setUninstallCandidate(null);
                  onDeleteApp(target, shouldRemoveVolumes);
                }}
                className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-3.5 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer"
              >
                <Trash2 className="h-3.5 w-3.5" />
                {removeVolumes ? "Uninstall & Delete Volumes" : "Uninstall (Keep Data)"}
              </button>
            </div>
          </div>
        </div>
      )}

      {rollbackCandidate && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
          onClick={(e) => {
            if (e.target === e.currentTarget) setRollbackCandidate(null);
          }}
        >
          <div className="w-[calc(100%-1.5rem)] max-w-md max-h-[90dvh] overflow-y-auto rounded-xl border border-subtle bg-card shadow-2xl">
            <div className="flex items-center justify-between border-b border-subtle px-5 py-3.5">
              <div className="flex items-center gap-2.5">
                <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-amber-500/15 text-amber-400">
                  <RotateCcw className="h-4 w-4" />
                </div>
                <h3 className="text-sm font-semibold text-primary">
                  Rollback {rollbackCandidate.name}
                </h3>
              </div>
              <button
                type="button"
                onClick={() => setRollbackCandidate(null)}
                className="rounded-md p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="px-5 py-4 space-y-2">
              <p className="text-sm text-primary">
                Roll back to previous release (
                <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-amber-300">
                  {rollbackCandidate.previousCommitHash}
                </code>
                ) without rebuilding?
              </p>
              <p className="text-xs text-secondary">
                This restores the cached previous Docker image and restarts the container immediately using the current environment settings.
              </p>
            </div>

            <div className="flex items-center justify-end gap-2 border-t border-subtle bg-card/60 px-5 py-3">
              <button
                type="button"
                onClick={() => setRollbackCandidate(null)}
                className="rounded-lg bg-elevated px-3.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={() => {
                  const target = rollbackCandidate;
                  setRollbackCandidate(null);
                  onRollbackApp(target);
                }}
                className="inline-flex items-center gap-1.5 rounded-lg bg-amber-600 px-3.5 py-1.5 text-xs font-medium text-white transition hover:bg-amber-500 cursor-pointer"
              >
                <RotateCcw className="h-3.5 w-3.5" />
                Rollback
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
