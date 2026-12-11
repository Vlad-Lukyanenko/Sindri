import { useState, type FormEvent } from "react";
import { GitBranch, Layers3, Rocket, Save, X } from "lucide-react";
import { appsApi } from "../../api";
import { normalizeCustomDomain, useDomainDnsCheck } from "../DomainDnsCheck";
import type { AppDeploymentMode, CreateWebAppRequest, Server, WebApp } from "../../types";
import { APP_NAME_REGEX, type SaveMode } from "./types";
import { mergeEnvLines, parseEnvRows } from "./envUtils";
import { validateCompose } from "./composeUtils";
import { useEnvEditor } from "./useEnvEditor";
import { useServiceLink } from "./useServiceLink";
import { ServiceLinkPanel } from "./ServiceLinkPanel";
import { EnvEditor } from "./EnvEditor";
import { ComposeEditor } from "./ComposeEditor";
import { AppSettingsFields } from "./AppSettingsFields";
import { DomainSettingsFields } from "./DomainSettingsFields";

interface DeployAppModalProps {
  server: Server;
  onClose: () => void;
  onOpenDocs?: (docId?: string) => void;
  onCreated?: (app: WebApp, deployNow: boolean) => void;
}

export function DeployAppModal({
  server,
  onClose,
  onOpenDocs,
  onCreated,
}: DeployAppModalProps) {
  const isServiceEdit = false;
  const isEdit = false;
  const isCatalog = false;
  const isPrivateVpnApp = false;
  const isMatrixApp = false;

  const [deploymentMode, setDeploymentMode] = useState<AppDeploymentMode>("Dockerfile");
  const [composeFilePath, setComposeFilePath] = useState("docker-compose.yml");
  const [composeContent, setComposeContent] = useState("");
  const [targetServiceName, setTargetServiceName] = useState("");
  const isCompose = deploymentMode !== "Dockerfile";
  const isInline = deploymentMode === "InlineCompose";

  const [name, setName] = useState("");
  const [repoUrl, setRepoUrl] = useState("");
  const [branch, setBranch] = useState("main");
  const [gitToken, setGitToken] = useState("");
  const [clearGitToken, setClearGitToken] = useState(false);
  const [dockerfilePath, setDockerfilePath] = useState("Dockerfile");
  const [containerPort, setContainerPort] = useState("");
  const [domain, setDomain] = useState("");
  const savedDomain = "";
  const [hostPort, setHostPort] = useState("");
  const env = useEnvEditor("");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [pendingDnsMode, setPendingDnsMode] = useState<SaveMode | null>(null);
  const [linkSuccess, setLinkSuccess] = useState<string | null>(null);
  const busy = saving;
  const composeValidationError = validateCompose(composeContent);
  const normalizedDomain = normalizeCustomDomain(domain);
  const domainChanged = normalizedDomain !== normalizeCustomDomain(savedDomain);
  const dns = useDomainDnsCheck(server, normalizedDomain, domainChanged);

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

  const submitForm = async (mode: SaveMode, overrideDns = false) => {
    if (busy) return;
    setError(null);
    setPendingDnsMode(null);

    const trimmedName = name.trim().toLowerCase();
    if (
      !trimmedName ||
      !APP_NAME_REGEX.test(trimmedName) ||
      trimmedName.startsWith("-") ||
      trimmedName.endsWith("-")
    ) {
      setError("App name must contain only lowercase letters, digits, and hyphens.");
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
    if (isInline && composeValidationError) {
      setError(composeValidationError);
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
    if (!isCompose && !trimmedDomain && hostPort.trim()) {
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

    setSaving(true);

    try {
      if (trimmedDomain && domainChanged && !overrideDns) {
        const verification = await dns.check();
        if (!verification?.isMatch) {
          if (verification) setPendingDnsMode(mode);
          return;
        }
      }

      const settings = {
        internalPort: parsedContainerPort ?? 8080,
        containerPort: parsedContainerPort,
        domain: trimmedDomain || undefined,
        hostPort: parsedHostPort,
        envVars: env.envVars,
      };
      const source = {
        ...(isInline
          ? { composeContent }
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

      const payload: CreateWebAppRequest = {
        ...settings,
        ...source,
        name: trimmedName,
        deploymentMode,
      };
      const created = await appsApi.create(server.id, payload);
      onCreated?.(created, mode === "deploy");
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to save application.");
    } finally {
      setSaving(false);
    }
  };

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    void submitForm("deploy");
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs">
      <div className="flex max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-2xl flex-col overflow-hidden rounded-xl border border-subtle bg-card shadow-2xl">
        <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
          <div className="flex items-center gap-2">
            {isCompose ? (
              <Layers3 className="h-4 w-4 text-accent-text" />
            ) : (
              <GitBranch className="h-4 w-4 text-accent-text" />
            )}
            <div>
              <h2 className="text-base font-semibold text-primary">Deploy Custom Application</h2>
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
          <form id="app-form" onSubmit={handleSubmit} autoComplete="off" className="space-y-4">
            {error && (
              <div role="alert" className="rounded-lg border border-danger/40 bg-danger/10 px-3 py-2 text-xs text-danger">
                {error}
              </div>
            )}

            <>
                <AppSettingsFields
                  isEdit={isEdit}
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
                  hasGitToken={false}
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
                    onDnsContinue={() => void submitForm(pendingDnsMode ?? "deploy", true)}
                    onOpenDocs={onOpenDocs}
                  />
                )}

                <div>
                  <EnvEditor
                    env={env}
                    isServiceEdit={isServiceEdit}
                    isCompose={isCompose}
                    isEdit={isEdit}
                    onToggleLink={link.toggleLinkPopover}
                    linkSuccess={linkSuccess}
                    linkPopover={
                      link.linkOpen ? (
                        <ServiceLinkPanel link={link} onClose={() => link.setLinkOpen(false)} />
                      ) : null
                    }
                  />
                </div>
            </>

            <ComposeEditor
              composeContent={composeContent}
              composeDirty={false}
              composeValidationError={composeValidationError}
              busy={busy}
              isEdit={isEdit}
              isServiceEdit={isServiceEdit}
              isCatalog={isCatalog}
              onChange={setComposeContent}
              onReset={() => setComposeContent("")}
            />
          </form>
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

          <button
            type="button"
            disabled={busy}
            onClick={() => void submitForm("save")}
            className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-primary hover:bg-card-hover disabled:opacity-50 cursor-pointer"
          >
            <Save className="h-3.5 w-3.5" />
            Save Only
          </button>

          <button
            type="submit"
            form="app-form"
            disabled={busy}
            className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
          >
            <Rocket className="h-3.5 w-3.5" />
            {saving ? "Saving..." : "Save & Deploy"}
          </button>
        </div>
      </div>
    </div>
  );
}