import { useEffect, useState, type FormEvent } from "react";
import {
  Database,
  FileCode,
  GitBranch,
  Layers3,
  Loader2,
  Package,
  Save,
  SlidersHorizontal,
  X,
  Zap,
} from "lucide-react";
import { appsApi, servicesApi } from "../../api";
import { normalizeCustomDomain, useDomainDnsCheck } from "../DomainDnsCheck";
import type {
  AppDeploymentMode,
  DeployedService,
  Server,
  UpdateWebAppRequest,
  WebApp,
} from "../../types";
import { type SaveMode } from "./types";
import { mergeEnvLines, parseEnvRows } from "./envUtils";
import { validateCompose } from "./composeUtils";
import { useEnvEditor } from "./useEnvEditor";
import { useServiceLink } from "./useServiceLink";
import { ServiceLinkPanel } from "./ServiceLinkPanel";
import { EnvEditor } from "./EnvEditor";
import { ComposeEditor } from "./ComposeEditor";
import { AppSettingsFields } from "./AppSettingsFields";
import { DomainSettingsFields } from "./DomainSettingsFields";

interface PostInstallSettingsModalProps {
  server: Server;
  editingApp: WebApp | null | undefined;
  editingService: DeployedService | null | undefined;
  onClose: () => void;
  onOpenDocs?: (docId?: string) => void;
  onUpdated?: (app: WebApp) => void;
  onServiceUpdated?: (service: DeployedService) => void;
}

export function PostInstallSettingsModal({
  server,
  editingApp,
  editingService,
  onClose,
  onOpenDocs,
  onUpdated,
  onServiceUpdated,
}: PostInstallSettingsModalProps) {
  const isServiceEdit = Boolean(editingService);

  const [name, setName] = useState(editingApp?.name ?? editingService?.instanceName ?? "");
  const [deploymentMode, setDeploymentMode] = useState<AppDeploymentMode>(
    editingApp?.deploymentMode ?? "Dockerfile"
  );
  const [composeFilePath, setComposeFilePath] = useState(
    editingApp?.composeFilePath ?? "docker-compose.yml"
  );
  const [composeContent, setComposeContent] = useState("");
  const [loadedComposeContent, setLoadedComposeContent] = useState("");
  const [activeTab, setActiveTab] = useState<"settings" | "compose">("settings");
  const [targetServiceName, setTargetServiceName] = useState(editingApp?.targetServiceName ?? "");
  const [repoUrl, setRepoUrl] = useState(editingApp?.repoUrl ?? "");
  const [branch, setBranch] = useState(editingApp?.branch ?? "main");
  const [gitToken, setGitToken] = useState("");
  const [clearGitToken, setClearGitToken] = useState(false);
  const [dockerfilePath, setDockerfilePath] = useState(editingApp?.dockerfilePath ?? "Dockerfile");
  const [containerPort, setContainerPort] = useState(
    editingApp?.containerPort ? String(editingApp.containerPort) : "",
  );
  const [domain, setDomain] = useState(editingApp?.domain ?? "");
  const [savedDomain, setSavedDomain] = useState(editingApp?.domain ?? "");
  const [hostPort, setHostPort] = useState(
    editingApp?.hostPort ? String(editingApp.hostPort) : ""
  );
  const env = useEnvEditor("");
  const [loadingDetail, setLoadingDetail] = useState(true);
  const [saving, setSaving] = useState(false);
  const [applying, setApplying] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [pendingDnsMode, setPendingDnsMode] = useState<SaveMode | null>(null);
  const [linkSuccess, setLinkSuccess] = useState<string | null>(null);

  const isCatalog = !isServiceEdit && editingApp?.sourceType === "Catalog";
  const isPrivateVpnApp =
    isCatalog && editingApp?.templateId?.toLowerCase() === "adguard-home";
  const isMatrixApp = isCatalog && editingApp?.templateId?.toLowerCase() === "matrix";
  const isCompose = !isServiceEdit && !isCatalog && deploymentMode !== "Dockerfile";
  const isInline = deploymentMode === "InlineCompose";
  const busy = saving || applying;
  const composeDirty = composeContent !== loadedComposeContent;
  const composeValidationError = validateCompose(composeContent);
  const normalizedDomain = normalizeCustomDomain(domain);
  const domainChanged = normalizedDomain !== normalizeCustomDomain(savedDomain);
  const dns = useDomainDnsCheck(server, normalizedDomain, !loadingDetail && domainChanged);

  const handleLinked = (envLines: string, message: string) => {
    const revealedEnvKeys = new Set(
      env.envRows.filter((row) => row.isVar && row.revealed).map((row) => row.key)
    );
    const mergedEnv = mergeEnvLines(env.envVars, envLines);
    env.setEnvVars(mergedEnv);
    if (env.envMode === "kv") {
      env.setEnvRows(
        parseEnvRows(mergedEnv).map((row) =>
          row.isVar && revealedEnvKeys.has(row.key) ? { ...row, revealed: true } : row
        )
      );
    }
    setLinkSuccess(message);
    link.setLinkOpen(false);
    setTimeout(() => setLinkSuccess(null), 4000);
  };

  const link = useServiceLink(server.id, name, handleLinked);

  useEffect(() => {
    if (editingService) {
      let active = true;
      setLoadingDetail(true);
      setError(null);
      servicesApi
        .getConfig(server.id, editingService.id)
        .then((detail) => {
          if (!active) return;
          setName(editingService.instanceName);
          env.resetEnvRows(detail.envVars);
          setComposeContent(detail.composeContent);
          setLoadedComposeContent(detail.composeContent);
          setActiveTab("settings");
        })
        .catch((err) => {
          if (active) setError(err instanceof Error ? err.message : "Failed to load service settings.");
        })
        .finally(() => {
          if (active) setLoadingDetail(false);
        });
      return () => {
        active = false;
      };
    }

    if (!editingApp) return;
    let active = true;
    setLoadingDetail(true);

    appsApi
      .getById(server.id, editingApp.id)
      .then((detail) => {
        if (!active) return;
        setName(detail.name);
        setRepoUrl(detail.repoUrl);
        setBranch(detail.branch);
        setDockerfilePath(detail.dockerfilePath);
        setDeploymentMode(detail.deploymentMode ?? "Dockerfile");
        setComposeFilePath(detail.composeFilePath ?? "docker-compose.yml");
        setComposeContent(detail.composeContent ?? "");
        setLoadedComposeContent(detail.composeContent ?? "");
        setActiveTab("settings");
        setTargetServiceName(detail.targetServiceName ?? "");
        setContainerPort(detail.containerPort ? String(detail.containerPort) : "");
        setDomain(detail.domain ?? "");
        setSavedDomain(detail.domain ?? "");
        setHostPort(detail.hostPort ? String(detail.hostPort) : "");
        env.resetEnvRows(detail.envVars);
      })
      .catch((err) => {
        if (active) {
          setError(err instanceof Error ? err.message : "Failed to load app settings.");
        }
      })
      .finally(() => {
        if (active) setLoadingDetail(false);
      });

    return () => {
      active = false;
    };
  }, [editingApp, editingService, server.id]);

  const submitForm = async (mode: SaveMode, overrideDns = false) => {
    if (busy || loadingDetail) return;
    setError(null);
    setPendingDnsMode(null);

    if (isServiceEdit && editingService) {
      if (composeDirty && composeValidationError) {
        setActiveTab("compose");
        setError(composeValidationError);
        return;
      }
      setApplying(true);
      try {
        const updated = await servicesApi.applyConfig(server.id, editingService.id, {
          envVars: env.envVars,
          ...(composeDirty ? { composeContent } : {}),
        });
        onServiceUpdated?.(updated);
      } catch (err) {
        if (composeDirty) setActiveTab("compose");
        setError(err instanceof Error ? err.message : "Failed to apply service configuration.");
      } finally {
        setApplying(false);
      }
      return;
    }

    if (mode === "save" && composeDirty && !isInline) {
      setActiveTab("compose");
      setError("Use Save & Apply to save Compose changes on the server.");
      return;
    }
    if (composeDirty && composeValidationError) {
      setActiveTab("compose");
      setError(composeValidationError);
      return;
    }

    const parsedContainerPort = containerPort.trim() ? Number(containerPort) : null;
    if (
      parsedContainerPort !== null &&
      (!Number.isInteger(parsedContainerPort) || parsedContainerPort < 1 || parsedContainerPort > 65535)
    ) {
      setError("Container port must be between 1 and 65535.");
      return;
    }

    if (domain.trim() && !normalizedDomain) {
      setError("Enter a valid custom domain (e.g. app.example.com).");
      return;
    }
    if (normalizedDomain?.startsWith("*.")) {
      setError("Enter a specific hostname to attach it with automatic HTTPS. You can still check wildcard DNS.");
      return;
    }
    const trimmedDomain = normalizedDomain ?? "";
    if (isMatrixApp && !trimmedDomain) {
      setError("A custom domain is required for Matrix (Synapse).");
      return;
    }
    const target = targetServiceName.trim();
    if (
      isCompose &&
      ((trimmedDomain && !target) || (target && !/^[a-zA-Z0-9_.-]+$/.test(target)))
    ) {
      setError(
        trimmedDomain && !target
          ? "Enter the Compose service name that should receive traffic for this domain."
          : "Target service name may contain only letters, digits, underscores, periods, and hyphens."
      );
      return;
    }

    let parsedHostPort: number | null = null;
    if (!isCompose && !isPrivateVpnApp && !isMatrixApp && !trimmedDomain && hostPort.trim()) {
      parsedHostPort = Number(hostPort.trim());
      if (
        !Number.isInteger(parsedHostPort) ||
        parsedHostPort < 1 ||
        parsedHostPort > 65535
      ) {
        setError("Host port must be between 1 and 65535.");
        return;
      }
    }

    if (mode === "apply") {
      setApplying(true);
    } else {
      setSaving(true);
    }

    try {
      if (trimmedDomain && domainChanged && !overrideDns) {
        const verification = await dns.check();
        if (!verification?.isMatch) {
          if (verification) setPendingDnsMode(mode);
          return;
        }
      }

      const settings = {
        internalPort: isCatalog ? (editingApp?.internalPort ?? 8080) : (parsedContainerPort ?? 8080),
        ...(isCatalog ? {} : { containerPort: parsedContainerPort }),
        domain: trimmedDomain || undefined,
        hostPort: parsedHostPort,
        envVars: env.envVars,
      };
      const source = {
        ...(isInline
          ? composeDirty
            ? { composeContent }
            : {}
          : {
              repoUrl: repoUrl.trim(),
              branch: branch.trim() || "main",
              gitToken: clearGitToken ? undefined : gitToken.trim() || undefined,
            }),
        ...(deploymentMode === "Dockerfile"
          ? { dockerfilePath: dockerfilePath.trim() || "Dockerfile" }
          : {}),
        ...(deploymentMode === "GitCompose"
          ? { composeFilePath: composeFilePath.trim() || "docker-compose.yml" }
          : {}),
        ...(isCompose ? { targetServiceName: target } : {}),
      };
      const composeUpdate = composeDirty && !isInline ? { composeContent } : {};

      if (editingApp) {
        const payload: UpdateWebAppRequest = isCatalog
          ? { ...settings, ...composeUpdate }
          : { ...settings, ...source, ...composeUpdate, clearGitToken };
        const updated =
          mode === "apply"
            ? await appsApi.applyConfig(server.id, editingApp.id, payload)
            : await appsApi.update(server.id, editingApp.id, payload);
        onUpdated?.(updated);
      }
    } catch (err) {
      if (composeDirty) setActiveTab("compose");
      setError(
        err instanceof Error
          ? err.message
          : mode === "apply"
          ? "Failed to apply application configuration."
          : "Failed to save application."
      );
    } finally {
      setSaving(false);
      setApplying(false);
    }
  };

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    void submitForm("apply");
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs">
      <div className="flex max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-2xl flex-col overflow-hidden rounded-xl border border-subtle bg-card shadow-2xl">
        <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
          <div className="flex items-center gap-2">
            {isServiceEdit ? (
              <Database className="h-4 w-4 text-accent-text" />
            ) : isCatalog ? (
              <Package className="h-4 w-4 text-success" />
            ) : isCompose ? (
              <Layers3 className="h-4 w-4 text-accent-text" />
            ) : (
              <GitBranch className="h-4 w-4 text-accent-text" />
            )}
            <div>
              <h2 className="text-base font-semibold text-primary">
                {isServiceEdit
                  ? `Service Settings — ${editingService?.instanceName}`
                  : `App Settings — ${editingApp?.name}`}
              </h2>
              <p className="text-xs text-secondary">
                Target VM: <span className="font-mono text-secondary">{server.name}</span> (
                {server.host})
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            disabled={busy}
            className="rounded-lg p-1 text-secondary hover:bg-elevated hover:text-primary disabled:opacity-50 cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="flex-1 overflow-y-auto p-5">
          {loadingDetail ? (
            <div className="flex items-center justify-center gap-2 py-12 text-sm text-secondary">
              <Loader2 className="h-4 w-4 animate-spin text-accent-text" />
              Loading application settings &amp; .env...
            </div>
          ) : (
            <form id="app-form" onSubmit={handleSubmit} autoComplete="off" className="space-y-4">
              {error && (
                <div role="alert" className="rounded-lg border border-danger/40 bg-danger/10 px-3 py-2 text-xs text-danger">
                  {error}
                </div>
              )}

              <div role="tablist" aria-label="Post-install configuration" className="flex gap-1 rounded-lg border border-subtle bg-elevated/60 p-1">
                <button
                  type="button"
                  role="tab"
                  id="settings-tab"
                  aria-selected={activeTab === "settings"}
                  aria-controls="settings-panel"
                  onClick={() => setActiveTab("settings")}
                  className={`inline-flex flex-1 items-center justify-center gap-1.5 rounded-md px-3 py-2 text-xs font-medium transition cursor-pointer ${
                    activeTab === "settings"
                      ? "bg-card text-accent-text shadow-sm"
                      : "text-secondary hover:text-primary"
                  }`}
                >
                  <SlidersHorizontal className="h-3.5 w-3.5" />
                  .env &amp; Settings
                </button>
                <button
                  type="button"
                  role="tab"
                  id="compose-tab"
                  aria-selected={activeTab === "compose"}
                  aria-controls="compose-panel"
                  onClick={() => setActiveTab("compose")}
                  className={`inline-flex flex-1 items-center justify-center gap-1.5 rounded-md px-3 py-2 text-xs font-medium transition cursor-pointer ${
                    activeTab === "compose"
                      ? "bg-card text-accent-text shadow-sm"
                      : "text-secondary hover:text-primary"
                  }`}
                >
                  <FileCode className="h-3.5 w-3.5" />
                  Compose
                  {composeDirty && (
                    <span className="h-1.5 w-1.5 rounded-full bg-warning" aria-label="Unsaved changes" />
                  )}
                </button>
              </div>

              {activeTab === "settings" && (
                <>
                  {isServiceEdit ? (
                    <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                      <div>
                        <label className="mb-1 block text-xs font-medium text-secondary">
                          Service Instance
                        </label>
                        <input
                          type="text"
                          disabled
                          value={name}
                          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary opacity-60"
                        />
                      </div>
                      <div>
                        <label className="mb-1 block text-xs font-medium text-secondary">
                          Service Type
                        </label>
                        <input
                          type="text"
                          disabled
                          value={editingService?.serviceName ?? ""}
                          className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary opacity-60"
                        />
                      </div>
                    </div>
                  ) : isCatalog ? (
                    <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                      <div>
                        <label className="mb-1 block text-xs font-medium text-secondary">App Name</label>
                        <input
                          type="text"
                          disabled
                          value={name}
                          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary opacity-60"
                        />
                      </div>
                      <div>
                        <label className="mb-1 block text-xs font-medium text-secondary">Docker Image</label>
                        <input
                          type="text"
                          disabled
                          value={editingApp?.dockerImage ?? ""}
                          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary opacity-60"
                        />
                      </div>
                    </div>
                  ) : (
                    <AppSettingsFields
                      isEdit
                      isCompose={isCompose}
                      isInline={isInline}
                      deploymentMode={deploymentMode}
                      onDeploymentModeChange={setDeploymentMode}
                      name={name}
                      onNameChange={setName}
                      branch={branch}
                      onBranchChange={setBranch}
                      repoUrl={repoUrl}
                      onRepoUrlChange={setRepoUrl}
                      gitToken={gitToken}
                      onGitTokenChange={setGitToken}
                      clearGitToken={clearGitToken}
                      onClearGitTokenChange={setClearGitToken}
                      hasGitToken={editingApp?.hasGitToken ?? false}
                      composeContent={composeContent}
                      onComposeContentChange={setComposeContent}
                      dockerfilePath={dockerfilePath}
                      onDockerfilePathChange={setDockerfilePath}
                      composeFilePath={composeFilePath}
                      onComposeFilePathChange={setComposeFilePath}
                      targetServiceName={targetServiceName}
                      onTargetServiceNameChange={setTargetServiceName}
                      containerPort={containerPort}
                      onContainerPortChange={setContainerPort}
                      domain={domain}
                      onOpenDocs={onOpenDocs}
                    />
                  )}

                  {!isServiceEdit && (
                    <DomainSettingsFields
                      server={server}
                      domain={domain}
                      onDomainChange={(value) => {
                        setDomain(value);
                        setPendingDnsMode(null);
                      }}
                      normalizedDomain={normalizedDomain}
                      busy={busy}
                      isPrivateVpnApp={isPrivateVpnApp}
                      isMatrixApp={isMatrixApp}
                      isCompose={isCompose}
                      hostPort={hostPort}
                      onHostPortChange={setHostPort}
                      dns={dns}
                      pendingDnsMode={pendingDnsMode}
                      onDnsContinue={() => void submitForm(pendingDnsMode ?? "apply", true)}
                      onOpenDocs={onOpenDocs}
                    />
                  )}

                  <div>
                    <EnvEditor
                      env={env}
                      isServiceEdit={isServiceEdit}
                      isCompose={isCompose}
                      isEdit
                      onToggleLink={isServiceEdit ? undefined : link.toggleLinkPopover}
                      linkSuccess={linkSuccess}
                      linkPopover={
                        link.linkOpen ? (
                          <ServiceLinkPanel link={link} onClose={() => link.setLinkOpen(false)} />
                        ) : null
                      }
                    />
                  </div>
                </>
              )}

              {activeTab === "compose" && (
                <ComposeEditor
                  composeContent={composeContent}
                  composeDirty={composeDirty}
                  composeValidationError={composeValidationError}
                  busy={busy}
                  isEdit
                  isServiceEdit={isServiceEdit}
                  isCatalog={isCatalog}
                  onChange={setComposeContent}
                  onReset={() => setComposeContent(loadedComposeContent)}
                />
              )}
            </form>
          )}
        </div>

        <div className="flex items-center justify-end gap-2 border-t border-subtle px-5 py-3.5">
          <button
            type="button"
            disabled={busy}
            onClick={onClose}
            className="rounded-lg border border-strong px-4 py-2 text-xs font-medium text-secondary hover:bg-elevated disabled:opacity-50 cursor-pointer"
          >
            Cancel
          </button>

          {!isServiceEdit && (
            <button
              type="button"
              disabled={busy || loadingDetail}
              onClick={() => void submitForm("save")}
              className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-primary hover:bg-card-hover disabled:opacity-50 cursor-pointer"
            >
              {saving ? (
                <Loader2 className="h-3.5 w-3.5 animate-spin" />
              ) : (
                <Save className="h-3.5 w-3.5" />
              )}
              {saving ? "Saving..." : "Save"}
            </button>
          )}

          <button
            type="submit"
            form="app-form"
            disabled={busy || loadingDetail}
            className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
          >
            {applying ? (
              <Loader2 className="h-3.5 w-3.5 animate-spin" />
            ) : (
              <Zap className="h-3.5 w-3.5" />
            )}
            {applying ? "Applying..." : "Save & Apply"}
          </button>
        </div>
      </div>
    </div>
  );
}