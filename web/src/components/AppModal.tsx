import type { DeployedService, Server, WebApp } from "../types";
import { DeployAppModal } from "./apps/DeployAppModal";
import { PostInstallSettingsModal } from "./apps/PostInstallSettingsModal";

interface AppModalProps {
  server: Server;
  editingApp?: WebApp | null;
  editingService?: DeployedService | null;
  onClose: () => void;
  onOpenDocs?: (docId?: string) => void;
  onCreated?: (app: WebApp, deployNow: boolean) => void;
  onUpdated?: (app: WebApp) => void;
  onServiceUpdated?: (service: DeployedService) => void;
}

export function AppModal({
  server,
  editingApp,
  editingService,
  onClose,
  onOpenDocs,
  onCreated,
  onUpdated,
  onServiceUpdated,
}: AppModalProps) {
  if (editingApp || editingService) {
    return (
      <PostInstallSettingsModal
        server={server}
        editingApp={editingApp}
        editingService={editingService}
        onClose={onClose}
        onOpenDocs={onOpenDocs}
        onUpdated={onUpdated}
        onServiceUpdated={onServiceUpdated}
      />
    );
  }

  return (
    <DeployAppModal
      server={server}
      onClose={onClose}
      onOpenDocs={onOpenDocs}
      onCreated={onCreated}
    />
  );
}