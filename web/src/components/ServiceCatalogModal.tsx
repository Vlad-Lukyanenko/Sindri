import { useMemo, useState, type FormEvent } from "react";
import {
  X,
  ArrowLeft,
  Database,
  Radio,
  Zap,
  HardDrive,
  ScrollText,
  RefreshCw,
  Rocket,
  Eye,
  EyeOff,
  Layers,
  Leaf,
} from "lucide-react";
import type { CatalogService, Server, ServerMetrics } from "../types";
import { CatalogMemoryWarning, CatalogResourceBadges, CatalogResourceSummary } from "./CatalogResourceInfo";

interface ServiceCatalogModalProps {
  server: Server;
  metrics: ServerMetrics | null;
  catalog: CatalogService[];
  existingInstanceNames: string[];
  onClose: () => void;
  onDeploy: (
    service: CatalogService,
    instanceName: string,
    parameters: Record<string, string>
  ) => void;
}

const ALPHANUMERIC = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
const UPPER = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
const LOWER = "abcdefghijklmnopqrstuvwxyz";
const DIGITS = "0123456789";
const SAFE_SPECIAL = "!@#%^&*_-";
const COMPLEX_ALL = UPPER + LOWER + DIGITS + SAFE_SPECIAL;

function randomIndex(max: number): number {
  const arr = new Uint32Array(1);
  crypto.getRandomValues(arr);
  return arr[0] % max;
}

function generatePassword(length = 16): string {
  const bytes = new Uint8Array(length);
  crypto.getRandomValues(bytes);
  let out = "";
  for (let i = 0; i < length; i++) {
    out += ALPHANUMERIC[bytes[i] % ALPHANUMERIC.length];
  }
  return out;
}

function generateComplexPassword(length = 16): string {
  const finalLength = Math.max(length, 12);
  const chars: string[] = [
    UPPER[randomIndex(UPPER.length)],
    LOWER[randomIndex(LOWER.length)],
    DIGITS[randomIndex(DIGITS.length)],
    SAFE_SPECIAL[randomIndex(SAFE_SPECIAL.length)],
  ];
  for (let i = 4; i < finalLength; i++) {
    chars.push(COMPLEX_ALL[randomIndex(COMPLEX_ALL.length)]);
  }
  for (let i = chars.length - 1; i > 0; i--) {
    const j = randomIndex(i + 1);
    [chars[i], chars[j]] = [chars[j], chars[i]];
  }
  return chars.join("");
}

function generatePasswordForService(serviceId: string): string {
  return serviceId === "mssql" ? generateComplexPassword(16) : generatePassword(16);
}

function ServiceIcon({ serviceId }: { serviceId: string }) {
  switch (serviceId) {
    case "postgres":
      return <Database className="h-5 w-5 text-sky-400" />;
    case "mysql":
      return <Database className="h-5 w-5 text-cyan-400" />;
    case "mssql":
      return <Database className="h-5 w-5 text-rose-500" />;
    case "rabbitmq":
      return <Radio className="h-5 w-5 text-orange-400" />;
    case "redis":
      return <Zap className="h-5 w-5 text-rose-400" />;
    case "minio":
      return <HardDrive className="h-5 w-5 text-amber-400" />;
    case "seq":
      return <ScrollText className="h-5 w-5 text-emerald-400" />;
    case "mongodb":
      return <Leaf className="h-5 w-5 text-emerald-400" />;
    default:
      return <Layers className="h-5 w-5 text-accent-text" />;
  }
}

function getCardAccentClass(serviceId: string): string {
  switch (serviceId) {
    case "mysql":
      return "hover:border-cyan-500/50";
    case "mssql":
      return "hover:border-rose-500/50";
    default:
      return "hover:border-accent/50";
  }
}

function getIconRingClass(serviceId: string): string {
  switch (serviceId) {
    case "mysql":
      return "bg-cyan-500/10 ring-cyan-500/30 group-hover:ring-cyan-400/50";
    case "mssql":
      return "bg-rose-500/10 ring-rose-500/30 group-hover:ring-rose-400/50";
    default:
      return "bg-card ring-subtle group-hover:ring-accent/30";
  }
}

const INSTANCE_REGEX = /^[a-z0-9-]+$/;

export function ServiceCatalogModal({
  server,
  metrics,
  catalog,
  existingInstanceNames,
  onClose,
  onDeploy,
}: ServiceCatalogModalProps) {
  const [selectedService, setSelectedService] = useState<CatalogService | null>(null);
  const [selectedGroup, setSelectedGroup] = useState<string>("All");
  const [instanceName, setInstanceName] = useState("");
  const [params, setParams] = useState<Record<string, string>>({});
  const [revealedFields, setRevealedFields] = useState<Record<string, boolean>>({});
  const [error, setError] = useState<string | null>(null);

  const groupedCatalog = useMemo(() => {
    const sorted = [...catalog].sort((a, b) => (a.sortOrder ?? 999) - (b.sortOrder ?? 999));
    const map = new Map<string, CatalogService[]>();
    for (const svc of sorted) {
      const groupName = svc.group || "Other";
      const list = map.get(groupName);
      if (list) {
        list.push(svc);
      } else {
        map.set(groupName, [svc]);
      }
    }
    return Array.from(map.entries()).map(([group, services]) => ({ group, services }));
  }, [catalog]);

  const visibleGroups = useMemo(() => {
    if (selectedGroup === "All") return groupedCatalog;
    return groupedCatalog.filter((g) => g.group === selectedGroup);
  }, [groupedCatalog, selectedGroup]);

  const handleSelectService = (svc: CatalogService) => {
    setSelectedService(svc);
    setError(null);

    let candidate = svc.defaultInstanceName;
    let suffix = 2;
    while (existingInstanceNames.includes(candidate)) {
      candidate = `${svc.defaultInstanceName}-${suffix}`;
      suffix++;
    }
    setInstanceName(candidate);

    const initialParams: Record<string, string> = {};
    for (const field of svc.fields) {
      if (field.autoGeneratePassword) {
        initialParams[field.name] = generatePasswordForService(svc.id);
      } else {
        initialParams[field.name] = field.defaultValue;
      }
    }
    setParams(initialParams);
    setRevealedFields({});
  };

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    if (!selectedService) return;
    setError(null);

    const trimmed = instanceName.trim();
    if (!trimmed || !INSTANCE_REGEX.test(trimmed) || trimmed.startsWith("-") || trimmed.endsWith("-")) {
      setError("Instance name must contain only lowercase letters, digits, and hyphens (e.g. pg-main).");
      return;
    }

    if (existingInstanceNames.includes(trimmed)) {
      setError(`An instance named "${trimmed}" already exists on ${server.name}.`);
      return;
    }

    for (const field of selectedService.fields) {
      const val = (params[field.name] ?? "").trim();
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
      if (selectedService.id === "mssql" && field.name === "Password" && val) {
        const hasUpper = /[A-Z]/.test(val);
        const hasLower = /[a-z]/.test(val);
        const hasDigit = /[0-9]/.test(val);
        const hasSpecial = /[^A-Za-z0-9]/.test(val);
        const hasUnsafe = /['";$\\]/.test(val);
        if (val.length < 12 || !hasUpper || !hasLower || !hasDigit || !hasSpecial) {
          setError("SQL Server SA password must be at least 12 characters and include uppercase, lowercase, digits, and a special character.");
          return;
        }
        if (hasUnsafe) {
          setError("Avoid quotes, semicolons, $, or backslashes in the SA password. Use safe symbols like !@#%^&*_-");
          return;
        }
      }
    }

    onDeploy(selectedService, trimmed, params);
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs">
      <div className="flex max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-3xl flex-col overflow-hidden rounded-xl border border-subtle bg-card shadow-2xl">
        <div className="border-b border-subtle px-5 py-4">
          <div className="flex items-center justify-between">
            <div className="flex items-center gap-2.5">
              {selectedService && (
                <button
                  type="button"
                  onClick={() => {
                    setSelectedService(null);
                    setError(null);
                  }}
                  className="rounded-lg p-1 text-secondary hover:bg-elevated hover:text-primary cursor-pointer"
                >
                  <ArrowLeft className="h-4 w-4" />
                </button>
              )}
              <div>
                <h2 className="text-base font-semibold text-primary">
                  {selectedService
                    ? `Configure ${selectedService.name}`
                    : "1-Click Service Catalog"}
                </h2>
                <p className="text-xs text-secondary">
                  Target VM: <span className="font-mono text-secondary">{server.name}</span> ({server.host})
                </p>
              </div>
            </div>

            <button
              type="button"
              onClick={onClose}
              className="rounded-lg p-1 text-secondary hover:bg-elevated hover:text-primary cursor-pointer"
            >
              <X className="h-4 w-4" />
            </button>
          </div>

          {!selectedService && groupedCatalog.length > 0 && (
            <div className="mt-3.5 flex flex-wrap items-center gap-1.5">
              <button
                type="button"
                onClick={() => setSelectedGroup("All")}
                className={`rounded-full border px-3 py-1 text-xs font-medium transition cursor-pointer ${
                  selectedGroup === "All"
                    ? "border-accent/50 bg-accent/20 text-indigo-200"
                    : "border-subtle bg-input/60 text-secondary hover:border-strong hover:text-primary"
                }`}
              >
                All ({catalog.length})
              </button>
              {groupedCatalog.map(({ group, services }) => (
                <button
                  key={group}
                  type="button"
                  onClick={() => setSelectedGroup(group)}
                  className={`rounded-full border px-3 py-1 text-xs font-medium transition cursor-pointer ${
                    selectedGroup === group
                      ? "border-accent/50 bg-accent/20 text-indigo-200"
                      : "border-subtle bg-input/60 text-secondary hover:border-strong hover:text-primary"
                  }`}
                >
                  {group} ({services.length})
                </button>
              ))}
            </div>
          )}
        </div>

        <div className="max-h-[75vh] flex-1 overflow-y-auto p-5">
          {!selectedService ? (
            <div className="space-y-6">
              {visibleGroups.map(({ group, services }) => (
                <section key={group}>
                  <div className="mb-3 flex items-center gap-3">
                    <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
                      {group}
                    </h3>
                    <div className="h-px flex-1 bg-elevated/80" />
                  </div>

                  <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
                    {services.map((svc) => (
                      <button
                        key={svc.id}
                        type="button"
                        onClick={() => handleSelectService(svc)}
                        className={`group flex flex-col justify-between rounded-xl border border-subtle bg-input/60 p-4 text-left transition hover:bg-elevated/60 cursor-pointer ${getCardAccentClass(svc.id)}`}
                      >
                        <div>
                          <div className="flex items-start justify-between gap-2">
                            <div className="flex items-center gap-2.5">
                              <div className={`flex h-10 w-10 items-center justify-center rounded-lg ring-1 ${getIconRingClass(svc.id)}`}>
                                <ServiceIcon serviceId={svc.id} />
                              </div>
                              <div>
                                <div className="text-sm font-semibold text-primary">
                                  {svc.name}
                                </div>
                                <div className="text-[11px] text-secondary">
                                  {svc.category}
                                </div>
                              </div>
                            </div>
                          </div>

                          <p className="mt-3 text-xs leading-relaxed text-secondary">
                            {svc.description}
                          </p>
                        </div>

                        <div className="mt-3 w-full">
                          <CatalogResourceBadges template={svc} metrics={metrics} />
                          <div className="mt-3 flex items-center justify-between gap-2 border-t border-subtle/80 pt-3 text-[11px]">
                            <span className="truncate font-mono text-muted">{svc.image}</span>
                            <span className="shrink-0 rounded bg-elevated px-2 py-0.5 font-mono text-secondary">
                              {svc.defaultPorts.map((p) => `:${p}`).join(", ")}
                            </span>
                          </div>
                        </div>
                      </button>
                    ))}
                  </div>
                </section>
              ))}
            </div>
          ) : (
            <form onSubmit={handleSubmit} autoComplete="off" className="space-y-4">
              <CatalogResourceSummary template={selectedService} metrics={metrics} />

              {error && (
                <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-3 py-2 text-xs text-rose-300">
                  {error}
                </div>
              )}

              <div>
                <label className="mb-1 block text-xs font-medium text-secondary">
                  Instance Name
                </label>
                <input
                  type="text"
                  name="service_instance_name"
                  autoComplete="off"
                  data-1p-ignore="true"
                  data-lpignore="true"
                  required
                  value={instanceName}
                  onChange={(e) => setInstanceName(e.target.value.toLowerCase())}
                  placeholder={selectedService.defaultInstanceName}
                  className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
                />
                <p className="mt-1 text-[11px] text-muted">
                  Lowercase letters, digits, and hyphens only. Installed to{" "}
                  <span className="font-mono text-secondary">
                    /opt/devopstools/services/{instanceName || "..."}
                  </span>
                </p>
              </div>

              <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                {selectedService.fields.map((field) => {
                  const isPassword = field.type === "password";
                  const isRevealed = Boolean(revealedFields[field.name]);

                  return (
                    <div
                      key={field.name}
                      className={isPassword ? "sm:col-span-2" : ""}
                    >
                      <div className="mb-1 flex items-center justify-between">
                        <label className="text-xs font-medium text-secondary">
                          {field.label}
                          {!field.required && (
                            <span className="ml-1 text-muted">(optional)</span>
                          )}
                        </label>
                        {field.autoGeneratePassword && (
                          <button
                            type="button"
                            onClick={() =>
                              setParams((prev) => ({
                                ...prev,
                                [field.name]: generatePasswordForService(selectedService.id),
                              }))
                            }
                            className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text hover:text-indigo-300 cursor-pointer"
                          >
                            <RefreshCw className="h-3 w-3" />
                            Regenerate
                          </button>
                        )}
                      </div>

                      <div className="relative">
                        <input
                          type={
                            isPassword && !isRevealed
                              ? "password"
                              : field.type === "number"
                              ? "number"
                              : "text"
                          }
                          name={`service_param_${field.name}`}
                          autoComplete={isPassword ? "new-password" : "off"}
                          data-1p-ignore="true"
                          data-lpignore="true"
                          required={field.required}
                          value={params[field.name] ?? ""}
                          onChange={(e) =>
                            setParams((prev) => ({
                              ...prev,
                              [field.name]: e.target.value,
                            }))
                          }
                          placeholder={field.placeholder ?? field.defaultValue}
                          className={`w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none ${
                            isPassword ? "pr-10" : ""
                          }`}
                        />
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
                    </div>
                  );
                })}
              </div>

              <CatalogMemoryWarning template={selectedService} serverName={server.name} metrics={metrics} />

              <div className="flex items-center justify-end gap-2 border-t border-subtle pt-4">
                <button
                  type="button"
                  onClick={onClose}
                  className="rounded-lg border border-strong px-4 py-2 text-sm font-medium text-secondary hover:bg-elevated cursor-pointer"
                >
                  Cancel
                </button>
                <button
                  type="submit"
                  className="inline-flex items-center gap-2 rounded-lg bg-accent px-4 py-2 text-sm font-medium text-white hover:bg-accent-hover cursor-pointer"
                >
                  <Rocket className="h-4 w-4" />
                  Install Service
                </button>
              </div>
            </form>
          )}
        </div>
      </div>
    </div>
  );
}
