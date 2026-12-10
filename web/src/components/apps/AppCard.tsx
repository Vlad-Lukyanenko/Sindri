import { useState } from "react";
import type { ContainerItem, WebApp } from "../../types";
import type { AppCardModel } from "./appCardModel";
import { AppCardHeader } from "./AppCardHeader";
import { AppCardActions } from "./AppCardActions";
import {
  CreativeNote,
  MattermostDetails,
  MatrixDetails,
  NextcloudDetails,
  ShotShareNote,
  WgEasyInsideUrl,
} from "./AppStackDetails";
import {
  DeveloperToolDetails,
  OpenClawDetails,
  PicoShareDetails,
  ZiplineDetails,
} from "./AppCredentials";
import { AdGuardHomeDetails } from "./AdGuardHomeDetails";

interface AppCardProps {
  app: WebApp;
  model: AppCardModel;
  hasImageUpdate: boolean;
  deletingId: string | null;
  restartingId: string | null;
  stoppingId?: string | null;
  linkingAdGuardId?: string | null;
  syncingStatus?: boolean;
  checkingUpdates: boolean;
  hasWgEasyOnServer: boolean;
  onRestart: (app: WebApp) => void;
  onStop?: (app: WebApp) => void;
  onDeploy: (app: WebApp) => void;
  onOpenHistory: (app: WebApp) => void;
  onOpenLogs: (app: WebApp) => void;
  onOpenStackLogs: (app: WebApp) => void;
  onOpenContainerLogs: (containerName: string, serviceLabel?: string) => void;
  onOpenShell: (app: WebApp, container: ContainerItem) => void;
  onOpenMatrixUsers?: (app: WebApp) => void;
  onOpenDocs: (docId: string) => void;
  onEdit: (app: WebApp) => void;
  onOpenBackups?: (app: WebApp) => void;
  onDelete: (app: WebApp, removeVolumes?: boolean) => void;
  onLinkAdGuard?: (app: WebApp) => void;
  onUnlinkAdGuard?: (app: WebApp) => void;
  onRefresh?: () => void;
  onRequestUpdate: (app: WebApp) => void;
  onRequestRollback: (app: WebApp) => void;
  onRequestUninstall: (app: WebApp) => void;
}

export function AppCard({
  app,
  model,
  hasImageUpdate,
  deletingId,
  restartingId,
  stoppingId,
  linkingAdGuardId,
  syncingStatus = false,
  checkingUpdates,
  hasWgEasyOnServer,
  onRestart,
  onStop,
  onDeploy,
  onOpenHistory,
  onOpenLogs,
  onOpenStackLogs,
  onOpenContainerLogs,
  onOpenShell,
  onOpenMatrixUsers,
  onOpenDocs,
  onEdit,
  onOpenBackups,
  onDelete,
  onLinkAdGuard,
  onUnlinkAdGuard,
  onRefresh,
  onRequestUpdate,
  onRequestRollback,
  onRequestUninstall,
}: AppCardProps) {
  const [copiedUrl, setCopiedUrl] = useState<string | null>(null);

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

  const isDeleting = deletingId === app.id;
  const isRestarting = restartingId === app.id;
  const isDeploying =
    app.lastDeployStatus === "Queued" || app.lastDeployStatus === "Building";
  const isStopping = stoppingId === app.id;
  const isLinkingAdGuard = linkingAdGuardId === app.id;

  return (
    <div className="flex min-w-0 flex-col justify-between rounded-xl border border-subtle bg-card/60 p-4">
      <div className="space-y-2.5">
        <AppCardHeader
          app={app}
          model={model}
          hasImageUpdate={hasImageUpdate}
          hasWgEasyOnServer={hasWgEasyOnServer}
          syncingStatus={syncingStatus}
        />

        {model.nextcloudMeta && (
          <NextcloudDetails
            meta={model.nextcloudMeta}
            copiedUrl={copiedUrl}
            onCopy={handleCopyUrl}
            checking={syncingStatus}
            onRefresh={onRefresh}
            onOpenContainerLogs={onOpenContainerLogs}
          />
        )}

        {model.mattermostMeta && (
          <MattermostDetails
            meta={model.mattermostMeta}
            checking={syncingStatus}
            onRefresh={onRefresh}
            onOpenContainerLogs={onOpenContainerLogs}
          />
        )}

        {model.isOpenClaw && <OpenClawDetails app={app} />}

        {model.isZipline && <ZiplineDetails copiedUrl={copiedUrl} onCopy={handleCopyUrl} />}

        {model.isPicoShare && <PicoShareDetails app={app} />}
        {model.isDeveloperTool && <DeveloperToolDetails app={app} />}

        {model.isShotShare && <ShotShareNote />}

        {model.isCreative && <CreativeNote />}

        {model.matrixMeta && (
          <MatrixDetails
            meta={model.matrixMeta}
            copiedUrl={copiedUrl}
            onCopy={handleCopyUrl}
            checking={syncingStatus}
            onRefresh={onRefresh}
            onOpenContainerLogs={onOpenContainerLogs}
          />
        )}

        {model.wgInternalUrl && <WgEasyInsideUrl url={model.wgInternalUrl} />}

        {model.adGuardMeta && (
          <AdGuardHomeDetails
            app={app}
            adGuardMeta={model.adGuardMeta}
            copiedUrl={copiedUrl}
            onCopy={handleCopyUrl}
            hasWgEasyOnServer={hasWgEasyOnServer}
            isLinkingAdGuard={isLinkingAdGuard}
            isRestarting={isRestarting}
            isStopping={isStopping}
            isCheckingStatus={syncingStatus}
            onRefresh={onRefresh}
            onLink={onLinkAdGuard}
            onUnlink={onUnlinkAdGuard}
          />
        )}
      </div>

      <AppCardActions
        app={app}
        model={model}
        hasImageUpdate={hasImageUpdate}
        isDeleting={isDeleting}
        isRestarting={isRestarting}
        isStopping={isStopping}
        isDeploying={isDeploying}
        checkingUpdates={checkingUpdates}
        onRequestUpdate={onRequestUpdate}
        onRequestRollback={onRequestRollback}
        onRequestUninstall={onRequestUninstall}
        onDelete={onDelete}
        onRestart={onRestart}
        onStop={onStop}
        onDeploy={onDeploy}
        onOpenHistory={onOpenHistory}
        onOpenLogs={onOpenLogs}
        onOpenStackLogs={onOpenStackLogs}
        onOpenShell={onOpenShell}
        onOpenMatrixUsers={onOpenMatrixUsers}
        onOpenDocs={onOpenDocs}
        onEdit={onEdit}
        onOpenBackups={onOpenBackups}
      />
    </div>
  );
}
