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
import { AuthCard } from "./AuthCard";
import { TwoFactorLoginStep } from "./TwoFactorLoginStep";
import {
  isTwoFactorChallenge,
  type AuthConfig,
  type AuthLoginResult,
  type AuthSession,
  type AuthStatus,
} from "../types";

interface GoogleCredentialResponse {
  credential?: string;
}

interface GoogleButtonConfiguration {
  type?: "standard" | "icon";
  theme?: "outline" | "filled_blue" | "filled_black";
  size?: "large" | "medium" | "small";
  text?: "signin_with" | "signup_with" | "continue_with" | "signin";
  shape?: "rectangular" | "pill" | "circle" | "square";
  logo_alignment?: "left" | "center";
  width?: string;
  locale?: string;
}

interface GoogleAccountsId {
  initialize: (config: {
    client_id: string;
    callback: (response: GoogleCredentialResponse) => void;
    auto_select?: boolean;
    cancel_on_tap_outside?: boolean;
  }) => void;
  renderButton: (
    parent: HTMLElement,
    options: GoogleButtonConfiguration
  ) => void;
}

declare global {
  interface Window {
    google?: {
      accounts?: {
        id?: GoogleAccountsId;
      };
    };
  }
}

const GIS_SCRIPT_URL = "https://accounts.google.com/gsi/client";
const GIS_LOCALE = "en";
const GIS_SCRIPT_SRC = `${GIS_SCRIPT_URL}?hl=${GIS_LOCALE}`;
let gisScriptPromise: Promise<void> | null = null;

function loadGoogleIdentityScript(): Promise<void> {
  if (typeof window !== "undefined" && window.google?.accounts?.id) {
    return Promise.resolve();
  }

  if (gisScriptPromise) {
    return gisScriptPromise;
  }

  gisScriptPromise = new Promise<void>((resolve, reject) => {
    const existing = document.querySelector<HTMLScriptElement>(
      `script[src="${GIS_SCRIPT_URL}"], script[src^="${GIS_SCRIPT_URL}?"]`
    );
    if (existing) {
      if (window.google?.accounts?.id) {
        resolve();
        return;
      }
      existing.addEventListener("load", () => resolve(), { once: true });
      existing.addEventListener(
        "error",
        () => {
          gisScriptPromise = null;
          reject(new Error("Failed to load Google Sign-In script."));
        },
        { once: true }
      );
      return;
    }

    const script = document.createElement("script");
    script.src = GIS_SCRIPT_SRC;
    script.async = true;
    script.defer = true;
    script.onload = () => resolve();
    script.onerror = () => {
      gisScriptPromise = null;
      script.remove();
      reject(new Error("Failed to load Google Sign-In script."));
    };
    document.head.appendChild(script);
  });

  return gisScriptPromise;
}

interface AuthScreenProps {
  authStatus: AuthStatus;
  pathname: string;
  search: string;
  onNavigate: (path: string, replace?: boolean) => void;
  onAuthenticated: (session: AuthSession) => void;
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

interface GoogleSignInSectionProps {
  clientId: string;
  disabled?: boolean;
  onSuccess: (result: AuthLoginResult) => void;
  onError: (message: string) => void;
  onBusyChange?: (busy: boolean) => void;
  inviteToken?: string | null;
}

function GoogleSignInSection({
  clientId,
  disabled = false,
  onSuccess,
  onError,
  onBusyChange,
  inviteToken = null,
}: GoogleSignInSectionProps) {
  const wrapperRef = useRef<HTMLDivElement | null>(null);
  const buttonHostRef = useRef<HTMLDivElement | null>(null);
  const [sdkReady, setSdkReady] = useState(false);
  const [sdkError, setSdkError] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [buttonWidth, setButtonWidth] = useState(0);

  const handlersRef = useRef({ onSuccess, onError, onBusyChange, inviteToken });
  handlersRef.current = { onSuccess, onError, onBusyChange, inviteToken };

  useEffect(() => {
    const el = wrapperRef.current;
    if (!el) return;

    const updateWidth = () => {
      const measured = Math.floor(el.getBoundingClientRect().width);
      if (measured > 0) {
        setButtonWidth(Math.min(400, measured));
      }
    };

    updateWidth();
    if (typeof ResizeObserver === "undefined") return;
    const observer = new ResizeObserver(updateWidth);
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    let cancelled = false;
    setSdkError(false);

    loadGoogleIdentityScript()
      .then(() => {
        if (!cancelled) {
          setSdkReady(true);
        }
      })
      .catch(() => {
        if (!cancelled) {
          setSdkError(true);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [clientId]);

  useEffect(() => {
    if (!sdkReady || !buttonWidth || !buttonHostRef.current) return;
    const googleId = window.google?.accounts?.id;
    if (!googleId) return;

    googleId.initialize({
      client_id: clientId,
      callback: (response: GoogleCredentialResponse) => {
        const idToken = response.credential?.trim();
        if (!idToken) {
          handlersRef.current.onError(
            "Google did not return an authentication token."
          );
          return;
        }

        setSubmitting(true);
        handlersRef.current.onBusyChange?.(true);
        authApi
          .googleLogin(idToken, handlersRef.current.inviteToken)
          .then((session) => {
            handlersRef.current.onSuccess(session);
          })
          .catch((err: unknown) => {
            handlersRef.current.onError(
              err instanceof Error
                ? err.message
                : "Google Sign-In failed. Please try again."
            );
          })
          .finally(() => {
            setSubmitting(false);
            handlersRef.current.onBusyChange?.(false);
          });
      },
    });

    const isLight = document.documentElement.dataset.theme === "light";
    buttonHostRef.current.innerHTML = "";
    googleId.renderButton(buttonHostRef.current, {
      type: "standard",
      theme: isLight ? "outline" : "filled_black",
      size: "large",
      text: "continue_with",
      shape: "rectangular",
      logo_alignment: "left",
      width: String(buttonWidth),
      locale: GIS_LOCALE,
    });
  }, [sdkReady, clientId, buttonWidth]);

  const isBusy = submitting || disabled;
  const buttonReady = sdkReady && buttonWidth > 0;

  return (
    <div className="mb-4">
      <div ref={wrapperRef} className="relative w-full">
        {sdkError ? (
          <div className="rounded-lg border border-subtle bg-elevated/60 px-3 py-2.5 text-center text-xs text-secondary">
            Google Sign-In widget could not load (check content blockers) — use
            email below.
          </div>
        ) : (
          <div className="relative h-[40px] w-full">
            {!buttonReady && (
              <div className="flex h-[40px] w-full items-center justify-center gap-2 rounded-lg border border-strong bg-elevated px-4 text-xs font-medium text-secondary">
                <Loader2 className="h-3.5 w-3.5 animate-spin text-accent-text" />
                <span>Continue with Google</span>
              </div>
            )}
            <div
              ref={buttonHostRef}
              className={`h-full w-full overflow-hidden rounded-lg scheme-light ${
                !buttonReady ? "hidden" : ""
              } ${isBusy ? "pointer-events-none opacity-50" : ""}`}
            />
            {submitting && (
              <div className="absolute inset-0 flex items-center justify-center gap-2 rounded-lg border border-strong bg-card/90 text-xs font-medium text-primary">
                <Loader2 className="h-4 w-4 animate-spin text-accent-text" />
                <span>Signing in with Google...</span>
              </div>
            )}
          </div>
        )}
      </div>

      <div className="mt-4 flex items-center gap-3">
        <div className="h-px flex-1 bg-subtle" />
        <span className="text-xs text-muted">or continue with email</span>
        <div className="h-px flex-1 bg-subtle" />
      </div>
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
  const inviteParam = (queryParams.get("invite") ?? "").trim();

  const [loginFlash, setLoginFlash] = useState<string | null>(null);
  const [registeredEmail, setRegisteredEmail] = useState<string | null>(null);
  const [authConfig, setAuthConfig] = useState<AuthConfig | null>(null);
  const [twoFactorChallenge, setTwoFactorChallenge] = useState<string | null>(null);

  const handleAuthResult = (result: AuthLoginResult) => {
    if (isTwoFactorChallenge(result)) {
      setTwoFactorChallenge(result.challengeToken);
      return;
    }
    setTwoFactorChallenge(null);
    onAuthenticated(result);
  };

  useEffect(() => {
    let cancelled = false;
    authApi
      .config()
      .then((cfg) => {
        if (!cancelled) {
          setAuthConfig(cfg);
        }
      })
      .catch(() => {
        if (!cancelled) {
          setAuthConfig({ googleEnabled: false, googleClientId: null });
        }
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const [invite, setInvite] = useState<{
    token: string;
    status: "checking" | "valid" | "invalid";
    reason?: string;
  } | null>(null);

  useEffect(() => {
    if (!inviteParam) {
      setInvite(null);
      return;
    }
    let cancelled = false;
    setInvite({ token: inviteParam, status: "checking" });
    authApi
      .validateInvite(inviteParam)
      .then((result) => {
        if (cancelled) return;
        setInvite({
          token: inviteParam,
          status: result.valid ? "valid" : "invalid",
          reason: result.reason,
        });
      })
      .catch(() => {
        if (!cancelled) {
          setInvite({
            token: inviteParam,
            status: "invalid",
            reason: "We could not verify this invite link.",
          });
        }
      });
    return () => {
      cancelled = true;
    };
  }, [inviteParam]);

  const inviteToken =
    invite?.status === "valid" && invite.token === inviteParam
      ? inviteParam
      : null;
  const inviteChecking =
    Boolean(inviteParam) && (!invite || invite.status === "checking");
  const inviteInvalid = Boolean(inviteParam) && invite?.status === "invalid";
  const registrationAllowed =
    (authStatus.registrationAllowed ||
      (inviteToken !== null && authStatus.registrationMode !== "Disabled")) &&
    authStatus.hasUsers;
  const inviteLanding =
    Boolean(inviteParam) &&
    !registeredEmail &&
    (cleanPath === "/login" || cleanPath === "/register" || cleanPath === "/");

  useEffect(() => {
    if (registeredEmail || inviteChecking) return;

    if (!registrationAllowed && cleanPath === "/register") {
      onNavigate("/login", true);
    }
  }, [registrationAllowed, cleanPath, registeredEmail, inviteChecking, onNavigate]);

  const view = registeredEmail
    ? "register"
    : inviteLanding && inviteToken && registrationAllowed
      ? "register"
      : resolveView(cleanPath, registrationAllowed);

  const googleClientId =
    authConfig?.googleEnabled && authConfig.googleClientId
      ? authConfig.googleClientId
      : null;

  if (inviteLanding && (inviteChecking || inviteInvalid)) {
    return (
      <AuthCard>
        {inviteChecking ? (
          <div className="flex items-center justify-center gap-2 py-8 text-xs text-secondary">
            <Loader2 className="h-4 w-4 animate-spin text-accent-text" />
            Checking invite link...
          </div>
        ) : (
          <div className="mx-auto w-full max-w-[400px]">
            <div className="mb-4 flex items-start gap-2 rounded-lg border border-warning/30 bg-warning/10 p-3 text-xs text-warning">
              <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-warning" />
              <div>
                <p className="font-medium">
                  {invite?.reason ?? "This invite link is not valid."}
                </p>
                <p className="mt-1 text-secondary">
                  Please ask your administrator for a new invite link.
                </p>
              </div>
            </div>
            <button
              type="button"
              onClick={() => onNavigate("/login")}
              className="flex h-[40px] w-full items-center justify-center rounded-lg border border-strong bg-elevated/80 px-4 text-sm font-medium text-primary transition hover:bg-elevated cursor-pointer"
            >
              Go to Sign In
            </button>
          </div>
        )}
      </AuthCard>
    );
  }

  if (twoFactorChallenge) {
    return (
      <AuthCard>
        <TwoFactorLoginStep
          challengeToken={twoFactorChallenge}
          onVerified={(session) => {
            setTwoFactorChallenge(null);
            onAuthenticated(session);
          }}
          onBack={() => {
            setTwoFactorChallenge(null);
            onNavigate("/login");
          }}
        />
      </AuthCard>
    );
  }

  return (
    <AuthCard>
      {view === "login" && (
        <LoginView
          registrationAllowed={registrationAllowed}
          googleClientId={googleClientId}
          flashMessage={loginFlash}
          onClearFlash={() => setLoginFlash(null)}
          onNavigate={onNavigate}
          onAuthenticated={handleAuthResult}
        />
      )}

      {view === "register" && (
        <RegisterView
          registrationAllowed={registrationAllowed}
          inviteToken={inviteToken}
          googleClientId={googleClientId}
          registeredEmail={registeredEmail}
          onRegistered={(email) => setRegisteredEmail(email)}
          onBackToLogin={() => {
            setRegisteredEmail(null);
            onNavigate("/login");
          }}
          onNavigate={onNavigate}
          onAuthenticated={handleAuthResult}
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
            setLoginFlash(
              "Your password has been reset. You can now sign in."
            );
            onNavigate("/login");
          }}
          onNavigate={onNavigate}
        />
      )}
    </AuthCard>
  );
}

interface LoginViewProps {
  registrationAllowed: boolean;
  googleClientId: string | null;
  flashMessage: string | null;
  onClearFlash: () => void;
  onNavigate: (path: string) => void;
  onAuthenticated: (result: AuthLoginResult) => void;
}

function LoginView({
  registrationAllowed,
  googleClientId,
  flashMessage,
  onClearFlash,
  onNavigate,
  onAuthenticated,
}: LoginViewProps) {
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [googleBusy, setGoogleBusy] = useState(false);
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
      const session = await authApi.login(email.trim(), password);
      onAuthenticated(session);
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

  const busy = submitting || googleBusy;

  return (
    <div className="mx-auto w-full max-w-[400px]">
      <h2 className="mb-1 text-center text-base font-semibold text-primary">
        Sign in to your account
      </h2>
      <p className="mb-5 text-center text-xs text-secondary">
        Enter your credentials to manage your infrastructure
      </p>

      {flashMessage && (
        <div className="mb-4 flex items-start gap-2 rounded-lg border border-success/30 bg-success/10 p-3 text-xs text-success">
          <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-success" />
          <span>{flashMessage}</span>
        </div>
      )}

      {emailNotConfirmed ? (
        <div className="mb-4 rounded-lg border border-warning/30 bg-warning/10 p-3 text-xs text-warning">
          <div className="flex items-start gap-2">
            <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-warning" />
            <div className="flex-1">
              <p className="font-medium text-warning">Email not confirmed</p>
              <p className="mt-0.5 text-secondary">
                {error ||
                  "Please verify your email address before signing in."}
              </p>
              <button
                type="button"
                onClick={() => void handleResend()}
                disabled={resending}
                className="mt-2.5 inline-flex items-center gap-1.5 rounded-md border border-warning/40 bg-warning/15 px-2.5 py-1 text-xs font-medium text-warning transition hover:bg-warning/25 disabled:opacity-50 cursor-pointer"
              >
                {resending ? (
                  <Loader2 className="h-3.5 w-3.5 animate-spin" />
                ) : (
                  <RefreshCw className="h-3.5 w-3.5" />
                )}
                Resend email
              </button>
              {resendSuccess && (
                <p className="mt-2 text-success">{resendSuccess}</p>
              )}
            </div>
          </div>
        </div>
      ) : (
        error && (
          <div className="mb-4 flex items-start gap-2 rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">
            <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-danger" />
            <span>{error}</span>
          </div>
        )
      )}

      {googleClientId && (
        <GoogleSignInSection
          clientId={googleClientId}
          disabled={submitting}
          onBusyChange={(b) => {
            setGoogleBusy(b);
            if (b) {
              setError(null);
              setEmailNotConfirmed(false);
              onClearFlash();
            }
          }}
          onSuccess={onAuthenticated}
          onError={(msg) => {
            setEmailNotConfirmed(false);
            setError(msg);
          }}
        />
      )}

      <form onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
        <div>
          <label className="mb-1.5 block text-xs font-medium text-secondary">
            Email
          </label>
          <input
            type="email"
            required
            autoComplete="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="you@example.com"
            className="h-[40px] w-full rounded-lg border border-strong bg-input px-3 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
          />
        </div>

        <div>
          <div className="mb-1.5 flex items-center justify-between">
            <label className="block text-xs font-medium text-secondary">
              Password
            </label>
            <button
              type="button"
              onClick={() => onNavigate("/forgot-password")}
              className="text-xs font-medium text-accent-text transition hover:underline cursor-pointer"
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
            className="h-[40px] w-full rounded-lg border border-strong bg-input px-3 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
          />
        </div>

        <button
          type="submit"
          disabled={busy}
          className="flex h-[40px] w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 text-sm font-medium text-accent-foreground transition hover:bg-accent-hover active:bg-accent disabled:opacity-50 cursor-pointer"
        >
          {submitting && <Loader2 className="h-4 w-4 animate-spin" />}
          Sign In
        </button>
      </form>

      {registrationAllowed && (
        <button
          type="button"
          onClick={() => onNavigate("/register")}
          disabled={busy}
          className="mt-3 flex h-[40px] w-full items-center justify-center rounded-lg border border-strong bg-elevated/80 px-4 text-sm font-medium text-primary transition hover:border-strong hover:bg-elevated disabled:opacity-50 cursor-pointer"
        >
          Create account
        </button>
      )}
    </div>
  );
}

interface RegisterViewProps {
  registrationAllowed: boolean;
  inviteToken: string | null;
  googleClientId: string | null;
  registeredEmail: string | null;
  onRegistered: (email: string) => void;
  onBackToLogin: () => void;
  onNavigate: (path: string) => void;
  onAuthenticated: (result: AuthLoginResult) => void;
  onRefreshStatus: () => Promise<void>;
}

function RegisterView({
  registrationAllowed,
  inviteToken,
  googleClientId,
  registeredEmail,
  onRegistered,
  onBackToLogin,
  onNavigate,
  onAuthenticated,
  onRefreshStatus,
}: RegisterViewProps) {
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [googleBusy, setGoogleBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  if (registeredEmail) {
    return (
      <div className="text-center">
        <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-accent/15 ring-1 ring-accent/30">
          <MailCheck className="h-6 w-6 text-accent-text" />
        </div>
        <h2 className="text-base font-semibold text-primary">
          Check your email
        </h2>
        <p className="mt-2 text-xs leading-relaxed text-secondary">
          We sent a verification link to{" "}
          <span className="font-medium text-primary">{registeredEmail}</span>.
          Open the link to confirm your account before signing in.
        </p>
        <button
          type="button"
          onClick={onBackToLogin}
          className="mt-6 inline-flex w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 py-2.5 text-sm font-medium text-accent-foreground transition hover:bg-accent-hover cursor-pointer"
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
      await authApi.register(normalized, password, inviteToken);
      onRegistered(normalized);
      await onRefreshStatus();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Registration failed.");
    } finally {
      setSubmitting(false);
    }
  };

  const busy = submitting || googleBusy;

  return (
    <div className="mx-auto w-full max-w-[400px]">
      <h2 className="mb-1 text-center text-base font-semibold text-primary">
        Create an account
      </h2>
      <p className="mb-5 text-center text-xs text-secondary">
        Register a new SindriLab account
      </p>

      {inviteToken && (
        <div className="mb-4 flex items-center gap-2 rounded-lg border border-accent/30 bg-accent/10 p-3 text-xs font-medium text-accent-text">
          <MailCheck className="h-4 w-4 shrink-0" />
          <span>You've been invited to join SindriLab</span>
        </div>
      )}

      {error && (
        <div className="mb-4 flex items-start gap-2 rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">
          <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-danger" />
          <span>{error}</span>
        </div>
      )}

      {googleClientId && (
        <GoogleSignInSection
          clientId={googleClientId}
          disabled={submitting}
          inviteToken={inviteToken}
          onBusyChange={(b) => {
            setGoogleBusy(b);
            if (b) setError(null);
          }}
          onSuccess={onAuthenticated}
          onError={(msg) => setError(msg)}
        />
      )}

      <form onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
        <div>
          <label className="mb-1.5 block text-xs font-medium text-secondary">
            Email
          </label>
          <input
            type="email"
            required
            autoComplete="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="you@example.com"
            className="h-[40px] w-full rounded-lg border border-strong bg-input px-3 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
          />
        </div>

        <div>
          <label className="mb-1.5 block text-xs font-medium text-secondary">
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
            className="h-[40px] w-full rounded-lg border border-strong bg-input px-3 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
          />
        </div>

        <div>
          <label className="mb-1.5 block text-xs font-medium text-secondary">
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
            className="h-[40px] w-full rounded-lg border border-strong bg-input px-3 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
          />
        </div>

        <button
          type="submit"
          disabled={busy}
          className="flex h-[40px] w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 text-sm font-medium text-accent-foreground transition hover:bg-accent-hover active:bg-accent disabled:opacity-50 cursor-pointer"
        >
          {submitting && <Loader2 className="h-4 w-4 animate-spin" />}
          Create account
        </button>
      </form>

      <div className="mt-5 border-t border-subtle pt-4 text-center text-xs text-secondary">
        Already have an account?{" "}
        <button
          type="button"
          onClick={() => onNavigate("/login")}
          className="font-medium text-accent-text transition hover:underline cursor-pointer"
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
          <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-accent/15 ring-1 ring-accent/30">
            <Loader2 className="h-6 w-6 animate-spin text-accent-text" />
          </div>
          <h2 className="text-base font-semibold text-primary">
            Verifying email
          </h2>
          <p className="mt-2 text-xs text-secondary">{message}</p>
        </>
      )}

      {status === "success" && (
        <>
          <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-success/15 ring-1 ring-success/30">
            <CheckCircle2 className="h-6 w-6 text-success" />
          </div>
          <h2 className="text-base font-semibold text-primary">
            Email verified
          </h2>
          <p className="mt-2 text-xs text-secondary">{message}</p>
          <button
            type="button"
            onClick={() => onNavigate("/login")}
            className="mt-6 inline-flex w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 py-2.5 text-sm font-medium text-accent-foreground transition hover:bg-accent-hover cursor-pointer"
          >
            Sign In
          </button>
        </>
      )}

      {status === "error" && (
        <>
          <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-danger/15 ring-1 ring-danger/30">
            <AlertCircle className="h-6 w-6 text-danger" />
          </div>
          <h2 className="text-base font-semibold text-primary">
            Verification failed
          </h2>
          <p className="mt-2 text-xs text-secondary">{message}</p>
          <button
            type="button"
            onClick={() => onNavigate("/login")}
            className="mt-6 inline-flex w-full items-center justify-center gap-2 rounded-lg border border-strong bg-elevated px-4 py-2.5 text-sm font-medium text-primary transition hover:bg-card-hover cursor-pointer"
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
        <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-accent/15 ring-1 ring-accent/30">
          <MailCheck className="h-6 w-6 text-accent-text" />
        </div>
        <h2 className="text-base font-semibold text-primary">
          Check your email
        </h2>
        <p className="mt-2 text-xs leading-relaxed text-secondary">
          {sentMessage}
        </p>
        <button
          type="button"
          onClick={() => onNavigate("/login")}
          className="mt-6 inline-flex w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 py-2.5 text-sm font-medium text-accent-foreground transition hover:bg-accent-hover cursor-pointer"
        >
          Back to Sign In
        </button>
      </div>
    );
  }

  return (
    <div>
      <h2 className="mb-1 text-center text-base font-semibold text-primary">
        Reset your password
      </h2>
      <p className="mb-5 text-center text-xs text-secondary">
        Enter your email address and we&apos;ll send you a password reset link
      </p>

      {error && (
        <div className="mb-4 flex items-start gap-2 rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">
          <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-danger" />
          <span>{error}</span>
        </div>
      )}

      <form onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
        <div>
          <label className="mb-1.5 block text-xs font-medium text-secondary">
            Email
          </label>
          <input
            type="email"
            required
            autoComplete="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="you@example.com"
            className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
          />
        </div>

        <button
          type="submit"
          disabled={submitting}
          className="flex w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 py-2.5 text-sm font-medium text-accent-foreground transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
        >
          {submitting && <Loader2 className="h-4 w-4 animate-spin" />}
          Send Reset Link
        </button>
      </form>

      <div className="mt-5 border-t border-subtle pt-4 text-center">
        <button
          type="button"
          onClick={() => onNavigate("/login")}
          className="inline-flex items-center gap-1.5 text-xs font-medium text-secondary transition hover:text-primary cursor-pointer"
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
      <h2 className="mb-1 text-center text-base font-semibold text-primary">
        Choose a new password
      </h2>
      <p className="mb-5 text-center text-xs text-secondary">
        Enter a new password for your SindriLab account
      </p>

      {error && (
        <div className="mb-4 flex items-start gap-2 rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">
          <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-danger" />
          <span>{error}</span>
        </div>
      )}

      <form onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
        <div>
          <label className="mb-1.5 block text-xs font-medium text-secondary">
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
            className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
          />
        </div>

        <div>
          <label className="mb-1.5 block text-xs font-medium text-secondary">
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
            className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent"
          />
        </div>

        <button
          type="submit"
          disabled={submitting || !token}
          className="flex w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 py-2.5 text-sm font-medium text-accent-foreground transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
        >
          {submitting && <Loader2 className="h-4 w-4 animate-spin" />}
          Reset Password
        </button>
      </form>

      <div className="mt-5 border-t border-subtle pt-4 text-center">
        <button
          type="button"
          onClick={() => onNavigate("/login")}
          className="inline-flex items-center gap-1.5 text-xs font-medium text-secondary transition hover:text-primary cursor-pointer"
        >
          <ArrowLeft className="h-3.5 w-3.5" />
          Back to Sign In
        </button>
      </div>
    </div>
  );
}
