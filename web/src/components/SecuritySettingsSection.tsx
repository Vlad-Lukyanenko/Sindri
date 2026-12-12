import { useCallback, useEffect, useMemo, useState, type FormEvent } from "react";
import {
  AlertTriangle,
  Check,
  CheckCircle2,
  Copy,
  Download,
  KeyRound,
  Loader2,
  RefreshCw,
  ShieldAlert,
  ShieldCheck,
  ShieldOff,
  X,
} from "lucide-react";
import { authApi } from "../api";
import type { AuthMe } from "../types";
import { generateQrMatrix, qrMatrixToSvgPath } from "../utils/qrCode";

interface SecuritySettingsSectionProps {
  onTwoFactorChanged?: () => void;
}

export function SecuritySettingsSection({
  onTwoFactorChanged,
}: SecuritySettingsSectionProps) {
  const [me, setMe] = useState<AuthMe | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<{
    type: "success" | "error";
    message: string;
  } | null>(null);

  // Enable 2FA 3-step modal state
  const [setupModalOpen, setSetupModalOpen] = useState(false);
  const [setupStep, setSetupStep] = useState<1 | 2 | 3>(1);
  const [setupLoading, setSetupLoading] = useState(false);
  const [setupSecret, setSetupSecret] = useState("");
  const [setupUri, setSetupUri] = useState("");
  const [copiedSecret, setCopiedSecret] = useState(false);
  const [confirmCode, setConfirmCode] = useState("");
  const [confirming, setConfirming] = useState(false);
  const [setupError, setSetupError] = useState<string | null>(null);
  const [recoveryCodes, setRecoveryCodes] = useState<string[]>([]);
  const [savedConfirmed, setSavedConfirmed] = useState(false);
  const [copiedCodes, setCopiedCodes] = useState(false);

  // Regenerate recovery codes modal state
  const [regenModalOpen, setRegenModalOpen] = useState(false);
  const [regenCode, setRegenCode] = useState("");
  const [regenSubmitting, setRegenSubmitting] = useState(false);
  const [regenError, setRegenError] = useState<string | null>(null);
  const [regenCodesResult, setRegenCodesResult] = useState<string[] | null>(null);
  const [regenSavedConfirmed, setRegenSavedConfirmed] = useState(false);
  const [copiedRegenCodes, setCopiedRegenCodes] = useState(false);

  // Disable 2FA modal state
  const [disableModalOpen, setDisableModalOpen] = useState(false);
  const [disablePassword, setDisablePassword] = useState("");
  const [disableCode, setDisableCode] = useState("");
  const [disableUseRecovery, setDisableUseRecovery] = useState(false);
  const [disabling, setDisabling] = useState(false);
  const [disableError, setDisableError] = useState<string | null>(null);

  const loadMe = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const data = await authApi.me();
      setMe(data);
    } catch (err) {
      setLoadError(
        err instanceof Error ? err.message : "Failed to load account security status."
      );
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadMe();
  }, [loadMe]);

  const qrData = useMemo(() => {
    if (!setupUri) return null;
    try {
      const matrix = generateQrMatrix(setupUri);
      return {
        size: matrix.length,
        path: qrMatrixToSvgPath(matrix),
      };
    } catch {
      return null;
    }
  }, [setupUri]);

  const startEnableFlow = async () => {
    setFeedback(null);
    setSetupError(null);
    setSetupLoading(true);
    setSetupStep(1);
    setConfirmCode("");
    setRecoveryCodes([]);
    setSavedConfirmed(false);
    setCopiedSecret(false);
    setCopiedCodes(false);
    setSetupModalOpen(true);

    try {
      const res = await authApi.setupTwoFactor();
      setSetupSecret(res.secret);
      setSetupUri(res.otpauthUri);
    } catch (err) {
      setSetupError(
        err instanceof Error ? err.message : "Failed to initialize two-factor setup."
      );
    } finally {
      setSetupLoading(false);
    }
  };

  const handleConfirmSetup = async (e: FormEvent) => {
    e.preventDefault();
    const cleaned = confirmCode.replace(/\D/g, "");
    if (cleaned.length !== 6) {
      setSetupError("Enter the 6-digit code from your authenticator app.");
      return;
    }

    setSetupError(null);
    setConfirming(true);
    try {
      const res = await authApi.confirmTwoFactor(cleaned);
      setRecoveryCodes(res.recoveryCodes);
      setSetupStep(3);
      await loadMe();
      onTwoFactorChanged?.();
    } catch (err) {
      setSetupError(
        err instanceof Error ? err.message : "Invalid verification code."
      );
    } finally {
      setConfirming(false);
    }
  };

  const handleCopySecret = async () => {
    if (!setupSecret) return;
    try {
      await navigator.clipboard.writeText(setupSecret);
      setCopiedSecret(true);
      window.setTimeout(() => setCopiedSecret(false), 1500);
    } catch {
      // Clipboard may be restricted outside secure contexts.
    }
  };

  const handleCopyCodes = async (codes: string[], setCopied: (v: boolean) => void) => {
    try {
      await navigator.clipboard.writeText(codes.join("\n"));
      setCopied(true);
      window.setTimeout(() => setCopied(false), 1500);
    } catch {
      // Clipboard may be restricted outside secure contexts.
    }
  };

  const handleDownloadCodes = (codes: string[]) => {
    const content = [
      "SindriLab Two-Factor Authentication Recovery Codes",
      `Account: ${me?.email ?? ""}`,
      `Generated: ${new Date().toISOString()}`,
      "",
      "Each code can only be used once. Store them in a safe place.",
      "",
      ...codes,
      "",
    ].join("\n");

    const blob = new Blob([content], { type: "text/plain;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = "sindrilab-recovery-codes.txt";
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  };

  const handleRegenerateCodes = async (e: FormEvent) => {
    e.preventDefault();
    const cleaned = regenCode.replace(/\D/g, "");
    if (cleaned.length !== 6) {
      setRegenError("Enter a valid 6-digit code from your authenticator app.");
      return;
    }

    setRegenError(null);
    setRegenSubmitting(true);
    try {
      const res = await authApi.regenerateRecoveryCodes(cleaned);
      setRegenCodesResult(res.recoveryCodes);
      setRegenSavedConfirmed(false);
      await loadMe();
    } catch (err) {
      setRegenError(
        err instanceof Error ? err.message : "Failed to regenerate recovery codes."
      );
    } finally {
      setRegenSubmitting(false);
    }
  };

  const handleDisableTwoFactor = async (e: FormEvent) => {
    e.preventDefault();
    setDisableError(null);
    setDisabling(true);
    try {
      await authApi.disableTwoFactor(
        me?.hasPassword ? disablePassword : null,
        disableCode.trim(),
        disableUseRecovery
      );
      setDisableModalOpen(false);
      setDisablePassword("");
      setDisableCode("");
      setFeedback({
        type: "success",
        message: "Two-factor authentication has been disabled.",
      });
      await loadMe();
      onTwoFactorChanged?.();
    } catch (err) {
      setDisableError(
        err instanceof Error ? err.message : "Failed to disable two-factor authentication."
      );
    } finally {
      setDisabling(false);
    }
  };

  if (loading && !me) {
    return (
      <div className="flex items-center justify-center py-12 text-xs text-secondary">
        <Loader2 className="mr-2 h-4 w-4 animate-spin text-accent-text" />
        Loading security settings...
      </div>
    );
  }

  if (loadError || !me) {
    return (
      <div className="space-y-3 rounded-xl border border-danger/30 bg-danger/10 p-4 text-xs text-danger">
        <div className="flex items-center gap-2 font-medium">
          <AlertTriangle className="h-4 w-4 shrink-0" />
          <span>{loadError ?? "Unable to load security settings."}</span>
        </div>
        <button
          type="button"
          onClick={() => void loadMe()}
          className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary hover:bg-card-hover cursor-pointer"
        >
          <RefreshCw className="h-3.5 w-3.5" />
          Retry
        </button>
      </div>
    );
  }

  const lowRecoveryCodes = me.isTwoFactorEnabled && me.remainingRecoveryCodes <= 2;

  return (
    <div className="space-y-4">
      {me.enforceTwoFactor && !me.isTwoFactorEnabled && (
        <div className="flex items-start gap-2.5 rounded-xl border border-warning/30 bg-warning/10 p-3.5 text-xs text-warning">
          <ShieldAlert className="mt-0.5 h-4 w-4 shrink-0" />
          <div>
            <p className="font-semibold">Two-factor authentication is required</p>
            <p className="mt-0.5 text-secondary">
              Your administrator requires all accounts to enable TOTP two-factor authentication.
            </p>
          </div>
        </div>
      )}

      {feedback && (
        <div
          className={`flex items-center gap-2 rounded-lg border px-3 py-2 text-xs ${
            feedback.type === "success"
              ? "border-success/30 bg-success/10 text-success"
              : "border-danger/30 bg-danger/10 text-danger"
          }`}
        >
          {feedback.type === "success" ? (
            <CheckCircle2 className="h-3.5 w-3.5 shrink-0" />
          ) : (
            <AlertTriangle className="h-3.5 w-3.5 shrink-0" />
          )}
          <span>{feedback.message}</span>
        </div>
      )}

      {/* 2FA Status Card */}
      <div className="rounded-xl border border-subtle bg-app/50 p-4">
        <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
          <div className="min-w-0 space-y-1">
            <div className="flex flex-wrap items-center gap-2">
              <span className="text-xs font-semibold text-primary">
                Two-Factor Authentication (TOTP)
              </span>
              <span
                className={`rounded-full px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide ${
                  me.isTwoFactorEnabled
                    ? "bg-success/15 text-success ring-1 ring-success/30"
                    : "bg-elevated text-muted ring-1 ring-subtle"
                }`}
              >
                {me.isTwoFactorEnabled ? "Enabled" : "Disabled"}
              </span>
            </div>
            <p className="text-xs leading-relaxed text-secondary">
              Protect your account with a time-based 6-digit verification code from Google
              Authenticator, 2FAS, Bitwarden, Proton Pass, or any RFC 6238 app.
            </p>
          </div>

          {!me.isTwoFactorEnabled ? (
            <button
              type="button"
              onClick={() => void startEnableFlow()}
              className="inline-flex shrink-0 items-center justify-center gap-1.5 rounded-lg bg-accent px-3.5 py-2 text-xs font-medium text-accent-foreground transition hover:bg-accent-hover cursor-pointer"
            >
              <ShieldCheck className="h-3.5 w-3.5" />
              <span>Enable 2FA</span>
            </button>
          ) : (
            <button
              type="button"
              onClick={() => {
                setDisableError(null);
                setDisablePassword("");
                setDisableCode("");
                setDisableUseRecovery(false);
                setDisableModalOpen(true);
              }}
              className="inline-flex shrink-0 items-center justify-center gap-1.5 rounded-lg border border-danger/40 bg-danger/10 px-3.5 py-2 text-xs font-medium text-danger transition hover:bg-danger/20 cursor-pointer"
            >
              <ShieldOff className="h-3.5 w-3.5" />
              <span>Disable 2FA</span>
            </button>
          )}
        </div>

        {me.isTwoFactorEnabled && (
          <div className="mt-4 flex flex-col gap-3 border-t border-subtle pt-4 sm:flex-row sm:items-center sm:justify-between">
            <div className="flex items-start gap-2.5">
              <KeyRound
                className={`mt-0.5 h-4 w-4 shrink-0 ${
                  lowRecoveryCodes ? "text-warning" : "text-accent-text"
                }`}
              />
              <div>
                <p className="text-xs font-medium text-primary">
                  Recovery codes remaining:{" "}
                  <span
                    className={`font-semibold ${
                      lowRecoveryCodes ? "text-warning" : "text-primary"
                    }`}
                  >
                    {me.remainingRecoveryCodes}
                  </span>
                </p>
                <p className="text-[11px] text-secondary">
                  {lowRecoveryCodes
                    ? "You are running low on single-use recovery codes. Regenerate a fresh set."
                    : "Single-use backup codes allow access if you lose your authenticator device."}
                </p>
              </div>
            </div>

            <button
              type="button"
              onClick={() => {
                setRegenCode("");
                setRegenError(null);
                setRegenCodesResult(null);
                setRegenSavedConfirmed(false);
                setCopiedRegenCodes(false);
                setRegenModalOpen(true);
              }}
              className="inline-flex shrink-0 items-center justify-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
            >
              <RefreshCw className="h-3.5 w-3.5 text-accent-text" />
              <span>Regenerate recovery codes</span>
            </button>
          </div>
        )}
      </div>

      {/* 3-Step Enable 2FA Modal */}
      {setupModalOpen && (
        <div
          className="fixed inset-0 z-[60] flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
          onClick={(e) => {
            if (e.target === e.currentTarget && setupStep !== 3 && !confirming) {
              setSetupModalOpen(false);
            }
          }}
        >
          <div className="w-[calc(100%-1.5rem)] max-w-md max-h-[90dvh] overflow-y-auto rounded-2xl border border-subtle bg-card p-5 shadow-2xl">
            <div className="mb-4 flex items-center justify-between gap-2">
              <div>
                <h3 className="text-sm font-semibold text-primary">
                  Set up Two-Factor Authentication
                </h3>
                <p className="text-[11px] text-muted">Step {setupStep} of 3</p>
              </div>
              {setupStep !== 3 && (
                <button
                  type="button"
                  onClick={() => setSetupModalOpen(false)}
                  className="rounded-lg p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
                >
                  <X className="h-4 w-4" />
                </button>
              )}
            </div>

            {setupError && (
              <div className="mb-4 flex items-start gap-2 rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                <span>{setupError}</span>
              </div>
            )}

            {setupStep === 1 && (
              <div className="space-y-4">
                {setupLoading ? (
                  <div className="flex items-center justify-center py-10 text-xs text-secondary">
                    <Loader2 className="mr-2 h-4 w-4 animate-spin text-accent-text" />
                    Generating secret...
                  </div>
                ) : (
                  <>
                    <p className="text-xs leading-relaxed text-secondary">
                      Scan this QR code with your authenticator app, or copy the setup key
                      below to add the account manually.
                    </p>

                    {qrData && (
                      <div className="flex justify-center">
                        <div className="p-3 bg-white rounded-lg shadow-sm">
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            viewBox={`0 0 ${qrData.size} ${qrData.size}`}
                            className="h-44 w-44"
                            shapeRendering="crispEdges"
                            role="img"
                            aria-label="Two-factor authentication QR code"
                          >
                            <rect width={qrData.size} height={qrData.size} fill="#ffffff" />
                            <path d={qrData.path} fill="#000000" />
                          </svg>
                        </div>
                      </div>
                    )}

                    <div className="space-y-1.5">
                      <label className="block text-[11px] font-medium text-muted">
                        Manual entry key
                      </label>
                      <div className="flex items-center gap-2">
                        <code className="flex-1 break-all rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary">
                          {setupSecret}
                        </code>
                        <button
                          type="button"
                          onClick={() => void handleCopySecret()}
                          className="inline-flex shrink-0 items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-2 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
                        >
                          {copiedSecret ? (
                            <Check className="h-3.5 w-3.5 text-success" />
                          ) : (
                            <Copy className="h-3.5 w-3.5 text-accent-text" />
                          )}
                          <span>{copiedSecret ? "Copied" : "Copy"}</span>
                        </button>
                      </div>
                    </div>

                    <div className="flex justify-end gap-2 pt-2">
                      <button
                        type="button"
                        onClick={() => setSetupModalOpen(false)}
                        className="rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                      >
                        Cancel
                      </button>
                      <button
                        type="button"
                        disabled={!setupSecret}
                        onClick={() => {
                          setSetupError(null);
                          setSetupStep(2);
                        }}
                        className="rounded-lg bg-accent px-4 py-2 text-xs font-medium text-accent-foreground transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                      >
                        Next
                      </button>
                    </div>
                  </>
                )}
              </div>
            )}

            {setupStep === 2 && (
              <form onSubmit={(e) => void handleConfirmSetup(e)} className="space-y-4">
                <p className="text-xs leading-relaxed text-secondary">
                  Enter the 6-digit verification code currently shown in your authenticator app
                  to confirm setup.
                </p>

                <div>
                  <label
                    htmlFor="setup-2fa-code"
                    className="mb-1.5 block text-xs font-medium text-secondary"
                  >
                    6-digit code
                  </label>
                  <input
                    id="setup-2fa-code"
                    type="text"
                    inputMode="numeric"
                    autoComplete="one-time-code"
                    pattern="[0-9]*"
                    maxLength={6}
                    autoFocus
                    required
                    value={confirmCode}
                    onChange={(e) => {
                      setConfirmCode(e.target.value.replace(/\D/g, "").slice(0, 6));
                      setSetupError(null);
                    }}
                    placeholder="000000"
                    className="h-[44px] w-full rounded-lg border border-strong bg-input px-3 text-center font-mono text-lg tracking-[0.35em] text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
                  />
                </div>

                <div className="flex justify-end gap-2 pt-2">
                  <button
                    type="button"
                    disabled={confirming}
                    onClick={() => {
                      setSetupError(null);
                      setSetupStep(1);
                    }}
                    className="rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
                  >
                    Back
                  </button>
                  <button
                    type="submit"
                    disabled={confirming || confirmCode.length !== 6}
                    className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-accent-foreground transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                  >
                    {confirming && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                    <span>Verify &amp; Enable</span>
                  </button>
                </div>
              </form>
            )}

            {setupStep === 3 && (
              <div className="space-y-4">
                <div className="flex items-start gap-2 rounded-lg border border-success/30 bg-success/10 p-3 text-xs text-success">
                  <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0" />
                  <span>
                    Two-factor authentication is now enabled. Save these single-use recovery
                    codes — they will not be shown again.
                  </span>
                </div>

                <div className="grid grid-cols-2 gap-2 rounded-xl border border-subtle bg-app/60 p-3">
                  {recoveryCodes.map((code) => (
                    <code
                      key={code}
                      className="rounded border border-subtle bg-card px-2.5 py-1.5 text-center font-mono text-xs text-primary"
                    >
                      {code}
                    </code>
                  ))}
                </div>

                <div className="flex flex-wrap gap-2">
                  <button
                    type="button"
                    onClick={() => void handleCopyCodes(recoveryCodes, setCopiedCodes)}
                    className="inline-flex flex-1 items-center justify-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-2 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
                  >
                    {copiedCodes ? (
                      <Check className="h-3.5 w-3.5 text-success" />
                    ) : (
                      <Copy className="h-3.5 w-3.5 text-accent-text" />
                    )}
                    <span>{copiedCodes ? "Copied" : "Copy all"}</span>
                  </button>
                  <button
                    type="button"
                    onClick={() => handleDownloadCodes(recoveryCodes)}
                    className="inline-flex flex-1 items-center justify-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-2 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
                  >
                    <Download className="h-3.5 w-3.5 text-accent-text" />
                    <span>Download .txt</span>
                  </button>
                </div>

                <label className="flex items-start gap-2 text-xs text-secondary cursor-pointer">
                  <input
                    type="checkbox"
                    checked={savedConfirmed}
                    onChange={(e) => setSavedConfirmed(e.target.checked)}
                    className="mt-0.5 rounded border-strong bg-input"
                  />
                  <span>I have saved these recovery codes in a safe place.</span>
                </label>

                <div className="flex justify-end">
                  <button
                    type="button"
                    disabled={!savedConfirmed}
                    onClick={() => {
                      setSetupModalOpen(false);
                      setFeedback({
                        type: "success",
                        message: "Two-factor authentication has been enabled.",
                      });
                    }}
                    className="rounded-lg bg-accent px-4 py-2 text-xs font-medium text-accent-foreground transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                  >
                    Done
                  </button>
                </div>
              </div>
            )}
          </div>
        </div>
      )}

      {/* Regenerate Recovery Codes Modal */}
      {regenModalOpen && (
        <div
          className="fixed inset-0 z-[60] flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
          onClick={(e) => {
            if (e.target === e.currentTarget && !regenCodesResult && !regenSubmitting) {
              setRegenModalOpen(false);
            }
          }}
        >
          <div className="w-[calc(100%-1.5rem)] max-w-md max-h-[90dvh] overflow-y-auto rounded-2xl border border-subtle bg-card p-5 shadow-2xl">
            <div className="mb-4 flex items-center justify-between gap-2">
              <h3 className="text-sm font-semibold text-primary">
                Regenerate Recovery Codes
              </h3>
              {!regenCodesResult && (
                <button
                  type="button"
                  onClick={() => setRegenModalOpen(false)}
                  className="rounded-lg p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
                >
                  <X className="h-4 w-4" />
                </button>
              )}
            </div>

            {regenError && (
              <div className="mb-4 flex items-start gap-2 rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                <span>{regenError}</span>
              </div>
            )}

            {!regenCodesResult ? (
              <form onSubmit={(e) => void handleRegenerateCodes(e)} className="space-y-4">
                <p className="text-xs leading-relaxed text-secondary">
                  Generating a new set will invalidate all previously issued recovery codes.
                  Enter a current 6-digit authenticator code to continue.
                </p>

                <div>
                  <label
                    htmlFor="regen-2fa-code"
                    className="mb-1.5 block text-xs font-medium text-secondary"
                  >
                    6-digit code
                  </label>
                  <input
                    id="regen-2fa-code"
                    type="text"
                    inputMode="numeric"
                    autoComplete="one-time-code"
                    pattern="[0-9]*"
                    maxLength={6}
                    autoFocus
                    required
                    value={regenCode}
                    onChange={(e) => {
                      setRegenCode(e.target.value.replace(/\D/g, "").slice(0, 6));
                      setRegenError(null);
                    }}
                    placeholder="000000"
                    className="h-[44px] w-full rounded-lg border border-strong bg-input px-3 text-center font-mono text-lg tracking-[0.35em] text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
                  />
                </div>

                <div className="flex justify-end gap-2">
                  <button
                    type="button"
                    disabled={regenSubmitting}
                    onClick={() => setRegenModalOpen(false)}
                    className="rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                  >
                    Cancel
                  </button>
                  <button
                    type="submit"
                    disabled={regenSubmitting || regenCode.length !== 6}
                    className="inline-flex items-center gap-1.5 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-accent-foreground transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                  >
                    {regenSubmitting && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                    <span>Regenerate</span>
                  </button>
                </div>
              </form>
            ) : (
              <div className="space-y-4">
                <p className="text-xs text-secondary">
                  Your old recovery codes are no longer valid. Store these new codes safely.
                </p>

                <div className="grid grid-cols-2 gap-2 rounded-xl border border-subtle bg-app/60 p-3">
                  {regenCodesResult.map((code) => (
                    <code
                      key={code}
                      className="rounded border border-subtle bg-card px-2.5 py-1.5 text-center font-mono text-xs text-primary"
                    >
                      {code}
                    </code>
                  ))}
                </div>

                <div className="flex flex-wrap gap-2">
                  <button
                    type="button"
                    onClick={() => void handleCopyCodes(regenCodesResult, setCopiedRegenCodes)}
                    className="inline-flex flex-1 items-center justify-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-2 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
                  >
                    {copiedRegenCodes ? (
                      <Check className="h-3.5 w-3.5 text-success" />
                    ) : (
                      <Copy className="h-3.5 w-3.5 text-accent-text" />
                    )}
                    <span>{copiedRegenCodes ? "Copied" : "Copy all"}</span>
                  </button>
                  <button
                    type="button"
                    onClick={() => handleDownloadCodes(regenCodesResult)}
                    className="inline-flex flex-1 items-center justify-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-2 text-xs font-medium text-primary transition hover:bg-card-hover cursor-pointer"
                  >
                    <Download className="h-3.5 w-3.5 text-accent-text" />
                    <span>Download .txt</span>
                  </button>
                </div>

                <label className="flex items-start gap-2 text-xs text-secondary cursor-pointer">
                  <input
                    type="checkbox"
                    checked={regenSavedConfirmed}
                    onChange={(e) => setRegenSavedConfirmed(e.target.checked)}
                    className="mt-0.5 rounded border-strong bg-input"
                  />
                  <span>I have saved these new recovery codes.</span>
                </label>

                <div className="flex justify-end">
                  <button
                    type="button"
                    disabled={!regenSavedConfirmed}
                    onClick={() => {
                      setRegenModalOpen(false);
                      setFeedback({
                        type: "success",
                        message: "Recovery codes regenerated.",
                      });
                    }}
                    className="rounded-lg bg-accent px-4 py-2 text-xs font-medium text-accent-foreground transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                  >
                    Done
                  </button>
                </div>
              </div>
            )}
          </div>
        </div>
      )}

      {/* Disable 2FA Modal */}
      {disableModalOpen && (
        <div
          className="fixed inset-0 z-[60] flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
          onClick={(e) => {
            if (e.target === e.currentTarget && !disabling) {
              setDisableModalOpen(false);
            }
          }}
        >
          <div className="w-[calc(100%-1.5rem)] max-w-md max-h-[90dvh] overflow-y-auto rounded-2xl border border-subtle bg-card p-5 shadow-2xl">
            <div className="mb-4 flex items-center justify-between gap-2">
              <h3 className="text-sm font-semibold text-primary">
                Disable Two-Factor Authentication
              </h3>
              <button
                type="button"
                onClick={() => setDisableModalOpen(false)}
                className="rounded-lg p-1 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            {disableError && (
              <div className="mb-4 flex items-start gap-2 rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                <span>{disableError}</span>
              </div>
            )}

            <form onSubmit={(e) => void handleDisableTwoFactor(e)} className="space-y-4">
              <p className="text-xs leading-relaxed text-secondary">
                Confirm your identity to turn off two-factor authentication.
              </p>

              {me.hasPassword && (
                <div>
                  <label
                    htmlFor="disable-2fa-password"
                    className="mb-1.5 block text-xs font-medium text-secondary"
                  >
                    Current password
                  </label>
                  <input
                    id="disable-2fa-password"
                    type="password"
                    autoComplete="current-password"
                    required
                    value={disablePassword}
                    onChange={(e) => {
                      setDisablePassword(e.target.value);
                      setDisableError(null);
                    }}
                    placeholder="••••••••"
                    className="h-[40px] w-full rounded-lg border border-strong bg-input px-3 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
                  />
                </div>
              )}

              <div>
                <div className="mb-1.5 flex items-center justify-between">
                  <label
                    htmlFor="disable-2fa-code"
                    className="text-xs font-medium text-secondary"
                  >
                    {disableUseRecovery ? "Recovery code" : "6-digit authenticator code"}
                  </label>
                  <button
                    type="button"
                    onClick={() => {
                      setDisableUseRecovery((prev) => !prev);
                      setDisableCode("");
                      setDisableError(null);
                    }}
                    className="text-[11px] font-medium text-accent-text hover:underline cursor-pointer"
                  >
                    {disableUseRecovery ? "Use TOTP code" : "Use recovery code"}
                  </button>
                </div>
                <input
                  id="disable-2fa-code"
                  type="text"
                  inputMode={disableUseRecovery ? "text" : "numeric"}
                  autoComplete={disableUseRecovery ? "off" : "one-time-code"}
                  maxLength={disableUseRecovery ? 12 : 6}
                  required
                  value={disableCode}
                  onChange={(e) => {
                    const val = e.target.value;
                    setDisableCode(
                      disableUseRecovery
                        ? val.toUpperCase()
                        : val.replace(/\D/g, "").slice(0, 6)
                    );
                    setDisableError(null);
                  }}
                  placeholder={disableUseRecovery ? "XXXX-XXXX" : "000000"}
                  className="h-[40px] w-full rounded-lg border border-strong bg-input px-3 text-center font-mono text-sm tracking-widest text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
                />
              </div>

              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  disabled={disabling}
                  onClick={() => setDisableModalOpen(false)}
                  className="rounded-lg border border-strong bg-elevated px-3.5 py-2 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
                >
                  Cancel
                </button>
                <button
                  type="submit"
                  disabled={
                    disabling ||
                    (me.hasPassword && !disablePassword) ||
                    (!disableUseRecovery && disableCode.length !== 6) ||
                    (disableUseRecovery && disableCode.trim().length < 8)
                  }
                  className="inline-flex items-center gap-1.5 rounded-lg border border-danger/40 bg-danger/15 px-4 py-2 text-xs font-medium text-danger transition hover:bg-danger/25 disabled:opacity-50 cursor-pointer"
                >
                  {disabling && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                  <span>Disable 2FA</span>
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
