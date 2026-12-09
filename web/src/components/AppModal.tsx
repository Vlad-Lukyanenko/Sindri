import { useEffect, useState, type FormEvent } from "react";
import { X, GitBranch, Package, Globe, Lock, Loader2, Rocket, Save, Link2, Check, Copy, Database, Zap, BookOpen, Eye, EyeOff, Layers3, FileCode, Plus, Trash2, RotateCcw, SlidersHorizontal, AlertTriangle } from "lucide-react";
import { isMap, parseDocument } from "yaml";
import { appsApi, servicesApi } from "../api";
import { DomainDnsCheck, normalizeCustomDomain, useDomainDnsCheck } from "./DomainDnsCheck";
import type {
  AppDeploymentMode,
  CreateWebAppRequest,
  DeployedService,
  Server,
  ServiceLinkPreset,
  UpdateWebAppRequest,
  WebApp,
} from "../types";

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

const APP_NAME_REGEX = /^[a-z0-9-]+$/;
const DB_NAME_REGEX = /^[a-zA-Z_][a-zA-Z0-9_]{0,62}$/;
type SaveMode = "save" | "deploy" | "apply";
const DNS_OVERRIDE_LABELS: Record<SaveMode, string> = {
  save: "Save Anyway",
  deploy: "Deploy Anyway",
  apply: "Save & Apply Anyway",
};

function suggestDbName(appName: string, fallback: string | null): string {
  const sanitized = appName
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9_]+/g, "_")
    .replace(/^_+/, "");
  if (sanitized && DB_NAME_REGEX.test(sanitized)) {
    return sanitized;
  }
  return fallback ?? "app_db";
}

function mergeEnvLines(existing: string, incoming: string): string {
  const lines = existing ? existing.split(/\r?\n/) : [];
  const incomingLines = incoming
    .split(/\r?\n/)
    .map((l) => l.trim())
    .filter(Boolean);

  for (const newLine of incomingLines) {
    const eqIdx = newLine.indexOf("=");
    if (eqIdx <= 0) {
      lines.push(newLine);
      continue;
    }
    const key = newLine.slice(0, eqIdx).trim();
    const existingIdx = lines.findIndex((line) => {
      const trimmed = line.trim();
      return trimmed.startsWith(`${key}=`);
    });
    if (existingIdx >= 0) {
      lines[existingIdx] = newLine;
    } else {
      lines.push(newLine);
    }
  }

  return lines.join("\n").replace(/^\n+/, "");
}

const ENV_VALUE_MASK = "••••••••";

interface EnvRow {
  id: string;
  isVar: boolean;
  key: string;
  value: string;
  line: string; // full original line for comment/blank rows
  revealed: boolean;
}

let envRowIdSeq = 0;
const nextEnvRowId = () => `env-row-${envRowIdSeq++}`;

function splitEnvLine(line: string): { isVar: boolean; eqIdx: number; key: string; value: string } {
  const eqIdx = line.indexOf("=");
  if (eqIdx <= 0) {
    return { isVar: false, eqIdx, key: "", value: "" };
  }
  const key = line.slice(0, eqIdx).trim();
  const isVar = key !== "" && !/\s/.test(key) && !key.startsWith("#");
  return { isVar, eqIdx, key, value: isVar ? line.slice(eqIdx + 1) : "" };
}

function parseEnvRows(raw: string): EnvRow[] {
  const lines = raw ? raw.split(/\r?\n/) : [];
  return lines.map((line) => {
    const parsed = splitEnvLine(line);
    return {
      id: nextEnvRowId(),
      isVar: parsed.isVar,
      key: parsed.key,
      value: parsed.value,
      line: parsed.isVar ? "" : line,
      revealed: false,
    };
  });
}

function serializeEnvRows(rows: EnvRow[]): string {
  return rows
    .map((row) => {
      if (!row.isVar) return row.line;
      if (row.key === "" && row.value === "") return null; // skip empty placeholder rows
      return `${row.key}=${row.value}`;
    })
    .filter((line): line is string => line !== null)
    .join("\n");
}

function maskEnvText(raw: string): string {
  const lines = raw ? raw.split(/\r?\n/) : [];
  return lines
    .map((line) => {
      const parsed = splitEnvLine(line);
      return parsed.isVar ? `${line.slice(0, parsed.eqIdx + 1)}${ENV_VALUE_MASK}` : line;
    })
    .join("\n");
}

function validateCompose(content: string): string | null {
  if (!content.trim()) return "Compose file content cannot be empty.";
  const document = parseDocument(content, { prettyErrors: true });
  if (document.errors.length > 0) {
    return `Invalid Compose YAML: ${document.errors[0].message.split("\n")[0]}`;
  }
  const services = isMap(document.contents) ? document.contents.get("services") : null;
  return isMap(services) && services.items.length > 0
    ? null
    : "Compose YAML must contain a non-empty top-level services mapping.";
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
  const isServiceEdit = Boolean(editingService);
  const isEdit = Boolean(editingApp || editingService);
  const isCatalog = !isServiceEdit && editingApp?.sourceType === "Catalog";
  const isPrivateVpnApp =
    isCatalog && editingApp?.templateId?.toLowerCase() === "adguard-home";
  const isMatrixApp =
    isCatalog && editingApp?.templateId?.toLowerCase() === "matrix";

  const [deploymentMode, setDeploymentMode] = useState<AppDeploymentMode>(editingApp?.deploymentMode ?? "Dockerfile");
  const [composeFilePath, setComposeFilePath] = useState(editingApp?.composeFilePath ?? "docker-compose.yml");
  const [composeContent, setComposeContent] = useState("");
  const [loadedComposeContent, setLoadedComposeContent] = useState("");
  const [activeTab, setActiveTab] = useState<"settings" | "compose">("settings");
  const [targetServiceName, setTargetServiceName] = useState(editingApp?.targetServiceName ?? "");
  const isCompose = !isServiceEdit && !isCatalog && deploymentMode !== "Dockerfile";
  const isInline = deploymentMode === "InlineCompose";

  const [loadingDetail, setLoadingDetail] = useState(isEdit);
  const [name, setName] = useState(editingApp?.name ?? editingService?.instanceName ?? "");
  const [repoUrl, setRepoUrl] = useState(editingApp?.repoUrl ?? "");
  const [branch, setBranch] = useState(editingApp?.branch ?? "main");
  const [gitToken, setGitToken] = useState("");
  const [clearGitToken, setClearGitToken] = useState(false);
  const [dockerfilePath, setDockerfilePath] = useState(
    editingApp?.dockerfilePath ?? "Dockerfile"
  );
  const [internalPort, setInternalPort] = useState(
    String(editingApp?.internalPort ?? 8080)
  );
  const [domain, setDomain] = useState(editingApp?.domain ?? "");
  const [savedDomain, setSavedDomain] = useState(editingApp?.domain ?? "");
  const [hostPort, setHostPort] = useState(
    editingApp?.hostPort ? String(editingApp.hostPort) : ""
  );
  const [envVars, setEnvVars] = useState("");
  const [envRows, setEnvRows] = useState<EnvRow[]>([]);
  const [envMode, setEnvMode] = useState<"kv" | "raw">("kv");
  const [rawRevealed, setRawRevealed] = useState(false);
  const [copiedRowId, setCopiedRowId] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [applying, setApplying] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [pendingDnsMode, setPendingDnsMode] = useState<SaveMode | null>(null);
  const busy = saving || applying;
  const composeDirty = isEdit && composeContent !== loadedComposeContent;
  const composeValidationError = validateCompose(composeContent);
  const normalizedDomain = normalizeCustomDomain(domain);
  const domainChanged = normalizedDomain !== normalizeCustomDomain(savedDomain);
  const dns = useDomainDnsCheck(server, normalizedDomain, !loadingDetail && domainChanged);

  // + Link Service popover state (metadata-driven via GET /services/link-presets)
  const [linkOpen, setLinkOpen] = useState(false);
  const [linkLoading, setLinkLoading] = useState(false);
  const [linkPresets, setLinkPresets] = useState<ServiceLinkPreset[]>([]);
  const [linkError, setLinkError] = useState<string | null>(null);
  const [linkSuccess, setLinkSuccess] = useState<string | null>(null);
  const [selectedLinkServiceId, setSelectedLinkServiceId] = useState<string>("");
  const [selectedPresetId, setSelectedPresetId] = useState<string>("");
  const [linkDbName, setLinkDbName] = useState<string>("");
  const [linkCreateDb, setLinkCreateDb] = useState<boolean>(true);
  const [linkRedisDbIndex, setLinkRedisDbIndex] = useState<string>("0");
  const [linking, setLinking] = useState(false);

  const selectedLinkService =
    linkPresets.find((s) => s.serviceId === selectedLinkServiceId) ?? null;

  const selectLinkService = (svc: ServiceLinkPreset) => {
    setSelectedLinkServiceId(svc.serviceId);
    setSelectedPresetId(svc.presets[0]?.id ?? "");
    setLinkDbName(
      svc.supportsCustomDatabase
        ? suggestDbName(name, svc.defaultDatabaseName)
        : ""
    );
    setLinkCreateDb(svc.autoCreatesDatabase);
    setLinkRedisDbIndex("0");
    setLinkError(null);
  };

  const handleToggleLinkPopover = async () => {
    if (linkOpen) {
      setLinkOpen(false);
      return;
    }
    setLinkOpen(true);
    setLinkError(null);
    setLinkLoading(true);
    try {
      const list = await servicesApi.getLinkPresets(server.id);
      setLinkPresets(list);
      if (list.length > 0) {
        const current = list.find((s) => s.serviceId === selectedLinkServiceId) ?? list[0];
        selectLinkService(current);
      } else {
        setSelectedLinkServiceId("");
        setSelectedPresetId("");
      }
    } catch (err) {
      setLinkError(err instanceof Error ? err.message : "Failed to load deployed services.");
    } finally {
      setLinkLoading(false);
    }
  };

  const handleLinkService = async () => {
    if (!selectedLinkService) return;
    setLinkError(null);

    const trimmedDb = linkDbName.trim();
    if (selectedLinkService.supportsCustomDatabase) {
      if (!DB_NAME_REGEX.test(trimmedDb)) {
        setLinkError(
          "Database name must start with a letter or underscore and contain only letters, digits, and underscores (max 63 chars)."
        );
        return;
      }
    }

    let parsedRedisIdx: number | undefined;
    if (selectedLinkService.supportsRedisDbIndex) {
      parsedRedisIdx = Number(linkRedisDbIndex);
      if (!Number.isInteger(parsedRedisIdx) || parsedRedisIdx < 0 || parsedRedisIdx > 15) {
        setLinkError("Redis DB index must be an integer between 0 and 15.");
        return;
      }
    }

    setLinking(true);
    try {
      const res = await servicesApi.linkService(server.id, selectedLinkService.serviceId, {
        presetId: selectedPresetId || undefined,
        databaseName: selectedLinkService.supportsCustomDatabase ? trimmedDb : undefined,
        redisDbIndex: parsedRedisIdx,
        createDatabase: selectedLinkService.autoCreatesDatabase ? linkCreateDb : false,
      });

      const revealedEnvKeys = new Set(
        envRows.filter((row) => row.isVar && row.revealed).map((row) => row.key)
      );
      const mergedEnv = mergeEnvLines(envVars, res.envLines);
      setEnvVars(mergedEnv);
      if (envMode === "kv") {
        setEnvRows(
          parseEnvRows(mergedEnv).map((row) =>
            row.isVar && revealedEnvKeys.has(row.key) ? { ...row, revealed: true } : row
          )
        );
      }
      setLinkSuccess(
        res.message ?? `Linked ${selectedLinkService.instanceName} to .env`
      );
      setLinkOpen(false);
      setTimeout(() => setLinkSuccess(null), 4000);
    } catch (err) {
      setLinkError(err instanceof Error ? err.message : "Failed to link service.");
    } finally {
      setLinking(false);
    }
  };

  useEffect(() => {
    if (editingService) {
      let active = true;
      setLoadingDetail(true);
      setError(null);
      servicesApi.getConfig(server.id, editingService.id)
        .then((detail) => {
          if (!active) return;
          setName(editingService.instanceName);
          setEnvVars(detail.envVars);
          setEnvRows(parseEnvRows(detail.envVars));
          setComposeContent(detail.composeContent);
          setLoadedComposeContent(detail.composeContent);
          setEnvMode("kv");
          setRawRevealed(false);
          setCopiedRowId(null);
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
        setInternalPort(String(detail.internalPort));
        setDomain(detail.domain ?? "");
        setSavedDomain(detail.domain ?? "");
        setHostPort(detail.hostPort ? String(detail.hostPort) : "");
        setEnvVars(detail.envVars);
        setEnvRows(parseEnvRows(detail.envVars));
        setEnvMode("kv");
        setRawRevealed(false);
        setCopiedRowId(null);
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
          envVars,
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

    if (isEdit && mode === "save" && composeDirty && !isInline) {
      setActiveTab("compose");
      setError("Use Save & Apply to save Compose changes on the server.");
      return;
    }
    if (isEdit && composeDirty && composeValidationError) {
      setActiveTab("compose");
      setError(composeValidationError);
      return;
    }

    const trimmedName = name.trim().toLowerCase();
    if (!isEdit) {
      if (
        !trimmedName ||
        !APP_NAME_REGEX.test(trimmedName) ||
        trimmedName.startsWith("-") ||
        trimmedName.endsWith("-")
      ) {
        setError("App name must contain only lowercase letters, digits, and hyphens.");
        return;
      }
    }

    const parsedInternalPort = Number(internalPort);
    if (
      !Number.isInteger(parsedInternalPort) ||
      parsedInternalPort < 1 ||
      parsedInternalPort > 65535
    ) {
      setError("Internal port must be between 1 and 65535.");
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
    if (isInline && !isEdit && composeValidationError) {
      setError(composeValidationError);
      return;
    }
    const target = targetServiceName.trim();
    if (isCompose && ((trimmedDomain && !target) || (target && !/^[a-zA-Z0-9_.-]+$/.test(target)))) {
      setError(trimmedDomain && !target
        ? "Enter the Compose service name that should receive traffic for this domain."
        : "Target service name may contain only letters, digits, underscores, periods, and hyphens.");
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
        internalPort: parsedInternalPort,
        domain: trimmedDomain || undefined,
        hostPort: parsedHostPort,
        envVars,
      };
      const source = {
        ...(isInline ? (!isEdit || composeDirty ? { composeContent } : {}) : {
          repoUrl: repoUrl.trim(),
          branch: branch.trim() || "main",
          gitToken: clearGitToken ? undefined : gitToken.trim() || undefined,
        }),
        ...(deploymentMode === "Dockerfile" ? { dockerfilePath: dockerfilePath.trim() || "Dockerfile" } : {}),
        ...(deploymentMode === "GitCompose" ? { composeFilePath: composeFilePath.trim() || "docker-compose.yml" } : {}),
        ...(isCompose ? { targetServiceName: target } : {}),
      };
      const composeUpdate = isEdit && composeDirty && !isInline ? { composeContent } : {};

      if (isEdit && editingApp) {
        const payload: UpdateWebAppRequest = isCatalog
          ? { ...settings, ...composeUpdate }
          : { ...settings, ...source, ...composeUpdate, clearGitToken };
        const updated =
          mode === "apply"
            ? await appsApi.applyConfig(server.id, editingApp.id, payload)
            : await appsApi.update(server.id, editingApp.id, payload);
        onUpdated?.(updated);
      } else {
        const payload: CreateWebAppRequest = { ...settings, ...source, name: trimmedName, deploymentMode };
        const created = await appsApi.create(server.id, payload);
        onCreated?.(created, mode === "deploy");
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
    void submitForm(isEdit ? "apply" : "deploy");
  };

  // + .env editor: rows are the editing source of truth in Key-Value mode;
  // envVars always mirrors the real (unmasked) serialized content.
  const envVarRows = envRows.filter((row) => row.isVar);
  const allEnvRevealed = envVarRows.length > 0 && envVarRows.every((row) => row.revealed);

  const syncEnvVarsFromRows = (rows: EnvRow[]) => {
    setEnvRows(rows);
    setEnvVars(serializeEnvRows(rows));
  };

  const updateEnvRow = (id: string, patch: Partial<EnvRow>) => {
    syncEnvVarsFromRows(envRows.map((row) => (row.id === id ? { ...row, ...patch } : row)));
  };

  const addEnvRow = () => {
    syncEnvVarsFromRows([
      ...envRows,
      { id: nextEnvRowId(), isVar: true, key: "", value: "", line: "", revealed: true },
    ]);
  };

  const removeEnvRow = (id: string) => {
    syncEnvVarsFromRows(envRows.filter((row) => row.id !== id));
  };

  const setAllEnvRevealed = (revealed: boolean) => {
    syncEnvVarsFromRows(envRows.map((row) => (row.isVar ? { ...row, revealed } : row)));
  };

  const switchEnvMode = (mode: "kv" | "raw") => {
    if (mode === envMode) return;
    setCopiedRowId(null);
    setRawRevealed(false);
    if (mode === "raw") {
      setEnvVars(serializeEnvRows(envRows));
      setEnvMode("raw");
    } else {
      // Re-parse from envVars and re-mask every row.
      setEnvRows(parseEnvRows(envVars));
      setEnvMode("kv");
    }
  };

  const handleCopyEnvValue = async (row: EnvRow) => {
    try {
      await navigator.clipboard.writeText(row.value);
      setCopiedRowId(row.id);
      window.setTimeout(() => setCopiedRowId((prev) => (prev === row.id ? null : prev)), 1500);
    } catch {
      // Clipboard unavailable (e.g. insecure context) — keep the mask and skip feedback.
    }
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
                  : isEdit
                  ? `App Settings — ${editingApp?.name}`
                  : "Deploy Custom Application"}
              </h2>
              <p className="text-xs text-secondary">
                Target VM: <span className="font-mono text-secondary">{server.name}</span> ({server.host})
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

              {isEdit && (
                <div role="tablist" aria-label="Post-install configuration" className="flex gap-1 rounded-lg border border-subtle bg-elevated/60 p-1">
                  <button
                    type="button"
                    role="tab"
                    id="settings-tab"
                    aria-selected={activeTab === "settings"}
                    aria-controls="settings-panel"
                    onClick={() => setActiveTab("settings")}
                    className={`inline-flex flex-1 items-center justify-center gap-1.5 rounded-md px-3 py-2 text-xs font-medium transition cursor-pointer ${
                      activeTab === "settings" ? "bg-card text-accent-text shadow-sm" : "text-secondary hover:text-primary"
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
                      activeTab === "compose" ? "bg-card text-accent-text shadow-sm" : "text-secondary hover:text-primary"
                    }`}
                  >
                    <FileCode className="h-3.5 w-3.5" />
                    Compose
                    {composeDirty && <span className="h-1.5 w-1.5 rounded-full bg-warning" aria-label="Unsaved changes" />}
                  </button>
                </div>
              )}

              {(!isEdit || activeTab === "settings") && (
                <>
              {isServiceEdit ? (
                <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                  <div>
                    <label className="mb-1 block text-xs font-medium text-secondary">Service Instance</label>
                    <input type="text" disabled value={name} className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary opacity-60" />
                  </div>
                  <div>
                    <label className="mb-1 block text-xs font-medium text-secondary">Service Type</label>
                    <input type="text" disabled value={editingService?.serviceName ?? ""} className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary opacity-60" />
                  </div>
                </div>
              ) : isCatalog ? (
                <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                  <div>
                    <label className="mb-1 block text-xs font-medium text-secondary">
                      App Name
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
                      Docker Image
                    </label>
                    <input
                      type="text"
                      disabled
                      value={editingApp?.dockerImage ?? ""}
                      className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary opacity-60"
                    />
                  </div>
                </div>
              ) : (
                <>
                  {!isEdit ? (
                    <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                      <label className="block text-xs font-medium text-secondary">
                        Deployment Mode
                        <select
                          value={isCompose ? "compose" : "dockerfile"}
                          onChange={(e) => setDeploymentMode(e.target.value === "compose" ? "GitCompose" : "Dockerfile")}
                          className="mt-1 w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary focus:border-accent focus:outline-none"
                        >
                          <option value="dockerfile">Dockerfile</option>
                          <option value="compose">Docker Compose</option>
                        </select>
                      </label>
                      {isCompose && (
                        <label className="block text-xs font-medium text-secondary">
                          Compose Source
                          <select
                            value={deploymentMode}
                            onChange={(e) => setDeploymentMode(e.target.value === "InlineCompose" ? "InlineCompose" : "GitCompose")}
                            className="mt-1 w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary focus:border-accent focus:outline-none"
                          >
                            <option value="GitCompose">From Git Repository</option>
                            <option value="InlineCompose">Paste YAML</option>
                          </select>
                        </label>
                      )}
                    </div>
                  ) : isCompose && (
                    <span className="inline-flex items-center gap-1.5 rounded-md bg-elevated px-2 py-1 text-xs text-secondary">
                      <Layers3 className="h-3.5 w-3.5 text-accent-text" />
                      {isInline ? "Docker Compose · Pasted YAML" : "Docker Compose · Git Repository"}
                    </span>
                  )}

                  <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                    <div>
                      <label className="mb-1 block text-xs font-medium text-secondary">
                        App Name
                      </label>
                      <input
                        type="text"
                        name="sindri_app_name"
                        autoComplete="off"
                        data-1p-ignore="true"
                        data-lpignore="true"
                        required
                        disabled={isEdit}
                        value={name}
                        onChange={(e) => setName(e.target.value.toLowerCase())}
                        placeholder="my-web-api"
                        className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-60"
                      />
                    </div>
                    {!isInline && (
                      <div>
                        <label className="mb-1 block text-xs font-medium text-secondary">
                          Branch
                        </label>
                        <input
                          type="text"
                          name="sindri_git_branch"
                          autoComplete="off"
                          required
                          value={branch}
                          onChange={(e) => setBranch(e.target.value)}
                          placeholder="main"
                          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
                        />
                      </div>
                    )}
                  </div>

                  {!isInline && (
                    <>
                      <div>
                        <label className="mb-1 block text-xs font-medium text-secondary">
                          Git Repository URL (HTTPS)
                        </label>
                        <input
                          type="url"
                          name="git_repo_url"
                          autoComplete="off"
                          data-1p-ignore="true"
                          data-lpignore="true"
                          required
                          value={repoUrl}
                          onChange={(e) => setRepoUrl(e.target.value)}
                          placeholder="https://github.com/user/repo.git"
                          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
                        />
                      </div>

                      <div>
                        <label className="mb-1 flex items-center gap-1.5 text-xs font-medium text-secondary">
                          <Lock className="h-3.5 w-3.5 text-secondary" />
                          Git Access Token (optional, for private repos)
                        </label>
                        <input
                          type="password"
                          name="git_access_token"
                          autoComplete="new-password"
                          data-1p-ignore="true"
                          data-lpignore="true"
                          disabled={clearGitToken}
                          value={gitToken}
                          onChange={(e) => setGitToken(e.target.value)}
                          placeholder={
                            isEdit && editingApp?.hasGitToken
                              ? "•••••••• (leave blank to keep existing token)"
                              : "ghp_... or GitLab PAT"
                          }
                          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-50"
                        />
                        {isEdit && editingApp?.hasGitToken && (
                          <label className="mt-1.5 inline-flex items-center gap-2 text-xs text-secondary cursor-pointer">
                            <input
                              type="checkbox"
                              checked={clearGitToken}
                              onChange={(e) => setClearGitToken(e.target.checked)}
                              className="rounded border-strong bg-input"
                            />
                            Remove saved Git token
                          </label>
                        )}
                      </div>
                    </>
                  )}

                  {isInline && !isEdit && (
                    <label className="block text-xs font-medium text-secondary">
                      <span className="mb-1 flex items-center gap-1.5">
                        <FileCode className="h-3.5 w-3.5 text-accent-text" />
                        docker-compose.yml
                      </span>
                      <textarea
                        required
                        rows={10}
                        spellCheck={false}
                        value={composeContent}
                        onChange={(e) => setComposeContent(e.target.value)}
                        onKeyDown={(e) => {
                          if (e.key !== "Tab" || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey) return;
                          e.preventDefault();
                          const editor = e.currentTarget;
                          const { selectionStart, selectionEnd } = editor;
                          setComposeContent(editor.value.slice(0, selectionStart) + "  " + editor.value.slice(selectionEnd));
                          requestAnimationFrame(() => editor.setSelectionRange(selectionStart + 2, selectionStart + 2));
                        }}
                        placeholder={"services:\n  web:\n    image: nginx:alpine"}
                        className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
                      />
                    </label>
                  )}

                  <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                    {deploymentMode === "Dockerfile" && (
                      <div>
                        <div className="mb-1 flex items-center justify-between gap-2">
                          <label className="block text-xs font-medium text-secondary">
                            Dockerfile Path
                          </label>
                          {onOpenDocs && (
                            <button
                              type="button"
                              onClick={() => onOpenDocs("deployment-guide")}
                              className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text transition hover:underline cursor-pointer"
                            >
                              <BookOpen className="h-3 w-3" />
                              Need a Dockerfile?
                            </button>
                          )}
                        </div>
                        <input
                          type="text"
                          name="dockerfile_path"
                          autoComplete="off"
                          required
                          value={dockerfilePath}
                          onChange={(e) => setDockerfilePath(e.target.value)}
                          placeholder="Dockerfile"
                          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
                        />
                      </div>
                    )}
                    {deploymentMode === "GitCompose" && (
                      <label className="block text-xs font-medium text-secondary">
                        Compose File Path
                        <input
                          value={composeFilePath}
                          onChange={(e) => setComposeFilePath(e.target.value)}
                          placeholder="docker-compose.yml"
                          maxLength={255}
                          className="mt-1 w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
                        />
                      </label>
                    )}
                    {isCompose && (
                      <label className="block text-xs font-medium text-secondary">
                        Target Service Name
                        <input
                          value={targetServiceName}
                          onChange={(e) => setTargetServiceName(e.target.value)}
                          placeholder="web"
                          required={Boolean(domain.trim())}
                          maxLength={128}
                          aria-describedby="compose-target-help"
                          className="mt-1 w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
                        />
                        <span id="compose-target-help" className="mt-1 block text-[11px] text-muted">
                          Required for domain routing.
                        </span>
                      </label>
                    )}
                    <div>
                      <label className="mb-1 block text-xs font-medium text-secondary">
                        Container Internal Port
                      </label>
                      <input
                        type="number"
                        required
                        min={1}
                        max={65535}
                        value={internalPort}
                        onChange={(e) => setInternalPort(e.target.value)}
                        placeholder="8080"
                        className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
                      />
                    </div>
                  </div>
                </>
              )}

              {!isServiceEdit && (
              <div className="rounded-lg border border-subtle bg-input/60 p-3.5 space-y-3">
                <div>
                  <div className="mb-1 flex items-center justify-between gap-2">
                    <label className="flex items-center gap-1.5 text-xs font-medium text-secondary">
                      <Globe className="h-3.5 w-3.5 text-accent-text" />
                      Custom Domain (Auto-HTTPS via Caddy)
                    </label>
                    {onOpenDocs && (
                      <button
                        type="button"
                        onClick={() => onOpenDocs("custom-domains")}
                        className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text transition hover:underline cursor-pointer"
                      >
                        <BookOpen className="h-3 w-3" />
                        DNS &amp; HTTPS guide
                      </button>
                    )}
                  </div>
                  <input
                    type="text"
                    name="app_custom_domain"
                    autoComplete="off"
                    required={isMatrixApp}
                    disabled={busy}
                    value={domain}
                    onChange={(e) => {
                      setDomain(e.target.value);
                      setPendingDnsMode(null);
                    }}
                    placeholder={
                      isPrivateVpnApp
                        ? "adguard.example.com (leave empty for VPN-only access)"
                        : isMatrixApp
                        ? "matrix.sindrilab.dev (required for Element X & HTTPS discovery)"
                        : isCompose
                        ? "app.example.com (optional)"
                        : "app.example.com (leave empty to expose a host port)"
                    }
                    className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
                  />
                  <p className="mt-1.5 text-[11px] text-secondary">
                    {isPrivateVpnApp ? (
                      <>
                        Leave blank to keep AdGuard Home private inside the WireGuard VPN (
                        <span className="font-mono text-primary">172.28.0.10</span>). Provide a domain pointing to{" "}
                        <span className="font-mono text-primary">{server.host}</span> for Caddy HTTPS proxy to{" "}
                        <span className="font-mono text-primary">172.28.0.10:80</span>.
                      </>
                    ) : (
                      <>
                        Point your domain&apos;s A-record to{" "}
                        <span className="font-mono text-primary">{server.host}</span> for
                        automatic Let&apos;s Encrypt SSL.
                      </>
                    )}
                    {!server.caddyEnabled && domain.trim() && (
                      <span className="ml-1 text-warning">
                        Remember to click &ldquo;Enable Auto-HTTPS&rdquo; in the server header.
                      </span>
                    )}
                  </p>
                  {domain.trim() && (
                    <DomainDnsCheck
                      dns={dns}
                      disabled={busy || !normalizedDomain}
                      confirmation={pendingDnsMode ? {
                        label: DNS_OVERRIDE_LABELS[pendingDnsMode],
                        onContinue: () => void submitForm(pendingDnsMode, true),
                      } : undefined}
                    />
                  )}
                </div>

                {isCompose && !domain.trim() && (
                  <p className="text-[11px] text-muted">
                    Publish ports in your Compose file to access services directly.
                  </p>
                )}
                {!isCompose && !isPrivateVpnApp && !isMatrixApp && !domain.trim() && (
                  <div>
                    <label className="mb-1 block text-xs font-medium text-secondary">
                      Fallback Host Port (optional)
                    </label>
                    <input
                      type="number"
                      min={1}
                      max={65535}
                      value={hostPort}
                      onChange={(e) => setHostPort(e.target.value)}
                      placeholder="e.g. 8080"
                      className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
                    />
                  </div>
                )}
              </div>
              )}

              <div>
                <div className="mb-1.5 flex flex-wrap items-center justify-between gap-2">
                  <label className="block text-xs font-medium text-secondary">
                    Environment Variables (`.env`)
                  </label>
                  <div className="flex flex-wrap items-center gap-1.5">
                    <div className="flex items-center overflow-hidden rounded-md border border-strong bg-card text-[11px] font-medium">
                      <button
                        type="button"
                        onClick={() => switchEnvMode("kv")}
                        className={`px-2.5 py-1 transition cursor-pointer ${
                          envMode === "kv" ? "bg-accent/20 text-accent-text" : "text-secondary hover:text-primary"
                        }`}
                      >
                        Key-Value
                      </button>
                      <button
                        type="button"
                        onClick={() => switchEnvMode("raw")}
                        className={`border-l border-strong px-2.5 py-1 transition cursor-pointer ${
                          envMode === "raw" ? "bg-accent/20 text-accent-text" : "text-secondary hover:text-primary"
                        }`}
                      >
                        Raw .env
                      </button>
                    </div>
                    {envMode === "kv" && envVarRows.length > 0 && (
                      <button
                        type="button"
                        onClick={() => setAllEnvRevealed(!allEnvRevealed)}
                        title={allEnvRevealed ? "Mask all values" : "Reveal all values"}
                        className="inline-flex items-center gap-1 rounded-md border border-strong bg-card px-2 py-1 text-[11px] font-medium text-secondary transition hover:text-primary cursor-pointer"
                      >
                        {allEnvRevealed ? (
                          <EyeOff className="h-3.5 w-3.5" />
                        ) : (
                          <Eye className="h-3.5 w-3.5" />
                        )}
                        {allEnvRevealed ? "Hide All" : "Show All"}
                      </button>
                    )}
                    {!isServiceEdit && (
                    <button
                      type="button"
                      onClick={() => void handleToggleLinkPopover()}
                      className="inline-flex items-center gap-1 rounded-md border border-accent/40 bg-accent/10 px-2.5 py-1 text-[11px] font-medium text-indigo-300 transition hover:bg-accent-hover/20 cursor-pointer"
                    >
                      <Link2 className="h-3 w-3" />
                      + Link Service
                    </button>
                    )}
                  </div>
                </div>

                {linkSuccess && (
                  <div className="mb-2 flex items-center gap-1.5 rounded-lg border border-emerald-500/30 bg-emerald-500/10 px-3 py-1.5 text-xs text-emerald-300">
                    <Check className="h-3.5 w-3.5 shrink-0" />
                    <span>{linkSuccess}</span>
                  </div>
                )}

                {linkOpen && (
                  <div className="mb-3 rounded-xl border border-accent/30 bg-app/90 p-3.5 shadow-lg space-y-3">
                    <div className="flex items-center justify-between">
                      <div className="flex items-center gap-1.5 text-xs font-semibold text-primary">
                        <Database className="h-3.5 w-3.5 text-accent-text" />
                        Link Managed Service
                      </div>
                      <button
                        type="button"
                        onClick={() => setLinkOpen(false)}
                        className="rounded p-0.5 text-secondary hover:bg-elevated hover:text-primary cursor-pointer"
                      >
                        <X className="h-3.5 w-3.5" />
                      </button>
                    </div>

                    {linkLoading ? (
                      <div className="flex items-center gap-2 py-4 text-xs text-secondary">
                        <Loader2 className="h-3.5 w-3.5 animate-spin text-accent-text" />
                        Loading deployed services...
                      </div>
                    ) : linkPresets.length === 0 ? (
                      <p className="py-2 text-xs text-secondary">
                        No managed services deployed on this server yet. Deploy a database or cache from the 1-Click Service Catalog first.
                      </p>
                    ) : (
                      <>
                        {linkError && (
                          <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-2.5 py-1.5 text-xs text-rose-300">
                            {linkError}
                          </div>
                        )}

                        <div>
                          <label className="mb-1 block text-[11px] font-medium text-secondary">
                            Service Instance
                          </label>
                          <select
                            value={selectedLinkServiceId}
                            onChange={(e) => {
                              const found = linkPresets.find((s) => s.serviceId === e.target.value);
                              if (found) selectLinkService(found);
                            }}
                            className="w-full rounded-lg border border-strong bg-card px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none"
                          >
                            {linkPresets.map((svc) => (
                              <option key={svc.serviceId} value={svc.serviceId}>
                                {svc.instanceName} ({svc.serviceName})
                              </option>
                            ))}
                          </select>
                        </div>

                        {selectedLinkService && (
                          <>
                            {selectedLinkService.presets.length > 0 && (
                              <div>
                                <label className="mb-1 block text-[11px] font-medium text-secondary">
                                  Format Preset
                                </label>
                                <div className="flex flex-wrap gap-1.5">
                                  {selectedLinkService.presets.map((preset) => (
                                    <button
                                      key={preset.id}
                                      type="button"
                                      onClick={() => setSelectedPresetId(preset.id)}
                                      className={`rounded-md border px-2.5 py-1 text-[11px] font-medium transition cursor-pointer ${
                                        selectedPresetId === preset.id
                                          ? "border-accent bg-accent/20 text-indigo-200"
                                          : "border-strong bg-card text-secondary hover:border-strong"
                                      }`}
                                    >
                                      {preset.label}
                                    </button>
                                  ))}
                                </div>
                              </div>
                            )}

                            {selectedLinkService.supportsCustomDatabase && (
                              <div className="space-y-2">
                                <div>
                                  <label className="mb-1 block text-[11px] font-medium text-secondary">
                                    Database Name
                                  </label>
                                  <input
                                    type="text"
                                    value={linkDbName}
                                    onChange={(e) => setLinkDbName(e.target.value)}
                                    placeholder={selectedLinkService.defaultDatabaseName ?? "app_db"}
                                    className="w-full rounded-lg border border-strong bg-card px-2.5 py-1.5 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
                                  />
                                </div>

                                {selectedLinkService.autoCreatesDatabase ? (
                                  <label className="inline-flex items-center gap-2 text-[11px] text-secondary cursor-pointer">
                                    <input
                                      type="checkbox"
                                      checked={linkCreateDb}
                                      onChange={(e) => setLinkCreateDb(e.target.checked)}
                                      className="rounded border-strong bg-card"
                                    />
                                    Auto-create database on {selectedLinkService.instanceName} if it does not exist
                                  </label>
                                ) : (
                                  <p className="text-[11px] text-muted">
                                    This database is created automatically on first write.
                                  </p>
                                )}
                              </div>
                            )}

                            {selectedLinkService.supportsRedisDbIndex && (
                              <div>
                                <label className="mb-1 block text-[11px] font-medium text-secondary">
                                  Redis DB Index (0–15)
                                </label>
                                <input
                                  type="number"
                                  min={0}
                                  max={15}
                                  value={linkRedisDbIndex}
                                  onChange={(e) => setLinkRedisDbIndex(e.target.value)}
                                  className="w-28 rounded-lg border border-strong bg-card px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none"
                                />
                              </div>
                            )}

                            <div className="flex items-center justify-end gap-2 pt-1">
                              <button
                                type="button"
                                onClick={() => setLinkOpen(false)}
                                className="rounded-md border border-strong px-2.5 py-1 text-[11px] font-medium text-secondary hover:bg-elevated cursor-pointer"
                              >
                                Cancel
                              </button>
                              <button
                                type="button"
                                disabled={linking}
                                onClick={() => void handleLinkService()}
                                className="inline-flex items-center gap-1.5 rounded-md bg-accent px-3 py-1 text-[11px] font-medium text-white hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                              >
                                {linking ? (
                                  <>
                                    <Loader2 className="h-3 w-3 animate-spin" />
                                    Linking...
                                  </>
                                ) : (
                                  <>
                                    <Link2 className="h-3 w-3" />
                                    Insert into .env
                                  </>
                                )}
                              </button>
                            </div>
                          </>
                        )}
                      </>
                    )}
                  </div>
                )}

                {envMode === "kv" ? (
                  <div className="space-y-1.5">
                    {envRows.length === 0 ? (
                      <p className="rounded-lg border border-dashed border-strong px-3 py-3 text-center text-[11px] text-muted">
                        No environment variables yet — add one or link a managed service.
                      </p>
                    ) : (
                      envRows.map((row) =>
                        row.isVar ? (
                          <div key={row.id} className="flex flex-wrap items-center gap-1.5">
                            <input
                              type="text"
                              autoComplete="off"
                              data-1p-ignore="true"
                              data-lpignore="true"
                              value={row.key}
                              onChange={(e) => updateEnvRow(row.id, { key: e.target.value })}
                              placeholder="KEY"
                              aria-label="Variable name"
                              className="w-full rounded-md border border-strong bg-input px-2 py-1.5 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none sm:w-44 sm:shrink-0"
                            />
                            <input
                              type={row.revealed ? "text" : "password"}
                              autoComplete="off"
                              data-1p-ignore="true"
                              data-lpignore="true"
                              value={row.value}
                              onChange={(e) => updateEnvRow(row.id, { value: e.target.value })}
                              placeholder="value"
                              aria-label="Variable value"
                              className="min-w-0 flex-1 rounded-md border border-strong bg-input px-2 py-1.5 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
                            />
                            <div className="flex shrink-0 items-center gap-0.5">
                              <button
                                type="button"
                                onClick={() => updateEnvRow(row.id, { revealed: !row.revealed })}
                                title={row.revealed ? "Hide value" : "Show value"}
                                aria-label={row.revealed ? "Hide value" : "Show value"}
                                className="rounded p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
                              >
                                {row.revealed ? (
                                  <EyeOff className="h-3.5 w-3.5" />
                                ) : (
                                  <Eye className="h-3.5 w-3.5" />
                                )}
                              </button>
                              <button
                                type="button"
                                onClick={() => void handleCopyEnvValue(row)}
                                title={copiedRowId === row.id ? "Copied" : "Copy value"}
                                aria-label="Copy value"
                                className={`rounded p-1 transition hover:bg-elevated cursor-pointer ${
                                  copiedRowId === row.id
                                    ? "text-success"
                                    : "text-secondary hover:text-primary"
                                }`}
                              >
                                {copiedRowId === row.id ? (
                                  <Check className="h-3.5 w-3.5" />
                                ) : (
                                  <Copy className="h-3.5 w-3.5" />
                                )}
                              </button>
                              <button
                                type="button"
                                onClick={() => removeEnvRow(row.id)}
                                title="Remove variable"
                                aria-label="Remove variable"
                                className="rounded p-1 text-secondary transition hover:bg-rose-500/20 hover:text-rose-400 cursor-pointer"
                              >
                                <Trash2 className="h-3.5 w-3.5" />
                              </button>
                            </div>
                          </div>
                        ) : (
                          <div key={row.id} className="flex flex-wrap items-center gap-1.5">
                            <input
                              type="text"
                              autoComplete="off"
                              value={row.line}
                              onChange={(e) => updateEnvRow(row.id, { line: e.target.value })}
                              placeholder="# comment or blank line"
                              aria-label="Comment line"
                              className="w-full min-w-0 flex-1 rounded-md border border-strong bg-input px-2 py-1.5 font-mono text-xs italic text-muted placeholder-muted focus:border-accent focus:outline-none"
                            />
                            <button
                              type="button"
                              onClick={() => removeEnvRow(row.id)}
                              title="Remove line"
                              aria-label="Remove line"
                              className="rounded p-1 text-secondary transition hover:bg-rose-500/20 hover:text-rose-400 cursor-pointer"
                            >
                              <Trash2 className="h-3.5 w-3.5" />
                            </button>
                          </div>
                        )
                      )
                    )}
                    <button
                      type="button"
                      onClick={addEnvRow}
                      className="inline-flex items-center gap-1.5 rounded-md border border-dashed border-strong px-2.5 py-1.5 text-[11px] font-medium text-secondary transition hover:border-accent hover:text-accent-text cursor-pointer"
                    >
                      <Plus className="h-3.5 w-3.5" />
                      Add Variable
                    </button>
                  </div>
                ) : rawRevealed ? (
                  <div className="space-y-1">
                    <textarea
                      rows={6}
                      name="app_env_vars"
                      autoComplete="off"
                      data-1p-ignore="true"
                      data-lpignore="true"
                      value={envVars}
                      onChange={(e) => setEnvVars(e.target.value)}
                      placeholder={"ASPNETCORE_ENVIRONMENT=Production\nConnectionStrings__Default=Host=pg-main;Port=5432;..."}
                      className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
                    />
                    <p className="flex items-center gap-1 text-[11px] text-muted">
                      <EyeOff className="h-3 w-3 shrink-0" />
                      Values are visible while editing raw .env. Switching back to Key-Value re-masks them.
                    </p>
                  </div>
                ) : (
                  <div className="space-y-1.5">
                    <textarea
                      rows={6}
                      readOnly
                      autoComplete="off"
                      value={maskEnvText(envVars)}
                      placeholder="Values are masked while raw mode is read-only."
                      className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:outline-none"
                    />
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <p className="text-[11px] text-muted">
                        Raw mode is read-only while values are masked.
                      </p>
                      <button
                        type="button"
                        onClick={() => setRawRevealed(true)}
                        className="inline-flex items-center gap-1.5 rounded-md border border-accent/40 bg-accent/10 px-2.5 py-1 text-[11px] font-medium text-accent-text transition hover:bg-accent-hover/20 cursor-pointer"
                      >
                        <Eye className="h-3.5 w-3.5" />
                        Reveal &amp; Edit Raw
                      </button>
                    </div>
                  </div>
                )}
                <p className="mt-1 text-[11px] text-muted">
                  Encrypted at rest in SQLite and written to the VM as <span className="font-mono">.env</span> (chmod 600).
                </p>
                {envMode === "kv" && (
                  <p className="mt-1 text-[11px] text-muted">
                    Values are masked by default — Copy and Save &amp; Apply always use the real values.
                  </p>
                )}
                {isCompose && (
                  <p className="mt-1 text-[11px] text-muted">
                    Use <code>{"${VAR}"}</code> to interpolate values in your YAML or add <code>env_file: .env</code> to a service to pass them to its container.
                  </p>
                )}
                {isEdit && (
                  <p className="mt-1 text-[11px] text-muted">
                    {isCompose
                      ? "Save & Apply queues a Compose deploy with the updated settings and .env."
                      : "Changes to ports or environment variables require container recreation. Use Save & Apply to apply immediately without rebuilding."}
                  </p>
                )}
              </div>
                </>
              )}

              {(!isEdit || activeTab === "compose") && (
                <div id="compose-panel" role="tabpanel" aria-labelledby="compose-tab" className="space-y-2">
                  <div className="flex items-center justify-between gap-2">
                    <label className="flex items-center gap-1.5 text-xs font-medium text-secondary">
                      <FileCode className="h-3.5 w-3.5 text-accent-text" />
                      docker-compose.yml
                    </label>
                    <div className="flex items-center gap-2">
                      {composeDirty && (
                        <span className="inline-flex items-center gap-1 text-[11px] font-medium text-warning">
                          <span className="h-1.5 w-1.5 rounded-full bg-warning" />
                          Unsaved changes
                        </span>
                      )}
                      <button
                        type="button"
                        disabled={!composeDirty || busy}
                        onClick={() => setComposeContent(loadedComposeContent)}
                        title="Revert unsaved edits to the server version"
                        className="inline-flex items-center gap-1.5 rounded-md border border-strong bg-card px-2 py-1 text-[11px] font-medium text-secondary transition hover:text-primary disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
                      >
                        <RotateCcw className="h-3 w-3" />
                        Reset
                      </button>
                    </div>
                  </div>
                  <textarea
                    rows={18}
                    spellCheck={false}
                    value={composeContent}
                    onChange={(e) => setComposeContent(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key !== "Tab" || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey) return;
                      e.preventDefault();
                      const editor = e.currentTarget;
                      const { selectionStart, selectionEnd } = editor;
                      setComposeContent(editor.value.slice(0, selectionStart) + "  " + editor.value.slice(selectionEnd));
                      requestAnimationFrame(() => editor.setSelectionRange(selectionStart + 2, selectionStart + 2));
                    }}
                    placeholder={"services:\n  web:\n    image: nginx:alpine"}
                    className="w-full resize-y rounded-lg border border-code-border bg-code px-3 py-2 font-mono text-xs text-code-text placeholder-muted focus:border-accent focus:outline-none"
                  />
                  {isEdit && composeValidationError
                    ? (
                      <p role="alert" className="flex items-start gap-1.5 rounded-lg border border-danger/40 bg-danger/10 px-3 py-2 text-xs text-danger">
                        <AlertTriangle className="h-3.5 w-3.5 mt-px shrink-0" />
                        {composeValidationError}
                      </p>
                    )
                    : (
                      <p className="text-[11px] text-muted">
                        {isServiceEdit
                          ? "Save & Apply re-creates the service with the updated Compose file and preserves its Sindri network and labels."
                          : isCatalog
                          ? "Sindri restores its managed routing, labels, and networks around your edits, so you can change images, ports, and volumes safely."
                          : "Use the Compose file to change images, ports, and volumes. Save & Apply applies changes without rebuilding images."}
                      </p>
                    )}
                </div>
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

          {isEdit ? (
            <>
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
            </>
          ) : (
            <>
              <button
                type="button"
                disabled={busy || loadingDetail}
                onClick={() => void submitForm("save")}
                className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-primary hover:bg-card-hover disabled:opacity-50 cursor-pointer"
              >
                <Save className="h-3.5 w-3.5" />
                Save Only
              </button>

              <button
                type="submit"
                form="app-form"
                disabled={busy || loadingDetail}
                className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
              >
                <Rocket className="h-3.5 w-3.5" />
                {saving ? "Saving..." : "Save & Deploy"}
              </button>
            </>
          )}
        </div>
      </div>
    </div>
  );
}
