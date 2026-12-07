import { useEffect, useRef, useState } from "react";
import {
  AlertCircle,
  ArrowLeft,
  CheckCircle2,
  Loader2,
  MailCheck,
  RefreshCw,
} from "lucide-react";
import { ApiError, authApi } from "../api";
import type { AuthStatus } from "../types";

interface AuthScreenProps {
  authStatus: AuthStatus;
  pathname: string;
  search: string;
  onNavigate: (path: string, replace?: boolean) => void;
  onAuthenticated: (email: string) => void;
  onRefreshStatus: () => Promise<void>;
}

type AuthView =
  | "login"
  | "register"
  | "verify-email"
  | "forgot-password"
  | "reset-password";

function normalizePath(pathname: string): string {
  return pathname.replace(/\/+$/, "") || "/";
}

function resolveView(
  pathname: string,
  registrationAllowed: boolean
): AuthView {
  const cleanPath = normalizePath(pathname);
  if (cleanPath === "/verify-email") return "verify-email";
  if (cleanPath === "/reset-password") return "reset-password";
  if (cleanPath === "/forgot-password") return "forgot-password";
  if (cleanPath === "/register") {
    return registrationAllowed ? "register" : "login";
  }
  return "login";
}

function SindriLogo() {
  return (
    <div className="mb-6 flex flex-col items-center text-center">
      <svg
        xmlns="http://www.w3.org/2000/svg"
        viewBox="0 0 32 32"
        fill="none"
        className="mb-3 h-12 w-12"
        aria-label="Sindri logo"
      >
        <rect width="32" height="32" rx="8" fill="#0F172A" />
        <rect
          x="0.75"
          y="0.75"
          width="30.5"
          height="30.5"
          rx="7.25"
          stroke="#334155"
          strokeWidth="1.5"
        />
        <path d="M16 5.5L18.2 8.8L16 12.1L13.8 8.8L16 5.5Z" fill="#F59E0B" />
        <path
          d="M6.5 14.5H25.5L22.5 18.5H19.5L21.5 24.5H10.5L12.5 18.5H9.5L6.5 14.5Z"
          fill="url(#sindri_auth_grad)"
        />
        <defs>
          <linearGradient
            id="sindri_auth_grad"
            x1="6.5"
            y1="14.5"
            x2="25.5"
            y2="24.5"
            gradientUnits="userSpaceOnUse"
          >
            <stop stopColor="#6366F1" />
            <stop offset="1" stopColor="#3B82F6" />
          </linearGradient>
        </defs>
      </svg>
      <h1 className="text-xl font-semibold tracking-tight text-slate-100">
        Sindri
      </h1>
      <p className="text-xs text-slate-400">Infrastructure Forge</p>
    </div>
  );
}

export function AuthScreen({
  authStatus,
  pathname,
  search,
  onNavigate,
  onAuthenticated,
  onRefreshStatus,
}: AuthScreenProps) {
  const cleanPath = normalizePath(pathname);
  const queryParams = new URLSearchParams(search);
  const tokenParam = queryParams.get("token") ?? "";

  const [loginFlash, setLoginFlash] = useState<string | null>(null);
  const [registeredEmail, setRegisteredEmail] = useState<string | null>(null);

  useEffect(() => {
    if (registeredEmail) return;

    if (!authStatus.registrationAllowed && cleanPath === "/register") {
      onNavigate("/login", true);
    }
  }, [authStatus.registrationAllowed, cleanPath, registeredEmail, onNavigate]);

  const view = registeredEmail
    ? "register"
    : resolveView(cleanPath, authStatus.registrationAllowed);

  return (
    <div className="relative flex min-h-screen items-center justify-center overflow-hidden bg-slate-950 px-4 py-10 text-slate-100">
      <div className="pointer-events-none absolute inset-0 bg-[radial-gradient(ellipse_at_top,rgba(99,102,241,0.12),transparent_55%)]" />

      <div className="relative z-10 w-full max-w-md rounded-2xl border border-slate-800 bg-slate-900/90 p-7 shadow-2xl backdrop-blur-sm">
        <SindriLogo />

        {view === "login" && (
          <LoginView
            registrationAllowed={authStatus.registrationAllowed}
            flashMessage={loginFlash}
            onClearFlash={() => setLoginFlash(null)}
            onNavigate={onNavigate}
            onAuthenticated={onAuthenticated}
          />
        )}

        {view === "register" && (
          <RegisterView
            registrationAllowed={authStatus.registrationAllowed}
            registeredEmail={registeredEmail}
            onRegistered={(email) => setRegisteredEmail(email)}
            onBackToLogin={() => {
              setRegisteredEmail(null);
              onNavigate("/login");
            }}
            onNavigate={onNavigate}
            onRefreshStatus={onRefreshStatus}
          />
        )}

        {view === "verify-email" && (
          <VerifyEmailView
            token={tokenParam}
            onNavigate={(path) => {
              setLoginFlash(null);
              onNavigate(path);
            }}
          />
        )}

        {view === "forgot-password" && (
          <ForgotPasswordView onNavigate={onNavigate} />
        )}

        {view === "reset-password" && (
          <ResetPasswordView
            token={tokenParam}
            onSuccess={() => {
              setLoginFlash("Your password has been reset. You can now sign in.");
              onNavigate("/login");
            }}
            onNavigate={onNavigate}
          />
        )}
      </div>
    </div>
  );
}

interface LoginViewProps {
  registrationAllowed: boolean;
  flashMessage: string | null;
  onClearFlash: () => void;
  onNavigate: (path: string) => void;
  onAuthenticated: (email: string) => void;
}

function LoginView({
  registrationAllowed,
  flashMessage,
  onClearFlash,
  onNavigate,
  onAuthenticated,
}: LoginViewProps) {
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [emailNotConfirmed, setEmailNotConfirmed] = useState(false);
  const [resending, setResending] = useState(false);
  const [resendSuccess, setResendSuccess] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setEmailNotConfirmed(false);
    setResendSuccess(null);
    onClearFlash();
    setSubmitting(true);

    try {
      const res = await authApi.login(email.trim(), password);
      onAuthenticated(res.email);
    } catch (err) {
      if (err instanceof ApiError && err.code === "EMAIL_NOT_CONFIRMED") {
        setEmailNotConfirmed(true);
        setError(err.message);
      } else {
        setError(err instanceof Error ? err.message : "Sign in failed.");
      }
    } finally {
      setSubmitting(false);
    }
  };

  const handleResend = async () => {
    if (!email.trim()) return;
    setResending(true);
    setResendSuccess(null);
    try {
      const res = await authApi.resendVerification(email.trim());
      setResendSuccess(res.message);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to resend email.");
    } finally {
      setResending(false);
    }
  };

  return (
    <div>
      <h2 className="mb-1 text-center text-base font-semibold text-slate-100">
        Sign in to your account
      </h2>
      <p className="mb-5 text-center text-xs text-slate-400">
        Enter your credentials to manage your infrastructure
      </p>

      {flashMessage && (
        <div className="mb-4 flex items-start gap-2 rounded-lg border border-emerald-500/30 bg-emerald-500/10 p-3 text-xs text-emerald-300">
          <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-emerald-400" />
          <span>{flashMessage}</span>
        </div>
      )}

      {emailNotConfirmed ? (
        <div className="mb-4 rounded-lg border border-amber-500/30 bg-amber-500/10 p-3 text-xs text-amber-200">
          <div className="flex items-start gap-2">
            <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-amber-400" />
            <div className="flex-1">
              <p className="font-medium text-amber-300">Email not confirmed</p>
              <p className="mt-0.5 text-amber-200/80">
                {error || "Please verify your email address before signing in."}
              </p>
              <button
                type="button"
                onClick={() => void handleResend()}
                disabled={resending}
                className="mt-2.5 inline-flex items-center gap-1.5 rounded-md border border-amber-500/40 bg-amber-500/20 px-2.5 py-1 text-xs font-medium text-amber-200 transition hover:bg-amber-500/30 disabled:opacity-50 cursor-pointer"
              >
                {resending ? (
                  <Loader2 className="h-3.5 w-3.5 animate-spin" />
                ) : (
                  <RefreshCw className="h-3.5 w-3.5" />
                )}
                Resend email
              </button>
              {resendSuccess && (
                <p className="mt-2 text-emerald-300">{resendSuccess}</p>
              )}
            </div>
          </div>
        </div>
      ) : (
        error && (
          <div className="mb-4 flex items-start gap-2 rounded-lg border border-rose-500/30 bg-rose-500/10 p-3 text-xs text-rose-300">
            <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-rose-400" />
            <span>{error}</span>
          </div>
        )
      )}

      <form onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
        <div>
          <label className="mb-1.5 block text-xs font-medium text-slate-300">
            Email
          </label>
          <input
            type="email"
            required
            autoComplete="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="you@example.com"
            className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500"
          />
        </div>

        <div>
          <div className="mb-1.5 flex items-center justify-between">
            <label className="block text-xs font-medium text-slate-300">
              Password
            </label>
            <button
              type="button"
              onClick={() => onNavigate("/forgot-password")}
              className="text-xs font-medium text-indigo-400 transition hover:text-indigo-300 cursor-pointer"
            >
              Forgot password?
            </button>
          </div>
          <input
            type="password"
            required
            autoComplete="current-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            placeholder="••••••••"
            className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500"
          />
        </div>

        <button
          type="submit"
          disabled={submitting}
          className="flex w-full items-center justify-center gap-2 rounded-lg bg-indigo-600 px-4 py-2.5 text-sm font-medium text-white transition hover:bg-indigo-500 active:bg-indigo-700 disabled:opacity-50 cursor-pointer"
        >
          {submitting && <Loader2 className="h-4 w-4 animate-spin" />}
          Sign In
        </button>
      </form>

      {registrationAllowed && (
        <button
          type="button"
          onClick={() => onNavigate("/register")}
          className="mt-3 flex w-full items-center justify-center rounded-lg border border-slate-700 bg-slate-800/80 px-4 py-2.5 text-sm font-medium text-slate-200 transition hover:border-slate-600 hover:bg-slate-800 cursor-pointer"
        >
          Create account
        </button>
      )}
    </div>
  );
}

interface RegisterViewProps {
  registrationAllowed: boolean;
  registeredEmail: string | null;
  onRegistered: (email: string) => void;
  onBackToLogin: () => void;
  onNavigate: (path: string) => void;
  onRefreshStatus: () => Promise<void>;
}

function RegisterView({
  registrationAllowed,
  registeredEmail,
  onRegistered,
  onBackToLogin,
  onNavigate,
  onRefreshStatus,
}: RegisterViewProps) {
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  if (registeredEmail) {
    return (
      <div className="text-center">
        <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-indigo-500/15 ring-1 ring-indigo-500/30">
          <MailCheck className="h-6 w-6 text-indigo-400" />
        </div>
        <h2 className="text-base font-semibold text-slate-100">
          Check your email
        </h2>
        <p className="mt-2 text-xs leading-relaxed text-slate-400">
          We sent a verification link to{" "}
          <span className="font-medium text-slate-200">{registeredEmail}</span>.
          Open the link to confirm your account before signing in.
        </p>
        <button
          type="button"
          onClick={onBackToLogin}
          className="mt-6 inline-flex w-full items-center justify-center gap-2 rounded-lg bg-indigo-600 px-4 py-2.5 text-sm font-medium text-white transition hover:bg-indigo-500 cursor-pointer"
        >
          Back to Sign In
        </button>
      </div>
    );
  }

  if (!registrationAllowed) {
    return null;
  }

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);

    if (password.length < 8) {
      setError("Password must be at least 8 characters long.");
      return;
    }

    if (password !== confirmPassword) {
      setError("Passwords do not match.");
      return;
    }

    setSubmitting(true);
    try {
      const normalized = email.trim().toLowerCase();
      await authApi.register(normalized, password);
      onRegistered(normalized);
      await onRefreshStatus();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Registration failed.");
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div>
      <h2 className="mb-1 text-center text-base font-semibold text-slate-100">
        Create an account
      </h2>
      <p className="mb-5 text-center text-xs text-slate-400">
        Register a new Sindri account
      </p>

      {error && (
        <div className="mb-4 flex items-start gap-2 rounded-lg border border-rose-500/30 bg-rose-500/10 p-3 text-xs text-rose-300">
          <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-rose-400" />
          <span>{error}</span>
        </div>
      )}

      <form onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
        <div>
          <label className="mb-1.5 block text-xs font-medium text-slate-300">
            Email
          </label>
          <input
            type="email"
            required
            autoComplete="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="you@example.com"
            className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500"
          />
        </div>

        <div>
          <label className="mb-1.5 block text-xs font-medium text-slate-300">
            Password
          </label>
          <input
            type="password"
            required
            minLength={8}
            autoComplete="new-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            placeholder="At least 8 characters"
            className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500"
          />
        </div>

        <div>
          <label className="mb-1.5 block text-xs font-medium text-slate-300">
            Confirm Password
          </label>
          <input
            type="password"
            required
            minLength={8}
            autoComplete="new-password"
            value={confirmPassword}
            onChange={(e) => setConfirmPassword(e.target.value)}
            placeholder="Repeat your password"
            className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500"
          />
        </div>

        <button
          type="submit"
          disabled={submitting}
          className="flex w-full items-center justify-center gap-2 rounded-lg bg-indigo-600 px-4 py-2.5 text-sm font-medium text-white transition hover:bg-indigo-500 active:bg-indigo-700 disabled:opacity-50 cursor-pointer"
        >
          {submitting && <Loader2 className="h-4 w-4 animate-spin" />}
          Create account
        </button>
      </form>

      <div className="mt-5 border-t border-slate-800 pt-4 text-center text-xs text-slate-400">
        Already have an account?{" "}
        <button
          type="button"
          onClick={() => onNavigate("/login")}
          className="font-medium text-indigo-400 transition hover:text-indigo-300 cursor-pointer"
        >
          Sign in
        </button>
      </div>
    </div>
  );
}

interface VerifyEmailViewProps {
  token: string;
  onNavigate: (path: string) => void;
}

function VerifyEmailView({ token, onNavigate }: VerifyEmailViewProps) {
  const [status, setStatus] = useState<"loading" | "success" | "error">(
    token ? "loading" : "error"
  );
  const [message, setMessage] = useState(
    token ? "Verifying your email address..." : "Verification token is missing."
  );
  const submittedTokenRef = useRef<string | null>(null);

  useEffect(() => {
    if (!token || submittedTokenRef.current === token) return;
    submittedTokenRef.current = token;

    setStatus("loading");
    setMessage("Verifying your email address...");

    authApi
      .verifyEmail(token)
      .then((res) => {
        setStatus("success");
        setMessage(res.message || "Email confirmed successfully.");
      })
      .catch((err) => {
        setStatus("error");
        setMessage(
          err instanceof Error
            ? err.message
            : "This verification link is invalid or has expired."
        );
      });
  }, [token]);

  return (
    <div className="text-center">
      {status === "loading" && (
        <>
          <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-indigo-500/15 ring-1 ring-indigo-500/30">
            <Loader2 className="h-6 w-6 animate-spin text-indigo-400" />
          </div>
          <h2 className="text-base font-semibold text-slate-100">
            Verifying email
          </h2>
          <p className="mt-2 text-xs text-slate-400">{message}</p>
        </>
      )}

      {status === "success" && (
        <>
          <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-emerald-500/15 ring-1 ring-emerald-500/30">
            <CheckCircle2 className="h-6 w-6 text-emerald-400" />
          </div>
          <h2 className="text-base font-semibold text-slate-100">
            Email verified
          </h2>
          <p className="mt-2 text-xs text-slate-400">{message}</p>
          <button
            type="button"
            onClick={() => onNavigate("/login")}
            className="mt-6 inline-flex w-full items-center justify-center gap-2 rounded-lg bg-indigo-600 px-4 py-2.5 text-sm font-medium text-white transition hover:bg-indigo-500 cursor-pointer"
          >
            Sign In
          </button>
        </>
      )}

      {status === "error" && (
        <>
          <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-rose-500/15 ring-1 ring-rose-500/30">
            <AlertCircle className="h-6 w-6 text-rose-400" />
          </div>
          <h2 className="text-base font-semibold text-slate-100">
            Verification failed
          </h2>
          <p className="mt-2 text-xs text-slate-400">{message}</p>
          <button
            type="button"
            onClick={() => onNavigate("/login")}
            className="mt-6 inline-flex w-full items-center justify-center gap-2 rounded-lg border border-slate-700 bg-slate-800 px-4 py-2.5 text-sm font-medium text-slate-200 transition hover:bg-slate-700 cursor-pointer"
          >
            Back to Sign In
          </button>
        </>
      )}
    </div>
  );
}

interface ForgotPasswordViewProps {
  onNavigate: (path: string) => void;
}

function ForgotPasswordView({ onNavigate }: ForgotPasswordViewProps) {
  const [email, setEmail] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [sentMessage, setSentMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      const res = await authApi.forgotPassword(email.trim());
      setSentMessage(res.message);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to send reset email.");
    } finally {
      setSubmitting(false);
    }
  };

  if (sentMessage) {
    return (
      <div className="text-center">
        <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-indigo-500/15 ring-1 ring-indigo-500/30">
          <MailCheck className="h-6 w-6 text-indigo-400" />
        </div>
        <h2 className="text-base font-semibold text-slate-100">
          Check your email
        </h2>
        <p className="mt-2 text-xs leading-relaxed text-slate-400">
          {sentMessage}
        </p>
        <button
          type="button"
          onClick={() => onNavigate("/login")}
          className="mt-6 inline-flex w-full items-center justify-center gap-2 rounded-lg bg-indigo-600 px-4 py-2.5 text-sm font-medium text-white transition hover:bg-indigo-500 cursor-pointer"
        >
          Back to Sign In
        </button>
      </div>
    );
  }

  return (
    <div>
      <h2 className="mb-1 text-center text-base font-semibold text-slate-100">
        Reset your password
      </h2>
      <p className="mb-5 text-center text-xs text-slate-400">
        Enter your email address and we&apos;ll send you a password reset link
      </p>

      {error && (
        <div className="mb-4 flex items-start gap-2 rounded-lg border border-rose-500/30 bg-rose-500/10 p-3 text-xs text-rose-300">
          <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-rose-400" />
          <span>{error}</span>
        </div>
      )}

      <form onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
        <div>
          <label className="mb-1.5 block text-xs font-medium text-slate-300">
            Email
          </label>
          <input
            type="email"
            required
            autoComplete="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="you@example.com"
            className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500"
          />
        </div>

        <button
          type="submit"
          disabled={submitting}
          className="flex w-full items-center justify-center gap-2 rounded-lg bg-indigo-600 px-4 py-2.5 text-sm font-medium text-white transition hover:bg-indigo-500 disabled:opacity-50 cursor-pointer"
        >
          {submitting && <Loader2 className="h-4 w-4 animate-spin" />}
          Send Reset Link
        </button>
      </form>

      <div className="mt-5 border-t border-slate-800 pt-4 text-center">
        <button
          type="button"
          onClick={() => onNavigate("/login")}
          className="inline-flex items-center gap-1.5 text-xs font-medium text-slate-400 transition hover:text-slate-200 cursor-pointer"
        >
          <ArrowLeft className="h-3.5 w-3.5" />
          Back to Sign In
        </button>
      </div>
    </div>
  );
}

interface ResetPasswordViewProps {
  token: string;
  onSuccess: () => void;
  onNavigate: (path: string) => void;
}

function ResetPasswordView({
  token,
  onSuccess,
  onNavigate,
}: ResetPasswordViewProps) {
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(
    token ? null : "Password reset token is missing."
  );

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);

    if (!token) {
      setError("Password reset token is missing.");
      return;
    }

    if (newPassword.length < 8) {
      setError("Password must be at least 8 characters long.");
      return;
    }

    if (newPassword !== confirmPassword) {
      setError("Passwords do not match.");
      return;
    }

    setSubmitting(true);
    try {
      await authApi.resetPassword(token, newPassword);
      onSuccess();
    } catch (err) {
      setError(
        err instanceof Error
          ? err.message
          : "This password reset link is invalid or has expired."
      );
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div>
      <h2 className="mb-1 text-center text-base font-semibold text-slate-100">
        Choose a new password
      </h2>
      <p className="mb-5 text-center text-xs text-slate-400">
        Enter a new password for your Sindri account
      </p>

      {error && (
        <div className="mb-4 flex items-start gap-2 rounded-lg border border-rose-500/30 bg-rose-500/10 p-3 text-xs text-rose-300">
          <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-rose-400" />
          <span>{error}</span>
        </div>
      )}

      <form onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
        <div>
          <label className="mb-1.5 block text-xs font-medium text-slate-300">
            New Password
          </label>
          <input
            type="password"
            required
            minLength={8}
            autoComplete="new-password"
            value={newPassword}
            onChange={(e) => setNewPassword(e.target.value)}
            placeholder="At least 8 characters"
            className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500"
          />
        </div>

        <div>
          <label className="mb-1.5 block text-xs font-medium text-slate-300">
            Confirm New Password
          </label>
          <input
            type="password"
            required
            minLength={8}
            autoComplete="new-password"
            value={confirmPassword}
            onChange={(e) => setConfirmPassword(e.target.value)}
            placeholder="Repeat your new password"
            className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500"
          />
        </div>

        <button
          type="submit"
          disabled={submitting || !token}
          className="flex w-full items-center justify-center gap-2 rounded-lg bg-indigo-600 px-4 py-2.5 text-sm font-medium text-white transition hover:bg-indigo-500 disabled:opacity-50 cursor-pointer"
        >
          {submitting && <Loader2 className="h-4 w-4 animate-spin" />}
          Reset Password
        </button>
      </form>

      <div className="mt-5 border-t border-slate-800 pt-4 text-center">
        <button
          type="button"
          onClick={() => onNavigate("/login")}
          className="inline-flex items-center gap-1.5 text-xs font-medium text-slate-400 transition hover:text-slate-200 cursor-pointer"
        >
          <ArrowLeft className="h-3.5 w-3.5" />
          Back to Sign In
        </button>
      </div>
    </div>
  );
}
