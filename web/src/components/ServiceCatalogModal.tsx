import { useState, type FormEvent } from "react";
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
import type { CatalogService, Server } from "../types";

interface ServiceCatalogModalProps {
  server: Server;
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

function generatePassword(length = 16): string {
  const bytes = new Uint8Array(length);
  crypto.getRandomValues(bytes);
  let out = "";
  for (let i = 0; i < length; i++) {
    out += ALPHANUMERIC[bytes[i] % ALPHANUMERIC.length];
  }
  return out;
}

function ServiceIcon({ serviceId }: { serviceId: string }) {
  switch (serviceId) {
    case "postgres":
      return <Database className="h-5 w-5 text-sky-400" />;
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
      return <Layers className="h-5 w-5 text-indigo-400" />;
  }
}

const INSTANCE_REGEX = /^[a-z0-9-]+$/;

export function ServiceCatalogModal({
  server,
  catalog,
  existingInstanceNames,
  onClose,
  onDeploy,
}: ServiceCatalogModalProps) {
  const [selectedService, setSelectedService] = useState<CatalogService | null>(null);
  const [instanceName, setInstanceName] = useState("");
  const [params, setParams] = useState<Record<string, string>>({});
  const [revealedFields, setRevealedFields] = useState<Record<string, boolean>>({});
  const [error, setError] = useState<string | null>(null);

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
        initialParams[field.name] = generatePassword(16);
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
    }

    onDeploy(selectedService, trimmed, params);
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs">
      <div className="flex max-h-[85vh] w-full max-w-3xl flex-col overflow-hidden rounded-xl border border-slate-800 bg-slate-900 shadow-2xl">
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4">
          <div className="flex items-center gap-2.5">
            {selectedService && (
              <button
                type="button"
                onClick={() => {
                  setSelectedService(null);
                  setError(null);
                }}
                className="rounded-lg p-1 text-slate-400 hover:bg-slate-800 hover:text-slate-200 cursor-pointer"
              >
                <ArrowLeft className="h-4 w-4" />
              </button>
            )}
            <div>
              <h2 className="text-base font-semibold text-slate-100">
                {selectedService
                  ? `Configure ${selectedService.name}`
                  : "1-Click Service Catalog"}
              </h2>
              <p className="text-xs text-slate-400">
                Target VM: <span className="font-mono text-slate-300">{server.name}</span> ({server.host})
              </p>
            </div>
          </div>

          <button
            type="button"
            onClick={onClose}
            className="rounded-lg p-1 text-slate-400 hover:bg-slate-800 hover:text-slate-200 cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="flex-1 overflow-y-auto p-5">
          {!selectedService ? (
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              {catalog.map((svc) => (
                <button
                  key={svc.id}
                  type="button"
                  onClick={() => handleSelectService(svc)}
                  className="group flex flex-col justify-between rounded-xl border border-slate-800 bg-slate-950/60 p-4 text-left transition hover:border-indigo-500/50 hover:bg-slate-800/60 cursor-pointer"
                >
                  <div>
                    <div className="flex items-start justify-between gap-2">
                      <div className="flex items-center gap-2.5">
                        <div className="flex h-10 w-10 items-center justify-center rounded-lg bg-slate-900 ring-1 ring-slate-800 group-hover:ring-indigo-500/30">
                          <ServiceIcon serviceId={svc.id} />
                        </div>
                        <div>
                          <div className="text-sm font-semibold text-slate-100">
                            {svc.name}
                          </div>
                          <div className="text-[11px] text-slate-400">
                            {svc.category}
                          </div>
                        </div>
                      </div>
                    </div>

                    <p className="mt-3 text-xs leading-relaxed text-slate-400">
                      {svc.description}
                    </p>
                  </div>

                  <div className="mt-4 flex items-center justify-between border-t border-slate-800/80 pt-3 text-[11px]">
                    <span className="font-mono text-slate-500">{svc.image}</span>
                    <span className="rounded bg-slate-800 px-2 py-0.5 font-mono text-slate-300">
                      {svc.defaultPorts.map((p) => `:${p}`).join(", ")}
                    </span>
                  </div>
                </button>
              ))}
            </div>
          ) : (
            <form onSubmit={handleSubmit} className="space-y-4">
              {error && (
                <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-3 py-2 text-xs text-rose-300">
                  {error}
                </div>
              )}

              <div>
                <label className="mb-1 block text-xs font-medium text-slate-300">
                  Instance Name
                </label>
                <input
                  type="text"
                  required
                  value={instanceName}
                  onChange={(e) => setInstanceName(e.target.value.toLowerCase())}
                  placeholder={selectedService.defaultInstanceName}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
                />
                <p className="mt-1 text-[11px] text-slate-500">
                  Lowercase letters, digits, and hyphens only. Installed to{" "}
                  <span className="font-mono text-slate-400">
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
                        <label className="text-xs font-medium text-slate-300">
                          {field.label}
                          {!field.required && (
                            <span className="ml-1 text-slate-500">(optional)</span>
                          )}
                        </label>
                        {field.autoGeneratePassword && (
                          <button
                            type="button"
                            onClick={() =>
                              setParams((prev) => ({
                                ...prev,
                                [field.name]: generatePassword(16),
                              }))
                            }
                            className="inline-flex items-center gap-1 text-[11px] font-medium text-indigo-400 hover:text-indigo-300 cursor-pointer"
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
                          required={field.required}
                          value={params[field.name] ?? ""}
                          onChange={(e) =>
                            setParams((prev) => ({
                              ...prev,
                              [field.name]: e.target.value,
                            }))
                          }
                          placeholder={field.placeholder ?? field.defaultValue}
                          className={`w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none ${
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
                            className="absolute right-2.5 top-1/2 -translate-y-1/2 text-slate-400 hover:text-slate-200 cursor-pointer"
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

              <div className="flex items-center justify-end gap-2 border-t border-slate-800 pt-4">
                <button
                  type="button"
                  onClick={onClose}
                  className="rounded-lg border border-slate-700 px-4 py-2 text-sm font-medium text-slate-300 hover:bg-slate-800 cursor-pointer"
                >
                  Cancel
                </button>
                <button
                  type="submit"
                  className="inline-flex items-center gap-2 rounded-lg bg-indigo-600 px-4 py-2 text-sm font-medium text-white hover:bg-indigo-500 cursor-pointer"
                >
                  <Rocket className="h-4 w-4" />
                  Deploy Service
                </button>
              </div>
            </form>
          )}
        </div>
      </div>
    </div>
  );
}
