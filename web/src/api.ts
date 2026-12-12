import type {
  ActiveIncident,
  AppBackupPolicy,
  AppImageUpdateEvent,
  AppUpdateStatus,
  AdGuardWireGuardLinkResponse,
  AlertSettings,
  BackupDestination,
  BackupDestinationTestResult,
  BackupBundle,
  BackupOperationEvent,
  BackupSnapshot,
  BlueprintExportResult,
  BlueprintImportResult,
  BlueprintPreviewDto,
  ExportBlueprintRequest,
  FullBackupJobStatus,
  StartFullBackupRequest,
  StartFullBackupResult,
  GoogleAuthUrl,
  StartBackupRequest,
  UpdateAppBackupPolicyRequest,
  UpsertBackupDestinationRequest,
  AuditLogPage,
  AuditLogQuery,
  AuthConfig,
  AuthLoginResult,
  AuthMe,
  AuthSession,
  AuthStatus,
  TwoFactorRecoveryCodesResponse,
  TwoFactorSetupResponse,
  TwoFactorVerifyLoginResponse,
  CatalogAppTemplate,
  CatalogService,
  ContainerAction,
  ContainerItem,
  CreateMatrixUserRequest,
  CreateMatrixUserResponse,
  CreateServerRequest,
  BootstrapSshKeyRequest,
  BootstrapSshKeyResponse,
  GeneratedSshKey,
  ServerSshKey,
  CreateWebAppRequest,
  DeployedService,
  DeploymentDetail,
  DeploymentSummary,
  DnsVerificationResult,
  DockerPruneResult,
  HardeningActionResult,
  InstallCatalogAppRequest,
  LinkServiceRequest,
  LinkServiceResponse,
  MatrixCallsStatusResponse,
  MatrixConfig,
  MatrixUsersResponse,
  OverviewResponse,
  PanelSource,
  SelfHostPanelRequest,
  SelfHostPanelResponse,
  SendTestAlertRequest,
  SendTestAlertResponse,
  Server,
  SystemSettings,
  InviteLink,
  CreateInviteRequest,
  AdminUser,
  UserRole,
  InviteValidation,
  UpdateSystemSettingsRequest,
  ServerHardeningAudit,
  ServerInitEvent,
  ServerMetricsResponse,
  ServerSyncResult,
  ServiceConfig,
  ServiceConnectionInfo,
  ServiceLinkPreset,
  TestConnectionResponse,
  UpdateAlertSettingsRequest,
  UpdateServerRequest,
  UpdateServiceConfigRequest,
  UpdateWebAppRequest,
  UserPreferences,
  WebApp,
  WebAppDetail,
} from "./types";
import { isValidThemeId, type ThemeId } from "./themes/themes";

export class ApiError extends Error {
  status: number;
  code?: string;
  logs?: string;

  constructor(message: string, status: number, code?: string, logs?: string) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.code = code;
    this.logs = logs;
  }
}

export class DuplicateServerError extends ApiError {
  constructor(
    public readonly existingServerId: string,
    public readonly existingServerName: string,
    message: string,
  ) {
    super(message, 409, "DUPLICATE_SERVER");
    this.name = "DuplicateServerError";
  }
}

let unauthorizedHandler: (() => void) | null = null;
let cachedCsrfToken: string | null = null;
let csrfTokenPromise: Promise<string | null> | null = null;

export function setUnauthorizedHandler(handler: (() => void) | null) {
  unauthorizedHandler = handler;
}

function clearCsrfToken() {
  cachedCsrfToken = null;
  csrfTokenPromise = null;
}

async function getCsrfToken(forceRefresh = false): Promise<string | null> {
  if (!forceRefresh && cachedCsrfToken) {
    return cachedCsrfToken;
  }
  if (!forceRefresh && csrfTokenPromise) {
    return csrfTokenPromise;
  }

  csrfTokenPromise = (async () => {
    try {
      const res = await fetch("/api/auth/csrf", {
        credentials: "include",
        cache: "no-store",
      });
      if (!res.ok) return null;
      const body = (await res.json()) as { token?: unknown };
      const token = typeof body?.token === "string" && body.token ? body.token : null;
      cachedCsrfToken = token;
      return token;
    } catch {
      return null;
    } finally {
      csrfTokenPromise = null;
    }
  })();

  return csrfTokenPromise;
}

function isMutatingMethod(method?: string): boolean {
  const normalized = (method ?? "GET").toUpperCase();
  return normalized === "POST" || normalized === "PUT" || normalized === "PATCH" || normalized === "DELETE";
}

async function fetchWithCsrf(url: string, init: RequestInit): Promise<Response> {
  const mutating = isMutatingMethod(init.method);
  const buildHeaders = async (forceRefresh: boolean): Promise<HeadersInit> => {
    const baseHeaders: Record<string, string> = {
      ...((init.headers as Record<string, string> | undefined) ?? {}),
    };
    if (mutating) {
      const token = await getCsrfToken(forceRefresh);
      if (token) {
        baseHeaders["X-CSRF-TOKEN"] = token;
      }
    }
    return baseHeaders;
  };

  let res = await fetch(url, {
    credentials: "include",
    ...init,
    headers: await buildHeaders(false),
  });

  if (mutating && res.status === 400) {
    try {
      const cloned = await res.clone().json();
      if (cloned?.code === "CSRF_INVALID") {
        clearCsrfToken();
        res = await fetch(url, {
          credentials: "include",
          ...init,
          headers: await buildHeaders(true),
        });
      }
    } catch {
      // ignore parse failure
    }
  }

  return res;
}

async function ensureSuccess(res: Response, url: string) {
  if (!res.ok) {
    let errorMessage = `Request failed (${res.status})`;
    let errorCode: string | undefined;
    let errorLogs: string | undefined;
    let duplicateError: DuplicateServerError | undefined;
    try {
      const body = await res.json();
      if (body?.error) {
        errorMessage = body.error;
      } else if (typeof body?.message === "string") {
        errorMessage = body.message;
      } else if (body?.title) {
        errorMessage = body.title;
      }
      if (
        res.status === 409 &&
        body?.code === "DUPLICATE_SERVER" &&
        typeof body.existingServerId === "string" &&
        typeof body.existingServerName === "string"
      ) {
        duplicateError = new DuplicateServerError(body.existingServerId, body.existingServerName, errorMessage);
      }
      if (typeof body?.code === "string") {
        errorCode = body.code;
      }
      if (typeof body?.logs === "string") {
        errorLogs = body.logs;
      }
    } catch {
      // ignore parse failure
    }

    if (res.status === 401 && !url.startsWith("/api/auth/")) {
      unauthorizedHandler?.();
    }

    throw duplicateError ?? new ApiError(errorMessage, res.status, errorCode, errorLogs);
  }
}

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const res = await fetchWithCsrf(url, {
    headers: {
      "Content-Type": "application/json",
      ...(init?.headers ?? {}),
    },
    ...init,
  });
  await ensureSuccess(res, url);

  if (res.status === 204) {
    return undefined as T;
  }

  return res.json() as Promise<T>;
}

async function streamOperation<T extends { step: string }>(
  url: string,
  onStep: (event: T) => void,
  signal?: AbortSignal,
  body?: unknown,
): Promise<T> {
  const response = await fetchWithCsrf(url, {
    method: "POST",
    signal,
    headers:
      body !== undefined ? { "Content-Type": "application/json" } : undefined,
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  await ensureSuccess(response, url);
  if (!response.body) throw new Error("The server did not return progress.");

  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
  let pending = "";
  try {
    while (true) {
      const { done, value } = await reader.read();
      if (done) throw new Error("The progress stream ended before the server reported the result.");
      const lines = (pending + value).split("\n");
      pending = lines.pop() ?? "";
      for (const line of lines) {
        if (!line.trim()) continue;
        const event = JSON.parse(line) as T;
        if (event.step === "result") return event;
        onStep(event);
      }
    }
  } finally {
    await reader.cancel().catch(() => undefined);
    reader.releaseLock();
  }
}

export const authApi = {
  setupStatus: () =>
    request<{ needsSetup: boolean }>("/api/auth/setup-status", { cache: "no-store" }),
  setup: async (data: {
    email: string;
    password: string;
    allowRegistration: boolean;
    googleClientId?: string;
    theme: ThemeId;
  }) => {
    const res = await request<AuthSession>("/api/auth/setup", {
      method: "POST",
      body: JSON.stringify(data),
    });
    clearCsrfToken();
    return res;
  },
  config: async (): Promise<AuthConfig> => {
    const raw = await request<Partial<AuthConfig>>("/api/auth/config", {
      cache: "no-store",
    });
    const clientId =
      typeof raw.googleClientId === "string" && raw.googleClientId.trim()
        ? raw.googleClientId.trim()
        : null;
    return {
      googleEnabled: Boolean(raw.googleEnabled && clientId),
      googleClientId: clientId,
    };
  },
  status: async (): Promise<AuthStatus> => {
    const raw = await request<Partial<AuthStatus>>("/api/auth/status", {
      cache: "no-store",
    });
    return {
      isAuthenticated: Boolean(raw.isAuthenticated),
      email: typeof raw.email === "string" ? raw.email : null,
      role: raw.role === "Admin" ? "Admin" : raw.role === "User" ? "User" : null,
      avatarUrl: typeof raw.avatarUrl === "string" ? raw.avatarUrl : null,
      registrationAllowed: Boolean(raw.registrationAllowed),
      registrationMode:
        raw.registrationMode === "InviteOnly" || raw.registrationMode === "Disabled"
          ? raw.registrationMode
          : "Public",
      hasUsers: Boolean(raw.hasUsers),
      theme: isValidThemeId(raw.theme) ? raw.theme : null,
      isTwoFactorEnabled: Boolean(raw.isTwoFactorEnabled),
      enforceTwoFactor: Boolean(raw.enforceTwoFactor),
    };
  },
  me: () => request<AuthMe>("/api/auth/me", { cache: "no-store" }),
  updatePreferences: (theme: ThemeId) =>
    request<UserPreferences>("/api/auth/preferences", {
      method: "PUT",
      body: JSON.stringify({ theme }),
    }),
  register: (email: string, password: string, inviteToken?: string | null) =>
    request<{ message: string }>("/api/auth/register", {
      method: "POST",
      body: JSON.stringify({ email, password, inviteToken: inviteToken || undefined }),
    }),
  validateInvite: (token: string) =>
    request<InviteValidation>(`/api/auth/invites/${encodeURIComponent(token)}`, {
      cache: "no-store",
    }),
  verifyEmail: (token: string) =>
    request<{ message: string }>("/api/auth/verify-email", {
      method: "POST",
      body: JSON.stringify({ token }),
    }),
  resendVerification: (email: string) =>
    request<{ message: string }>("/api/auth/resend-verification", {
      method: "POST",
      body: JSON.stringify({ email }),
    }),
  login: async (email: string, password: string) => {
    const res = await request<AuthLoginResult>("/api/auth/login", {
      method: "POST",
      body: JSON.stringify({ email, password }),
    });
    clearCsrfToken();
    return res;
  },
  googleLogin: async (idToken: string, inviteToken?: string | null) => {
    const res = await request<AuthLoginResult>("/api/auth/google", {
      method: "POST",
      body: JSON.stringify({ idToken, inviteToken: inviteToken || undefined }),
    });
    clearCsrfToken();
    return res;
  },
  verifyTwoFactorLogin: async (
    challengeToken: string,
    code: string,
    isRecoveryCode = false
  ) => {
    const res = await request<TwoFactorVerifyLoginResponse>("/api/auth/2fa/verify-login", {
      method: "POST",
      body: JSON.stringify({ challengeToken, code, isRecoveryCode }),
    });
    clearCsrfToken();
    return res;
  },
  setupTwoFactor: () =>
    request<TwoFactorSetupResponse>("/api/auth/2fa/setup", {
      method: "POST",
    }),
  confirmTwoFactor: (code: string) =>
    request<TwoFactorRecoveryCodesResponse>("/api/auth/2fa/confirm", {
      method: "POST",
      body: JSON.stringify({ code }),
    }),
  disableTwoFactor: (
    password: string | null,
    code: string,
    isRecoveryCode = false
  ) =>
    request<{ message: string }>("/api/auth/2fa/disable", {
      method: "POST",
      body: JSON.stringify({ password, code, isRecoveryCode }),
    }),
  regenerateRecoveryCodes: (code: string) =>
    request<TwoFactorRecoveryCodesResponse>("/api/auth/2fa/recovery-codes/regenerate", {
      method: "POST",
      body: JSON.stringify({ code }),
    }),
  logout: async () => {
    const res = await request<{ message: string }>("/api/auth/logout", {
      method: "POST",
    });
    clearCsrfToken();
    return res;
  },
  forgotPassword: (email: string) =>
    request<{ message: string }>("/api/auth/forgot-password", {
      method: "POST",
      body: JSON.stringify({ email }),
    }),
  resetPassword: (token: string, newPassword: string) =>
    request<{ message: string }>("/api/auth/reset-password", {
      method: "POST",
      body: JSON.stringify({ token, newPassword }),
    }),
};

export const adminApi = {
  listInvites: () =>
    request<InviteLink[]>("/api/admin/invites", { cache: "no-store" }),
  createInvite: (data: CreateInviteRequest) =>
    request<InviteLink>("/api/admin/invites", {
      method: "POST",
      body: JSON.stringify(data),
    }),
  listUsers: (search?: string, role?: string) => {
    const qs = new URLSearchParams();
    if (search) qs.set("search", search);
    if (role) qs.set("role", role);
    const q = qs.toString();
    return request<AdminUser[]>(`/api/admin/users${q ? `?${q}` : ""}`, { cache: "no-store" });
  },
  updateUser: (id: string, data: { role?: UserRole; isActive?: boolean }) =>
    request<AdminUser>(`/api/admin/users/${id}`, {
      method: "PATCH",
      body: JSON.stringify(data),
    }),
  deleteUser: (id: string) =>
    request<void>(`/api/admin/users/${id}`, { method: "DELETE" }),
  revokeInvite: (id: string) =>
    request<void>(`/api/admin/invites/${id}`, { method: "DELETE" }),
  getSettings: () =>
    request<SystemSettings>("/api/admin/settings", { cache: "no-store" }),
  updateSettings: (data: UpdateSystemSettingsRequest) =>
    request<SystemSettings>("/api/admin/settings", {
      method: "PUT",
      body: JSON.stringify(data),
    }),
};

export const sshKeysApi = {
  generate: (name?: string) =>
    request<GeneratedSshKey>("/api/ssh-keys/generate", {
      method: "POST",
      body: JSON.stringify({ name }),
    }),
};

export const serversApi = {
  list: () => request<Server[]>("/api/servers"),
  getById: (id: string) => request<Server>(`/api/servers/${id}`),
  verifyDns: (id: string, domain: string, signal: AbortSignal) =>
    request<DnsVerificationResult>(`/api/servers/${id}/dns/verify`, {
      method: "POST",
      body: JSON.stringify({ domain }),
      signal,
    }),
  create: (data: CreateServerRequest) =>
    request<Server>("/api/servers", {
      method: "POST",
      body: JSON.stringify(data),
    }),
  bootstrapSshKey: (data: BootstrapSshKeyRequest) =>
    request<BootstrapSshKeyResponse>("/api/servers/bootstrap-ssh-key", {
      method: "POST",
      body: JSON.stringify(data),
    }),
  getSshKey: (id: string, includePrivate = false) =>
    request<ServerSshKey>(`/api/servers/${id}/ssh-key?includePrivate=${includePrivate}`, {
      cache: "no-store",
    }),
  update: (id: string, data: UpdateServerRequest) =>
    request<Server>(`/api/servers/${id}`, {
      method: "PUT",
      body: JSON.stringify(data),
    }),
  delete: (id: string) =>
    request<void>(`/api/servers/${id}`, {
      method: "DELETE",
    }),
  reorder: (orderedIds: string[]) =>
    request<{ success: boolean }>("/api/servers/reorder", {
      method: "PUT",
      body: JSON.stringify({ orderedIds }),
    }),
  testConnection: (id: string) =>
    request<TestConnectionResponse>(`/api/servers/${id}/test`, {
      method: "POST",
    }),
  init: (id: string, onStep: (event: ServerInitEvent) => void, signal: AbortSignal) =>
    streamOperation(`/api/servers/${id}/init`, onStep, signal),
  enableCaddy: (id: string) =>
    request<Server>(`/api/servers/${id}/caddy/enable`, {
      method: "POST",
    }),
  savePanelSource: (id: string, repoUrl: string | null, branch: string | null) =>
    request<PanelSource>(`/api/servers/${id}/self-host/source`, {
      method: "PUT",
      body: JSON.stringify({ repoUrl, branch }),
    }),
  selfHost: (id: string, data: SelfHostPanelRequest) =>
    request<SelfHostPanelResponse>(`/api/servers/${id}/self-host`, {
      method: "POST",
      body: JSON.stringify(data),
    }),
  getMetrics: (id: string, force = false, signal?: AbortSignal) =>
    request<ServerMetricsResponse>(`/api/servers/${id}/metrics?force=${force}`, { signal }),
  updateMetricsSettings: (id: string, autoMetricsEnabled: boolean) =>
    request<Server>(`/api/servers/${id}/metrics-settings`, {
      method: "PATCH",
      body: JSON.stringify({ autoMetricsEnabled }),
    }),
  pruneDocker: (id: string) =>
    request<DockerPruneResult>(`/api/servers/${id}/docker/prune`, {
      method: "POST",
    }),
  sync: (id: string) =>
    request<ServerSyncResult>(`/api/servers/${id}/sync`, {
      method: "POST",
    }),
  getHardeningAudit: (id: string, signal?: AbortSignal) =>
    request<ServerHardeningAudit>(`/api/servers/${id}/hardening/audit`, { signal }),
  createSwap: (id: string, sizeGb = 2) =>
    request<HardeningActionResult>(`/api/servers/${id}/hardening/swap`, {
      method: "POST",
      body: JSON.stringify({ sizeGb }),
    }),
  disableSshPasswordAuth: (id: string) =>
    request<HardeningActionResult>(
      `/api/servers/${id}/hardening/ssh-disable-password`,
      { method: "POST" }
    ),
  enableUfw: (id: string) =>
    request<HardeningActionResult>(`/api/servers/${id}/hardening/ufw`, {
      method: "POST",
    }),
  installFail2ban: (id: string) =>
    request<HardeningActionResult>(`/api/servers/${id}/hardening/fail2ban`, {
      method: "POST",
    }),
  toggleMonitoring: (id: string, isMonitoringEnabled?: boolean) =>
    request<Server>(`/api/servers/${id}/monitoring`, {
      method: "PATCH",
      body: JSON.stringify(
        typeof isMonitoringEnabled === "boolean" ? { isMonitoringEnabled } : {}
      ),
    }),
};

export const alertsApi = {
  getSettings: () => request<AlertSettings>("/api/alerts/settings"),
  updateSettings: (data: UpdateAlertSettingsRequest) =>
    request<AlertSettings>("/api/alerts/settings", {
      method: "PUT",
      body: JSON.stringify(data),
    }),
  sendTest: (data?: SendTestAlertRequest) =>
    request<SendTestAlertResponse>("/api/alerts/test", {
      method: "POST",
      body: JSON.stringify(data ?? {}),
    }),
  getIncidents: (params?: {
    activeOnly?: boolean;
    serverId?: string;
    limit?: number;
  }) => {
    const qs = new URLSearchParams();
    if (params?.activeOnly) qs.set("activeOnly", "true");
    if (params?.serverId) qs.set("serverId", params.serverId);
    if (typeof params?.limit === "number") qs.set("limit", String(params.limit));
    const suffix = qs.toString();
    return request<ActiveIncident[]>(
      suffix ? `/api/alerts/incidents?${suffix}` : "/api/alerts/incidents"
    );
  },
};

export const containersApi = {
  list: (serverId: string) =>
    request<ContainerItem[]>(`/api/servers/${serverId}/containers`),
  action: (serverId: string, containerId: string, action: ContainerAction) =>
    request<{ success: boolean }>(
      `/api/servers/${serverId}/containers/${encodeURIComponent(containerId)}/${action}`,
      { method: "POST" }
    ),
};

export const catalogApi = {
  list: () => request<CatalogService[]>("/api/catalog"),
};

export const appCatalogApi = {
  list: () => request<CatalogAppTemplate[]>("/api/app-catalog"),
};

export const servicesApi = {
  list: (serverId: string) =>
    request<DeployedService[]>(`/api/servers/${serverId}/services`),
  getConnection: (serverId: string, serviceId: string) =>
    request<ServiceConnectionInfo>(
      `/api/servers/${serverId}/services/${serviceId}/connection`
    ),
  getConfig: (serverId: string, serviceId: string) =>
    request<ServiceConfig>(`/api/servers/${serverId}/services/${serviceId}/config`, { cache: "no-store" }),
  applyConfig: (serverId: string, serviceId: string, data: UpdateServiceConfigRequest) =>
    request<DeployedService>(`/api/servers/${serverId}/services/${serviceId}/apply-config`, {
      method: "POST",
      body: JSON.stringify(data),
    }),
  remove: (serverId: string, serviceId: string, removeVolumes: boolean) =>
    request<void>(
      `/api/servers/${serverId}/services/${serviceId}?removeVolumes=${removeVolumes}`,
      { method: "DELETE" }
    ),
  getLinkPresets: (serverId: string) =>
    request<ServiceLinkPreset[]>(`/api/servers/${serverId}/services/link-presets`),
  linkService: (serverId: string, serviceId: string, data: LinkServiceRequest) =>
    request<LinkServiceResponse>(
      `/api/servers/${serverId}/services/${serviceId}/link`,
      {
        method: "POST",
        body: JSON.stringify(data),
      }
    ),
};

export const appsApi = {
  list: (serverId: string, signal?: AbortSignal) =>
    request<WebApp[]>(`/api/servers/${serverId}/apps`, {
      cache: "no-store",
      signal,
    }),
  liveStatus: (serverId: string, signal?: AbortSignal) =>
    request<WebApp[]>(`/api/servers/${serverId}/apps/live-status`, {
      cache: "no-store",
      signal,
    }),
  listUpdates: (serverId: string, signal?: AbortSignal) =>
    request<AppUpdateStatus[]>(`/api/servers/${serverId}/apps/updates`, { cache: "no-store", signal }),
  checkUpdates: (serverId: string) =>
    request<AppUpdateStatus[]>(`/api/servers/${serverId}/apps/check-updates`, { method: "POST" }),
  updateImage: (serverId: string, appName: string, onStep: (event: AppImageUpdateEvent) => void) =>
    streamOperation(`/api/servers/${serverId}/apps/${encodeURIComponent(appName)}/update`, onStep),
  getById: (serverId: string, appId: string) =>
    request<WebAppDetail>(`/api/servers/${serverId}/apps/${appId}`),
  getOpenClawToken: (serverId: string, appId: string) =>
    request<{ token: string }>(`/api/servers/${serverId}/apps/${appId}/openclaw-token`, { cache: "no-store" }),
  getForgejoAdminPassword: (serverId: string, appId: string) =>
    request<{ password: string }>(`/api/servers/${serverId}/apps/${appId}/forgejo-admin-password`, { cache: "no-store" }),
  getPicoSharePassphrase: (serverId: string, appId: string) =>
    request<{ passphrase: string }>(`/api/servers/${serverId}/apps/${appId}/picoshare-passphrase`, { cache: "no-store" }),
  create: (serverId: string, data: CreateWebAppRequest) =>
    request<WebApp>(`/api/servers/${serverId}/apps`, {
      method: "POST",
      body: JSON.stringify(data),
    }),
  installCatalog: (serverId: string, data: InstallCatalogAppRequest) =>
    request<WebApp>(`/api/servers/${serverId}/apps/install-catalog`, {
      method: "POST",
      body: JSON.stringify(data),
    }),
  update: (serverId: string, appId: string, data: UpdateWebAppRequest) =>
    request<WebApp>(`/api/servers/${serverId}/apps/${appId}`, {
      method: "PUT",
      body: JSON.stringify(data),
    }),
  applyConfig: (serverId: string, appId: string, data: UpdateWebAppRequest) =>
    request<WebApp>(`/api/servers/${serverId}/apps/${appId}/apply-config`, {
      method: "POST",
      body: JSON.stringify(data),
    }),
  linkAdGuardToWireGuard: (serverId: string, appId: string) =>
    request<AdGuardWireGuardLinkResponse>(
      `/api/servers/${serverId}/apps/${appId}/adguard/link-wireguard`,
      { method: "POST" }
    ),
  unlinkAdGuardFromWireGuard: (serverId: string, appId: string) =>
    request<AdGuardWireGuardLinkResponse>(
      `/api/servers/${serverId}/apps/${appId}/adguard/unlink-wireguard`,
      { method: "POST" }
    ),
  listMatrixUsers: (serverId: string, appId?: string) =>
    request<MatrixUsersResponse>(
      `/api/servers/${serverId}/apps/matrix/users${appId ? `?appId=${encodeURIComponent(appId)}` : ""}`
    ),
  createMatrixUser: (
    serverId: string,
    data: CreateMatrixUserRequest,
    appId?: string
  ) =>
    request<CreateMatrixUserResponse>(
      `/api/servers/${serverId}/apps/matrix/users${appId ? `?appId=${encodeURIComponent(appId)}` : ""}`,
      {
        method: "POST",
        body: JSON.stringify(data),
      }
    ),
  updateMatrixConfig: (
    serverId: string,
    data: MatrixConfig,
    appId?: string
  ) =>
    request<MatrixConfig>(
      `/api/servers/${serverId}/apps/matrix/config${appId ? `?appId=${encodeURIComponent(appId)}` : ""}`,
      {
        method: "POST",
        body: JSON.stringify(data),
      }
    ),
  updateMatrixCalls: (
    serverId: string,
    enabled: boolean,
    appId?: string
  ) =>
    request<MatrixCallsStatusResponse>(
      `/api/servers/${serverId}/apps/matrix/calls${appId ? `?appId=${encodeURIComponent(appId)}` : ""}`,
      {
        method: "POST",
        body: JSON.stringify({ enabled }),
      }
    ),
  delete: (serverId: string, appId: string, removeVolumes = true) =>
    request<void>(
      `/api/servers/${serverId}/apps/${appId}?removeVolumes=${removeVolumes}`,
      {
        method: "DELETE",
      }
    ),
};

export const deploymentsApi = {
  start: (serverId: string, appId: string) =>
    request<{ deploymentId: string }>(`/api/servers/${serverId}/apps/${appId}/deployments`, { method: "POST" }),
  listByApp: (appId: string, signal?: AbortSignal) =>
    request<DeploymentSummary[]>(`/api/apps/${appId}/deployments`, { signal, cache: "no-store" }),
  getById: (id: string, signal?: AbortSignal) =>
    request<DeploymentDetail>(`/api/deployments/${id}`, { signal, cache: "no-store" }),
  rollback: (appId: string) =>
    request<{ app: WebApp; deploymentId: string; status: string }>(
      `/api/apps/${appId}/rollback`,
      { method: "POST" }
    ),
};

export const overviewApi = {
  get: (refresh: "none" | "auto" | "all" = "none", signal?: AbortSignal) =>
    request<OverviewResponse>(`/api/overview?refresh=${refresh}`, { signal }),
};

export const auditApi = {
  list: (params: AuditLogQuery = {}, signal?: AbortSignal) => {
    const qs = new URLSearchParams();
    if (params.category) qs.set("category", params.category);
    if (params.status) qs.set("status", params.status);
    if (params.search) qs.set("search", params.search);
    if (params.from) qs.set("from", params.from);
    if (params.to) qs.set("to", params.to);
    if (typeof params.page === "number" && params.page > 1) qs.set("page", String(params.page));
    if (typeof params.pageSize === "number" && params.pageSize !== 25) qs.set("pageSize", String(params.pageSize));
    const suffix = qs.toString();
    return request<AuditLogPage>(
      suffix ? `/api/audit?${suffix}` : "/api/audit",
      { signal, cache: "no-store" }
    );
  },
};

async function requestForm<T>(url: string, formData: FormData): Promise<T> {
  const res = await fetchWithCsrf(url, {
    method: "POST",
    body: formData,
  });
  await ensureSuccess(res, url);
  return res.json() as Promise<T>;
}

export const backupsApi = {
  // Destinations
  listDestinations: () =>
    request<BackupDestination[]>("/api/backups/destinations", { cache: "no-store" }),
  createDestination: (data: UpsertBackupDestinationRequest) =>
    request<BackupDestination>("/api/backups/destinations", {
      method: "POST",
      body: JSON.stringify(data),
    }),
  updateDestination: (id: string, data: UpsertBackupDestinationRequest) =>
    request<BackupDestination>(`/api/backups/destinations/${id}`, {
      method: "PUT",
      body: JSON.stringify(data),
    }),
  deleteDestination: (id: string) =>
    request<void>(`/api/backups/destinations/${id}`, { method: "DELETE" }),
  testDestination: (id: string) =>
    request<BackupDestinationTestResult>(`/api/backups/destinations/${id}/test`, {
      method: "POST",
    }),
  googleAuthUrl: (destinationId: string) =>
    request<GoogleAuthUrl>(
      `/api/backups/destinations/google/auth-url?destinationId=${encodeURIComponent(destinationId)}`,
      { cache: "no-store" }
    ),

  // Blueprint
  exportToDestination: (data: ExportBlueprintRequest) =>
    request<BlueprintExportResult>("/api/backups/blueprint/export", {
      method: "POST",
      body: JSON.stringify(data),
    }),
  exportDownload: async (data: ExportBlueprintRequest): Promise<Blob> => {
    const res = await fetchWithCsrf("/api/backups/blueprint/export", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(data),
    });
    await ensureSuccess(res, "/api/backups/blueprint/export");
    return res.blob();
  },
  previewBlueprint: (
    file: File | null,
    options: {
      passphrase?: string;
      destinationId?: string;
      bundleName?: string;
    }
  ) => {
    const form = new FormData();
    if (file) form.append("file", file);
    if (options.passphrase) form.append("passphrase", options.passphrase);
    if (options.destinationId) form.append("destinationId", options.destinationId);
    if (options.bundleName) form.append("bundleName", options.bundleName);
    return requestForm<BlueprintPreviewDto>("/api/backups/blueprint/preview", form);
  },
  importBlueprint: (
    file: File | null,
    options: {
      passphrase?: string;
      deploy: boolean;
      selectedServerKeys?: string[];
      selectedAppKeys?: string[];
      destinationId?: string;
      bundleName?: string;
      restoreAppData?: boolean;
    }
  ) => {
    const form = new FormData();
    if (file) form.append("file", file);
    if (options.passphrase) form.append("passphrase", options.passphrase);
    form.append("deploy", String(options.deploy));
    if (options.selectedServerKeys?.length) {
      form.append("selectedServerKeys", JSON.stringify(options.selectedServerKeys));
    }
    if (options.selectedAppKeys?.length) {
      form.append("selectedAppKeys", JSON.stringify(options.selectedAppKeys));
    }
    if (options.destinationId) form.append("destinationId", options.destinationId);
    if (options.bundleName) form.append("bundleName", options.bundleName);
    if (options.restoreAppData) form.append("restoreAppData", String(options.restoreAppData));
    return requestForm<BlueprintImportResult>("/api/backups/blueprint/import", form);
  },

  // Full infrastructure backup (one-shot, includes app data & databases)
  listBundles: (destinationId: string) =>
    request<BackupBundle[]>(`/api/backups/destinations/${destinationId}/bundles`, { cache: "no-store" }),
  startFullBackup: (data: StartFullBackupRequest) =>
    request<StartFullBackupResult>("/api/backups/full/start", {
      method: "POST",
      body: JSON.stringify(data),
    }),
  getFullBackupJob: (jobId: string) =>
    request<FullBackupJobStatus>(`/api/backups/full/${jobId}`, { cache: "no-store" }),

  // App policy + snapshots
  getPolicy: (appId: string) =>
    request<AppBackupPolicy>(`/api/apps/${appId}/backups/policy`, { cache: "no-store" }),
  savePolicy: (appId: string, data: UpdateAppBackupPolicyRequest) =>
    request<AppBackupPolicy>(`/api/apps/${appId}/backups/policy`, {
      method: "PUT",
      body: JSON.stringify(data),
    }),
  listSnapshots: (appId: string) =>
    request<BackupSnapshot[]>(`/api/apps/${appId}/backups?take=200`, { cache: "no-store" }),
  runBackup: (
    appId: string,
    onStep: (event: BackupOperationEvent) => void,
    body?: StartBackupRequest
  ) => streamOperation<BackupOperationEvent>(`/api/apps/${appId}/backups`, onStep, undefined, body),
  deleteSnapshot: (appId: string, snapshotId: string) =>
    request<void>(`/api/apps/${appId}/backups/${snapshotId}`, { method: "DELETE" }),
  restoreSnapshot: (appId: string, snapshotId: string, onStep: (event: BackupOperationEvent) => void) =>
    streamOperation<BackupOperationEvent>(
      `/api/apps/${appId}/backups/${snapshotId}/restore`,
      onStep
    ),
};
