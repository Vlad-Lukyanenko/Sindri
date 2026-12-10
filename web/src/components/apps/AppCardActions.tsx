import {
  ArrowUpCircle,
  BookOpen,
  History,
  Layers,
  Loader2,
  RefreshCw,
  Rocket,
  RotateCcw,
  Settings,
  SlidersHorizontal,
  Square,
  Terminal,
  Trash2,
} from "lucide-react";
import { useConfirm } from "../ConfirmDialog";
import {
  ADGUARD_DOC_ID,
  CREATIVE_TOOLS_DOC_ID,
  DEVELOPER_TOOLS_DOC_ID,
  MATRIX_DOC_ID,
  OPENCLAW_DOC_ID,
  SCREENSHOT_SHARING_DOC_ID,
  UPTIME_KUMA_DOC_ID,
  WIREGUARD_DOC_ID,
} from "../../docs/docsRegistry";
import type { ContainerItem, WebApp } from "../../types";
import type { AppCardModel } from "./appCardModel";
import { AppShellAction } from "./AppShellAction";

interface AppCardActionsProps {
  app: WebApp;
  model: AppCardModel;
  hasImageUpdate: boolean;
  isDeleting: boolean;
  isRestarting: boolean;
  isStopping: boolean;
  isDeploying: boolean;
  checkingUpdates: boolean;
  onRequestUpdate: (app: WebApp) => void;
  onRequestRollback: (app: WebApp) => void;
  onRequestUninstall: (app: WebApp) => void;
  onDelete: (app: WebApp, removeVolumes?: boolean) => void;
  onRestart: (app: WebApp) => void;
  onStop?: (app: WebApp) => void;
  onDeploy: (app: WebApp) => void;
  onOpenHistory: (app: WebApp) => void;
  onOpenLogs: (app: WebApp) => void;
  onOpenStackLogs: (app: WebApp) => void;
  onOpenShell: (app: WebApp, container: ContainerItem) => void;
  onOpenMatrixUsers?: (app: WebApp) => void;
  onOpenDocs: (docId: string) => void;
  onEdit: (app: WebApp) => void;
}

export function AppCardActions({
  app,
  model,
  hasImageUpdate,
  isDeleting,
  isRestarting,
  isStopping,
  isDeploying,
  checkingUpdates,
  onRequestUpdate,
  onRequestRollback,
  onRequestUninstall,
  onDelete,
  onRestart,
  onStop,
  onDeploy,
  onOpenHistory,
  onOpenLogs,
  onOpenStackLogs,
  onOpenShell,
  onOpenMatrixUsers,
  onOpenDocs,
  onEdit,
}: AppCardActionsProps) {
  const confirm = useConfirm();
  const { adGuardMeta } = model;

  const docsId = model.isDeveloperTool
    ? DEVELOPER_TOOLS_DOC_ID
    : model.isMatrix
    ? MATRIX_DOC_ID
    : model.isAdGuardHome
    ? ADGUARD_DOC_ID
    : model.isUptimeKuma
    ? UPTIME_KUMA_DOC_ID
    : model.isOpenClaw
    ? OPENCLAW_DOC_ID
    : model.isSharing
    ? SCREENSHOT_SHARING_DOC_ID
    : model.isCreative
    ? CREATIVE_TOOLS_DOC_ID
    : WIREGUARD_DOC_ID;

  const showDocs =
    model.isWgEasy ||
    model.isAdGuardHome ||
    model.isMatrix ||
    model.isUptimeKuma ||
    model.isOpenClaw ||
    model.isSharing ||
    model.isCreative ||
    model.isDeveloperTool;

  const showStackLogs =
    model.isCompose ||
    model.appContainers.length > 1 ||
    model.isNextcloud ||
    model.isMattermost ||
    model.isMatrix ||
    model.isOpenClaw ||
    model.isDeveloperTool ||
    model.isZipline;

  return (
    <div className="mt-4 flex flex-wrap items-center justify-end gap-2 border-t border-subtle/80 pt-3">
      {hasImageUpdate && !isDeleting && (
        <button
          type="button"
          disabled={checkingUpdates || isRestarting || isStopping}
          onClick={() => onRequestUpdate(app)}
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
          {model.isCatalog ? (
            <>
              <button
                type="button"
                disabled={isRestarting || isStopping}
                onClick={() => onRestart(app)}
                className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
              >
                {isRestarting ? (
                  <Loader2 className="h-3.5 w-3.5 animate-spin text-accent-text" />
                ) : (
                  <RefreshCw className="h-3.5 w-3.5 text-accent-text" />
                )}
                {isRestarting ? "Restarting..." : "Restart"}
              </button>

              {model.isAdGuardHome && onStop && (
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
                    onStop(app);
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
                onClick={() => (isDeploying ? onOpenHistory(app) : onDeploy(app))}
                className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-accent px-2.5 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer"
              >
                <Rocket className="h-3.5 w-3.5" />
                {isDeploying ? "View deployment" : app.lastDeployedAt ? "Redeploy" : "Deploy"}
              </button>

              {!model.isCompose && (
                <button
                  type="button"
                  disabled={isDeploying || !app.previousCommitHash}
                  onClick={() => onRequestRollback(app)}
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

          {model.isMatrix && onOpenMatrixUsers && (
            <button
              type="button"
              onClick={() => onOpenMatrixUsers(app)}
              className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-accent/15 px-2.5 py-1.5 text-xs font-medium text-accent-text ring-1 ring-accent/30 transition hover:bg-accent/25 cursor-pointer"
            >
              <SlidersHorizontal className="h-3.5 w-3.5" />
              Settings
            </button>
          )}

          {showDocs && (
            <button
              type="button"
              onClick={() => onOpenDocs(docsId)}
              className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-accent/15 px-2.5 py-1.5 text-xs font-medium text-accent-text ring-1 ring-accent/30 transition hover:bg-accent/25 cursor-pointer"
            >
              <BookOpen className="h-3.5 w-3.5" />
              Setup Guide
            </button>
          )}

          {showStackLogs && (
            <button
              onClick={() => onOpenStackLogs(app)}
              title="View aggregated logs for the whole Compose stack"
              className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
            >
              <Layers className="h-3.5 w-3.5 text-info" />
              Stack Logs
            </button>
          )}

          {!model.isCompose && (
            <button
              onClick={() => onOpenLogs(app)}
              className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
            >
              <Terminal className="h-3.5 w-3.5" />
              Logs
            </button>
          )}

          <AppShellAction
            containers={model.appContainers}
            disabled={isDeploying || isRestarting || isStopping}
            onSelect={(container) => onOpenShell(app, container)}
          />

          {!model.isCatalog && (
            <button
              onClick={() => onOpenHistory(app)}
              className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
            >
              <History className="h-3.5 w-3.5" />
              History
            </button>
          )}

          <button
            disabled={isDeploying}
            onClick={() => onEdit(app)}
            className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
          >
            <Settings className="h-3.5 w-3.5" />
            Settings / .env
          </button>

          <button
            disabled={isDeploying}
            onClick={async () => {
              if (
                model.isCompose ||
                model.isNextcloud ||
                model.isMattermost ||
                model.isMatrix ||
                model.isOpenClaw ||
                model.isDeveloperTool
              ) {
                onRequestUninstall(app);
                return;
              }
              const extraUfwNote =
                model.isCatalog && app.extraPorts.length > 0
                  ? ` Any matching UFW rules (${app.extraPorts
                      .map((p) => `${p.hostPort}/${p.protocol}`)
                      .join(", ")}) will also be removed.`
                  : "";
              const wgRevertNote = adGuardMeta?.isWgEasyLinked
                ? ` Linked WireGuard (${adGuardMeta.linkedWgEasyAppName ?? "wg-easy"}) will automatically revert WG_DEFAULT_DNS to 1.1.1.1 without touching existing peers.`
                : "";
              const confirmed = await confirm({
                title: "Delete Application",
                description: model.isCatalog
                  ? `Delete app "${app.name}"? This stops and removes its container and deletes /opt/devopstools/apps/${app.name}.${extraUfwNote}${wgRevertNote}`
                  : `Delete app "${app.name}"? This stops its container, removes the built image, and deletes /opt/devopstools/apps/${app.name}.`,
                confirmLabel: "Delete",
                cancelLabel: "Cancel",
                variant: "danger",
              });
              if (confirmed) {
                onDelete(app, true);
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
  );
}
