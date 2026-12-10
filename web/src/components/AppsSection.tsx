import { useEffect, useState } from "react";
import { Code2, GitBranch, RefreshCw } from "lucide-react";
import type {
  AppUpdateStatus,
  CatalogAppTemplate,
  ContainerItem,
  Server,
  WebApp,
} from "../types";
import { appsApi } from "../api";
import { CatalogInstallButton } from "./CatalogInstallButton";
import { AppImageUpdateModal } from "./AppImageUpdateModal";
import { AppCard } from "./apps/AppCard";
import { buildAppCardModel } from "./apps/appCardModel";
import { UninstallAppModal } from "./apps/UninstallAppModal";
import { RollbackAppModal } from "./apps/RollbackAppModal";
import { AppBackupsModal } from "./backups/AppBackupsModal";

interface AppsSectionProps {
  server: Server;
  apps: WebApp[];
  appCatalog: CatalogAppTemplate[];
  containers: ContainerItem[];
  deletingId: string | null;
  restartingId: string | null;
  stoppingId?: string | null;
  linkingAdGuardId?: string | null;
  initialLoading: boolean;
  syncingStatus: boolean;
  statusError: string | null;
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
  onOpenStackLogs: (app: WebApp) => void;
  onOpenContainerLogs: (containerName: string, serviceLabel?: string) => void;
  onOpenHistory: (app: WebApp) => void;
  onOpenShell: (app: WebApp, container: ContainerItem) => void;
  onOpenMatrixUsers?: (app: WebApp) => void;
  onOpenDocs: (docId: string) => void;
  onDeleteApp: (app: WebApp, removeVolumes?: boolean) => void;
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
  containers,
  deletingId,
  restartingId,
  stoppingId = null,
  linkingAdGuardId = null,
  initialLoading,
  syncingStatus,
  statusError,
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
  onOpenStackLogs,
  onOpenContainerLogs,
  onOpenHistory,
  onOpenShell,
  onOpenMatrixUsers,
  onOpenDocs,
  onDeleteApp,
}: AppsSectionProps) {
  const [rollbackCandidate, setRollbackCandidate] = useState<WebApp | null>(null);
  const [uninstallCandidate, setUninstallCandidate] = useState<WebApp | null>(null);
  const [removeVolumes, setRemoveVolumes] = useState(false);
  const [updates, setUpdates] = useState<AppUpdateStatus[]>([]);
  const [updateCandidate, setUpdateCandidate] = useState<WebApp | null>(null);
  const [backupApp, setBackupApp] = useState<WebApp | null>(null);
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
    (a) => a.sourceType === "Catalog" && a.templateId?.toLowerCase() === "wg-easy"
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
          {syncingStatus && (
            <span
              className="inline-flex items-center gap-1 text-xs text-secondary"
              role="status"
            >
              <RefreshCw aria-hidden="true" className="h-3 w-3 animate-spin text-accent-text" />
              Syncing live status…
            </span>
          )}
          <button
            type="button"
            disabled={syncingStatus || initialLoading || apps.length === 0}
            onClick={onRefreshApps}
            title="Refresh live Docker status"
            aria-label="Refresh live Docker status"
            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw
              aria-hidden="true"
              className={`h-3.5 w-3.5 text-accent-text ${syncingStatus ? "animate-spin" : ""}`}
            />
            Refresh
          </button>
          <span
            className="text-xs text-secondary"
            role="status"
            title={lastChecked ? new Date(lastChecked).toLocaleString() : undefined}
          >
            {lastChecked ? `Checked ${formatLastChecked(lastChecked)}` : "Not checked yet"}
          </span>
          <button
            type="button"
            disabled={checkingUpdates || apps.length === 0}
            onClick={() => void checkUpdates()}
            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw
              aria-hidden="true"
              className={`h-3.5 w-3.5 text-accent-text ${checkingUpdates ? "animate-spin" : ""}`}
            />
            {checkingUpdates ? "Checking Updates…" : "Check Updates"}
          </button>
          <DeployAppButton onClick={onCreateApp} />
          <CatalogInstallButton label="Install App" onClick={onInstallCatalogApp} />
        </div>
      </div>

      {(checkError || cacheError) && (
        <p role="alert" className="mb-3 text-xs text-rose-300">
          {checkError || cacheError}
        </p>
      )}
      {statusError && (
        <p role="status" className="mb-3 text-xs text-secondary">
          Live status sync failed: {statusError}
        </p>
      )}
      {updateErrors.length > 0 && (
        <details className="mb-3 text-xs text-amber-300">
          <summary className="cursor-pointer">
            Image errors for {updateErrors.length} {updateErrors.length === 1 ? "app" : "apps"}
          </summary>
          <ul className="mt-1 list-disc space-y-1 pl-5 text-secondary">
            {updateErrors.map((item) => (
              <li key={item.appName} className="whitespace-pre-line break-words">
                <strong>{item.appName}</strong> — {item.lastError}
              </li>
            ))}
          </ul>
        </details>
      )}

      {initialLoading ? (
        <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
          {Array.from({ length: 2 }).map((_, idx) => (
            <div
              key={idx}
              className="h-40 animate-pulse rounded-xl border border-subtle bg-card/40"
            />
          ))}
        </div>
      ) : apps.length === 0 ? (
        <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-subtle bg-card/30 p-12 text-center">
          <Code2 className="mb-3 h-10 w-10 text-muted" />
          <h3 className="text-base font-medium text-primary">No applications deployed yet</h3>
          <p className="mt-1 max-w-md text-xs text-secondary">
            Install a ready-to-run app from the catalog (like WireGuard VPN) in 1 click, or connect
            any Git repository with a Dockerfile.
          </p>
          <div className="mt-4 flex flex-wrap items-center justify-center gap-2">
            <DeployAppButton onClick={onCreateApp} />
            <CatalogInstallButton label="Install App" onClick={onInstallCatalogApp} />
          </div>
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
          {apps.map((app) => {
            const hasImageUpdate = Boolean(updatesByName.get(app.name)?.hasUpdate);
            const model = buildAppCardModel(app, server, appCatalog, containers);
            return (
              <AppCard
                key={app.id}
                app={app}
                model={model}
                hasImageUpdate={hasImageUpdate}
                deletingId={deletingId}
                restartingId={restartingId}
                stoppingId={stoppingId}
                linkingAdGuardId={linkingAdGuardId}
                syncingStatus={syncingStatus}
                checkingUpdates={checkingUpdates}
                hasWgEasyOnServer={hasWgEasyOnServer}
                onRestart={onRestartApp}
                onStop={onStopApp}
                onDeploy={onDeployApp}
                onOpenHistory={onOpenHistory}
                onOpenLogs={onOpenLogs}
                onOpenStackLogs={onOpenStackLogs}
                onOpenContainerLogs={onOpenContainerLogs}
                onOpenShell={onOpenShell}
                onOpenMatrixUsers={onOpenMatrixUsers}
                onOpenDocs={onOpenDocs}
                onEdit={onEditApp}
                onDelete={onDeleteApp}
                onLinkAdGuard={onLinkAdGuardToWireGuard}
                onUnlinkAdGuard={onUnlinkAdGuardFromWireGuard}
                onRefresh={onRefreshApps}
                onOpenBackups={setBackupApp}
                onRequestUpdate={setUpdateCandidate}
                onRequestRollback={setRollbackCandidate}
                onRequestUninstall={(a) => {
                  setRemoveVolumes(false);
                  setUninstallCandidate(a);
                }}
              />
            );
          })}
        </div>
      )}

      {updateCandidate && (
        <AppImageUpdateModal
          app={updateCandidate}
          onClose={() => setUpdateCandidate(null)}
          onStatus={(status) =>
            setUpdates((current) => [
              ...current.filter((item) => item.appName !== status.appName),
              status,
            ])
          }
        />
      )}

      {uninstallCandidate && (
        <UninstallAppModal
          app={uninstallCandidate}
          removeVolumes={removeVolumes}
          onRemoveVolumesChange={setRemoveVolumes}
          onClose={() => setUninstallCandidate(null)}
          onConfirm={(target, shouldRemoveVolumes) => {
            setUninstallCandidate(null);
            onDeleteApp(target, shouldRemoveVolumes);
          }}
        />
      )}

      {rollbackCandidate && (
        <RollbackAppModal
          app={rollbackCandidate}
          onClose={() => setRollbackCandidate(null)}
          onConfirm={(target) => {
            setRollbackCandidate(null);
            onRollbackApp(target);
          }}
        />
      )}

      {backupApp && (
        <AppBackupsModal
          app={backupApp}
          onClose={() => setBackupApp(null)}
          onRestored={onRefreshApps}
        />
      )}
    </div>
  );
}
