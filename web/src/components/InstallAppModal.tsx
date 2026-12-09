import { useEffect, useMemo, useState, type FormEvent } from "react";
import {
  X,
  ArrowLeft,
  Activity,
  AlertTriangle,
  Bot,
  Shield,
  ShieldCheck,
  Cloud,
  MessageSquare,
  MessageCircle,
  Image,
  Package,
  Globe,
  ExternalLink,
  GitBranch,
  Kanban,
  Lock,
  Eye,
  EyeOff,
  RefreshCw,
  Loader2,
  Download,
  BookOpen,
} from "lucide-react";
import { appsApi } from "../api";
import {
  ADGUARD_DOC_ID,
  MATRIX_DOC_ID,
  UPTIME_KUMA_DOC_ID,
} from "../docs/docsRegistry";
import type { CatalogAppTemplate, Server, ServerMetrics, WebApp } from "../types";
import { CatalogMemoryWarning, CatalogResourceBadges, CatalogResourceSummary } from "./CatalogResourceInfo";
import { DomainDnsCheck, normalizeCustomDomain, useDomainDnsCheck } from "./DomainDnsCheck";

interface InstallAppModalProps {
  server: Server;
  metrics: ServerMetrics | null;
  catalog: CatalogAppTemplate[];
  existingAppNames: string[];
  existingApps?: WebApp[];
  onClose: () => void;
  onOpenDocs?: (docId?: string) => void;
  onInstalled: (app: WebApp) => void;
}

const APP_NAME_REGEX = /^[a-z0-9-]+$/;
const CATEGORY_ORDER = [
  "Networking & Privacy",
  "Storage & Productivity",
  "Communication & Collaboration",
  "Developer Tools",
  "Media & Sharing",
  "AI & Automation",
  "Monitoring",
];
const PASSWORD_ALPHABET =
  "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
const DOMAIN_EXAMPLES: Partial<Record<string, string>> = {
  zipline: "shot.example.com",
  picoshare: "share.example.com",
  shotshare: "snaps.example.com",
  minipaint: "paint.example.com",
  excalidraw: "draw.example.com",
  forgejo: "git.example.com",
  plane: "plane.example.com",
};

const OPENCLAW_PRESETS: Record<string, { base_url: string; model: string }> = {
  "OpenRouter (All Models)": { base_url: "https://openrouter.ai/api/v1", model: "anthropic/claude-sonnet-4" },
  OpenAI: { base_url: "https://api.openai.com/v1", model: "gpt-4o" },
  "Anthropic (Claude)": { base_url: "", model: "claude-sonnet-4-6" },
  "Google Gemini": { base_url: "https://generativelanguage.googleapis.com/v1beta/openai/", model: "gemini-2.5-flash" },
  DeepSeek: { base_url: "https://api.deepseek.com", model: "deepseek-flash" },
  "Custom (OpenAI-Compatible)": { base_url: "", model: "" },
};

function generateStrongPassword(length = 20): string {
  const bytes = new Uint8Array(length);
  crypto.getRandomValues(bytes);
  let out = "";
  for (let i = 0; i < length; i++) {
    out += PASSWORD_ALPHABET[bytes[i] % PASSWORD_ALPHABET.length];
  }
  return out;
}

function AppTemplateIcon({ icon }: { icon: string }) {
  switch (icon) {
    case "shield":
      return <Shield className="h-5 w-5 text-emerald-400" />;
    case "shield-check":
      return <ShieldCheck className="h-5 w-5 text-emerald-400" />;
    case "cloud":
      return <Cloud className="h-5 w-5 text-accent-text" />;
    case "message-square":
      return <MessageSquare className="h-5 w-5 text-accent-text" />;
    case "message-circle":
      return <MessageCircle className="h-5 w-5 text-accent-text" />;
    case "image":
      return <Image className="h-5 w-5 text-accent-text" />;
    case "activity":
      return <Activity className="h-5 w-5 text-emerald-400" />;
    case "git-branch":
      return <GitBranch className="h-5 w-5 text-accent-text" />;
    case "kanban":
      return <Kanban className="h-5 w-5 text-accent-text" />;
    case "bot":
      return <Bot className="h-5 w-5 text-accent-text" />;
    default:
      return <Package className="h-5 w-5 text-accent-text" />;
  }
}

function architectureCompatibility(template: CatalogAppTemplate, server: Server) {
  if (!template.architectures?.length) return null;

  const supported = template.architectures.map((value) => {
    const architecture = value.trim().toLowerCase();
    if (architecture === "amd64") return "x86_64";
    if (architecture === "aarch64") return "arm64";
    return architecture;
  });

  if (!server.architecture) {
    return { blocked: false, message: `Supports ${supported.join(", ")}. Server architecture will be verified at install.` };
  }

  const blocked = !supported.includes(server.architecture);
  return {
    blocked,
    message: blocked
      ? `Supports ${supported.join(", ")}. This server uses ${server.architecture}.`
      : `Supports ${supported.join(", ")}`,
  };
}

export function InstallAppModal({
  server,
  metrics,
  catalog,
  existingAppNames,
  existingApps = [],
  onClose,
  onOpenDocs,
  onInstalled,
}: InstallAppModalProps) {
  const [selectedTemplate, setSelectedTemplate] = useState<CatalogAppTemplate | null>(null);
  const [selectedCategory, setSelectedCategory] = useState<string>("All");
  const [appName, setAppName] = useState("");
  const [domain, setDomain] = useState("");
  const [hostPort, setHostPort] = useState("");
  const [configValues, setConfigValues] = useState<Record<string, string>>({});
  const [revealedFields, setRevealedFields] = useState<Record<string, boolean>>({});
  const [installing, setInstalling] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [pendingDnsInstall, setPendingDnsInstall] = useState(false);
  const compatibility = selectedTemplate ? architectureCompatibility(selectedTemplate, server) : null;
  const normalizedDomain = selectedTemplate ? normalizeCustomDomain(domain) : null;
  const dns = useDomainDnsCheck(server, normalizedDomain, true);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape" && !installing) {
        onClose();
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [installing, onClose]);

  const categories = useMemo(() => {
    const map = new Map<string, CatalogAppTemplate[]>();
    for (const tpl of catalog) {
      const cat = tpl.category || "Other";
      const list = map.get(cat);
      if (list) {
        list.push(tpl);
      } else {
        map.set(cat, [tpl]);
      }
    }
    return Array.from(map.entries())
      .map(([category, items]) => ({ category, items }))
      .sort((a, b) => {
        const idxA = CATEGORY_ORDER.indexOf(a.category);
        const idxB = CATEGORY_ORDER.indexOf(b.category);
        if (idxA !== -1 && idxB !== -1) return idxA - idxB;
        if (idxA !== -1) return -1;
        if (idxB !== -1) return 1;
        if (a.category === "Other") return 1;
        if (b.category === "Other") return -1;
        return 0;
      });
  }, [catalog]);

  const visibleCategories = useMemo(() => {
    if (selectedCategory === "All") return categories;
    return categories.filter((g) => g.category === selectedCategory);
  }, [categories, selectedCategory]);

  const hasConfiguredAdGuardOnServer = useMemo(
    () =>
      existingApps.some(
        (a) =>
          a.sourceType === "Catalog" &&
          a.templateId?.toLowerCase() === "adguard-home" &&
          a.adGuard?.isConfigured === true
      ),
    [existingApps]
  );

  const hasWgEasyOnServer = useMemo(
    () =>
      existingApps.some(
        (a) =>
          a.sourceType === "Catalog" &&
          a.templateId?.toLowerCase() === "wg-easy"
      ),
    [existingApps]
  );

  const handleSelectTemplate = (tpl: CatalogAppTemplate) => {
    setSelectedTemplate(tpl);
    setError(null);

    let candidate = tpl.defaultAppName || tpl.id;
    let suffix = 2;
    while (existingAppNames.includes(candidate)) {
      candidate = `${tpl.defaultAppName || tpl.id}-${suffix}`;
      suffix++;
    }
    setAppName(candidate);
    setDomain("");
    setHostPort(
      tpl.exposeHostWebPort && tpl.defaultHostPort
        ? String(tpl.defaultHostPort)
        : ""
    );

    const initialConfig: Record<string, string> = {};
    for (const field of tpl.configFields) {
      if (field.prefillServerHost) {
        initialConfig[field.name] = server.host;
      } else if (field.autoGeneratePassword) {
        initialConfig[field.name] = generateStrongPassword(20);
      } else if (
        tpl.id === "wg-easy" &&
        field.envVar === "WG_DEFAULT_DNS" &&
        hasConfiguredAdGuardOnServer
      ) {
        initialConfig[field.name] = "172.28.0.10";
      } else {
        initialConfig[field.name] = field.defaultValue ?? "";
      }
    }
    setConfigValues(tpl.id === "openclaw"
      ? { ...initialConfig, ...OPENCLAW_PRESETS[initialConfig.provider] }
      : initialConfig);
    setRevealedFields({});
  };

  const install = async (overrideDns = false) => {
    if (!selectedTemplate || installing || compatibility?.blocked) return;
    setError(null);
    setPendingDnsInstall(false);

    const trimmedName = appName.trim().toLowerCase();
    if (
      !trimmedName ||
      !APP_NAME_REGEX.test(trimmedName) ||
      trimmedName.startsWith("-") ||
      trimmedName.endsWith("-")
    ) {
      setError("App name must contain only lowercase letters, digits, and hyphens (e.g. wireguard).");
      return;
    }

    if (existingAppNames.includes(trimmedName)) {
      setError(`An application named "${trimmedName}" already exists on ${server.name}.`);
      return;
    }

    for (const field of selectedTemplate.configFields) {
      const val = (configValues[field.name] ?? "").trim();
      if (field.required && !val) {
        setError(`${field.label} is required.`);
        return;
      }
      if (field.type === "number" && val) {
        const port = Number(val);
        if (!Number.isInteger(port) || port < 1 || port > 65535) {
          setError(`${field.label} must be a valid port (1–65535).`);
          return;
        }
      }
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
    if (selectedTemplate.requireDomain && !trimmedDomain) {
      setError(`A custom domain is required for ${selectedTemplate.name}.`);
      return;
    }

    let parsedHostPort: number | null = null;
    if (selectedTemplate.exposeHostWebPort && !trimmedDomain && hostPort.trim()) {
      parsedHostPort = Number(hostPort.trim());
      if (!Number.isInteger(parsedHostPort) || parsedHostPort < 1 || parsedHostPort > 65535) {
        setError("Host port must be between 1 and 65535.");
        return;
      }
    }

    setInstalling(true);
    try {
      if (trimmedDomain && !overrideDns) {
        const verification = await dns.check();
        if (!verification?.isMatch) {
          if (verification) setPendingDnsInstall(true);
          return;
        }
      }

      const created = await appsApi.installCatalog(server.id, {
        templateId: selectedTemplate.id,
        name: trimmedName,
        domain: trimmedDomain || undefined,
        hostPort: selectedTemplate.exposeHostWebPort && !trimmedDomain ? parsedHostPort : null,
        configValues,
      });
      onInstalled(created);
    } catch (err) {
      setError(
        err instanceof Error ? err.message : `Failed to install ${selectedTemplate.name}.`
      );
    } finally {
      setInstalling(false);
    }
  };

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    void install();
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
      onClick={(e) => {
        if (e.target === e.currentTarget && !installing) {
          onClose();
        }
      }}
    >
      <div className="flex max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-3xl flex-col overflow-hidden rounded-xl border border-subtle bg-card shadow-2xl">
        <div className="border-b border-subtle px-5 py-4">
          <div className="flex items-center justify-between gap-3">
            <div className="flex items-center gap-2.5 min-w-0">
              {selectedTemplate && (
                <button
                  type="button"
                  disabled={installing}
                  onClick={() => {
                    setSelectedTemplate(null);
                    setError(null);
                    setPendingDnsInstall(false);
                  }}
                  className="inline-flex items-center gap-1 rounded-lg border border-subtle bg-elevated px-2.5 py-1 text-xs font-medium text-secondary transition hover:border-strong hover:text-primary disabled:opacity-50 cursor-pointer"
                >
                  <ArrowLeft className="h-3.5 w-3.5" />
                  Back to Catalog
                </button>
              )}
              <div className="min-w-0">
                <h2 className="truncate text-base font-semibold text-primary">
                  {selectedTemplate ? `Install ${selectedTemplate.name}` : "App Catalog"}
                </h2>
                <p className="text-xs text-secondary">
                  Target VM: <span className="font-mono text-secondary">{server.name}</span> ({server.host})
                </p>
              </div>
            </div>

            <button
              type="button"
              disabled={installing}
              onClick={onClose}
              className="rounded-lg p-1 text-secondary hover:bg-elevated hover:text-primary disabled:opacity-50 cursor-pointer"
            >
              <X className="h-4 w-4" />
            </button>
          </div>

          {!selectedTemplate && categories.length > 0 && (
            <div className="mt-3.5 flex flex-wrap items-center gap-1.5">
              <button
                type="button"
                onClick={() => setSelectedCategory("All")}
                className={`rounded-full border px-3 py-1 text-xs font-medium transition cursor-pointer ${
                  selectedCategory === "All"
                    ? "border-accent/50 bg-accent/20 text-accent-text"
                    : "border-subtle bg-input/60 text-secondary hover:border-strong hover:text-primary"
                }`}
              >
                All ({catalog.length})
              </button>
              {categories.map(({ category, items }) => (
                <button
                  key={category}
                  type="button"
                  onClick={() => setSelectedCategory(category)}
                  className={`rounded-full border px-3 py-1 text-xs font-medium transition cursor-pointer ${
                    selectedCategory === category
                      ? "border-accent/50 bg-accent/20 text-accent-text"
                      : "border-subtle bg-input/60 text-secondary hover:border-strong hover:text-primary"
                  }`}
                >
                  {category} ({items.length})
                </button>
              ))}
            </div>
          )}
        </div>

        <div className="flex-1 overflow-y-auto p-5">
          {!selectedTemplate ? (
            visibleCategories.length === 0 ? (
              <div className="py-12 text-center text-sm text-secondary">
                No catalog applications available in this category.
              </div>
            ) : (
              <div className="space-y-6">
                {visibleCategories.map(({ category, items }) => (
                  <section key={category}>
                    <div className="mb-3 flex items-center gap-3">
                      <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
                        {category}
                      </h3>
                      <div className="h-px flex-1 bg-elevated/80" />
                    </div>

                    <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
                      {items.map((tpl) => {
                        const architecture = architectureCompatibility(tpl, server);
                        const portBadges = [
                          ...tpl.extraPorts.map(
                            (p) => `${p.protocol.toUpperCase()} :${p.defaultHostPort}`
                          ),
                          ...(tpl.exposeHostWebPort && tpl.defaultHostPort
                            ? [`Web :${tpl.defaultHostPort}`]
                            : []),
                          ...(!tpl.exposeHostWebPort && tpl.vpnStaticIp
                            ? [`VPN ${tpl.vpnStaticIp}`]
                            : []),
                          ...(!tpl.exposeHostWebPort && tpl.requireDomain
                            ? ["HTTPS Domain"]
                            : []),
                        ];

                        return (
                          <div key={tpl.id} className="group relative">
                            <button
                              type="button"
                              onClick={() => handleSelectTemplate(tpl)}
                              className="flex h-full w-full flex-col justify-between rounded-xl border border-subtle bg-input/60 p-4 text-left transition group-hover:border-accent/50 group-hover:bg-elevated/60 cursor-pointer"
                            >
                              <div>
                                <div className={`flex items-center gap-2.5 ${tpl.websiteUrl ? "pr-8" : ""}`}>
                                  <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-lg bg-card ring-1 ring-subtle transition group-hover:ring-accent/40">
                                    <AppTemplateIcon icon={tpl.icon} />
                                  </div>
                                  <div>
                                    <div className="text-sm font-semibold text-primary">
                                      {tpl.name}
                                    </div>
                                    <div className="text-[11px] text-secondary">
                                      {tpl.category}
                                    </div>
                                  </div>
                                </div>

                                <p className="mt-3 text-xs leading-relaxed text-secondary">
                                  {tpl.description}
                                </p>
                              </div>

                              <div className="mt-3 w-full">
                                <CatalogResourceBadges template={tpl} metrics={metrics} />
                                {architecture && (
                                  <p className={`mt-2 text-[11px] ${architecture.blocked ? "text-warning" : "text-secondary"}`}>
                                    {architecture.message}
                                  </p>
                                )}
                                <div className="mt-3 flex flex-wrap items-center justify-between gap-2 border-t border-subtle/80 pt-3 text-[11px]">
                                  <span className="truncate font-mono text-muted">
                                    {tpl.dockerImage}
                                  </span>
                                  <div className="flex flex-wrap items-center gap-1">
                                    {portBadges.map((badge) => (
                                      <span
                                        key={badge}
                                        className="shrink-0 rounded bg-elevated px-2 py-0.5 font-mono text-secondary"
                                      >
                                        {badge}
                                      </span>
                                    ))}
                                  </div>
                                </div>
                              </div>
                            </button>
                            {tpl.websiteUrl && (
                              <a
                                href={tpl.websiteUrl}
                                onClick={(e) => e.stopPropagation()}
                                target="_blank"
                                rel="noopener noreferrer"
                                title={tpl.websiteUrl}
                                aria-label={`Open ${tpl.name} website in a new tab`}
                                className="absolute right-4 top-4 inline-flex h-7 w-7 items-center justify-center rounded-md text-secondary transition hover:bg-elevated hover:text-primary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
                              >
                                <ExternalLink aria-hidden="true" className="h-3.5 w-3.5" />
                              </a>
                            )}
                          </div>
                        );
                      })}
                    </div>
                  </section>
                ))}
              </div>
            )
          ) : (
            <form
              id="install-catalog-form"
              onSubmit={(e) => void handleSubmit(e)}
              autoComplete="off"
              className="space-y-4"
            >
              <CatalogResourceSummary template={selectedTemplate} metrics={metrics} />

              {error && (
                <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-3 py-2 text-xs text-rose-300">
                  {error}
                </div>
              )}

              <div>
                <label className="mb-1 block text-xs font-medium text-secondary">
                  App Name
                </label>
                <input
                  type="text"
                  name="catalog_app_name"
                  autoComplete="off"
                  data-1p-ignore="true"
                  data-lpignore="true"
                  required
                  disabled={installing}
                  value={appName}
                  onChange={(e) => setAppName(e.target.value.toLowerCase())}
                  placeholder={selectedTemplate.defaultAppName}
                  className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-60"
                />
                <p className="mt-1 text-[11px] text-muted">
                  Lowercase letters, digits, and hyphens only. Data stored in{" "}
                  <span className="font-mono text-secondary">
                    /opt/devopstools/apps/{appName || "..."}
                    {selectedTemplate.id === "mattermost"
                      ? "/{mattermost,postgres}"
                      : selectedTemplate.volumes.length === 1 && selectedTemplate.volumes[0].hostSubPath
                      ? `/${selectedTemplate.volumes[0].hostSubPath}`
                      : selectedTemplate.volumes.length > 1
                      ? `/{${selectedTemplate.volumes.map((v) => v.hostSubPath).join(",")}}`
                      : ""}
                  </span>
                </p>
              </div>

              {selectedTemplate.id === "adguard-home" && (
                <div className="rounded-lg border border-subtle bg-elevated/60 p-3.5 text-xs space-y-1.5">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div className="flex items-center gap-1.5 font-medium text-primary">
                      <Lock className="h-3.5 w-3.5 text-emerald-400 shrink-0" />
                      Private WireGuard VPN DNS Integration
                    </div>
                    {onOpenDocs && (
                      <button
                        type="button"
                        onClick={() => onOpenDocs(ADGUARD_DOC_ID)}
                        className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text transition hover:underline cursor-pointer"
                      >
                        <BookOpen className="h-3 w-3" />
                        AdGuard &amp; VPN DNS guide
                      </button>
                    )}
                  </div>
                  <p className="text-[11px] leading-relaxed text-secondary">
                    Bound privately to <span className="font-mono text-primary">172.28.0.10</span> on{" "}
                    <span className="font-mono text-primary">sindri-vpn-net</span>. Port{" "}
                    <span className="font-mono text-primary">53</span> is never exposed publicly.
                    {hasWgEasyOnServer ? (
                      <>
                        {" "}
                        Installing AdGuard Home will <strong className="font-medium text-primary">not</strong> restart
                        WireGuard or interrupt active VPN sessions. Complete the setup wizard at{" "}
                        <span className="font-mono text-primary">http://172.28.0.10:3000</span> over VPN first, then click{" "}
                        <strong className="font-medium text-primary">Link WireGuard DNS</strong> on the AdGuard card.
                      </>
                    ) : (
                      <>
                        {" "}
                        Once you complete the setup wizard at{" "}
                        <span className="font-mono text-primary">http://172.28.0.10:3000</span>, WireGuard installations
                        can use <span className="font-mono text-primary">DNS = 172.28.0.10</span>.
                      </>
                    )}
                  </p>
                </div>
              )}

              {selectedTemplate.id === "nextcloud" && (
                <div className="rounded-lg border border-subtle bg-elevated/60 p-3.5 text-xs space-y-1.5">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div className="flex items-center gap-1.5 font-medium text-primary">
                      <Cloud className="h-3.5 w-3.5 text-accent-text shrink-0" />
                      Production Multi-Container Stack
                    </div>
                    <span className="rounded-full border border-subtle bg-card px-2 py-0.5 font-mono text-[10px] text-secondary">
                      Nextcloud · MariaDB · Redis · Cron
                    </span>
                  </div>
                  <p className="text-[11px] leading-relaxed text-secondary">
                    Deploys <span className="font-mono text-primary">nextcloud:apache</span>,{" "}
                    <span className="font-mono text-primary">mariadb:11</span>,{" "}
                    <span className="font-mono text-primary">redis:7-alpine</span>, and a dedicated{" "}
                    <span className="font-mono text-primary">cron</span> worker on an isolated{" "}
                    <span className="font-mono text-primary">nextcloud-net</span> bridge network with
                    auto-generated database passwords and a <span className="font-mono text-primary">16 GB</span> upload limit.
                  </p>
                </div>
              )}

              {selectedTemplate.id === "mattermost" && (
                <div className="rounded-lg border border-subtle bg-elevated/60 p-3.5 text-xs space-y-1.5">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div className="flex items-center gap-1.5 font-medium text-primary">
                      <MessageSquare className="h-3.5 w-3.5 text-accent-text shrink-0" />
                      Private Invite-Only Messaging Stack
                    </div>
                    <span className="rounded-full border border-subtle bg-card px-2 py-0.5 font-mono text-[10px] text-secondary">
                      Mattermost · PostgreSQL
                    </span>
                  </div>
                  <p className="text-[11px] leading-relaxed text-secondary">
                    Deploys{" "}
                    <span className="font-mono text-primary">mattermost-team-edition</span> and{" "}
                    <span className="font-mono text-primary">postgres:16-alpine</span> on an isolated{" "}
                    <span className="font-mono text-primary">mattermost-net</span> bridge network with
                    an auto-generated database password and{" "}
                    <span className="font-mono text-primary">EnableOpenServer=false</span> so only
                    invited members can join.
                  </p>
                </div>
              )}

              {selectedTemplate.id === "matrix" && (
                <div className="rounded-lg border border-subtle bg-elevated/60 p-3.5 text-xs space-y-1.5">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div className="flex items-center gap-1.5 font-medium text-primary">
                      <MessageCircle className="h-3.5 w-3.5 text-accent-text shrink-0" />
                      Private Invite-Only Matrix Homeserver
                    </div>
                    <div className="flex flex-wrap items-center gap-2">
                      {onOpenDocs && (
                        <button
                          type="button"
                          onClick={() => onOpenDocs(MATRIX_DOC_ID)}
                          className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text transition hover:underline cursor-pointer"
                        >
                          <BookOpen className="h-3 w-3" />
                          Element X setup guide
                        </button>
                      )}
                      <span className="rounded-full border border-subtle bg-card px-2 py-0.5 font-mono text-[10px] text-secondary">
                        Matrix Synapse · Element X
                      </span>
                    </div>
                  </div>
                  <p className="text-[11px] leading-relaxed text-secondary">
                    Deploys <span className="font-mono text-primary">matrixdotorg/synapse</span>{" "}
                    behind Caddy with <span className="font-mono text-primary">enable_registration: false</span>,
                    automatic <span className="font-mono text-primary">/.well-known/matrix/client</span>{" "}
                    &amp; <span className="font-mono text-primary">server</span> discovery for Element X,
                    and an auto-created administrator account. Port{" "}
                    <span className="font-mono text-primary">8008</span> is never exposed publicly.
                  </p>
                </div>
              )}

              {selectedTemplate.id === "uptime-kuma" && (
                <div className="rounded-lg border border-subtle bg-elevated/60 p-3.5 text-xs space-y-1.5">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div className="flex items-center gap-1.5 font-medium text-primary">
                      <Activity className="h-3.5 w-3.5 text-emerald-400 shrink-0" />
                      Status Page &amp; Uptime Monitoring
                    </div>
                    {onOpenDocs && (
                      <button
                        type="button"
                        onClick={() => onOpenDocs(UPTIME_KUMA_DOC_ID)}
                        className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text transition hover:underline cursor-pointer"
                      >
                        <BookOpen className="h-3 w-3" />
                        Uptime Kuma setup guide
                      </button>
                    )}
                  </div>
                  <p className="text-[11px] leading-relaxed text-secondary">
                    Deploys <span className="font-mono text-primary">louislam/uptime-kuma:latest</span>{" "}
                    with persistent monitor data in{" "}
                    <span className="font-mono text-primary">
                      /opt/devopstools/apps/{appName || "uptime-kuma"}/data
                    </span>
                    . Create your admin account on first launch, then configure HTTP(s)/TCP/SSL
                    monitors and Telegram notifications.
                  </p>
                </div>
              )}

              {selectedTemplate.configFields.length > 0 && (
              <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                {selectedTemplate.configFields.map((field) => {
                  const isPassword = field.type === "password";
                  const isRevealed = Boolean(revealedFields[field.name]);

                  return (
                    <div
                      key={field.name}
                      className={
                        isPassword || selectedTemplate.configFields.length === 1
                          ? "sm:col-span-2"
                          : ""
                      }
                    >
                      <div className="mb-1 flex items-center justify-between gap-2">
                        <label htmlFor={`catalog_field_${field.name}`} className="block text-xs font-medium text-secondary">
                          {field.label}
                          {!field.required && !(field.name === "base_url" && configValues.provider !== "Anthropic (Claude)") && (
                            <span className="ml-1 text-muted">(optional)</span>
                          )}
                        </label>
                        {field.autoGeneratePassword && (
                          <button
                            type="button"
                            disabled={installing}
                            onClick={() =>
                              setConfigValues((prev) => ({
                                ...prev,
                                [field.name]: generateStrongPassword(20),
                              }))
                            }
                            className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text transition hover:underline disabled:opacity-50 cursor-pointer"
                          >
                            <RefreshCw className="h-3 w-3" />
                            Generate
                          </button>
                        )}
                      </div>
                      <div className="relative">
                        {field.type === "select" ? (
                          <select
                            id={`catalog_field_${field.name}`}
                            disabled={installing}
                            value={configValues[field.name] ?? ""}
                            onChange={(e) => {
                              const provider = e.target.value;
                              setConfigValues((prev) => ({
                                ...prev,
                                [field.name]: provider,
                                ...(selectedTemplate.id === "openclaw" && field.name === "provider"
                                  ? { ...OPENCLAW_PRESETS[provider], api_key: "" } : {}),
                              }));
                              setRevealedFields({});
                            }}
                            className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary focus:border-accent focus:outline-none disabled:opacity-60"
                          >
                            {field.options?.map((option) => <option key={option}>{option}</option>)}
                          </select>
                        ) : <input
                          type={
                            isPassword && !isRevealed
                              ? "password"
                              : field.type
                          }
                          name={`catalog_field_${field.name}`}
                          id={`catalog_field_${field.name}`}
                          autoComplete={isPassword ? "new-password" : "off"}
                          data-1p-ignore="true"
                          data-lpignore="true"
                          required={field.required || (field.name === "base_url" && configValues.provider !== "Anthropic (Claude)")}
                          disabled={installing}
                          min={field.type === "number" ? 1 : undefined}
                          max={field.type === "number" ? 65535 : undefined}
                          value={configValues[field.name] ?? ""}
                          onChange={(e) =>
                            setConfigValues((prev) => ({
                              ...prev,
                              [field.name]: e.target.value,
                            }))
                          }
                          placeholder={field.placeholder ?? field.defaultValue}
                          className={`w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-60 ${
                            isPassword ? "pr-10" : ""
                          }`}
                        />}
                        {isPassword && (
                          <button
                            type="button"
                            onClick={() =>
                              setRevealedFields((prev) => ({
                                ...prev,
                                [field.name]: !prev[field.name],
                              }))
                            }
                            className="absolute right-2.5 top-1/2 -translate-y-1/2 text-secondary hover:text-primary cursor-pointer"
                            title={isRevealed ? "Hide" : "Reveal"}
                          >
                            {isRevealed ? (
                              <EyeOff className="h-4 w-4" />
                            ) : (
                              <Eye className="h-4 w-4" />
                            )}
                          </button>
                        )}
                      </div>
                      {field.helpText && (
                        <p className="mt-1 text-[11px] text-muted">{field.helpText}</p>
                      )}
                    </div>
                  );
                })}
              </div>
              )}

              <div className="rounded-lg border border-subtle bg-input/60 p-3.5 space-y-3">
                <div>
                  <div className="mb-1 flex items-center justify-between gap-2">
                    <label htmlFor="catalog_app_domain" className="flex items-center gap-1.5 text-xs font-medium text-secondary">
                      <Globe className="h-3.5 w-3.5 text-accent-text" />
                      {selectedTemplate.requireDomain
                        ? "Custom Domain (Auto-HTTPS via Caddy)"
                        : "Web UI Custom Domain (Auto-HTTPS via Caddy)"}
                      {selectedTemplate.requireDomain ? (
                        <span className="text-accent-text font-normal">(required)</span>
                      ) : (
                        !selectedTemplate.exposeHostWebPort && (
                          <span className="text-muted font-normal">(optional)</span>
                        )
                      )}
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
                    id="catalog_app_domain"
                    name="catalog_app_domain"
                    autoComplete="off"
                    required={Boolean(selectedTemplate.requireDomain)}
                    disabled={installing}
                    value={domain}
                    onChange={(e) => {
                      setDomain(e.target.value);
                      setPendingDnsInstall(false);
                    }}
                    placeholder={
                      DOMAIN_EXAMPLES[selectedTemplate.id] ?? (selectedTemplate.id === "matrix"
                        ? "matrix.sindrilab.dev (required for Element X & HTTPS discovery)"
                        : selectedTemplate.id === "nextcloud"
                        ? "cloud.sindrilab.dev (recommended for HTTPS sync clients)"
                        : selectedTemplate.id === "mattermost"
                        ? "chat.sindrilab.dev (recommended for HTTPS & mobile apps)"
                        : selectedTemplate.id === "uptime-kuma"
                        ? "status.example.com (leave empty to expose a host port)"
                        : selectedTemplate.id === "openclaw"
                        ? "claw.example.com"
                        : selectedTemplate.exposeHostWebPort
                        ? "vpn.example.com (leave empty to expose a host port)"
                        : "adguard.example.com (leave empty to keep UI private inside WireGuard VPN)")
                    }
                    className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-60"
                  />
                  <p className="mt-1.5 text-[11px] text-secondary">
                    {selectedTemplate.id === "matrix" ? (
                      <>
                        <strong className="font-medium text-primary">Required:</strong> HTTPS via a
                        custom domain pointing to{" "}
                        <span className="font-mono text-primary">{server.host}</span> is required for
                        Element X discovery (
                        <span className="font-mono text-primary">/.well-known/matrix/client</span> &amp;{" "}
                        <span className="font-mono text-primary">/.well-known/matrix/server</span>)
                        and Matrix client connections.
                      </>
                    ) : selectedTemplate.id === "nextcloud" ? (
                      <>
                        <strong className="font-medium text-primary">Recommended:</strong> Configure a
                        custom domain pointing to{" "}
                        <span className="font-mono text-primary">{server.host}</span> for automatic
                        HTTPS via Caddy — Nextcloud mobile and desktop sync clients require HTTPS for
                        reliable syncing and large file uploads.
                      </>
                    ) : selectedTemplate.id === "mattermost" ? (
                      <>
                        <strong className="font-medium text-primary">Recommended:</strong> Configure a
                        custom domain pointing to{" "}
                        <span className="font-mono text-primary">{server.host}</span> for automatic
                        HTTPS via Caddy (proxies HTTP &amp; WebSockets to port{" "}
                        <span className="font-mono text-primary">8065</span>) — official Mattermost
                        iOS and Android mobile apps require HTTPS.
                      </>
                    ) : selectedTemplate.id === "openclaw" ? (
                      <>
                        Use the VM&apos;s Caddy HTTPS proxy, or leave this blank for WireGuard or local SSH tunnel access.
                      </>
                    ) : selectedTemplate.exposeHostWebPort || selectedTemplate.requireDomain ? (
                      <>
                        Point your domain&apos;s A-record to{" "}
                        <span className="font-mono text-primary">{server.host}</span> for
                        automatic Let&apos;s Encrypt SSL (proxies to internal port{" "}
                        <span className="font-mono text-primary">
                          {selectedTemplate.internalWebPort}
                        </span>
                        ).
                      </>
                    ) : (
                      <>
                        Leave blank to keep the admin UI accessible exclusively through the WireGuard tunnel (
                        <span className="font-mono text-primary">
                          {selectedTemplate.vpnStaticIp ?? "172.28.0.10"}
                        </span>
                        ). Provide a domain pointing to{" "}
                        <span className="font-mono text-primary">{server.host}</span> to route HTTPS traffic via Caddy to{" "}
                        <span className="font-mono text-primary">
                          {selectedTemplate.vpnStaticIp ?? "172.28.0.10"}:{selectedTemplate.internalWebPort}
                        </span>
                        .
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
                      disabled={installing || !normalizedDomain}
                      confirmation={pendingDnsInstall ? {
                        label: "Install Anyway",
                        onContinue: () => void install(true),
                      } : undefined}
                    />
                  )}
                </div>

                {selectedTemplate.exposeHostWebPort && !domain.trim() && (
                  <div>
                    <label className="mb-1 block text-xs font-medium text-secondary">
                      Fallback Host Port
                    </label>
                    <input
                      type="number"
                      min={1}
                      max={65535}
                      disabled={installing}
                      value={hostPort}
                      onChange={(e) => setHostPort(e.target.value)}
                      placeholder={String(selectedTemplate.defaultHostPort ?? selectedTemplate.internalWebPort)}
                      className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-60"
                    />
                  </div>
                )}
              </div>
            </form>
          )}
        </div>

        {selectedTemplate && (
          <div className="space-y-3 border-t border-subtle px-5 py-3.5">
            {compatibility && (
              <p className={`flex items-center gap-1.5 text-xs ${compatibility.blocked ? "text-warning" : "text-secondary"}`}>
                {compatibility.blocked && <AlertTriangle aria-hidden="true" className="h-3.5 w-3.5 shrink-0" />}
                {compatibility.message}
              </p>
            )}
            <CatalogMemoryWarning template={selectedTemplate} serverName={server.name} metrics={metrics} />
            <div className="flex items-center justify-end gap-2">
              <button
                type="button"
                disabled={installing}
                onClick={onClose}
                className="rounded-lg border border-strong px-4 py-2 text-xs font-medium text-secondary hover:bg-elevated disabled:opacity-50 cursor-pointer"
              >
                Cancel
              </button>
              <button
                type="submit"
                form="install-catalog-form"
                disabled={installing || compatibility?.blocked}
                className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
              >
                {installing ? (
                  <>
                    <Loader2 className="h-3.5 w-3.5 animate-spin" />
                    Installing...
                  </>
                ) : (
                  <>
                    <Download className="h-3.5 w-3.5" />
                    Install Application
                  </>
                )}
              </button>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
