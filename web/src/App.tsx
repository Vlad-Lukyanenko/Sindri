import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState } from "react";
import { AlertTriangle, Code2, Layers, Box, Terminal as TerminalIcon, CheckCircle2, Loader2, LogOut, Menu } from "lucide-react";
import { ApiError, adminApi, appCatalogApi, appsApi, authApi, catalogApi, containersApi, deploymentsApi, serversApi, servicesApi, setUnauthorizedHandler } from "./api";
import { usePwaInstall } from "./hooks/usePwaInstall";
import { useInstalledApps } from "./hooks/useInstalledApps";
import { AuthScreen } from "./components/AuthScreen";
import { Sidebar } from "./components/Sidebar";
import { OverviewPage } from "./components/OverviewPage";
import {
  buildDocsPath,
  buildServerPath,
  parseAppRoute,
  type ServerTab,
} from "./routing";
import { ServerHeader } from "./components/ServerHeader";
import { ServerMetricsBar } from "./components/ServerMetricsBar";
import { ServerModal } from "./components/ServerModal";
import { ContainersTable } from "./components/ContainersTable";
import { DeployedServicesSection } from "./components/DeployedServicesSection";
import { ConnectionInfoModal } from "./components/ConnectionInfoModal";
import { AppsSection } from "./components/AppsSection";
import { SelfHostModal } from "./components/SelfHostModal";
import { UninstallDockerModal } from "./components/UninstallDockerModal";
import { type SettingsSectionId } from "./components/SettingsModal";
import { useConfirm } from "./components/ConfirmDialog";
import {
  applyTheme,
  getStoredTheme,
  isValidThemeId,
  type ThemeId,
} from "./themes/themes";
import type {
  AuthSession,
  AuthStatus,
  CatalogAppTemplate,
  CatalogService,
  ContainerAction,
  ContainerItem,
  CreateServerRequest,
  DeployedService,
  OverviewResponse,
  OverviewServer,
  Server,
  ServerHardeningAudit,
  ServerMetrics,
  ServerMetricsResponse,
  TerminalSession,
  TestConnectionResponse,
  UpdateServerRequest,
  WebApp,
} from "./types";

const DocsPage = lazy(() => import("./components/DocsPage").then(module => ({ default: module.DocsPage })));
const SetupWizard = lazy(() => import("./components/SetupWizard").then(module => ({ default: module.SetupWizard })));
const UsersPage = lazy(() => import("./components/UsersPage").then(module => ({ default: module.UsersPage })));
const AuditLogPage = lazy(() => import("./components/AuditLogPage").then(module => ({ default: module.AuditLogPage })));
const WebTerminal = lazy(() => import("./components/WebTerminal").then(module => ({ default: module.WebTerminal })));
const TerminalDrawer = lazy(() => import("./components/TerminalDrawer").then(module => ({ default: module.TerminalDrawer })));
const AppModal = lazy(() => import("./components/AppModal").then(module => ({ default: module.AppModal })));
const InstallAppModal = lazy(() => import("./components/InstallAppModal").then(module => ({ default: module.InstallAppModal })));
const SettingsModal = lazy(() => import("./components/SettingsModal").then(module => ({ default: module.SettingsModal })));
const ServiceCatalogModal = lazy(() => import("./components/ServiceCatalogModal").then(module => ({ default: module.ServiceCatalogModal })));
const MatrixUsersModal = lazy(() => import("./components/MatrixUsersModal").then(module => ({ default: module.MatrixUsersModal })));
const ServerSetupModal = lazy(() => import("./components/ServerSetupModal").then(module => ({ default: module.ServerSetupModal })));
const DeploymentHistoryModal = lazy(() => import("./components/DeploymentHistoryModal").then(module => ({ default: module.DeploymentHistoryModal })));

const MOBILE_SPECS_STORAGE_KEY = "sindrilab.mobileSpecsCollapsed";

interface ContainerShellTarget {
  serverId: string;
  containerName: string;
  appName?: string;
}

export default function App() {
  const confirm = useConfirm();
  const [overviewSnapshot, setOverviewSnapshot] = useState<OverviewResponse | null>(null);
  const [metricsByServer, setMetricsByServer] = useState<Partial<Record<string, ServerMetricsResponse>>>({});
  const [authStatus, setAuthStatus] = useState<AuthStatus | null>(null);
  const [needsSetup, setNeedsSetup] = useState<boolean | null>(null);
  const authStatusRequest = useRef(0);
  const [authLoading, setAuthLoading] = useState(true);
  const [authError, setAuthError] = useState<string | null>(null);
  const [loggingOut, setLoggingOut] = useState(false);
  const [logoutConfirmOpen, setLogoutConfirmOpen] = useState(false);
  const [theme, setTheme] = useState<ThemeId>(() => getStoredTheme());
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [settingsInitialSection, setSettingsInitialSection] = useState<SettingsSectionId>("appearance");
  const [mobileNavOpen, setMobileNavOpen] = useState(false);
  const [mobileSpecsCollapsed, setMobileSpecsCollapsed] = useState<boolean>(() => {
    try {
      return window.localStorage.getItem(MOBILE_SPECS_STORAGE_KEY) === "true";
    } catch {
      return false;
    }
  });

  const handleToggleMobileSpecs = useCallback(() => {
    setMobileSpecsCollapsed((prev) => {
      const next = !prev;
      try {
        window.localStorage.setItem(MOBILE_SPECS_STORAGE_KEY, String(next));
      } catch {
        // Ignore storage errors (e.g., private browsing quota)
      }
      return next;
    });
  }, []);
  const {
    canInstall: canInstallPwa,
    isStandalone: isPwaStandalone,
    installing: installingPwa,
    promptInstall,
  } = usePwaInstall();
  const [savingTheme, setSavingTheme] = useState(false);
  const [themeError, setThemeError] = useState<string | null>(null);
  const [locationState, setLocationState] = useState(() => ({
    pathname: window.location.pathname,
    search: window.location.search,
  }));

  const navigate = useCallback((to: string, replace = false) => {
    const url = new URL(to, window.location.origin);
    const nextUrl = url.pathname + url.search;
    const currentUrl = window.location.pathname + window.location.search;
    if (replace) {
      if (currentUrl !== nextUrl) {
        window.history.replaceState({}, "", nextUrl);
      }
    } else {
      if (currentUrl === nextUrl) {
        return;
      }
      window.history.pushState({}, "", nextUrl);
    }
    setLocationState((prev) =>
      prev.pathname === url.pathname && prev.search === url.search
        ? prev
        : { pathname: url.pathname, search: url.search }
    );
  }, []);

  // Handle the Google Drive backup OAuth return: ?settings=backups&backupGoogle=connected|error
  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    const section = params.get("settings");
    if (section === "backups" && !settingsOpen) {
      setSettingsInitialSection("backups");
      setSettingsOpen(true);
      navigate(window.location.pathname, true);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const refreshAuthStatus = useCallback(async () => {
    const requestId = ++authStatusRequest.current;
    setAuthError(null);
    try {
      const setup = await authApi.setupStatus();
      if (requestId !== authStatusRequest.current) return;
      if (setup.needsSetup) {
        setAuthStatus(null);
        setNeedsSetup(true);
        return;
      }

      const status = await authApi.status();
      if (requestId !== authStatusRequest.current) return;
      setAuthStatus(status);
      setNeedsSetup(false);
      if (status.isAuthenticated && isValidThemeId(status.theme)) {
        const applied = applyTheme(status.theme, true);
        setTheme(applied);
      }
    } catch (err) {
      if (requestId !== authStatusRequest.current) return;
      setAuthError(
        err instanceof Error
          ? err.message
          : "Unable to connect to the SindriLab API."
      );
    } finally {
      if (requestId === authStatusRequest.current) setAuthLoading(false);
    }
  }, []);

  useEffect(() => {
    const onPopState = () => {
      setLocationState({
        pathname: window.location.pathname,
        search: window.location.search,
      });
    };
    window.addEventListener("popstate", onPopState);
    return () => window.removeEventListener("popstate", onPopState);
  }, []);

  useEffect(() => {
    void refreshAuthStatus();
  }, [refreshAuthStatus]);

  const [servers, setServers] = useState<Server[]>([]);
  const [serversLoaded, setServersLoaded] = useState(false);
  const route = useMemo(
    () => parseAppRoute(locationState.pathname),
    [locationState.pathname]
  );

  useEffect(() => {
    setUnauthorizedHandler(() => {
      setServersLoaded(false);
      setOverviewSnapshot(null);
      setMetricsByServer({});
      setAuthStatus((prev) =>
        prev
          ? { ...prev, isAuthenticated: false, email: null, role: null, avatarUrl: null }
          : {
              isAuthenticated: false,
              email: null,
              role: null,
              avatarUrl: null,
              registrationAllowed: true,
              registrationMode: "Public",
              hasUsers: true,
            }
      );
      navigate("/login");
    });
    return () => setUnauthorizedHandler(null);
  }, [navigate]);

  const isAuthenticated = authStatus?.isAuthenticated === true;
  const isSetupRoute = route.kind === "auth" && route.pathname === "/setup";

  useEffect(() => {
    if (needsSetup && locationState.pathname !== "/setup") {
      navigate("/setup", true);
    } else if (needsSetup === false && isSetupRoute && !isAuthenticated) {
      navigate("/login", true);
    }
  }, [needsSetup, isSetupRoute, isAuthenticated, locationState.pathname, navigate]);

  const selectedServerId = route.kind === "server" ? route.serverId : null;
  const selectedServerIdRef = useRef(selectedServerId);
  selectedServerIdRef.current = selectedServerId;
  const activeTab: ServerTab =
    route.kind === "server" ? route.tab : "applications";
  const showDocs = route.kind === "docs";
  const activeDocId = route.kind === "docs" ? route.docId : "";
  const showAudit = route.kind === "audit";
  const showUsers = route.kind === "users";
  const [usersCount, setUsersCount] = useState<number | null>(null);
  useEffect(() => {
    if (authStatus?.role !== "Admin") return;
    adminApi.listUsers().then((u) => setUsersCount(u.length)).catch(() => {});
  }, [authStatus?.role]);
  const showAllServers = route.kind === "servers";
  const [onlineStatus, setOnlineStatus] = useState<
    Record<string, "online" | "offline" | "unknown">
  >({});

  const [catalog, setCatalog] = useState<CatalogService[]>([]);
  const [appCatalog, setAppCatalog] = useState<CatalogAppTemplate[]>([]);
  const {
    apps,
    setApps,
    loadApps,
    clearApps,
    initialLoading,
    syncingStatus,
    statusError,
  } = useInstalledApps(selectedServerId);
  const [deletingAppId, setDeletingAppId] = useState<string | null>(null);
  const [restartingAppId, setRestartingAppId] = useState<string | null>(null);
  const [stoppingAppId, setStoppingAppId] = useState<string | null>(null);
  const [linkingAdGuardId, setLinkingAdGuardId] = useState<string | null>(null);
  const [deployedServices, setDeployedServices] = useState<DeployedService[]>([]);
  const [removingServiceId, setRemovingServiceId] = useState<string | null>(null);

  const [containers, setContainers] = useState<ContainerItem[]>([]);
  const [loadingContainers, setLoadingContainers] = useState(false);
  const [containersError, setContainersError] = useState<string | null>(null);
  const [busyContainerId, setBusyContainerId] = useState<string | null>(null);

  const [testing, setTesting] = useState(false);
  const [enablingCaddy, setEnablingCaddy] = useState(false);
  const [togglingMonitoring, setTogglingMonitoring] = useState(false);
  const [refreshingServer, setRefreshingServer] = useState(false);
  const [testResult, setTestResult] = useState<TestConnectionResponse | null>(null);
  const [toast, setToast] = useState<{ message: string; variant: "success" | "error" } | null>(null);
  const toastTimerRef = useRef<number | null>(null);
  const serversRef = useRef<Server[]>([]);
  serversRef.current = servers;
  const reorderRequestIdRef = useRef(0);

  const showToast = useCallback(
    (message: string, variant: "success" | "error" = "success") => {
      setToast({ message, variant });
      if (toastTimerRef.current !== null) {
        window.clearTimeout(toastTimerRef.current);
      }
      toastTimerRef.current = window.setTimeout(() => {
        setToast(null);
      }, 5000);
    },
    []
  );

  const showSyncToast = useCallback(
    (servicesCount: number, appsCount: number) => {
      if (servicesCount <= 0 && appsCount <= 0) return;

      const parts: string[] = [];
      if (servicesCount > 0) {
        parts.push(`${servicesCount} ${servicesCount === 1 ? "service" : "services"}`);
      }
      if (appsCount > 0) {
        parts.push(`${appsCount} ${appsCount === 1 ? "app" : "apps"}`);
      }

      showToast(`Synced ${parts.join(" and ")} from VM`, "success");
    },
    [showToast]
  );

  const handleReorderServers = useCallback(
    async (orderedIds: string[]) => {
      const previousServers = serversRef.current;
      const byId = new Map(previousServers.map((s) => [s.id, s]));
      const reordered: Server[] = [];

      for (const id of orderedIds) {
        const srv = byId.get(id);
        if (srv) {
          reordered.push({ ...srv, sortOrder: reordered.length });
          byId.delete(id);
        }
      }

      for (const remaining of byId.values()) {
        reordered.push({ ...remaining, sortOrder: reordered.length });
      }

      const requestId = ++reorderRequestIdRef.current;
      setServers(reordered);

      try {
        await serversApi.reorder(reordered.map((s) => s.id));
      } catch (err) {
        if (reorderRequestIdRef.current === requestId) {
          setServers(previousServers);
        }
        showToast(
          err instanceof Error
            ? `Failed to save server order: ${err.message}`
            : "Failed to save server order.",
          "error"
        );
      }
    },
    [showToast]
  );

  const [modalOpen, setModalOpen] = useState(false);
  const [editingServer, setEditingServer] = useState<Server | null>(null);
  const [appModalOpen, setAppModalOpen] = useState(false);
  const [installAppModalOpen, setInstallAppModalOpen] = useState(false);
  const [editingApp, setEditingApp] = useState<WebApp | null>(null);
  const [editingService, setEditingService] = useState<DeployedService | null>(null);
  const [historyApp, setHistoryApp] = useState<{ app: WebApp; deploymentId?: string } | null>(null);
  const [matrixUsersApp, setMatrixUsersApp] = useState<WebApp | null>(null);
  const [catalogOpen, setCatalogOpen] = useState(false);
  const [connectionService, setConnectionService] = useState<DeployedService | null>(null);
  const [terminalSession, setTerminalSession] = useState<TerminalSession | null>(null);
  const [containerShellTarget, setContainerShellTarget] = useState<ContainerShellTarget | null>(null);
  const [setupModal, setSetupModal] = useState<{
    serverId: string;
    expandBaseSetup: boolean;
  } | null>(null);
  const [selfHostOpen, setSelfHostOpen] = useState(false);
  const [uninstallDockerOpen, setUninstallDockerOpen] = useState(false);
  const [hardeningAudit, setHardeningAudit] = useState<ServerHardeningAudit | null>(null);
  const [serverMetrics, setServerMetrics] = useState<{ serverId: string; metrics: ServerMetrics } | null>(null);
  const [metricsRefreshTrigger, setMetricsRefreshTrigger] = useState(0);
  const [overviewRefreshTrigger, setOverviewRefreshTrigger] = useState(0);
  const pendingHardeningServerIdRef = useRef<string | null>(null);

  const selectedServer =
    selectedServerId !== null
      ? servers.find((s) => s.id === selectedServerId) ?? null
      : null;
  const activeContainerTarget =
    containerShellTarget &&
    selectedServer &&
    containerShellTarget.serverId === selectedServer.id
      ? containerShellTarget
      : null;
  const selectedServerMetrics = serverMetrics?.serverId === selectedServerId ? serverMetrics.metrics : null;

  const handleMetricsChange = useCallback((serverId: string, metrics: ServerMetrics | null) => {
    setServerMetrics(metrics ? { serverId, metrics } : null);
  }, []);

  const updateMetricsSnapshot = useCallback((
    serverId: string,
    update: (previous: ServerMetricsResponse | undefined) => ServerMetricsResponse | undefined,
  ) => {
    setMetricsByServer((previous) => {
      const snapshot = update(previous[serverId]);
      return snapshot ? { ...previous, [serverId]: snapshot } : previous;
    });
  }, []);

  const loadServers = useCallback(async () => {
    try {
      const list = await serversApi.list();
      setServers(list);
      setServersLoaded(true);
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) {
        return;
      }
      setServersLoaded(true);
    }
  }, []);

  const loadServices = useCallback(async (serverId: string) => {
    try {
      const list = await servicesApi.list(serverId);
      setDeployedServices(list);
    } catch {
      setDeployedServices([]);
    }
  }, []);

  const loadContainers = useCallback(async (server: Server) => {
    if (!server.dockerInstalled) {
      setContainers([]);
      setContainersError(null);
      return;
    }

    setLoadingContainers(true);
    setContainersError(null);
    try {
      const list = await containersApi.list(server.id);
      setContainers(list);
      setOnlineStatus((prev) => ({ ...prev, [server.id]: "online" }));
    } catch (err) {
      setContainersError(err instanceof Error ? err.message : "Failed to list containers.");
      setOnlineStatus((prev) => ({ ...prev, [server.id]: "offline" }));
    } finally {
      setLoadingContainers(false);
    }
  }, []);

  useEffect(() => {
    if (!isAuthenticated) return;
    void loadServers();
    catalogApi.list().then(setCatalog).catch(() => {});
    appCatalogApi.list().then(setAppCatalog).catch(() => {});
  }, [isAuthenticated, loadServers]);

  useEffect(() => {
    if (!isAuthenticated) return;

    if (route.kind === "redirect" || route.kind === "auth") {
      navigate("/overview", true);
      return;
    }

    if (route.kind === "server") {
      if (!serversLoaded) return;

      const exists = servers.some((s) => s.id === route.serverId);
      if (!exists) {
        navigate("/overview", true);
        return;
      }

      if (locationState.pathname !== route.canonicalPath) {
        navigate(route.canonicalPath, true);
      }
      return;
    }

    if (locationState.pathname !== route.canonicalPath) {
      navigate(route.canonicalPath, true);
    }
  }, [
    isAuthenticated,
    route,
    serversLoaded,
    servers,
    locationState.pathname,
    navigate,
  ]);

  const handleAuthenticated = useCallback(
    (session: AuthSession) => {
      setServersLoaded(false);
      setNeedsSetup(false);
      if (isValidThemeId(session.theme)) {
        const applied = applyTheme(session.theme, true);
        setTheme(applied);
      }
      setAuthStatus((prev) => ({
        isAuthenticated: true,
        email: session.email,
        role: session.role,
        avatarUrl: session.avatarUrl ?? null,
        theme: isValidThemeId(session.theme) ? session.theme : prev?.theme ?? null,
        registrationAllowed: prev?.registrationAllowed ?? true,
        registrationMode: prev?.registrationMode ?? "Public",
        hasUsers: true,
        isTwoFactorEnabled: prev?.isTwoFactorEnabled,
        enforceTwoFactor: prev?.enforceTwoFactor,
      }));
      void refreshAuthStatus();
      if (session.lowRecoveryCodesWarning) {
        const count = session.remainingRecoveryCodes ?? 0;
        showToast(
          `Only ${count} two-factor recovery ${count === 1 ? "code" : "codes"} remaining. Regenerate them in Settings → Security.`,
          "error"
        );
      }
      const currentRoute = parseAppRoute(window.location.pathname);
      if (currentRoute.kind === "auth" || currentRoute.kind === "redirect") {
        navigate("/overview", true);
      }
    },
    [navigate, refreshAuthStatus, showToast]
  );

  const handleSelectTheme = useCallback(async (nextTheme: ThemeId) => {
    setThemeError(null);
    const applied = applyTheme(nextTheme, true);
    setTheme(applied);
    setAuthStatus((prev) => (prev ? { ...prev, theme: applied } : prev));
    setSavingTheme(true);
    try {
      const saved = await authApi.updatePreferences(applied);
      if (isValidThemeId(saved.theme)) {
        const synced = applyTheme(saved.theme, true);
        setTheme(synced);
      }
    } catch (err) {
      setThemeError(
        err instanceof Error ? err.message : "Failed to save theme preference."
      );
    } finally {
      setSavingTheme(false);
    }
  }, []);

  const handleLogout = useCallback(async () => {
    setLogoutConfirmOpen(false);
    setLoggingOut(true);
    try {
      await authApi.logout();
    } catch {
      // ignore logout error and clear local state anyway
    } finally {
      setServers([]);
      setServersLoaded(false);
      clearApps();
      setOverviewSnapshot(null);
      setMetricsByServer({});
      setDeployedServices([]);
      setContainers([]);
      setTerminalSession(null);
      setSelfHostOpen(false);
      setLoggingOut(false);
      await refreshAuthStatus();
      navigate("/login");
    }
  }, [navigate, refreshAuthStatus, clearApps]);

  useEffect(() => {
    let cancelled = false;
    setTestResult(null);
    setContainers([]);
    setContainersError(null);
    setDeployedServices([]);
    setHardeningAudit(null);
    setSelfHostOpen(false);
    setUninstallDockerOpen(false);
    setAppModalOpen(false);
    setInstallAppModalOpen(false);
    setCatalogOpen(false);
    setConnectionService(null);
    setHistoryApp(null);
    setMatrixUsersApp(null);
    if (selectedServer) {
      void loadApps(selectedServer.id);
      void loadServices(selectedServer.id);
      if (selectedServer.dockerInstalled) {
        void loadContainers(selectedServer);
      }
      serversApi
        .getHardeningAudit(selectedServer.id)
        .then((audit) => {
          if (!cancelled) {
            setHardeningAudit(audit);
          }
        })
        .catch(() => {
          // Keep shield neutral if server is unreachable or audit fails silently
        });
    }
    return () => {
      cancelled = true;
    };
  }, [selectedServer?.id, selectedServer?.dockerInstalled, loadApps, loadServices, loadContainers]);

  const handleServerCreated = async (created: Server) => {
    setServers((prev) =>
      prev.some((s) => s.id === created.id) ? prev : [...prev, created]
    );
    setServersLoaded(true);
    // Best-effort OS check so the compatibility badge is shown right after adding the VM.
    try {
      await serversApi.testConnection(created.id);
    } catch (err) {
      if (err instanceof ApiError && err.status === 403) {
        showToast(err.message, "error");
      }
    }
    await loadServers();
    navigate(buildServerPath(created.id, "applications"));
    setOverviewRefreshTrigger((n) => n + 1);
  };

  const handleSaveServer = async (
    payload: CreateServerRequest | UpdateServerRequest,
    existingId?: string
  ) => {
    if (existingId) {
      await serversApi.update(existingId, payload as UpdateServerRequest);
      await loadServers();
      if (selectedServerId !== existingId) {
        navigate(buildServerPath(existingId, "applications"));
      }
    } else {
      const created = await serversApi.create(payload as CreateServerRequest);
      await handleServerCreated(created);
    }
    setOverviewRefreshTrigger((n) => n + 1);
  };

  const handleSyncOnlineStatus = useCallback((overviewServers: OverviewServer[]) => {
    setOnlineStatus((prev) => {
      const next = { ...prev };
      for (const srv of overviewServers) {
        next[srv.id] = srv.isOnline ? "online" : "offline";
      }
      return next;
    });
  }, []);

  const openDocs = useCallback(
    (docId?: string) => {
      navigate(buildDocsPath(docId));
    },
    [navigate]
  );

  const handleSelectServer = useCallback(
    (serverId: string) => {
      navigate(buildServerPath(serverId, "applications"));
    },
    [navigate]
  );

  const handleOpenTerminalForServer = useCallback(
    (serverId: string) => {
      setContainerShellTarget(null);
      navigate(buildServerPath(serverId, "terminal"));
    },
    [navigate]
  );

  const handleOpenHardeningForServer = useCallback(
    (serverId: string) => {
      pendingHardeningServerIdRef.current = serverId;
      navigate(buildServerPath(serverId, "applications"));
    },
    [navigate]
  );

  const handleDeleteServer = async () => {
    if (!selectedServer) return;
    const confirmed = await confirm({
      title: "Delete Server",
      description: `Delete server "${selectedServer.name}"? This removes it from SindriLab without touching the remote VM.`,
      confirmLabel: "Delete Server",
      cancelLabel: "Cancel",
      variant: "danger",
    });
    if (!confirmed) return;
    await serversApi.delete(selectedServer.id);
    navigate("/overview", true);
    await loadServers();
  };

  const handleTestConnection = async () => {
    if (!selectedServer) return;
    setTesting(true);
    setTestResult(null);
    try {
      const res = await serversApi.testConnection(selectedServer.id);
      setTestResult(res);
      setOnlineStatus((prev) => ({
        ...prev,
        [selectedServer.id]: res.success ? "online" : "offline",
      }));
      await loadServers();
      if (res.success) {
        showSyncToast(res.importedServicesCount ?? 0, res.importedAppsCount ?? 0);
        await Promise.all([
          loadApps(selectedServer.id),
          loadServices(selectedServer.id),
          res.dockerInstalled
            ? loadContainers({ ...selectedServer, dockerInstalled: true })
            : Promise.resolve(),
        ]);
      }
    } catch (err) {
      setTestResult({
        success: false,
        message: err instanceof Error ? err.message : "Connection test failed.",
        osInfo: selectedServer.osInfo,
        dockerInstalled: selectedServer.dockerInstalled,
        caddyEnabled: selectedServer.caddyEnabled,
      });
      setOnlineStatus((prev) => ({ ...prev, [selectedServer.id]: "offline" }));
    } finally {
      setTesting(false);
    }
  };

  useEffect(() => {
    setSetupModal(null);
  }, [selectedServerId]);

  useEffect(() => {
    const pending = pendingHardeningServerIdRef.current;
    pendingHardeningServerIdRef.current = null;
    if (pending && pending === selectedServerId) {
      setSetupModal({ serverId: pending, expandBaseSetup: false });
    }
  }, [selectedServerId]);

  const handleRefreshServer = async () => {
    if (!selectedServer) return;
    setRefreshingServer(true);
    try {
      try {
        const syncRes = await serversApi.sync(selectedServer.id);
        showSyncToast(syncRes.importedServicesCount, syncRes.importedAppsCount);
      } catch {
        // Ignore sync errors so container refresh still reports connectivity status
      }
      await Promise.all([
        loadApps(selectedServer.id),
        loadServices(selectedServer.id),
        loadContainers(selectedServer),
        loadServers(),
      ]);
    } finally {
      setRefreshingServer(false);
    }
  };

  const handleEnableCaddy = async () => {
    if (!selectedServer) return;
    setEnablingCaddy(true);
    setTestResult(null);
    try {
      const updated = await serversApi.enableCaddy(selectedServer.id);
      await loadServers();
      await loadContainers(updated);
      setTestResult({
        success: true,
        message: "Caddy Auto-HTTPS proxy is active on ports 80/443.",
        osInfo: updated.osInfo,
        dockerInstalled: updated.dockerInstalled,
        caddyEnabled: updated.caddyEnabled,
      });
    } catch (err) {
      setTestResult({
        success: false,
        message: err instanceof Error ? err.message : "Failed to enable Caddy Auto-HTTPS.",
        osInfo: selectedServer.osInfo,
        dockerInstalled: selectedServer.dockerInstalled,
        caddyEnabled: selectedServer.caddyEnabled,
      });
    } finally {
      setEnablingCaddy(false);
    }
  };

  const handleToggleServerMonitoring = async () => {
    if (!selectedServer) return;
    setTogglingMonitoring(true);
    try {
      const updated = await serversApi.toggleMonitoring(
        selectedServer.id,
        !selectedServer.isMonitoringEnabled
      );
      setServers((prev) =>
        prev.map((s) => (s.id === updated.id ? updated : s))
      );
      showToast(
        updated.isMonitoringEnabled
          ? `Monitoring opted in for "${updated.name}".`
          : `Monitoring disabled for "${updated.name}".`,
        "success"
      );
    } catch (err) {
      showToast(
        err instanceof Error
          ? err.message
          : "Failed to toggle VM monitoring.",
        "error"
      );
    } finally {
      setTogglingMonitoring(false);
    }
  };

  const handleInstallDocker = () => {
    if (!selectedServer) return;
    setTerminalSession({
      mode: "install-docker",
      serverId: selectedServer.id,
      title: `Install Docker — ${selectedServer.name}`,
      subtitle: `${selectedServer.username}@${selectedServer.host}:${selectedServer.port}`,
    });
  };

  const handleDockerInstalled = useCallback(
    async (serverId: string) => {
      setOnlineStatus((prev) => ({ ...prev, [serverId]: "online" }));
      await loadServers();
    },
    [loadServers]
  );

  const handleConfirmUninstallDocker = (wipeData: boolean) => {
    if (!selectedServer) return;
    setUninstallDockerOpen(false);
    setTerminalSession({
      mode: "uninstall-docker",
      serverId: selectedServer.id,
      wipeData,
      title: `Uninstall Docker — ${selectedServer.name}`,
      subtitle: `${selectedServer.username}@${selectedServer.host}:${selectedServer.port}${
        wipeData ? " • wiping /opt/devopstools" : ""
      }`,
    });
  };

  const handleDockerUninstalled = useCallback(
    async () => {
      setContainers([]);
      setContainersError(null);
      setApps([]);
      setDeployedServices([]);
      setTestResult(null);
      setSetupModal(null);
      setHardeningAudit(null);
      setMetricsRefreshTrigger((n) => n + 1);
      await loadServers();
    },
    [loadServers, setApps]
  );

  const handleDeployService = (
    service: CatalogService,
    instanceName: string,
    parameters: Record<string, string>
  ) => {
    if (!selectedServer) return;
    setCatalogOpen(false);
    navigate(buildServerPath(selectedServer.id, "services"));
    setTerminalSession({
      mode: "deploy-service",
      serverId: selectedServer.id,
      serviceType: service.id,
      instanceName,
      parameters,
      title: `Deploy ${service.name} — ${instanceName}`,
      subtitle: `${selectedServer.name} • /opt/devopstools/services/${instanceName}`,
    });
  };

  const handleServiceDeployed = useCallback(
    async (serverId: string) => {
      await loadServices(serverId);
      const srv = servers.find((s) => s.id === serverId);
      if (srv) {
        await loadContainers(srv);
      }
    },
    [loadServices, loadContainers, servers]
  );

  const handleRemoveService = async (
    service: DeployedService,
    removeVolumes: boolean
  ) => {
    if (!selectedServer) return;
    setRemovingServiceId(service.id);
    setContainersError(null);
    try {
      await servicesApi.remove(selectedServer.id, service.id, removeVolumes);
      await loadServices(selectedServer.id);
      await loadContainers(selectedServer);
    } catch (err) {
      setContainersError(
        err instanceof Error ? err.message : `Failed to remove service "${service.instanceName}".`
      );
    } finally {
      setRemovingServiceId(null);
    }
  };

  const startAppDeploy = async (app: WebApp) => {
    try {
      const { deploymentId } = await deploymentsApi.start(app.serverId, app.id);
      if (window.location.pathname === buildServerPath(app.serverId)) {
        setApps((items) => items.map((item) =>
          item.id === app.id ? { ...item, lastDeployStatus: "Queued" } : item));
        setHistoryApp({ app, deploymentId });
      } else {
        showToast(`Deployment started for ${app.name}.`, "success");
      }
    } catch (err) {
      showToast(err instanceof Error ? err.message : "Failed to start deployment.", "error");
    }
  };

  const startAppRollback = (app: WebApp) => {
    if (!selectedServer) return;
    setTerminalSession({
      mode: "rollback-app",
      serverId: selectedServer.id,
      appId: app.id,
      title: `Rollback App — ${app.name}`,
      subtitle: `${selectedServer.name} • Rollback to ${app.previousCommitHash ?? "previous release"}`,
    });
  };

  const handleAppDeployed = useCallback(
    async (serverId: string) => {
      await loadApps(serverId);
      const srv = servers.find((s) => s.id === serverId);
      if (srv) {
        await loadContainers(srv);
      }
    },
    [loadApps, loadContainers, servers]
  );

  const activeDeploymentAppIds = apps
    .filter((app) => app.serverId === selectedServerId &&
      (app.lastDeployStatus === "Queued" || app.lastDeployStatus === "Building"))
    .map((app) => app.id).join(",");

  useEffect(() => {
    if (!selectedServerId || !activeDeploymentAppIds) return;

    const appIds = activeDeploymentAppIds.split(",");
    const controller = new AbortController();
    let timer: number | undefined;

    const check = async () => {
      try {
        const lists = await Promise.all(appIds.map((id) => deploymentsApi.listByApp(id, controller.signal)));
        if (controller.signal.aborted) return;
        const building = appIds.filter((_, index) => lists[index][0]?.status === "InProgress");
        if (building.length > 0) {
          setApps((items) => items.map((item) => item.lastDeployStatus === "Queued" && building.includes(item.id)
            ? { ...item, lastDeployStatus: "Building" } : item));
        }
        if (lists.some((entries) => entries.length > 0 &&
          entries[0].status !== "Queued" && entries[0].status !== "InProgress")) {
          await handleAppDeployed(selectedServerId);
        }
      } catch {
        // The next check retries a temporary connection failure.
      }
      if (!controller.signal.aborted) timer = window.setTimeout(check, 2500);
    };

    timer = window.setTimeout(check, 1500);
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [activeDeploymentAppIds, handleAppDeployed, selectedServerId]);

  const handleRestartApp = async (app: WebApp) => {
    if (!selectedServer) return;
    setRestartingAppId(app.id);
    setContainersError(null);
    try {
      await containersApi.action(selectedServer.id, app.templateId === "plane" ? `${app.name}-proxy` : app.name, "restart");
      await loadContainers(selectedServer);
      await loadApps(selectedServer.id);
    } catch (err) {
      setContainersError(
        err instanceof Error ? err.message : `Failed to restart app "${app.name}".`
      );
    } finally {
      setRestartingAppId(null);
    }
  };

  const handleStopApp = async (app: WebApp) => {
    if (!selectedServer) return;
    setStoppingAppId(app.id);
    setContainersError(null);
    try {
      await containersApi.action(selectedServer.id, app.templateId === "plane" ? `${app.name}-proxy` : app.name, "stop");
      await loadContainers(selectedServer);
      await loadApps(selectedServer.id);
    } catch (err) {
      setContainersError(
        err instanceof Error ? err.message : `Failed to stop app "${app.name}".`
      );
    } finally {
      setStoppingAppId(null);
    }
  };

  const handleDeleteApp = async (app: WebApp, removeVolumes = true) => {
    if (!selectedServer) return;
    setDeletingAppId(app.id);
    setContainersError(null);
    try {
      await appsApi.delete(selectedServer.id, app.id, removeVolumes);
      await loadApps(selectedServer.id);
      await loadContainers(selectedServer);
    } catch (err) {
      setContainersError(
        err instanceof Error ? err.message : `Failed to delete app "${app.name}".`
      );
    } finally {
      setDeletingAppId(null);
    }
  };

  const handleLinkAdGuardToWireGuard = async (app: WebApp) => {
    if (!selectedServer) return;
    setLinkingAdGuardId(app.id);
    try {
      const res = await appsApi.linkAdGuardToWireGuard(selectedServer.id, app.id);
      setApps((prev) => prev.map((a) => (a.id === res.app.id ? res.app : a)));
      showToast(res.message, "success");
      try {
        await loadApps(selectedServer.id);
        await loadContainers(selectedServer);
      } catch {
        // Ignore transient refresh failure if VPN tunnel is reconnecting
      }
    } catch (err) {
      showToast(
        err instanceof Error ? err.message : "Failed to link WireGuard DNS to AdGuard Home.",
        "error"
      );
    } finally {
      setLinkingAdGuardId(null);
    }
  };

  const handleUnlinkAdGuardFromWireGuard = async (app: WebApp) => {
    if (!selectedServer) return;
    setLinkingAdGuardId(app.id);
    try {
      const res = await appsApi.unlinkAdGuardFromWireGuard(selectedServer.id, app.id);
      setApps((prev) => prev.map((a) => (a.id === res.app.id ? res.app : a)));
      showToast(res.message, "success");
      try {
        await loadApps(selectedServer.id);
        await loadContainers(selectedServer);
      } catch {
        // Ignore transient refresh failure if VPN tunnel is reconnecting
      }
    } catch (err) {
      showToast(
        err instanceof Error ? err.message : "Failed to unlink WireGuard DNS from AdGuard Home.",
        "error"
      );
    } finally {
      setLinkingAdGuardId(null);
    }
  };

  const handleRefreshAppsStatus = async () => {
    if (!selectedServer) return;
    await loadApps(selectedServer.id);
  };

  const handleContainerAction = async (
    containerId: string,
    action: ContainerAction
  ) => {
    if (!selectedServer) return;
    setBusyContainerId(containerId);
    setContainersError(null);
    try {
      await containersApi.action(selectedServer.id, containerId, action);
      await loadContainers(selectedServer);
    } catch (err) {
      setContainersError(
        err instanceof Error ? err.message : `Failed to ${action} container.`
      );
    } finally {
      setBusyContainerId(null);
    }
  };

  const handleOpenLogs = (container: ContainerItem) => {
    if (!selectedServer) return;
    setTerminalSession({
      mode: "container-logs",
      serverId: selectedServer.id,
      containerId: container.id,
      logName: container.names.split(",")[0].replace(/^\/+/, "").trim() || container.id,
      title: `Logs — ${container.names}`,
      subtitle: `${selectedServer.name} • ${container.id.slice(0, 12)} (${container.image})`,
    });
  };

  const handleOpenAppLogs = (app: WebApp) => {
    if (!selectedServer) return;
    const containerName = app.templateId === "plane" ? `${app.name}-proxy` : app.name;
    setTerminalSession({
      mode: "container-logs",
      serverId: selectedServer.id,
      containerId: containerName,
      logName: app.name,
      title: `Logs — ${app.name}`,
      subtitle: `${selectedServer.name} • container ${containerName}`,
    });
  };

  const handleOpenStackLogs = (app: WebApp) => {
    if (!selectedServer) return;
    setTerminalSession({
      mode: "stack-logs",
      serverId: selectedServer.id,
      appId: app.id,
      name: app.name,
      title: `Stack Logs — ${app.name}`,
      subtitle: `${selectedServer.name} • ${app.name} Compose stack`,
    });
  };

  const handleOpenContainerLogs = (containerName: string, serviceLabel?: string) => {
    if (!selectedServer || !containerName) return;
    const label = serviceLabel || containerName;
    setTerminalSession({
      mode: "container-logs",
      serverId: selectedServer.id,
      containerId: containerName,
      logName: label,
      title: `Logs — ${label}`,
      subtitle: `${selectedServer.name} • container ${containerName}`,
    });
  };

  const handleOpenContainerShell = (container: ContainerItem, appName?: string) => {
    if (!selectedServer) return;

    const containerName = container.names
      .split(",")[0]
      .replace(/^\/+/, "")
      .trim();

    if (!containerName) return;

    setContainerShellTarget({
      serverId: selectedServer.id,
      containerName,
      appName,
    });
    navigate(buildServerPath(selectedServer.id, "terminal"));
  };

  if (authLoading) {
    return (
      <div className="flex h-[100dvh] items-center justify-center bg-app text-secondary">
        <div className="flex items-center gap-2.5 text-sm">
          <Loader2 className="h-5 w-5 animate-spin text-accent-text" />
          <span>Loading SindriLab...</span>
        </div>
      </div>
    );
  }

  if (needsSetup) {
    return (
      <Suspense
        fallback={
          <div className="flex h-[100dvh] items-center justify-center bg-app text-secondary">
            <div className="flex items-center gap-2.5 text-sm">
              <Loader2 className="h-5 w-5 animate-spin text-accent-text" />
              <span>Loading setup…</span>
            </div>
          </div>
        }
      >
        <SetupWizard
          onCompleted={handleAuthenticated}
          onRefreshStatus={refreshAuthStatus}
        />
      </Suspense>
    );
  }

  if (!authStatus) {
    return (
      <div className="flex h-[100dvh] items-center justify-center bg-app px-4 text-primary">
        <div className="w-full max-w-sm rounded-2xl border border-subtle bg-card p-6 text-center shadow-2xl">
          <h2 className="text-base font-semibold text-primary">
            Unable to reach SindriLab API
          </h2>
          <p className="mt-2 text-xs text-secondary">
            {authError ?? "Check that the backend server is running and try again."}
          </p>
          <button
            type="button"
            onClick={() => {
              setAuthLoading(true);
              void refreshAuthStatus();
            }}
            className="mt-5 inline-flex w-full items-center justify-center rounded-lg bg-accent px-4 py-2 text-sm font-medium text-white transition hover:bg-accent-hover cursor-pointer"
          >
            Retry
          </button>
        </div>
      </div>
    );
  }

  if (!authStatus.isAuthenticated) {
    return (
      <AuthScreen
        authStatus={authStatus}
        pathname={locationState.pathname}
        search={locationState.search}
        onNavigate={navigate}
        onAuthenticated={handleAuthenticated}
        onRefreshStatus={refreshAuthStatus}
      />
    );
  }

  const selectedServerStatus = selectedServer
    ? onlineStatus[selectedServer.id] ?? "unknown"
    : null;

  const isWaitingForRouteServer = route.kind === "server" && !serversLoaded;

  return (
    <div
      className={`flex bg-app text-primary ${
        showAudit
          ? "min-h-[100dvh] overflow-visible md:h-[100dvh] md:overflow-hidden"
          : "h-[100dvh] overflow-hidden"
      }`}
    >
      <Sidebar
        servers={servers}
        selectedServerId={selectedServerId}
        activeView={
          selectedServer || isWaitingForRouteServer
            ? "server"
            : showDocs
            ? "docs"
            : showAudit
            ? "audit"
            : showUsers
            ? "users"
            : showAllServers
            ? "servers"
            : "overview"
        }
        onlineStatus={onlineStatus}
        dockerDownServerId={containersError && selectedServerId ? selectedServerId : null}
        userEmail={authStatus.email ?? ""}
        userRole={authStatus.role ?? null}
        loggingOut={loggingOut}
        currentTheme={theme}
        mobileOpen={mobileNavOpen}
        onCloseMobile={() => setMobileNavOpen(false)}
        onSelectTheme={(nextTheme) => void handleSelectTheme(nextTheme)}
        onSelectOverview={() => navigate("/overview")}
        onSelectDocs={() => openDocs()}
        usersCount={usersCount}
        onSelectUsers={() => navigate("/users")}
        onSelectAudit={() => navigate("/audit")}
        onSelect={(id) => handleSelectServer(id)}
        onReorderServers={(orderedIds) => void handleReorderServers(orderedIds)}
        onAddServer={() => {
          setEditingServer(null);
          setModalOpen(true);
        }}
        onOpenSettings={() => {
          setThemeError(null);
          setSettingsOpen(true);
        }}
        onLogout={() => setLogoutConfirmOpen(true)}
      />

      <main
        className={`flex min-w-0 flex-1 flex-col ${
          showAudit ? "overflow-visible md:overflow-hidden" : "overflow-hidden"
        }`}
      >
        {/* Sticky Mobile Top Header */}
        <header className="sticky top-0 z-30 flex shrink-0 items-center justify-between gap-2 border-b border-subtle bg-sidebar/95 px-3 pb-2.5 pt-[max(0.625rem,env(safe-area-inset-top))] backdrop-blur-sm lg:hidden">
          <div className="flex min-w-0 items-center gap-2">
            <button
              type="button"
              onClick={() => setMobileNavOpen(true)}
              aria-label="Open navigation menu"
              className="inline-flex h-10 w-10 shrink-0 items-center justify-center rounded-lg border border-strong bg-elevated text-primary transition hover:bg-card-hover cursor-pointer"
            >
              <Menu className="h-5 w-5" />
            </button>
            <button
              type="button"
              onClick={() => navigate("/overview")}
              className="flex shrink-0 items-center gap-2 text-left cursor-pointer"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                viewBox="0 0 32 32"
                fill="none"
                className="h-7 w-7 shrink-0"
                aria-label="SindriLab logo"
              >
                <rect width="32" height="32" rx="8" fill="#0F172A" />
                <rect
                  x="0.75"
                  y="0.75"
                  width="30.5"
                  height="30.5"
                  rx="7.25"
                  stroke="#334155"
                  strokeWidth="1.5"
                />
                <path d="M16 5.5L18.2 8.8L16 12.1L13.8 8.8L16 5.5Z" fill="#F59E0B" />
                <path
                  d="M6.5 14.5H25.5L22.5 18.5H19.5L21.5 24.5H10.5L12.5 18.5H9.5L6.5 14.5Z"
                  fill="url(#sindri_mobile_grad)"
                />
                <defs>
                  <linearGradient
                    id="sindri_mobile_grad"
                    x1="6.5"
                    y1="14.5"
                    x2="25.5"
                    y2="24.5"
                    gradientUnits="userSpaceOnUse"
                  >
                    <stop stopColor="#6366F1" />
                    <stop offset="1" stopColor="#3B82F6" />
                  </linearGradient>
                </defs>
              </svg>
              <span className="flex items-center gap-1 text-sm font-semibold tracking-tight text-primary">
                <span>Sindri</span>
                <span className="rounded border border-accent/30 bg-accent/10 px-1 py-0.5 text-[9px] font-semibold uppercase leading-none tracking-wider text-accent-text">
                  Lab
                </span>
              </span>
            </button>
          </div>

          <div className="flex min-w-0 max-w-[44%] items-center gap-1.5 rounded-full border border-subtle bg-card/80 px-2.5 py-1 text-xs">
            {selectedServer ? (
              <>
                <span
                  aria-label={
                    selectedServerStatus === "online"
                      ? "Online"
                      : selectedServerStatus === "offline"
                      ? "Offline"
                      : "Unknown status"
                  }
                  className={`h-2 w-2 shrink-0 rounded-full ${
                    selectedServerStatus === "online"
                      ? "bg-emerald-400 shadow-[0_0_6px] shadow-emerald-400/70"
                      : selectedServerStatus === "offline"
                      ? "bg-rose-500"
                      : "bg-muted"
                  }`}
                />
                <span className="truncate font-medium text-primary">
                  {selectedServer.name}
                </span>
              </>
            ) : (
              <span className="truncate font-medium text-secondary">
                {isWaitingForRouteServer
                  ? "Loading..."
                  : showDocs
                  ? "Docs"
                  : showAudit
                  ? "Audit Log"
                  : showUsers
                  ? "Users"
                  : showAllServers
                  ? "All Servers"
                  : "Overview"}
              </span>
            )}
          </div>
        </header>

        {authStatus.enforceTwoFactor && !authStatus.isTwoFactorEnabled && (
          <div className="flex flex-wrap items-center justify-between gap-2 border-b border-warning/30 bg-warning/10 px-4 py-2 text-xs text-warning">
            <span>
              Two-factor authentication is required by your administrator. Please configure 2FA to secure your account.
            </span>
            <button
              type="button"
              onClick={() => {
                setSettingsInitialSection("security");
                setSettingsOpen(true);
              }}
              className="rounded-md border border-warning/40 bg-warning/15 px-2.5 py-1 text-[11px] font-semibold text-warning transition hover:bg-warning/25 cursor-pointer"
            >
              Set up 2FA
            </button>
          </div>
        )}

        {isWaitingForRouteServer ? (
          <div className="flex flex-1 items-center justify-center text-secondary">
            <div className="flex items-center gap-2.5 text-sm">
              <Loader2 className="h-5 w-5 animate-spin text-accent-text" />
              <span>Loading server...</span>
            </div>
          </div>
        ) : selectedServer ? (
          <div className="flex min-h-0 flex-1 flex-col overflow-y-auto lg:overflow-hidden">
            <ServerHeader
              server={selectedServer}
              testing={testing}
              enablingCaddy={enablingCaddy}
              togglingMonitoring={togglingMonitoring}
              refreshing={loadingContainers || refreshingServer}
              hardeningWarningsCount={hardeningAudit?.warningsCount ?? null}
              testResult={testResult}
              mobileSpecsCollapsed={mobileSpecsCollapsed}
              onToggleMobileSpecs={handleToggleMobileSpecs}
              onToggleMonitoring={() => void handleToggleServerMonitoring()}
              onTestConnection={handleTestConnection}
              onOpenHardening={() =>
                setSetupModal({ serverId: selectedServer.id, expandBaseSetup: false })
              }
              onOpenInit={() =>
                setSetupModal({ serverId: selectedServer.id, expandBaseSetup: true })
              }
              onInstallDocker={handleInstallDocker}
              onEnableCaddy={() => void handleEnableCaddy()}
              onRefresh={() => void handleRefreshServer()}
              onEdit={() => {
                setEditingServer(selectedServer);
                setModalOpen(true);
              }}
              onDelete={() => void handleDeleteServer()}
            />

            <ServerMetricsBar
              key={selectedServer.id}
              serverId={selectedServer.id}
              snapshot={metricsByServer[selectedServer.id]}
              onSnapshotChange={updateMetricsSnapshot}
              onMetricsChange={handleMetricsChange}
              refreshTrigger={metricsRefreshTrigger}
              mobileCollapsed={mobileSpecsCollapsed}
              onToggleMobileCollapsed={handleToggleMobileSpecs}
            />

            <div className="sticky top-0 z-20 flex shrink-0 items-center gap-1 overflow-x-auto border-b border-subtle bg-card/95 px-3 backdrop-blur-sm sm:px-6 lg:static lg:z-auto lg:bg-card/50 lg:backdrop-blur-none">
              <button
                onClick={() =>
                  navigate(buildServerPath(selectedServer.id, "applications"))
                }
                className={`inline-flex shrink-0 items-center gap-2 whitespace-nowrap border-b-2 px-3 py-3 text-xs font-medium transition cursor-pointer ${
                  activeTab === "applications"
                    ? "border-accent bg-active-tab text-accent-text"
                    : "border-transparent text-secondary hover:text-primary"
                }`}
              >
                <Code2 className="h-3.5 w-3.5 shrink-0" />
                Applications
                <span className="rounded-full bg-elevated px-1.5 py-0.5 text-[10px] text-secondary">
                  {apps.length}
                </span>
              </button>

              <button
                onClick={() =>
                  navigate(buildServerPath(selectedServer.id, "services"))
                }
                className={`inline-flex shrink-0 items-center gap-2 whitespace-nowrap border-b-2 px-3 py-3 text-xs font-medium transition cursor-pointer ${
                  activeTab === "services"
                    ? "border-accent bg-active-tab text-accent-text"
                    : "border-transparent text-secondary hover:text-primary"
                }`}
              >
                <Layers className="h-3.5 w-3.5 shrink-0" />
                Services
                <span className="rounded-full bg-elevated px-1.5 py-0.5 text-[10px] text-secondary">
                  {deployedServices.length}
                </span>
              </button>

              <button
                onClick={() =>
                  navigate(buildServerPath(selectedServer.id, "containers"))
                }
                className={`inline-flex shrink-0 items-center gap-2 whitespace-nowrap border-b-2 px-3 py-3 text-xs font-medium transition cursor-pointer ${
                  activeTab === "containers"
                    ? "border-accent bg-active-tab text-accent-text"
                    : "border-transparent text-secondary hover:text-primary"
                }`}
              >
                <Box className="h-3.5 w-3.5 shrink-0" />
                Containers
                <span className="rounded-full bg-elevated px-1.5 py-0.5 text-[10px] text-secondary">
                  {containers.length}
                </span>
              </button>

              <button
                onClick={() => {
                  setContainerShellTarget(null);
                  navigate(buildServerPath(selectedServer.id, "terminal"));
                }}
                className={`inline-flex shrink-0 items-center gap-2 whitespace-nowrap border-b-2 px-3 py-3 text-xs font-medium transition cursor-pointer ${
                  activeTab === "terminal"
                    ? "border-accent bg-active-tab text-accent-text"
                    : "border-transparent text-secondary hover:text-primary"
                }`}
              >
                <TerminalIcon className="h-3.5 w-3.5 shrink-0" />
                Terminal
              </button>
            </div>

            <div
              className={
                activeTab === "terminal"
                  ? "flex flex-1 flex-col p-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] sm:p-4 lg:min-h-0 lg:overflow-hidden"
                  : "flex-1 p-4 pb-[max(1.5rem,env(safe-area-inset-bottom))] sm:p-6 lg:min-h-0 lg:overflow-y-auto"
              }
            >
              {activeTab === "applications" && (
                <AppsSection
                  key={selectedServer.id}
                  server={selectedServer}
                  apps={apps}
                  appCatalog={appCatalog}
                  containers={containers}
                  deletingId={deletingAppId}
                  restartingId={restartingAppId}
                  stoppingId={stoppingAppId}
                  linkingAdGuardId={linkingAdGuardId}
                  initialLoading={initialLoading}
                  syncingStatus={syncingStatus}
                  statusError={statusError}
                  onCreateApp={() => {
                    setEditingApp(null);
                    setEditingService(null);
                    setAppModalOpen(true);
                  }}
                  onInstallCatalogApp={() => setInstallAppModalOpen(true)}
                  onEditApp={(app) => {
                    setEditingApp(app);
                    setEditingService(null);
                    setAppModalOpen(true);
                  }}
                  onDeployApp={(app) => void startAppDeploy(app)}
                  onRestartApp={(app) => void handleRestartApp(app)}
                  onStopApp={(app) => void handleStopApp(app)}
                  onLinkAdGuardToWireGuard={(app) => void handleLinkAdGuardToWireGuard(app)}
                  onUnlinkAdGuardFromWireGuard={(app) => void handleUnlinkAdGuardFromWireGuard(app)}
                  onRefreshApps={() => void handleRefreshAppsStatus()}
                  onRollbackApp={startAppRollback}
                  onOpenLogs={handleOpenAppLogs}
                  onOpenStackLogs={handleOpenStackLogs}
                  onOpenContainerLogs={handleOpenContainerLogs}
                  onOpenShell={(app, container) =>
                    handleOpenContainerShell(container, app.name)
                  }
                  onOpenHistory={(app) => setHistoryApp({ app })}
                  onOpenMatrixUsers={(app) => setMatrixUsersApp(app)}
                  onOpenDocs={(docId) => openDocs(docId)}
                  onDeleteApp={(app, removeVolumes) =>
                    void handleDeleteApp(app, removeVolumes)
                  }
                />
              )}

              {activeTab === "services" && (
                <DeployedServicesSection
                  server={selectedServer}
                  services={deployedServices}
                  removingId={removingServiceId}
                  onDeployService={() => setCatalogOpen(true)}
                  onOpenConnection={(svc) => setConnectionService(svc)}
                  onEditService={(svc) => {
                    setEditingService(svc);
                    setEditingApp(null);
                    setAppModalOpen(true);
                  }}
                  onRemove={(svc, removeVols) => void handleRemoveService(svc, removeVols)}
                />
              )}

              {activeTab === "containers" && (
                <>
                  <div className="mb-3 flex items-center justify-between">
                    <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
                      Containers ({containers.length})
                    </h3>
                  </div>

                  <ContainersTable
                    containers={containers}
                    loading={loadingContainers}
                    dockerInstalled={selectedServer.dockerInstalled}
                    error={containersError}
                    busyContainerId={busyContainerId}
                    linkedAdGuardContainerNames={apps
                      .filter(
                        (a) =>
                          a.sourceType === "Catalog" &&
                          a.templateId?.toLowerCase() === "adguard-home" &&
                          a.adGuard?.isWgEasyLinked
                      )
                      .map((a) => a.name)}
                    onAction={(id, action) => void handleContainerAction(id, action)}
                    onOpenLogs={handleOpenLogs}
                    onOpenShell={handleOpenContainerShell}
                    onInstallDocker={handleInstallDocker}
                  />
                </>
              )}

              {activeTab === "terminal" && (
                <Suspense fallback={<div role="status" className="p-4 text-sm text-secondary">Loading…</div>}>
                  <WebTerminal
                    key={selectedServer.id}
                    server={selectedServer}
                    theme={theme}
                    containerName={activeContainerTarget?.containerName}
                    appName={activeContainerTarget?.appName}
                    onOpenHostShell={() => setContainerShellTarget(null)}
                  />
                </Suspense>
              )}
            </div>
          </div>
        ) : showDocs ? (
          <Suspense fallback={<div role="status" className="p-4 text-sm text-secondary">Loading…</div>}>
            <DocsPage
              activeDocId={activeDocId}
              onSelectDoc={(docId) => navigate(buildDocsPath(docId))}
            />
          </Suspense>
        ) : showUsers ? (
          <Suspense fallback={<div role="status" className="p-4 text-sm text-secondary">Loading…</div>}>
            <UsersPage
              isAdmin={authStatus.role === "Admin"}
              currentEmail={authStatus.email ?? ""}
              onCountChange={setUsersCount}
            />
          </Suspense>
        ) : showAudit ? (
          <Suspense fallback={<div role="status" className="p-4 text-sm text-secondary">Loading…</div>}>
            <AuditLogPage />
          </Suspense>
        ) : (
          <OverviewPage
            data={overviewSnapshot}
            onDataChange={setOverviewSnapshot}
            refreshTrigger={overviewRefreshTrigger}
            showAllServers={showAllServers}
            registeredServers={servers}
            onlineStatus={onlineStatus}
            onViewAll={() => navigate("/servers")}
            onBackToOverview={() => navigate("/overview")}
            onSelectServer={handleSelectServer}
            onOpenTerminal={handleOpenTerminalForServer}
            onOpenHardening={handleOpenHardeningForServer}
            onAddServer={() => {
              setEditingServer(null);
              setModalOpen(true);
            }}
            onSyncOnlineStatus={handleSyncOnlineStatus}
          />
        )}
      </main>

      {modalOpen && (
        <ServerModal
          server={editingServer}
          onClose={() => setModalOpen(false)}
          onOpenServer={async (id) => {
            if (!servers.some((server) => server.id === id)) {
              await loadServers();
            }
            handleSelectServer(id);
          }}
          onOpenDocs={(docId) => {
            setModalOpen(false);
            openDocs(docId);
          }}
          onBootstrapped={handleServerCreated}
          onSave={handleSaveServer}
        />
      )}

      {appModalOpen && selectedServer && (
        <Suspense fallback={null}>
          <AppModal
            key={editingApp?.id ?? editingService?.id ?? "new"}
            server={selectedServer}
            editingApp={editingApp}
            editingService={editingService}
            onClose={() => setAppModalOpen(false)}
            onOpenDocs={(docId) => {
              setAppModalOpen(false);
              openDocs(docId);
            }}
            onServiceUpdated={() => {
              setAppModalOpen(false);
              void loadServices(selectedServer.id);
              if (selectedServer.dockerInstalled) {
                void loadContainers(selectedServer);
              }
            }}
            onCreated={(app, deployNow) => {
              setAppModalOpen(false);
              if (deployNow) {
                setApps((items) => [app, ...items.filter((item) => item.id !== app.id)]);
                void startAppDeploy(app);
              } else {
                void loadApps(selectedServer.id);
              }
            }}
            onUpdated={(app) => {
              setAppModalOpen(false);
              if (app.lastDeployStatus === "Queued") {
                setApps((items) => items.map((item) => item.id === app.id ? app : item));
                setHistoryApp({ app });
              }
              void loadApps(selectedServer.id);
              if (selectedServer.dockerInstalled) {
                void loadContainers(selectedServer);
              }
            }}
          />
        </Suspense>
      )}

      {installAppModalOpen && selectedServer && (
        <Suspense fallback={null}>
          <InstallAppModal
            server={selectedServer}
            metrics={selectedServerMetrics}
            catalog={appCatalog}
            existingAppNames={apps.map((a) => a.name)}
            existingApps={apps}
            onClose={() => setInstallAppModalOpen(false)}
            onOpenDocs={(docId) => {
              setInstallAppModalOpen(false);
              openDocs(docId);
            }}
            onInstalled={() => {
              setInstallAppModalOpen(false);
              void loadApps(selectedServer.id);
              if (selectedServer.dockerInstalled) {
                void loadContainers(selectedServer);
              }
            }}
          />
        </Suspense>
      )}

      {catalogOpen && selectedServer && (
        <Suspense fallback={null}>
          <ServiceCatalogModal
            server={selectedServer}
            metrics={selectedServerMetrics}
            catalog={catalog}
            existingInstanceNames={deployedServices.map((s) => s.instanceName)}
            onClose={() => setCatalogOpen(false)}
            onDeploy={handleDeployService}
          />
        </Suspense>
      )}

      {connectionService && selectedServer && (
        <ConnectionInfoModal
          serverId={selectedServer.id}
          service={connectionService}
          onClose={() => setConnectionService(null)}
        />
      )}

      {historyApp && (
        <Suspense fallback={null}>
          <DeploymentHistoryModal
            key={historyApp.deploymentId ?? historyApp.app.id}
            app={historyApp.app}
            initialDeploymentId={historyApp.deploymentId}
            onClose={() => setHistoryApp(null)}
          />
        </Suspense>
      )}

      {matrixUsersApp && selectedServer && (
        <Suspense fallback={null}>
          <MatrixUsersModal
            server={selectedServer}
            app={matrixUsersApp}
            onClose={() => setMatrixUsersApp(null)}
            onUserCreated={() => setOverviewRefreshTrigger((n) => n + 1)}
          />
        </Suspense>
      )}

      {selectedServer && setupModal?.serverId === selectedServer.id && (
        <Suspense fallback={null}>
          <ServerSetupModal
            key={selectedServer.id}
            server={selectedServer}
            initialAudit={hardeningAudit}
            initialExpandSetup={setupModal.expandBaseSetup}
            onClose={() => setSetupModal(null)}
            onAuditUpdated={(audit) => setHardeningAudit(audit)}
            onMetricsRefresh={() => setMetricsRefreshTrigger((n) => n + 1)}
            onSetupSettled={() => {
              void loadServers();
              setMetricsRefreshTrigger((n) => n + 1);
              if (selectedServer.dockerInstalled) void loadContainers(selectedServer);
            }}
            onRequestUninstallDocker={() => {
              setSetupModal(null);
              setUninstallDockerOpen(true);
            }}
          />
        </Suspense>
      )}

      {/* Keep panel deployment requests and restart polling alive while the dialog is hidden. */}
      <SelfHostModal
        servers={servers}
        initialServerId={selectedServerId}
        open={selfHostOpen}
        onClose={() => setSelfHostOpen(false)}
        onDeploymentError={(message) => showToast(message, "error")}
        onActivityChanged={() => setOverviewRefreshTrigger((n) => n + 1)}
        onSourceSaved={(serverId, source) =>
          setServers((prev) => prev.map((s) => (s.id === serverId ? { ...s, ...source } : s)))
        }
        onDeployed={(serverId, res) => {
          setServers((prev) =>
            prev.map((s) =>
              s.id === serverId
                ? {
                    ...s,
                    caddyEnabled: res.caddyEnabled || s.caddyEnabled,
                    panelDomain: res.domain,
                    isOfficialRepo: res.isOfficialRepo,
                    officialRepoUrl: res.officialRepoUrl,
                    customRepoUrl: res.customRepoUrl,
                    branch: res.branch,
                    currentCommitHash: res.currentCommitHash,
                  }
                : s
            )
          );
          void serversApi
            .getById(serverId)
            .then((fresh) => {
              setServers((prev) =>
                prev.map((s) => (s.id === fresh.id ? fresh : s))
              );
            })
            .catch(() => {
              // Ignore transient errors (e.g. while panel container is self-restarting)
            });
          const deployedServer = servers.find((s) => s.id === serverId);
          if (
            selectedServerIdRef.current === serverId &&
            deployedServer?.dockerInstalled
          ) {
            void loadContainers(deployedServer);
          }
          showToast(res.message, "success");
        }}
      />

      {uninstallDockerOpen && selectedServer && (
        <UninstallDockerModal
          server={selectedServer}
          onClose={() => setUninstallDockerOpen(false)}
          onConfirm={handleConfirmUninstallDocker}
        />
      )}

      {terminalSession && (
        <Suspense fallback={null}>
          <TerminalDrawer
            session={terminalSession}
            onClose={() => setTerminalSession(null)}
            onDockerInstalled={handleDockerInstalled}
            onDockerUninstalled={handleDockerUninstalled}
            onServiceDeployed={handleServiceDeployed}
            onAppDeployed={handleAppDeployed}
          />
        </Suspense>
      )}

      {settingsOpen && (
        <Suspense fallback={null}>
          <SettingsModal
            currentTheme={theme}
            userEmail={authStatus.email ?? ""}
            userRole={authStatus.role ?? null}
            initialSection={settingsInitialSection}
            monitoredServersCount={servers.filter((s) => s.isMonitoringEnabled).length}
            totalServersCount={servers.length}
            savingTheme={savingTheme}
            themeError={themeError}
            canInstallPwa={canInstallPwa}
            isPwaStandalone={isPwaStandalone}
            installingPwa={installingPwa}
            onSelectTheme={(nextTheme) => void handleSelectTheme(nextTheme)}
            onInstallPwa={() => void promptInstall()}
            onOpenSelfHost={() => {
              setSettingsOpen(false);
              setSelfHostOpen(true);
            }}
            onManageUsers={() => {
              setSettingsOpen(false);
              navigate("/users");
            }}
            onTwoFactorChanged={() => void refreshAuthStatus()}
            onClose={() => setSettingsOpen(false)}
          />
        </Suspense>
      )}

      {logoutConfirmOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
          onClick={(e) => {
            if (e.target === e.currentTarget && !loggingOut) {
              setLogoutConfirmOpen(false);
            }
          }}
        >
          <div className="w-[calc(100%-1.5rem)] max-w-sm max-h-[90dvh] overflow-y-auto rounded-2xl border border-subtle bg-card p-5 sm:p-6 shadow-2xl">
            <div className="flex items-start gap-3">
              <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-rose-500/15 text-rose-400 ring-1 ring-rose-500/30">
                <LogOut className="h-5 w-5" />
              </div>
              <div className="min-w-0">
                <h2 className="text-sm font-semibold text-primary">
                  Confirm Logout
                </h2>
                <p className="mt-1 text-xs leading-relaxed text-secondary">
                  Are you sure you want to log out of{" "}
                  <span className="font-medium text-primary">
                    {authStatus.email}
                  </span>
                  ?
                </p>
              </div>
            </div>

            <div className="mt-5 flex items-center justify-end gap-2">
              <button
                type="button"
                onClick={() => setLogoutConfirmOpen(false)}
                disabled={loggingOut}
                className="rounded-lg border border-strong bg-elevated px-4 py-2 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
              >
                No
              </button>
              <button
                type="button"
                onClick={() => void handleLogout()}
                disabled={loggingOut}
                className="inline-flex items-center gap-1.5 rounded-lg bg-rose-600 px-4 py-2 text-xs font-medium text-white transition hover:bg-rose-500 disabled:opacity-50 cursor-pointer"
              >
                {loggingOut && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                Yes
              </button>
            </div>
          </div>
        </div>
      )}

      {toast && (
        <div
          role={toast.variant === "error" ? "alert" : "status"}
          className={`fixed bottom-[max(1rem,env(safe-area-inset-bottom))] left-3 right-3 sm:left-auto sm:right-5 sm:bottom-5 z-50 flex items-center gap-2 rounded-lg border bg-card/95 px-4 py-2.5 text-xs font-medium shadow-2xl backdrop-blur-xs ${
            toast.variant === "error"
              ? "border-rose-500/40 text-rose-300"
              : "border-emerald-500/40 text-emerald-300"
          }`}
        >
          {toast.variant === "error" ? (
            <AlertTriangle className="h-4 w-4 shrink-0 text-rose-400" />
          ) : (
            <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-400" />
          )}
          <span>{toast.message}</span>
        </div>
      )}
    </div>
  );
}
