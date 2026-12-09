import type {
  AdGuardMetadata,
  CatalogAppTemplate,
  ContainerItem,
  MattermostMetadata,
  MatrixMetadata,
  NextcloudMetadata,
  Server,
  WebApp,
} from "../../types";

export interface AppCardModel {
  isCatalog: boolean;
  isInlineCompose: boolean;
  isCompose: boolean;
  isOpenClaw: boolean;
  isForgejo: boolean;
  isPlane: boolean;
  isDeveloperTool: boolean;
  isZipline: boolean;
  isPicoShare: boolean;
  isShotShare: boolean;
  isSharing: boolean;
  isCreative: boolean;
  isWgEasy: boolean;
  isAdGuardHome: boolean;
  isNextcloud: boolean;
  isMattermost: boolean;
  isMatrix: boolean;
  isUptimeKuma: boolean;
  template: CatalogAppTemplate | null;
  nextcloudMeta: NextcloudMetadata | null;
  mattermostMeta: MattermostMetadata | null;
  matrixMeta: MatrixMetadata | null;
  adGuardMeta: AdGuardMetadata | null;
  appUrl: string | null;
  wgInternalUrl: string | null;
  appContainers: ContainerItem[];
}

function normalizeContainerName(name: string): string {
  return name.replace(/^\/+/, "").trim();
}

export function buildAppCardModel(
  app: WebApp,
  server: Server,
  appCatalog: CatalogAppTemplate[],
  containers: ContainerItem[] = []
): AppCardModel {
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
  const isCreative =
    isCatalog && (app.templateId === "minipaint" || app.templateId === "excalidraw");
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
  const appUrl = isOpenClaw
    ? app.openClawUrl ?? null
    : app.domain
    ? `https://${app.domain}`
    : app.hostPort
    ? `http://${server.host}:${app.hostPort}`
    : null;
  const wgInternalUrl = isWgEasy
    ? `http://10.8.0.1:${app.internalPort || 51821}`
    : null;

  // Associate live container rows with this app. Prefer the Compose project label
  // (set for stacks), then fall back to an exact primary-name match for plain
  // `docker run` apps and the Plane proxy companion used by the existing logs flow.
  const primaryNames = new Set<string>(
    [app.name, isPlane ? `${app.name}-proxy` : null]
      .filter((n): n is string => Boolean(n))
      .map(normalizeContainerName)
  );
  const appContainers = containers.filter((container) => {
    if (container.composeProject && container.composeProject === app.name) {
      return true;
    }
    const containerNames = container.names
      .split(",")
      .map(normalizeContainerName);
    return containerNames.some((n) => primaryNames.has(n));
  });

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

  return {
    isCatalog,
    isInlineCompose,
    isCompose,
    isOpenClaw,
    isForgejo,
    isPlane,
    isDeveloperTool,
    isZipline,
    isPicoShare,
    isShotShare,
    isSharing,
    isCreative,
    isWgEasy,
    isAdGuardHome,
    isNextcloud,
    isMattermost,
    isMatrix,
    isUptimeKuma,
    template,
    nextcloudMeta,
    mattermostMeta,
    matrixMeta,
    adGuardMeta,
    appUrl,
    wgInternalUrl,
    appContainers,
  };
}
