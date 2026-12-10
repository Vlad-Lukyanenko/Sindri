import { useEffect, useRef, useState, type FormEvent } from "react";
import { ArrowLeft, ArrowRight, Check, ChevronDown, Eye, EyeOff, Loader2 } from "lucide-react";
import { ApiError, authApi } from "../api";
import { applyTheme, getStoredTheme, THEMES, type ThemeId } from "../themes/themes";
import type { AuthSession } from "../types";
import { AuthCard } from "./AuthCard";

interface SetupWizardProps {
  onCompleted: (session: AuthSession) => void;
  onRefreshStatus: () => Promise<void>;
}

const inputClass = "h-10 w-full rounded-lg border border-strong bg-input px-3 text-sm text-primary placeholder-secondary focus:border-accent focus:outline-none focus:ring-1 focus:ring-accent";
const primaryButtonClass = "flex min-h-10 items-center justify-center gap-2 rounded-lg bg-accent px-4 py-2 text-sm font-medium text-accent-foreground hover:bg-accent-hover disabled:opacity-50 cursor-pointer";

function PasswordStrength({ password }: { password: string }) {
  const varied = [/[a-z]/, /[A-Z]/, /[0-9]/, /[^A-Za-z0-9]/]
    .filter((pattern) => pattern.test(password)).length;
  const strength = password.length >= 16 || (password.length >= 12 && varied >= 3)
    ? 3
    : password.length >= 8 && (password.length >= 12 || varied >= 3) ? 2 : 1;
  const label = ["", "Weak", "Fair", "Strong"][strength];
  const color = ["", "bg-danger", "bg-warning", "bg-success"][strength];

  return (
    <div id="setup-password-hint" className="mt-2 space-y-1.5 text-xs text-secondary">
      {password && (
        <div className="flex items-center gap-2">
          <div className="flex flex-1 gap-1" aria-hidden="true">
            {[1, 2, 3].map((level) => (
              <span key={level} className={`h-1 flex-1 rounded-full ${level <= strength ? color : "bg-subtle"}`} />
            ))}
          </div>
          <span>{label}</span>
        </div>
      )}
      <p>Use at least 8 characters.</p>
    </div>
  );
}

export function SetupWizard({ onCompleted, onRefreshStatus }: SetupWizardProps) {
  const [step, setStep] = useState<1 | 2>(1);
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [confirmation, setConfirmation] = useState("");
  const [showPassword, setShowPassword] = useState(false);
  const [theme, setTheme] = useState<ThemeId>(getStoredTheme);
  const [allowRegistration, setAllowRegistration] = useState(false);
  const [googleClientId, setGoogleClientId] = useState("");
  const [googleOpen, setGoogleOpen] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);

  useEffect(() => {
    heading.current?.focus();
  }, [step]);

  useEffect(() => () => {
    applyTheme(getStoredTheme(), false);
  }, []);

  const continueSetup = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (password !== confirmation) {
      setError("Passwords do not match.");
      return;
    }
    setError(null);
    setStep(2);
  };

  const completeSetup = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (submitting) return;

    setError(null);
    setSubmitting(true);
    try {
      const session = await authApi.setup({
        email: email.trim(),
        password,
        allowRegistration,
        googleClientId: googleClientId.trim() || undefined,
        theme,
      });
      onCompleted(session);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Unable to complete setup.");
      if (err instanceof ApiError && err.code === "SETUP_ALREADY_COMPLETED") {
        await onRefreshStatus();
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <AuthCard>
      <p className="mb-2 text-center text-xs font-medium text-accent-text">Step {step} of 2</p>
      <h2 ref={heading} tabIndex={-1} className="mb-5 text-center text-base font-semibold text-primary">
        {step === 1 ? "Create Administrator Account" : "Workspace Preferences"}
      </h2>

      {error && (
        <p id="setup-error" role="alert" className="mb-4 rounded-lg border border-danger/30 bg-danger/10 p-3 text-xs text-danger">
          {error}
        </p>
      )}

      {step === 1 ? (
        <form key="account" className="space-y-4" onSubmit={continueSetup}>
          <div>
            <label htmlFor="setup-email" className="mb-1.5 block text-xs font-medium text-secondary">Admin Email</label>
            <input id="setup-email" type="email" autoComplete="email" required maxLength={255}
              className={inputClass} value={email} onChange={(event) => setEmail(event.target.value)} />
          </div>

          <div>
            <label htmlFor="setup-password" className="mb-1.5 block text-xs font-medium text-secondary">Password</label>
            <div className="relative">
              <input id="setup-password" type={showPassword ? "text" : "password"} autoComplete="new-password"
                required minLength={8} aria-describedby="setup-password-hint" className={`${inputClass} pr-12`}
                value={password} onChange={(event) => { setPassword(event.target.value); setError(null); }} />
              <button type="button" aria-label={showPassword ? "Hide password" : "Show password"}
                className="absolute inset-y-0 right-0 grid w-11 place-items-center rounded-lg text-secondary hover:text-primary cursor-pointer"
                onClick={() => setShowPassword(!showPassword)}>
                {showPassword ? <EyeOff size={16} aria-hidden="true" /> : <Eye size={16} aria-hidden="true" />}
              </button>
            </div>
            <PasswordStrength password={password} />
          </div>

          <div>
            <label htmlFor="setup-confirmation" className="mb-1.5 block text-xs font-medium text-secondary">Confirm Password</label>
            <input id="setup-confirmation" type="password" autoComplete="new-password" required minLength={8}
              aria-invalid={Boolean(error)} aria-describedby={error ? "setup-error" : undefined}
              className={inputClass} value={confirmation}
              onChange={(event) => { setConfirmation(event.target.value); setError(null); }} />
          </div>

          <button type="submit" className={`${primaryButtonClass} w-full`}>
            Continue <ArrowRight size={16} aria-hidden="true" />
          </button>
        </form>
      ) : (
        <form key="preferences" className="space-y-4" onSubmit={(event) => void completeSetup(event)}>
          <fieldset disabled={submitting}>
            <legend className="mb-2 text-xs font-medium text-secondary">Theme</legend>
            <div className="grid grid-cols-2 gap-2">
              {THEMES.map(({ id, name, icon: Icon }) => (
                <label key={id} className="relative block cursor-pointer">
                  <input type="radio" name="setup-theme" value={id} checked={theme === id}
                    className="peer sr-only" onChange={() => { applyTheme(id, false); setTheme(id); }} />
                  <span className="flex h-full flex-col gap-2 rounded-lg border border-strong bg-input p-2.5 text-xs font-medium peer-checked:border-accent peer-focus-visible:outline-2 peer-focus-visible:outline-accent hover:bg-card-hover">
                    <span data-theme={id} aria-hidden="true" className="flex h-7 items-center gap-1.5 rounded border border-strong bg-app px-2">
                      <span className="h-3 w-5 rounded-sm border border-strong bg-card" />
                      <span className="h-2 w-7 rounded-full bg-accent" />
                    </span>
                    <span className="flex items-center gap-1.5">
                      <Icon size={14} aria-hidden="true" className="shrink-0 text-secondary" />
                      {id === "midnight" ? "Midnight" : name}
                      {theme === id && <Check size={14} aria-hidden="true" className="ml-auto shrink-0 text-accent-text" />}
                    </span>
                  </span>
                </label>
              ))}
            </div>
          </fieldset>

          <label className="flex items-start gap-3 rounded-lg border border-subtle bg-app/50 p-3 cursor-pointer">
            <span className="flex-1 space-y-1">
              <span className="block text-xs font-medium">Allow public user registration</span>
              <span id="setup-registration-hint" className="block text-xs leading-relaxed text-secondary">
                Keep signup closed until you’re ready to invite users. You can enable it later in admin settings.
              </span>
            </span>
            <input type="checkbox" role="switch" checked={allowRegistration} disabled={submitting}
              aria-label="Allow public user registration" aria-describedby="setup-registration-hint"
              className="peer sr-only" onChange={(event) => setAllowRegistration(event.target.checked)} />
            <span aria-hidden="true" className="relative mt-0.5 h-6 w-11 shrink-0 rounded-full border border-strong bg-elevated after:absolute after:top-[3px] after:left-[3px] after:h-4 after:w-4 after:rounded-full after:bg-secondary after:transition-transform peer-checked:border-accent peer-checked:bg-accent peer-checked:after:translate-x-5 peer-checked:after:bg-accent-foreground peer-focus-visible:outline-2 peer-focus-visible:outline-accent" />
          </label>

          <div className="rounded-lg border border-subtle bg-app/50">
            <button type="button" aria-expanded={googleOpen} aria-controls="setup-google" disabled={submitting}
              className="flex min-h-10 w-full items-center justify-between gap-2 rounded-lg px-3 text-left text-xs font-medium hover:bg-card-hover cursor-pointer"
              onClick={() => setGoogleOpen(!googleOpen)}>
              Optional: Google Sign-In
              <ChevronDown size={16} aria-hidden="true" className={`text-secondary transition-transform ${googleOpen ? "rotate-180" : ""}`} />
            </button>
            <div id="setup-google" hidden={!googleOpen} className="px-3 pb-3">
              <label htmlFor="setup-google-client" className="mb-1.5 block text-xs text-secondary">Google Client ID</label>
              <input id="setup-google-client" type="text" autoComplete="off" maxLength={500}
                placeholder="…apps.googleusercontent.com" disabled={submitting} className={inputClass}
                value={googleClientId} onChange={(event) => setGoogleClientId(event.target.value)} />
            </div>
          </div>

          <div className="flex gap-2">
            <button type="button" disabled={submitting}
              className="flex min-h-10 items-center justify-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 text-sm font-medium hover:bg-card-hover disabled:opacity-50 cursor-pointer"
              onClick={() => { setError(null); setStep(1); }}>
              <ArrowLeft size={16} aria-hidden="true" /> Back
            </button>
            <button type="submit" disabled={submitting} className={`${primaryButtonClass} flex-1`}>
              {submitting && <Loader2 size={16} className="animate-spin" aria-hidden="true" />}
              {submitting ? "Completing setup…" : "Complete Setup"}
            </button>
          </div>
        </form>
      )}
    </AuthCard>
  );
}
