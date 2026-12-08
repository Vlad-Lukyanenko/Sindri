import { useCallback, useEffect, useState, type FormEvent } from "react";
import {
  X,
  UserPlus,
  Shield,
  RefreshCw,
  Copy,
  Check,
  Eye,
  EyeOff,
  Loader2,
  AlertTriangle,
  CheckCircle2,
  KeyRound,
  SlidersHorizontal,
  Video,
} from "lucide-react";
import { appsApi } from "../api";
import type {
  MatrixCallsStatus,
  MatrixConfig,
  MatrixUser,
  Server,
  WebApp,
} from "../types";

interface MatrixUsersModalProps {
  server: Server;
  app: WebApp;
  onClose: () => void;
  onUserCreated?: () => void;
}

interface CreatedInvite {
  matrixId: string;
  username: string;
  serverName: string;
  password: string;
  isAdmin: boolean;
}

const MATRIX_USERNAME_REGEX = /^[a-z0-9._=-]{1,64}$/;
// Readable alphabet excluding ambiguous characters (0, O, 1, l, I)
const READABLE_ALPHABET =
  "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

function generateReadablePassword(length = 16): string {
  const bytes = new Uint8Array(length);
  crypto.getRandomValues(bytes);
  let out = "";
  for (let i = 0; i < length; i++) {
    out += READABLE_ALPHABET[bytes[i] % READABLE_ALPHABET.length];
  }
  return out;
}

function buildElementXInviteText(invite: CreatedInvite): string {
  return [
    "App: Element X (iOS / Android)",
    '1. Tap "Sign in" -> "Change account provider"',
    `2. Server: ${invite.serverName}`,
    `3. Username: ${invite.username}`,
    `4. Password: ${invite.password}`,
    "5. Save your Recovery Key when prompted",
  ].join("\n");
}

export function MatrixUsersModal({
  server,
  app,
  onClose,
  onUserCreated,
}: MatrixUsersModalProps) {
  const [users, setUsers] = useState<MatrixUser[]>([]);
  const [serverName, setServerName] = useState<string>(app.domain?.trim() ?? "");
  const [config, setConfig] = useState<MatrixConfig>({
    searchAllUsers: false,
    disableFederation: false,
  });
  const [savingConfig, setSavingConfig] = useState(false);
  const [configError, setConfigError] = useState<string | null>(null);
  const [callsEnabled, setCallsEnabled] = useState(false);
  const [callsStatus, setCallsStatus] = useState<MatrixCallsStatus>("not_installed");
  const [savingCalls, setSavingCalls] = useState(false);
  const [callsPendingEnable, setCallsPendingEnable] = useState<boolean | null>(null);
  const [callsError, setCallsError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [username, setUsername] = useState("");
  const [password, setPassword] = useState(() => generateReadablePassword(16));
  const [showPassword, setShowPassword] = useState(true);
  const [isAdmin, setIsAdmin] = useState(false);
  const [creating, setCreating] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);

  const [createdInvite, setCreatedInvite] = useState<CreatedInvite | null>(null);
  const [copiedInvite, setCopiedInvite] = useState(false);
  const [copiedId, setCopiedId] = useState<string | null>(null);

  const fetchUsers = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const res = await appsApi.listMatrixUsers(server.id, app.id);
      setUsers(res.users);
      if (res.serverName) {
        setServerName(res.serverName);
      }
      if (res.config) {
        setConfig(res.config);
      }
      setCallsEnabled(Boolean(res.callsEnabled));
      setCallsStatus(res.callsStatus ?? "not_installed");
    } catch (err) {
      setLoadError(
        err instanceof Error ? err.message : "Failed to load Matrix settings."
      );
    } finally {
      setLoading(false);
    }
  }, [server.id, app.id]);

  useEffect(() => {
    void fetchUsers();
  }, [fetchUsers]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape" && !creating && !savingConfig && !savingCalls) {
        onClose();
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [creating, savingConfig, savingCalls, onClose]);

  const handleToggleCalls = async (nextEnabled: boolean) => {
    if (savingCalls || savingConfig || loading) return;

    setSavingCalls(true);
    setCallsPendingEnable(nextEnabled);
    setCallsError(null);
    try {
      const updated = await appsApi.updateMatrixCalls(
        server.id,
        nextEnabled,
        app.id
      );
      setCallsEnabled(updated.callsEnabled);
      setCallsStatus(updated.callsStatus);
      onUserCreated?.();
    } catch (err) {
      setCallsError(
        err instanceof Error
          ? err.message
          : nextEnabled
            ? "Failed to enable voice & video calls."
            : "Failed to disable voice & video calls."
      );
    } finally {
      setSavingCalls(false);
      setCallsPendingEnable(null);
    }
  };

  const handleToggleConfig = async (
    key: keyof MatrixConfig,
    nextValue: boolean
  ) => {
    if (savingConfig || loading) return;

    const nextConfig: MatrixConfig = {
      ...config,
      [key]: nextValue,
    };

    setSavingConfig(true);
    setConfigError(null);
    try {
      const updated = await appsApi.updateMatrixConfig(
        server.id,
        nextConfig,
        app.id
      );
      setConfig(updated);
      onUserCreated?.();
    } catch (err) {
      setConfigError(
        err instanceof Error
          ? err.message
          : "Failed to update Matrix configuration."
      );
    } finally {
      setSavingConfig(false);
    }
  };

  const normalizedUsername = username.trim().toLowerCase();
  const effectiveServerName = serverName || app.domain?.trim() || "your-server";
  const previewMatrixId = `@${normalizedUsername || "username"}:${effectiveServerName}`;
  const isUsernameInvalid =
    normalizedUsername.length > 0 && !MATRIX_USERNAME_REGEX.test(normalizedUsername);

  const handleCopyText = async (text: string, onSuccess: () => void) => {
    try {
      await navigator.clipboard.writeText(text);
      onSuccess();
    } catch {
      // Ignore clipboard permission errors
    }
  };

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setCreateError(null);

    if (!MATRIX_USERNAME_REGEX.test(normalizedUsername)) {
      setCreateError(
        "Username must be 1–64 characters using only lowercase letters, digits, and . _ = -."
      );
      return;
    }

    if (password.length < 8) {
      setCreateError("Password must be at least 8 characters long.");
      return;
    }

    setCreating(true);
    try {
      const created = await appsApi.createMatrixUser(
        server.id,
        {
          username: normalizedUsername,
          password,
          isAdmin,
        },
        app.id
      );

      const resolvedServer = created.serverName || effectiveServerName;
      setCreatedInvite({
        matrixId: created.matrixId,
        username: created.username,
        serverName: resolvedServer,
        password,
        isAdmin: created.isAdmin,
      });
      setCopiedInvite(false);
      setUsername("");
      setPassword(generateReadablePassword(16));
      setIsAdmin(false);
      onUserCreated?.();
      await fetchUsers();
    } catch (err) {
      setCreateError(
        err instanceof Error ? err.message : "Failed to create Matrix user."
      );
    } finally {
      setCreating(false);
    }
  };

  const activeUsers = users.filter((u) => !u.deactivated);
  const deactivatedUsers = users.filter((u) => u.deactivated);

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby="matrix-settings-modal-title"
      className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
      onClick={(e) => {
        if (e.target === e.currentTarget && !creating && !savingConfig && !savingCalls) {
          onClose();
        }
      }}
    >
      <div className="w-[calc(100%-1.5rem)] max-w-lg max-h-[90dvh] overflow-y-auto rounded-2xl border border-subtle bg-card shadow-2xl">
        {/* Header */}
        <div className="sticky top-0 z-10 flex items-center justify-between border-b border-subtle bg-card px-5 py-4">
          <div className="flex min-w-0 items-center gap-2.5">
            <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-accent/15 text-accent-text ring-1 ring-accent/30">
              <SlidersHorizontal className="h-4.5 w-4.5" />
            </div>
            <div className="min-w-0">
              <h2
                id="matrix-settings-modal-title"
                className="truncate text-sm font-semibold text-primary"
              >
                Matrix Settings — {app.name}
              </h2>
              <p className="truncate font-mono text-[11px] text-secondary">
                {effectiveServerName}
              </p>
            </div>
          </div>

          <button
            type="button"
            onClick={onClose}
            disabled={creating || savingConfig || savingCalls}
            aria-label="Close Matrix settings modal"
            className="rounded-lg p-1.5 text-secondary transition hover:bg-elevated hover:text-primary disabled:opacity-50 cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="space-y-5 p-5">
          {/* One-Click Element X Invite Card (shown after creation) */}
          {createdInvite && (
            <div className="space-y-3 rounded-xl border border-accent/40 bg-accent/10 p-4">
              <div className="flex items-start justify-between gap-2">
                <div className="flex items-center gap-2">
                  <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-400" />
                  <div>
                    <h3 className="text-xs font-semibold text-primary">
                      Account Created — Ready for Element X
                    </h3>
                    <p className="text-[11px] text-secondary">
                      Share these login instructions with the new user. The password is only shown once.
                    </p>
                  </div>
                </div>
                <button
                  type="button"
                  onClick={() => setCreatedInvite(null)}
                  aria-label="Dismiss invite card"
                  className="rounded p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
                >
                  <X className="h-3.5 w-3.5" />
                </button>
              </div>

              <div className="space-y-1.5 rounded-lg border border-subtle bg-card p-3 text-xs">
                <div className="flex items-center justify-between gap-2">
                  <span className="text-secondary">Matrix ID</span>
                  <code className="truncate font-mono text-primary">
                    {createdInvite.matrixId}
                  </code>
                </div>
                <div className="flex items-center justify-between gap-2">
                  <span className="text-secondary">Server</span>
                  <code className="truncate font-mono text-primary">
                    {createdInvite.serverName}
                  </code>
                </div>
                <div className="flex items-center justify-between gap-2">
                  <span className="text-secondary">Password</span>
                  <code className="truncate font-mono text-primary">
                    {createdInvite.password}
                  </code>
                </div>
              </div>

              <button
                type="button"
                onClick={() =>
                  void handleCopyText(buildElementXInviteText(createdInvite), () => {
                    setCopiedInvite(true);
                    setTimeout(() => setCopiedInvite(false), 2500);
                  })
                }
                className="inline-flex min-h-[38px] w-full items-center justify-center gap-2 rounded-lg bg-accent px-3.5 py-2 text-xs font-medium text-white transition hover:bg-accent-hover cursor-pointer"
              >
                {copiedInvite ? (
                  <>
                    <Check className="h-3.5 w-3.5" />
                    Copied Element X Login Info
                  </>
                ) : (
                  <>
                    <Copy className="h-3.5 w-3.5" />
                    Copy Element X Login Info
                  </>
                )}
              </button>
            </div>
          )}

          {/* Add New User Form */}
          <form
            onSubmit={handleSubmit}
            className="space-y-3.5 rounded-xl border border-subtle bg-elevated/50 p-4"
          >
            <div className="flex items-center gap-2">
              <UserPlus className="h-4 w-4 text-accent-text" />
              <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
                Add New User
              </h3>
            </div>

            {createError && (
              <div className="flex items-start gap-2 rounded-lg border border-rose-500/30 bg-rose-500/10 px-3 py-2 text-xs text-rose-400">
                <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0" />
                <span>{createError}</span>
              </div>
            )}

            <div className="space-y-1.5">
              <label
                htmlFor="matrix-username"
                className="block text-xs font-medium text-primary"
              >
                Username
              </label>
              <input
                id="matrix-username"
                type="text"
                autoComplete="off"
                autoCapitalize="none"
                spellCheck={false}
                value={username}
                onChange={(e) => {
                  setUsername(e.target.value.toLowerCase());
                  if (createError) setCreateError(null);
                }}
                placeholder="e.g. alice"
                disabled={creating}
                className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-base sm:text-sm text-primary placeholder:text-muted focus:border-accent focus:outline-none disabled:opacity-50"
              />
              <div className="flex flex-wrap items-center justify-between gap-1 text-[11px]">
                <span className="text-secondary">
                  Matrix ID:{" "}
                  <code className="rounded bg-card px-1.5 py-0.5 font-mono text-primary border border-subtle">
                    {previewMatrixId}
                  </code>
                </span>
                {isUsernameInvalid && (
                  <span className="text-rose-400">
                    Use a-z, 0-9, . _ = -
                  </span>
                )}
              </div>
            </div>

            <div className="space-y-1.5">
              <label
                htmlFor="matrix-password"
                className="block text-xs font-medium text-primary"
              >
                Password
              </label>
              <div className="flex items-center gap-2">
                <div className="relative flex-1">
                  <input
                    id="matrix-password"
                    type={showPassword ? "text" : "password"}
                    autoComplete="new-password"
                    value={password}
                    onChange={(e) => {
                      setPassword(e.target.value);
                      if (createError) setCreateError(null);
                    }}
                    placeholder="At least 8 characters"
                    disabled={creating}
                    className="w-full rounded-lg border border-strong bg-input py-2 pl-3 pr-9 font-mono text-base sm:text-sm text-primary placeholder:text-muted focus:border-accent focus:outline-none disabled:opacity-50"
                  />
                  <button
                    type="button"
                    onClick={() => setShowPassword((prev) => !prev)}
                    aria-label={showPassword ? "Hide password" : "Show password"}
                    className="absolute right-2 top-1/2 -translate-y-1/2 rounded p-1 text-secondary transition hover:text-primary cursor-pointer"
                  >
                    {showPassword ? (
                      <EyeOff className="h-3.5 w-3.5" />
                    ) : (
                      <Eye className="h-3.5 w-3.5" />
                    )}
                  </button>
                </div>
                <button
                  type="button"
                  disabled={creating}
                  onClick={() => setPassword(generateReadablePassword(16))}
                  title="Generate a new strong password"
                  className="inline-flex min-h-[38px] shrink-0 items-center gap-1.5 rounded-lg border border-strong bg-card px-3 py-2 text-xs font-medium text-primary transition hover:border-accent/50 hover:bg-card-hover disabled:opacity-50 cursor-pointer"
                >
                  <KeyRound className="h-3.5 w-3.5 text-accent-text" />
                  Regenerate
                </button>
              </div>
            </div>

            <label className="flex items-center justify-between gap-3 rounded-lg border border-subtle bg-card px-3 py-2.5 cursor-pointer">
              <div className="min-w-0">
                <span className="block text-xs font-medium text-primary">
                  Administrator
                </span>
                <span className="block text-[11px] text-secondary">
                  Grant Synapse server admin privileges (off by default)
                </span>
              </div>
              <input
                type="checkbox"
                checked={isAdmin}
                onChange={(e) => setIsAdmin(e.target.checked)}
                disabled={creating}
                className="h-4 w-4 rounded border-strong bg-input accent-accent cursor-pointer"
              />
            </label>

            <button
              type="submit"
              disabled={creating || !normalizedUsername || isUsernameInvalid || password.length < 8}
              className="inline-flex min-h-[38px] w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
            >
              {creating ? (
                <>
                  <Loader2 className="h-3.5 w-3.5 animate-spin" />
                  Creating User...
                </>
              ) : (
                <>
                  <UserPlus className="h-3.5 w-3.5" />
                  Create User
                </>
              )}
            </button>
          </form>

          {/* Server Discovery & Privacy */}
          <section className="space-y-3 rounded-xl border border-subtle bg-elevated/50 p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex items-center gap-2">
                <SlidersHorizontal className="h-4 w-4 shrink-0 text-accent-text" />
                <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
                  Server Discovery &amp; Privacy
                </h3>
              </div>
              {savingConfig && (
                <span className="inline-flex items-center gap-1.5 rounded-full bg-accent/15 px-2.5 py-0.5 text-[11px] font-medium text-accent-text ring-1 ring-accent/30">
                  <Loader2 className="h-3 w-3 animate-spin shrink-0" />
                  Applying settings &amp; restarting Synapse...
                </span>
              )}
            </div>

            {configError && (
              <div className="flex items-start gap-2 rounded-lg border border-strong bg-card px-3 py-2 text-xs text-primary">
                <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-accent-text" />
                <span className="min-w-0 break-words text-secondary">{configError}</span>
              </div>
            )}

            <div className="space-y-2">
              {/* Local User Directory Search */}
              <div className="flex min-h-[44px] items-start justify-between gap-3 rounded-lg border border-subtle bg-card px-3 py-2.5">
                <div className="min-w-0 flex-1 space-y-0.5">
                  <span
                    id="matrix-toggle-directory-label"
                    className="block text-xs font-medium text-primary"
                  >
                    Local User Directory Search
                  </span>
                  <span className="block text-[11px] leading-relaxed text-secondary">
                    Allow users to find each other by short username without typing the full domain
                  </span>
                </div>
                <button
                  type="button"
                  role="switch"
                  aria-checked={config.searchAllUsers}
                  aria-labelledby="matrix-toggle-directory-label"
                  disabled={loading || savingConfig}
                  onClick={() =>
                    void handleToggleConfig("searchAllUsers", !config.searchAllUsers)
                  }
                  className={`relative mt-0.5 inline-flex h-6 w-11 shrink-0 items-center rounded-full border transition-colors focus:outline-none focus:ring-2 focus:ring-accent/40 disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer ${
                    config.searchAllUsers
                      ? "border-accent bg-accent"
                      : "border-strong bg-elevated"
                  }`}
                >
                  <span
                    aria-hidden="true"
                    className={`inline-block h-4 w-4 rounded-full shadow-xs transition-transform ${
                      config.searchAllUsers
                        ? "translate-x-5.5 bg-white"
                        : "translate-x-1 bg-primary"
                    }`}
                  />
                </button>
              </div>

              {/* Private Server Mode (Disable Federation) */}
              <div className="flex min-h-[44px] items-start justify-between gap-3 rounded-lg border border-subtle bg-card px-3 py-2.5">
                <div className="min-w-0 flex-1 space-y-0.5">
                  <span
                    id="matrix-toggle-federation-label"
                    className="block text-xs font-medium text-primary"
                  >
                    Private Server Mode (Disable Federation)
                  </span>
                  <span className="block text-[11px] leading-relaxed text-secondary">
                    Restrict rooms to local users only and prevent external port 8448 invite timeouts
                  </span>
                </div>
                <button
                  type="button"
                  role="switch"
                  aria-checked={config.disableFederation}
                  aria-labelledby="matrix-toggle-federation-label"
                  disabled={loading || savingConfig}
                  onClick={() =>
                    void handleToggleConfig(
                      "disableFederation",
                      !config.disableFederation
                    )
                  }
                  className={`relative mt-0.5 inline-flex h-6 w-11 shrink-0 items-center rounded-full border transition-colors focus:outline-none focus:ring-2 focus:ring-accent/40 disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer ${
                    config.disableFederation
                      ? "border-accent bg-accent"
                      : "border-strong bg-elevated"
                  }`}
                >
                  <span
                    aria-hidden="true"
                    className={`inline-block h-4 w-4 rounded-full shadow-xs transition-transform ${
                      config.disableFederation
                        ? "translate-x-5.5 bg-white"
                        : "translate-x-1 bg-primary"
                    }`}
                  />
                </button>
              </div>
            </div>
          </section>

          {/* Voice & Video Calls (Element X / LiveKit) */}
          <section className="space-y-3 rounded-xl border border-subtle bg-elevated/50 p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex min-w-0 items-center gap-2">
                <Video className="h-4 w-4 shrink-0 text-accent-text" />
                <h3 className="truncate text-xs font-semibold uppercase tracking-wider text-secondary">
                  Voice &amp; Video Calls (Element X / LiveKit)
                </h3>
              </div>
              {callsEnabled && callsStatus === "running" ? (
                <span className="inline-flex shrink-0 items-center gap-1.5 rounded-full bg-accent/15 px-2.5 py-0.5 text-[11px] font-medium text-accent-text ring-1 ring-accent/30">
                  <span className="h-1.5 w-1.5 rounded-full bg-accent" aria-hidden="true" />
                  Enabled · LiveKit Active
                </span>
              ) : (
                <span className="inline-flex shrink-0 items-center rounded-full bg-card px-2.5 py-0.5 text-[11px] font-medium text-muted ring-1 ring-strong/60">
                  Disabled
                </span>
              )}
            </div>

            {callsError && (
              <div className="flex items-start gap-2 rounded-lg border border-strong bg-card px-3 py-2 text-xs text-primary">
                <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-accent-text" />
                <span className="min-w-0 break-words text-secondary">{callsError}</span>
              </div>
            )}

            <div className="space-y-3 rounded-lg border border-subtle bg-card p-3">
              <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
                <p className="min-w-0 flex-1 text-[11px] leading-relaxed text-secondary">
                  Deploys LiveKit &amp; MatrixRTC JWT service and configures Caddy{" "}
                  <code className="rounded border border-subtle bg-elevated px-1 py-0.5 font-mono text-[10px] text-primary">
                    .well-known
                  </code>{" "}
                  for native Element X audio/video calls.
                </p>

                <button
                  type="button"
                  disabled={loading || savingCalls || savingConfig}
                  onClick={() => void handleToggleCalls(!callsEnabled)}
                  className={
                    callsEnabled
                      ? "inline-flex min-h-[38px] w-full shrink-0 items-center justify-center gap-1.5 rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-primary transition hover:border-accent/50 hover:bg-card-hover disabled:cursor-not-allowed disabled:opacity-50 sm:w-auto cursor-pointer"
                      : "inline-flex min-h-[38px] w-full shrink-0 items-center justify-center gap-1.5 rounded-lg bg-accent px-3.5 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:cursor-not-allowed disabled:opacity-50 sm:w-auto cursor-pointer"
                  }
                >
                  {savingCalls ? (
                    <>
                      <Loader2 className="h-3.5 w-3.5 animate-spin shrink-0" />
                      {callsPendingEnable ? "Enabling..." : "Disabling..."}
                    </>
                  ) : callsEnabled ? (
                    "Disable"
                  ) : (
                    <>
                      <Video className="h-3.5 w-3.5 shrink-0" />
                      Enable Video Calls
                    </>
                  )}
                </button>
              </div>

              {savingCalls && (
                <div className="flex items-center gap-2 rounded-lg border border-accent/30 bg-accent/10 px-3 py-2 text-[11px] font-medium text-accent-text">
                  <Loader2 className="h-3.5 w-3.5 shrink-0 animate-spin" />
                  <span className="min-w-0 break-words">
                    {callsPendingEnable
                      ? "Deploying LiveKit & configuring Caddy..."
                      : "Stopping LiveKit stack & updating Caddy..."}
                  </span>
                </div>
              )}

              {callsEnabled && !savingCalls && (
                <p className="border-t border-subtle pt-2.5 text-[11px] leading-relaxed text-secondary">
                  Force-close and reopen Element X on each phone to reload call settings. If calls still appear disabled due to cached{" "}
                  <code className="rounded border border-subtle bg-elevated px-1 py-0.5 font-mono text-[10px] text-primary">
                    .well-known
                  </code>{" "}
                  discovery, verify your Recovery Key is saved, then sign out and sign in again.
                </p>
              )}
            </div>
          </section>

          {/* Existing Accounts List */}
          <div className="space-y-2.5">
            <div className="flex items-center justify-between gap-2">
              <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
                Existing Accounts ({activeUsers.length})
              </h3>
              <button
                type="button"
                disabled={loading}
                onClick={() => void fetchUsers()}
                className="inline-flex items-center gap-1 rounded-md border border-strong bg-elevated px-2 py-1 text-[11px] font-medium text-secondary transition hover:border-accent/50 hover:text-primary disabled:opacity-50 cursor-pointer"
              >
                <RefreshCw className={`h-3 w-3 text-accent-text ${loading ? "animate-spin" : ""}`} />
                Refresh
              </button>
            </div>

            {loadError ? (
              <div className="flex items-center justify-between gap-3 rounded-xl border border-rose-500/30 bg-rose-500/10 p-3 text-xs text-rose-400">
                <div className="flex items-start gap-2 min-w-0">
                  <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0" />
                  <span className="break-words">{loadError}</span>
                </div>
                <button
                  type="button"
                  onClick={() => void fetchUsers()}
                  className="shrink-0 rounded-md border border-rose-500/30 bg-card px-2.5 py-1 text-[11px] font-medium text-primary hover:bg-elevated cursor-pointer"
                >
                  Retry
                </button>
              </div>
            ) : loading ? (
              <div className="space-y-2">
                {[0, 1].map((idx) => (
                  <div
                    key={idx}
                    className="h-11 animate-pulse rounded-lg border border-subtle bg-elevated/50"
                  />
                ))}
              </div>
            ) : activeUsers.length === 0 && deactivatedUsers.length === 0 ? (
              <div className="rounded-xl border border-dashed border-subtle bg-elevated/30 px-4 py-6 text-center text-xs text-muted">
                No Matrix accounts found on this server yet.
              </div>
            ) : (
              <div className="divide-y divide-subtle overflow-hidden rounded-xl border border-subtle bg-elevated/40">
                {activeUsers.map((user) => (
                  <div
                    key={user.name}
                    className="flex items-center justify-between gap-2 px-3.5 py-2.5 text-xs"
                  >
                    <div className="flex min-w-0 items-center gap-2">
                      <code className="truncate font-mono text-xs text-primary">
                        {user.name}
                      </code>
                      {user.admin && (
                        <span className="inline-flex shrink-0 items-center gap-1 rounded-full bg-accent/15 px-2 py-0.5 text-[10px] font-medium text-accent-text ring-1 ring-accent/30">
                          <Shield className="h-2.5 w-2.5" />
                          Admin
                        </span>
                      )}
                    </div>
                    <button
                      type="button"
                      onClick={() =>
                        void handleCopyText(user.name, () => {
                          setCopiedId(user.name);
                          setTimeout(() => {
                            setCopiedId((prev) => (prev === user.name ? null : prev));
                          }, 1800);
                        })
                      }
                      title="Copy Matrix ID"
                      className="inline-flex shrink-0 items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
                    >
                      {copiedId === user.name ? (
                        <>
                          <Check className="h-3 w-3 text-accent-text" />
                          Copied
                        </>
                      ) : (
                        <>
                          <Copy className="h-3 w-3" />
                          Copy
                        </>
                      )}
                    </button>
                  </div>
                ))}

                {deactivatedUsers.map((user) => (
                  <div
                    key={user.name}
                    className="flex items-center justify-between gap-2 px-3.5 py-2.5 text-xs opacity-60"
                  >
                    <div className="flex min-w-0 items-center gap-2">
                      <code className="truncate font-mono text-xs text-secondary line-through">
                        {user.name}
                      </code>
                      <span className="inline-flex shrink-0 items-center rounded-full bg-card px-2 py-0.5 text-[10px] font-medium text-muted ring-1 ring-strong/60">
                        Deactivated
                      </span>
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
