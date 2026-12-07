import type {
  CatalogService,
  ContainerAction,
  ContainerItem,
  CreateServerRequest,
  CreateWebAppRequest,
  DeployedService,
  DeploymentDetail,
  DeploymentSummary,
  DockerPruneResult,
  HardeningActionResult,
  Server,
  ServerHardeningAudit,
  ServerMetrics,
  ServerSyncResult,
  ServiceConnectionInfo,
  TestConnectionResponse,
  UpdateServerRequest,
  UpdateWebAppRequest,
  WebApp,
  WebAppDetail,
} from "./types";

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const res = await fetch(url, {
    headers: {
      "Content-Type": "application/json",
      ...(init?.headers ?? {}),
    },
    ...init,
  });

  if (!res.ok) {
    let errorMessage = `Request failed (${res.status})`;
    try {
      const body = await res.json();
      if (body?.error) {
        errorMessage = body.error;
      } else if (body?.title) {
        errorMessage = body.title;
      }
    } catch {
      // ignore parse failure
    }
    throw new Error(errorMessage);
  }

  if (res.status === 204) {
    return undefined as T;
  }

  return res.json() as Promise<T>;
}

export const serversApi = {
  list: () => request<Server[]>("/api/servers"),
  create: (data: CreateServerRequest) =>
    request<Server>("/api/servers", {
      method: "POST",
      body: JSON.stringify(data),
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
  testConnection: (id: string) =>
    request<TestConnectionResponse>(`/api/servers/${id}/test`, {
      method: "POST",
    }),
  enableCaddy: (id: string) =>
    request<Server>(`/api/servers/${id}/caddy/enable`, {
      method: "POST",
    }),
  getMetrics: (id: string) =>
    request<ServerMetrics>(`/api/servers/${id}/metrics`),
  pruneDocker: (id: string) =>
    request<DockerPruneResult>(`/api/servers/${id}/docker/prune`, {
      method: "POST",
    }),
  sync: (id: string) =>
    request<ServerSyncResult>(`/api/servers/${id}/sync`, {
      method: "POST",
    }),
  getHardeningAudit: (id: string) =>
    request<ServerHardeningAudit>(`/api/servers/${id}/hardening/audit`),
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

export const servicesApi = {
  list: (serverId: string) =>
    request<DeployedService[]>(`/api/servers/${serverId}/services`),
  getConnection: (serverId: string, serviceId: string) =>
    request<ServiceConnectionInfo>(
      `/api/servers/${serverId}/services/${serviceId}/connection`
    ),
  remove: (serverId: string, serviceId: string, removeVolumes: boolean) =>
    request<void>(
      `/api/servers/${serverId}/services/${serviceId}?removeVolumes=${removeVolumes}`,
      { method: "DELETE" }
    ),
};

export const appsApi = {
  list: (serverId: string) =>
    request<WebApp[]>(`/api/servers/${serverId}/apps`),
  getById: (serverId: string, appId: string) =>
    request<WebAppDetail>(`/api/servers/${serverId}/apps/${appId}`),
  create: (serverId: string, data: CreateWebAppRequest) =>
    request<WebApp>(`/api/servers/${serverId}/apps`, {
      method: "POST",
      body: JSON.stringify(data),
    }),
  update: (serverId: string, appId: string, data: UpdateWebAppRequest) =>
    request<WebApp>(`/api/servers/${serverId}/apps/${appId}`, {
      method: "PUT",
      body: JSON.stringify(data),
    }),
  delete: (serverId: string, appId: string) =>
    request<void>(`/api/servers/${serverId}/apps/${appId}`, {
      method: "DELETE",
    }),
};

export const deploymentsApi = {
  listByApp: (appId: string) =>
    request<DeploymentSummary[]>(`/api/apps/${appId}/deployments`),
  getById: (id: string) =>
    request<DeploymentDetail>(`/api/deployments/${id}`),
  rollback: (appId: string) =>
    request<{ app: WebApp; deploymentId: string; status: string }>(
      `/api/apps/${appId}/rollback`,
      { method: "POST" }
    ),
};
