import { useCallback, useEffect, useState, type FormEvent } from "react";
import {
  AlertTriangle,
  Check,
  CheckCircle2,
  Copy,
  Loader2,
  RefreshCw,
} from "lucide-react";
import { adminApi } from "../api";
import type { RegistrationMode, SystemSettings } from "../types";

const REGISTRATION_MODES: {
  value: RegistrationMode;
  label: string;
  description: string;
}[] = [
  {
    value: "Disabled",
    label: "Disabled",
    description: "No new accounts can be created. Existing users can still sign in.",
  },
  {
    value: "InviteOnly",
    label: "Invite Link Only",
    description: "Registration requires a valid invite link created by an admin.",
  },
  {
    value: "Public",
    label: "Public",
    description: "Anyone who can reach this panel can create an account.",
  },
];

export function AuthenticationSettingsSection({
  onManageUsers,
}: {
  onManageUsers?: () => void;
}) {
  const [loading, setLoading] = useState(false);
  const [loaded, setLoaded] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [registrationMode, setRegistrationMode] = useState<RegistrationMode>("Disabled");

  const [googleAuthEnabled, setGoogleAuthEnabled] = useState(false);
  const [googleClientId, setGoogleClientId] = useState("");
  const [adminEmails, setAdminEmails] = useState("");
  const [googleClientIdFromEnv, setGoogleClientIdFromEnv] = useState(false);
  const [adminEmailsFromEnv, setAdminEmailsFromEnv] = useState(false);
  const [hasGoogleClientSecret, setHasGoogleClientSecret] = useState(false);
  const [googleClientSecretFromEnv, setGoogleClientSecretFromEnv] = useState(false);
  const [googleClientSecret, setGoogleClientSecret] = useState("");
  const [clearGoogleClientSecret, setClearGoogleClientSecret] = useState(false);
  const [enforceTwoFactor, setEnforceTwoFactor] = useState(false);

  const [saving, setSaving] = useState(false);
  const [saveFeedback, setSaveFeedback] = useState<{
    type: "success" | "error";
    message: string;
  } | null>(null);
  const [copiedOrigin, setCopiedOrigin] = useState(false);

  const applySettingsToForm = useCallback((settings: SystemSettings) => {
    setRegistrationMode(
      settings.registrationMode ?? (settings.allowRegistration ? "Public" : "Disabled")
    );
    setGoogleAuthEnabled(settings.googleAuthEnabled);
    setGoogleClientId(settings.googleClientId ?? "");
    setAdminEmails(settings.adminEmails ?? "");
    setGoogleClientIdFromEnv(settings.googleClientIdFromEnv);
    setAdminEmailsFromEnv(settings.adminEmailsFromEnv);
    setHasGoogleClientSecret(settings.hasGoogleClientSecret ?? false);
    setGoogleClientSecretFromEnv(settings.googleClientSecretFromEnv ?? false);
    setGoogleClientSecret("");
    setClearGoogleClientSecret(false);
    setEnforceTwoFactor(settings.enforceTwoFactor ?? false);
  }, []);

  const loadSettings = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const settings = await adminApi.getSettings();
      applySettingsToForm(settings);
      setLoaded(true);
    } catch (err) {
      setLoadError(
        err instanceof Error
          ? err.message
          : "Failed to load authentication settings."
      );
    } finally {
      setLoading(false);
    }
  }, [applySettingsToForm]);

  useEffect(() => {
    void loadSettings();
  }, [loadSettings]);

  const handleCopyOrigin = async () => {
    try {
      await navigator.clipboard.writeText(window.location.origin);
      setCopiedOrigin(true);
      window.setTimeout(() => setCopiedOrigin(false), 1500);
    } catch {
      // Clipboard access can be blocked outside secure contexts; no-op.
    }
  };

  const handleSave = async (e: FormEvent) => {
    e.preventDefault();
    setSaveFeedback(null);

    const trimmedClientId = googleClientId.trim();
    if (googleAuthEnabled && !trimmedClientId) {
      setSaveFeedback({
        type: "error",
        message:
          "Google OAuth Client ID is required when Google Sign-In is enabled.",
      });
      return;
    }

    setSaving(true);
    try {
      const updated = await adminApi.updateSettings({
        registrationMode,
        googleAuthEnabled,
        googleClientId: trimmedClientId || null,
        adminEmails: adminEmails.trim() || null,
        googleClientSecret: clearGoogleClientSecret ? undefined : googleClientSecret.trim() || undefined,
        clearGoogleClientSecret,
        enforceTwoFactor,
      });
      applySettingsToForm(updated);
      setSaveFeedback({
        type: "success",
        message: "Authentication & access settings saved.",
      });
    } catch (err) {
      setSaveFeedback({
        type: "error",
        message:
          err instanceof Error ? err.message : "Failed to save settings.",
      });
    } finally {
      setSaving(false);
    }
  };

  if (loading && !loaded) {
    return (
      <div className="flex items-center justify-center py-12 text-xs text-secondary">
        <Loader2 className="mr-2 h-4 w-4 animate-spin text-accent-text" />
        Loading authentication settings...
      </div>
    );
  }

  if (loadError) {
    return (
      <div className="space-y-3 rounded-xl border border-danger/30 bg-danger/10 p-4 text-xs text-danger">
        <div className="flex items-center gap-2 font-medium">
          <AlertTriangle className="h-4 w-4 shrink-0" />
          <span>{loadError}</span>
        </div>
        <button
          type="button"
          onClick={() => void loadSettings()}
          className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary hover:bg-card-hover cursor-pointer"
        >
          <RefreshCw className="h-3.5 w-3.5" />
          Retry
        </button>
      </div>
    );
  }

  return (
    <form onSubmit={(e) => void handleSave(e)} className="space-y-4">
      {/* Registration mode */}
      <div className="space-y-2 rounded-xl border border-subtle bg-app/50 p-3.5">
        <h4 className="text-xs font-semibold uppercase tracking-wider text-muted">
          User registration
        </h4>
        <div role="radiogroup" aria-label="Registration mode" className="grid gap-2 sm:grid-cols-3">
          {REGISTRATION_MODES.map((mode) => {
            const active = registrationMode === mode.value;
            return (
              <button
                key={mode.value}
                type="button"
                role="radio"
                aria-checked={active}
                onClick={() => {
                  setRegistrationMode(mode.value);
                  setSaveFeedback(null);
                }}
                className={`rounded-lg border p-3 text-left transition cursor-pointer ${
                  active
                    ? "border-accent bg-accent/10"
                    : "border-subtle bg-elevated/40 hover:bg-elevated"
                }`}
              >
                <span className="block text-xs font-semibold text-primary">{mode.label}</span>
                <span className="mt-1 block text-[11px] leading-relaxed text-secondary">
                  {mode.description}
                </span>
              </button>
            );
          })}
        </div>
      </div>

      {/* Enforce Two-Factor Authentication */}
      <div
        className={`flex items-start justify-between gap-4 rounded-xl border p-3.5 transition ${
          enforceTwoFactor
            ? "border-accent/40 bg-accent/10"
            : "border-subtle bg-app/50"
        }`}
      >
        <div className="min-w-0 space-y-1">
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-xs font-semibold text-primary">
              Require Two-Factor Authentication (2FA)
            </span>
            <span
              className={`rounded-full px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide ${
                enforceTwoFactor
                  ? "bg-success/15 text-success ring-1 ring-success/30"
                  : "bg-elevated text-muted ring-1 ring-subtle"
              }`}
            >
              {enforceTwoFactor ? "Enforced" : "Optional"}
            </span>
          </div>
          <p className="text-xs leading-relaxed text-secondary">
            Require all accounts to set up TOTP two-factor authentication in Settings → Security.
          </p>
        </div>

        <button
          type="button"
          role="switch"
          aria-checked={enforceTwoFactor}
          aria-label="Require Two-Factor Authentication"
          onClick={() => {
            setEnforceTwoFactor((prev) => !prev);
            setSaveFeedback(null);
          }}
          className={`relative mt-0.5 inline-flex h-6 w-11 shrink-0 items-center rounded-full border transition cursor-pointer ${
            enforceTwoFactor
              ? "border-accent bg-accent"
              : "border-strong bg-elevated"
          }`}
        >
          <span
            className={`inline-block h-4 w-4 rounded-full shadow-xs transition-transform ${
              enforceTwoFactor
                ? "translate-x-[23px] bg-white"
                : "translate-x-[3px] bg-secondary"
            }`}
          />
        </button>
      </div>

      {/* Master switch */}
      <div
        className={`flex items-start justify-between gap-4 rounded-xl border p-3.5 transition ${
          googleAuthEnabled
            ? "border-accent/40 bg-accent/10"
            : "border-subtle bg-app/50"
        }`}
      >
        <div className="min-w-0 space-y-1">
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-xs font-semibold text-primary">
              Enable Google Sign-In
            </span>
            <span
              className={`rounded-full px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide ${
                googleAuthEnabled
                  ? "bg-success/15 text-success ring-1 ring-success/30"
                  : "bg-elevated text-muted ring-1 ring-subtle"
              }`}
            >
              {googleAuthEnabled ? "Enabled" : "Disabled"}
            </span>
          </div>
          <p className="text-xs leading-relaxed text-secondary">
            Allow signing in with a Google account. Off by default; requires a
            valid OAuth Client ID below.
          </p>
        </div>

        <button
          type="button"
          role="switch"
          aria-checked={googleAuthEnabled}
          aria-label="Enable Google Sign-In"
          onClick={() => {
            setGoogleAuthEnabled((prev) => !prev);
            setSaveFeedback(null);
          }}
          className={`relative mt-0.5 inline-flex h-6 w-11 shrink-0 items-center rounded-full border transition cursor-pointer ${
            googleAuthEnabled
              ? "border-accent bg-accent"
              : "border-strong bg-elevated"
          }`}
        >
          <span
            className={`inline-block h-4 w-4 rounded-full shadow-xs transition-transform ${
              googleAuthEnabled
                ? "translate-x-[23px] bg-white"
                : "translate-x-[3px] bg-secondary"
            }`}
          />
        </button>
      </div>

      {/* Google OAuth Client ID */}
      <div className="space-y-3 rounded-xl border border-subtle bg-app/40 p-4">
        <div className="flex items-center justify-between gap-2">
          <h4 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Google OAuth Client ID
          </h4>
          {googleClientIdFromEnv && (
            <span className="inline-flex items-center gap-1 rounded-full border border-subtle bg-elevated px-2 py-0.5 text-[10px] font-medium text-muted">
              Inherited from .env
            </span>
          )}
        </div>

        <input
          type="text"
          name="google_client_id"
          autoComplete="off"
          data-1p-ignore="true"
          data-lpignore="true"
          value={googleClientId}
          onChange={(e) => {
            setGoogleClientId(e.target.value);
            setSaveFeedback(null);
          }}
          placeholder="1234567890-abc.apps.googleusercontent.com"
          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
        />

        <div className="flex flex-wrap items-center justify-between gap-2">
          <p className="text-[11px] leading-relaxed text-muted">
            Add{" "}
            <code className="rounded bg-elevated px-1 py-0.5 font-mono text-[10px] text-primary">
              {window.location.origin}
            </code>{" "}
            to <em>Authorized JavaScript origins</em> in Google Cloud Console.
          </p>
          <button
            type="button"
            onClick={() => void handleCopyOrigin()}
            className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-[11px] font-medium text-primary transition hover:bg-card-hover cursor-pointer"
          >
            {copiedOrigin ? (
              <Check className="h-3.5 w-3.5 text-success" />
            ) : (
              <Copy className="h-3.5 w-3.5 text-accent-text" />
            )}
            <span>{copiedOrigin ? "Copied" : "Copy origin"}</span>
          </button>
        </div>
      </div>

      {/* Google OAuth Client Secret (for backup Drive access) */}
      <div className="space-y-3 rounded-xl border border-subtle bg-app/40 p-4">
        <div className="flex items-center justify-between gap-2">
          <h4 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Google OAuth Client Secret
          </h4>
          {(hasGoogleClientSecret || googleClientSecretFromEnv) && !clearGoogleClientSecret && (
            <span className="inline-flex items-center gap-1 rounded-full bg-success/15 px-2 py-0.5 text-[10px] font-medium text-success ring-1 ring-success/30">
              <Check className="h-3 w-3" /> Secret Saved
            </span>
          )}
          {googleClientSecretFromEnv && (
            <span className="rounded-full border border-subtle bg-elevated px-2 py-0.5 text-[10px] font-medium text-muted">
              Inherited from .env
            </span>
          )}
        </div>

        <input
          type="password"
          name="google_client_secret"
          autoComplete="new-password"
          data-1p-ignore="true"
          data-lpignore="true"
          value={googleClientSecret}
          disabled={clearGoogleClientSecret}
          onChange={(e) => {
            setGoogleClientSecret(e.target.value);
            setSaveFeedback(null);
          }}
          placeholder={hasGoogleClientSecret && !clearGoogleClientSecret ? "•••••••• (keep saved)" : "GOCSPX-••••••••••••••••••••"}
          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-50"
        />

        <div className="flex flex-wrap items-center justify-between gap-2">
          <label className="inline-flex items-center gap-1.5 text-[11px] text-secondary cursor-pointer">
            <input
              type="checkbox"
              checked={clearGoogleClientSecret}
              onChange={(e) => {
                setClearGoogleClientSecret(e.target.checked);
                setSaveFeedback(null);
              }}
              className="rounded border-strong bg-input"
            />
            Remove saved secret
          </label>
          <p className="text-[11px] leading-relaxed text-muted">
            Used for Google Drive backup authorization (drive.file only).
          </p>
        </div>
      </div>

      {/* Administrator Emails */}
      <div className="rounded-xl border border-subtle bg-app/40 p-4">
        <div className="mb-1 flex items-center justify-between gap-2">
          <label
            htmlFor="admin-emails"
            className="text-xs font-semibold uppercase tracking-wider text-muted"
          >
            Administrator Emails
          </label>
          {adminEmailsFromEnv && (
            <span className="inline-flex items-center gap-1 rounded-full border border-subtle bg-elevated px-2 py-0.5 text-[10px] font-medium text-muted">
              Inherited from .env
            </span>
          )}
        </div>
        <input
          id="admin-emails"
          type="text"
          name="admin_emails"
          autoComplete="off"
          data-1p-ignore="true"
          data-lpignore="true"
          value={adminEmails}
          onChange={(e) => {
            setAdminEmails(e.target.value);
            setSaveFeedback(null);
          }}
          placeholder="admin@example.com, owner@example.com"
          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
        />
        <p className="mt-1.5 text-[11px] leading-relaxed text-muted">
          Accounts with these addresses are granted the{" "}
          <span className="font-medium text-secondary">Admin</span> role
          automatically. All other users register with the{" "}
          <span className="font-medium text-secondary">User</span> role and can
          only see their own VMs. Comma-separated.
        </p>
      </div>

      {onManageUsers && (
        <button
          type="button"
          onClick={onManageUsers}
          className="text-xs font-medium text-accent-text hover:underline cursor-pointer"
        >
          Manage users &amp; invite links →
        </button>
      )}

      {saveFeedback && (
        <div
          className={`flex items-center gap-2 rounded-lg border px-3 py-2 text-xs ${
            saveFeedback.type === "success"
              ? "border-success/30 bg-success/10 text-success"
              : "border-danger/30 bg-danger/10 text-danger"
          }`}
        >
          {saveFeedback.type === "success" ? (
            <CheckCircle2 className="h-3.5 w-3.5 shrink-0" />
          ) : (
            <AlertTriangle className="h-3.5 w-3.5 shrink-0" />
          )}
          <span className="break-words">{saveFeedback.message}</span>
        </div>
      )}

      <div className="flex items-center justify-end">
        <button
          type="submit"
          disabled={saving}
          className="inline-flex items-center gap-2 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
        >
          {saving && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
          <span>{saving ? "Saving..." : "Save Settings"}</span>
        </button>
      </div>
    </form>
  );
}
