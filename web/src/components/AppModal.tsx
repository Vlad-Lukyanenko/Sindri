import { useEffect, useState, type FormEvent } from "react";
import { X, GitBranch, Globe, Lock, Loader2, Rocket, Save } from "lucide-react";
import { appsApi } from "../api";
import type {
  CreateWebAppRequest,
  Server,
  UpdateWebAppRequest,
  WebApp,
} from "../types";

interface AppModalProps {
  server: Server;
  editingApp?: WebApp | null;
  onClose: () => void;
  onCreated: (app: WebApp, deployNow: boolean) => void;
  onUpdated: (app: WebApp) => void;
}

const APP_NAME_REGEX = /^[a-z0-9-]+$/;

export function AppModal({
  server,
  editingApp,
  onClose,
  onCreated,
  onUpdated,
}: AppModalProps) {
  const isEdit = Boolean(editingApp);

  const [loadingDetail, setLoadingDetail] = useState(isEdit);
  const [name, setName] = useState(editingApp?.name ?? "");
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
  const [hostPort, setHostPort] = useState(
    editingApp?.hostPort ? String(editingApp.hostPort) : ""
  );
  const [envVars, setEnvVars] = useState("");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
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
        setInternalPort(String(detail.internalPort));
        setDomain(detail.domain ?? "");
        setHostPort(detail.hostPort ? String(detail.hostPort) : "");
        setEnvVars(detail.envVars);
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
  }, [editingApp, server.id]);

  const submitForm = async (deployNow: boolean) => {
    setError(null);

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

    const trimmedDomain = domain.trim().toLowerCase();
    let parsedHostPort: number | null = null;
    if (!trimmedDomain && hostPort.trim()) {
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
      if (isEdit && editingApp) {
        const payload: UpdateWebAppRequest = {
          repoUrl: repoUrl.trim(),
          branch: branch.trim() || "main",
          gitToken: clearGitToken ? undefined : gitToken.trim() || undefined,
          clearGitToken,
          dockerfilePath: dockerfilePath.trim() || "Dockerfile",
          internalPort: parsedInternalPort,
          domain: trimmedDomain || undefined,
          hostPort: trimmedDomain ? null : parsedHostPort,
          envVars,
        };
        const updated = await appsApi.update(server.id, editingApp.id, payload);
        onUpdated(updated);
      } else {
        const payload: CreateWebAppRequest = {
          name: trimmedName,
          repoUrl: repoUrl.trim(),
          branch: branch.trim() || "main",
          gitToken: gitToken.trim() || undefined,
          dockerfilePath: dockerfilePath.trim() || "Dockerfile",
          internalPort: parsedInternalPort,
          domain: trimmedDomain || undefined,
          hostPort: trimmedDomain ? null : parsedHostPort,
          envVars: envVars || undefined,
        };
        const created = await appsApi.create(server.id, payload);
        onCreated(created, deployNow);
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to save application.");
    } finally {
      setSaving(false);
    }
  };

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    void submitForm(!isEdit);
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs">
      <div className="flex max-h-[90vh] w-full max-w-2xl flex-col overflow-hidden rounded-xl border border-slate-800 bg-slate-900 shadow-2xl">
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4">
          <div className="flex items-center gap-2">
            <GitBranch className="h-4 w-4 text-indigo-400" />
            <div>
              <h2 className="text-base font-semibold text-slate-100">
                {isEdit ? `App Settings — ${editingApp?.name}` : "Deploy Git Application"}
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
          {loadingDetail ? (
            <div className="flex items-center justify-center gap-2 py-12 text-sm text-slate-400">
              <Loader2 className="h-4 w-4 animate-spin text-indigo-400" />
              Loading application settings &amp; .env...
            </div>
          ) : (
            <form id="app-form" onSubmit={handleSubmit} className="space-y-4">
              {error && (
                <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-3 py-2 text-xs text-rose-300">
                  {error}
                </div>
              )}

              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                <div>
                  <label className="mb-1 block text-xs font-medium text-slate-300">
                    App Name
                  </label>
                  <input
                    type="text"
                    required
                    disabled={isEdit}
                    value={name}
                    onChange={(e) => setName(e.target.value.toLowerCase())}
                    placeholder="my-web-api"
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none disabled:opacity-60"
                  />
                </div>
                <div>
                  <label className="mb-1 block text-xs font-medium text-slate-300">
                    Branch
                  </label>
                  <input
                    type="text"
                    required
                    value={branch}
                    onChange={(e) => setBranch(e.target.value)}
                    placeholder="main"
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
                  />
                </div>
              </div>

              <div>
                <label className="mb-1 block text-xs font-medium text-slate-300">
                  Git Repository URL (HTTPS)
                </label>
                <input
                  type="url"
                  required
                  value={repoUrl}
                  onChange={(e) => setRepoUrl(e.target.value)}
                  placeholder="https://github.com/user/repo.git"
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
                />
              </div>

              <div>
                <label className="mb-1 flex items-center gap-1.5 text-xs font-medium text-slate-300">
                  <Lock className="h-3.5 w-3.5 text-slate-400" />
                  Git Access Token (optional, for private repos)
                </label>
                <input
                  type="password"
                  disabled={clearGitToken}
                  value={gitToken}
                  onChange={(e) => setGitToken(e.target.value)}
                  placeholder={
                    isEdit && editingApp?.hasGitToken
                      ? "•••••••• (leave blank to keep existing token)"
                      : "ghp_... or GitLab PAT"
                  }
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none disabled:opacity-50"
                />
                {isEdit && editingApp?.hasGitToken && (
                  <label className="mt-1.5 inline-flex items-center gap-2 text-xs text-slate-400 cursor-pointer">
                    <input
                      type="checkbox"
                      checked={clearGitToken}
                      onChange={(e) => setClearGitToken(e.target.checked)}
                      className="rounded border-slate-700 bg-slate-950"
                    />
                    Remove saved Git token
                  </label>
                )}
              </div>

              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                <div>
                  <label className="mb-1 block text-xs font-medium text-slate-300">
                    Dockerfile Path
                  </label>
                  <input
                    type="text"
                    required
                    value={dockerfilePath}
                    onChange={(e) => setDockerfilePath(e.target.value)}
                    placeholder="Dockerfile"
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
                  />
                </div>
                <div>
                  <label className="mb-1 block text-xs font-medium text-slate-300">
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
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
                  />
                </div>
              </div>

              <div className="rounded-lg border border-slate-800 bg-slate-950/60 p-3.5 space-y-3">
                <div>
                  <label className="mb-1 flex items-center gap-1.5 text-xs font-medium text-slate-300">
                    <Globe className="h-3.5 w-3.5 text-emerald-400" />
                    Custom Domain (Auto-HTTPS via Caddy)
                  </label>
                  <input
                    type="text"
                    value={domain}
                    onChange={(e) => setDomain(e.target.value)}
                    placeholder="app.example.com (leave empty to expose a host port)"
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
                  />
                  <p className="mt-1.5 text-[11px] text-slate-400">
                    Point your domain&apos;s A-record to{" "}
                    <span className="font-mono text-slate-200">{server.host}</span> for
                    automatic Let&apos;s Encrypt SSL.
                    {!server.caddyEnabled && domain.trim() && (
                      <span className="ml-1 text-amber-300">
                        Remember to click &ldquo;Enable Auto-HTTPS&rdquo; in the server header.
                      </span>
                    )}
                  </p>
                </div>

                {!domain.trim() && (
                  <div>
                    <label className="mb-1 block text-xs font-medium text-slate-300">
                      Fallback Host Port (optional)
                    </label>
                    <input
                      type="number"
                      min={1}
                      max={65535}
                      value={hostPort}
                      onChange={(e) => setHostPort(e.target.value)}
                      placeholder="e.g. 8080"
                      className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
                    />
                  </div>
                )}
              </div>

              <div>
                <label className="mb-1 block text-xs font-medium text-slate-300">
                  Environment Variables (`.env`)
                </label>
                <textarea
                  rows={6}
                  value={envVars}
                  onChange={(e) => setEnvVars(e.target.value)}
                  placeholder={"ASPNETCORE_ENVIRONMENT=Production\nConnectionStrings__Default=Host=pg-main;Port=5432;..."}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-xs text-slate-100 placeholder-slate-600 focus:border-indigo-500 focus:outline-none"
                />
                <p className="mt-1 text-[11px] text-slate-500">
                  Encrypted at rest in SQLite and written to the VM as <span className="font-mono">.env</span> (chmod 600).
                </p>
              </div>
            </form>
          )}
        </div>

        <div className="flex items-center justify-end gap-2 border-t border-slate-800 px-5 py-3.5">
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg border border-slate-700 px-4 py-2 text-xs font-medium text-slate-300 hover:bg-slate-800 cursor-pointer"
          >
            Cancel
          </button>

          {!isEdit && (
            <button
              type="button"
              disabled={saving || loadingDetail}
              onClick={() => void submitForm(false)}
              className="inline-flex items-center gap-1.5 rounded-lg border border-slate-700 bg-slate-800 px-3.5 py-2 text-xs font-medium text-slate-200 hover:bg-slate-700 disabled:opacity-50 cursor-pointer"
            >
              <Save className="h-3.5 w-3.5" />
              Save Only
            </button>
          )}

          <button
            type="submit"
            form="app-form"
            disabled={saving || loadingDetail}
            className="inline-flex items-center gap-1.5 rounded-lg bg-indigo-600 px-4 py-2 text-xs font-medium text-white hover:bg-indigo-500 disabled:opacity-50 cursor-pointer"
          >
            {isEdit ? <Save className="h-3.5 w-3.5" /> : <Rocket className="h-3.5 w-3.5" />}
            {saving ? "Saving..." : isEdit ? "Save Changes" : "Save & Deploy"}
          </button>
        </div>
      </div>
    </div>
  );
}
