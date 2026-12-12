import { useEffect, useRef, useState } from "react";
import { AlertCircle, ArrowLeft, KeyRound, Loader2, ShieldCheck } from "lucide-react";
import { ApiError, authApi } from "../api";
import type { TwoFactorVerifyLoginResponse } from "../types";

interface TwoFactorLoginStepProps {
  challengeToken: string;
  onVerified: (session: TwoFactorVerifyLoginResponse) => void;
  onBack: () => void;
}

export function TwoFactorLoginStep({
  challengeToken,
  onVerified,
  onBack,
}: TwoFactorLoginStepProps) {
  const [useRecoveryCode, setUseRecoveryCode] = useState(false);
  const [totpCode, setTotpCode] = useState("");
  const [recoveryCode, setRecoveryCode] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [challengeExpiredOrLocked, setChallengeExpiredOrLocked] = useState(false);

  const inputRef = useRef<HTMLInputElement | null>(null);
  const lastAutoSubmittedRef = useRef<string | null>(null);

  useEffect(() => {
    inputRef.current?.focus();
  }, [useRecoveryCode]);

  const submitVerification = async (codeValue: string, recoveryMode: boolean) => {
    const trimmed = codeValue.trim();
    if (!trimmed || submitting || challengeExpiredOrLocked) {
      return;
    }

    setError(null);
    setSubmitting(true);

    try {
      const session = await authApi.verifyTwoFactorLogin(
        challengeToken,
        trimmed,
        recoveryMode
      );
      onVerified(session);
    } catch (err) {
      if (
        err instanceof ApiError &&
        (err.code === "TOO_MANY_ATTEMPTS" || err.code === "INVALID_CHALLENGE")
      ) {
        setChallengeExpiredOrLocked(true);
      }
      setError(
        err instanceof Error ? err.message : "Two-factor verification failed."
      );
    } finally {
      setSubmitting(false);
    }
  };

  const handleTotpChange = (rawValue: string) => {
    const digitsOnly = rawValue.replace(/\D/g, "").slice(0, 6);
    setTotpCode(digitsOnly);
    setError(null);

    if (digitsOnly.length < 6) {
      lastAutoSubmittedRef.current = null;
      return;
    }

    if (digitsOnly.length === 6 && lastAutoSubmittedRef.current !== digitsOnly) {
      lastAutoSubmittedRef.current = digitsOnly;
      void submitVerification(digitsOnly, false);
    }
  };

  const handleTotpPaste = (e: React.ClipboardEvent<HTMLInputElement>) => {
    const pasted = e.clipboardData.getData("text");
    const digitsOnly = pasted.replace(/\D/g, "").slice(0, 6);
    if (!digitsOnly) return;

    e.preventDefault();
    handleTotpChange(digitsOnly);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (useRecoveryCode) {
      void submitVerification(recoveryCode, true);
    } else {
      void submitVerification(totpCode, false);
    }
  };

  return (
    <div className="mx-auto w-full max-w-[400px]">
      <div className="mb-4 flex flex-col items-center text-center">
        <div className="mb-3 flex h-11 w-11 items-center justify-center rounded-xl border border-accent/30 bg-accent/10 text-accent-text">
          {useRecoveryCode ? (
            <KeyRound className="h-5 w-5" />
          ) : (
            <ShieldCheck className="h-5 w-5" />
          )}
        </div>
        <h2 className="text-base font-semibold text-primary">
          Two-Factor Authentication
        </h2>
        <p className="mt-1 text-xs text-secondary">
          {useRecoveryCode
            ? "Enter one of your 8-character single-use recovery codes"
            : "Enter the 6-digit code from your authenticator app"}
        </p>
      </div>

      {error && (
        <div className="mb-4 flex items-start gap-2 rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">
          <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-danger" />
          <span>{error}</span>
        </div>
      )}

      <form onSubmit={handleSubmit} className="space-y-4">
        {useRecoveryCode ? (
          <div>
            <label
              htmlFor="two-factor-recovery-input"
              className="mb-1.5 block text-xs font-medium text-secondary"
            >
              Recovery code
            </label>
            <input
              ref={inputRef}
              id="two-factor-recovery-input"
              type="text"
              required
              autoComplete="off"
              spellCheck={false}
              disabled={submitting || challengeExpiredOrLocked}
              value={recoveryCode}
              onChange={(e) => {
                setRecoveryCode(e.target.value.toUpperCase());
                setError(null);
              }}
              placeholder="XXXX-XXXX"
              className="h-[42px] w-full rounded-lg border border-strong bg-input px-3 text-center font-mono text-sm tracking-widest text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent disabled:opacity-50"
            />
          </div>
        ) : (
          <div>
            <label
              htmlFor="two-factor-totp-input"
              className="mb-1.5 block text-xs font-medium text-secondary"
            >
              6-digit verification code
            </label>
            <input
              ref={inputRef}
              id="two-factor-totp-input"
              type="text"
              inputMode="numeric"
              autoComplete="one-time-code"
              pattern="[0-9]*"
              maxLength={6}
              required
              disabled={submitting || challengeExpiredOrLocked}
              value={totpCode}
              onChange={(e) => handleTotpChange(e.target.value)}
              onPaste={handleTotpPaste}
              placeholder="000000"
              className="h-[44px] w-full rounded-lg border border-strong bg-input px-3 text-center font-mono text-lg tracking-[0.35em] text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent disabled:opacity-50"
            />
          </div>
        )}

        <button
          type="submit"
          disabled={
            submitting ||
            challengeExpiredOrLocked ||
            (useRecoveryCode ? recoveryCode.trim().length < 8 : totpCode.length !== 6)
          }
          className="flex h-[40px] w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 text-sm font-medium text-accent-foreground transition hover:bg-accent-hover active:bg-accent disabled:opacity-50 cursor-pointer"
        >
          {submitting && <Loader2 className="h-4 w-4 animate-spin" />}
          <span>{submitting ? "Verifying..." : "Verify"}</span>
        </button>
      </form>

      <div className="mt-4 flex flex-col gap-2 border-t border-subtle pt-4">
        <button
          type="button"
          disabled={submitting || challengeExpiredOrLocked}
          onClick={() => {
            setUseRecoveryCode((prev) => !prev);
            setError(null);
            lastAutoSubmittedRef.current = null;
          }}
          className="text-center text-xs font-medium text-accent-text transition hover:underline disabled:opacity-50 cursor-pointer"
        >
          {useRecoveryCode ? "Use authenticator app code" : "Use a recovery code"}
        </button>

        <button
          type="button"
          disabled={submitting}
          onClick={onBack}
          className="inline-flex items-center justify-center gap-1.5 rounded-lg border border-strong bg-elevated/80 px-4 py-2 text-xs font-medium text-primary transition hover:bg-elevated disabled:opacity-50 cursor-pointer"
        >
          <ArrowLeft className="h-3.5 w-3.5" />
          <span>Back to sign in</span>
        </button>
      </div>
    </div>
  );
}
