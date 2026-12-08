import { useEffect, useState } from "react";
import {
  Check,
  CheckCircle2,
  Download,
  Palette,
  Settings as SettingsIcon,
  Smartphone,
  X,
} from "lucide-react";
import { THEMES, type ThemeDefinition, type ThemeId } from "../themes/themes";

type SettingsSectionId = "appearance";

interface SettingsSection {
  id: SettingsSectionId;
  label: string;
  description: string;
  icon: typeof Palette;
}

const SETTINGS_SECTIONS: readonly SettingsSection[] = [
  {
    id: "appearance",
    label: "Appearance",
    description: "Customize the color theme and visual style of SindriLab.",
    icon: Palette,
  },
] as const;

interface SettingsModalProps {
  currentTheme: ThemeId;
  userEmail: string;
  savingTheme?: boolean;
  themeError?: string | null;
  canInstallPwa?: boolean;
  isPwaStandalone?: boolean;
  installingPwa?: boolean;
  onSelectTheme: (themeId: ThemeId) => void;
  onInstallPwa?: () => void;
  onClose: () => void;
}

function ThemePreviewSwatch({ theme }: { theme: ThemeDefinition }) {
  const { bg, sidebar, card, accent } = theme.preview;
  const lineColor = theme.isDark ? "rgba(255,255,255,0.14)" : "rgba(15,23,42,0.12)";
  const lineSoft = theme.isDark ? "rgba(255,255,255,0.08)" : "rgba(15,23,42,0.07)";

  return (
    <div
      className="relative h-24 w-full overflow-hidden rounded-lg border border-strong/70"
      style={{ backgroundColor: bg }}
      aria-hidden="true"
    >
      <div className="flex h-full">
        {/* Mini sidebar */}
        <div
          className="flex w-1/4 flex-col justify-between border-r p-2"
          style={{ backgroundColor: sidebar, borderColor: lineSoft }}
        >
          <div className="space-y-1.5">
            <div
              className="h-2 w-3/4 rounded-xs"
              style={{ backgroundColor: accent }}
            />
            <div
              className="h-1.5 w-full rounded-xs"
              style={{ backgroundColor: lineColor }}
            />
            <div
              className="h-1.5 w-4/5 rounded-xs"
              style={{ backgroundColor: lineSoft }}
            />
          </div>
          <div
            className="h-1.5 w-2/3 rounded-xs"
            style={{ backgroundColor: lineSoft }}
          />
        </div>

        {/* Mini main content */}
        <div className="flex flex-1 flex-col gap-2 p-2.5">
          <div className="flex items-center justify-between">
            <div
              className="h-2 w-1/3 rounded-xs"
              style={{ backgroundColor: lineColor }}
            />
            <div
              className="h-2.5 w-8 rounded-xs"
              style={{ backgroundColor: accent }}
            />
          </div>

          <div className="grid flex-1 grid-cols-2 gap-1.5">
            <div
              className="flex flex-col justify-between rounded border p-1.5"
              style={{ backgroundColor: card, borderColor: lineSoft }}
            >
              <div
                className="h-1.5 w-2/3 rounded-xs"
                style={{ backgroundColor: lineColor }}
              />
              <div
                className="h-1 w-full rounded-xs"
                style={{ backgroundColor: accent, opacity: 0.75 }}
              />
            </div>
            <div
              className="flex flex-col justify-between rounded border p-1.5"
              style={{ backgroundColor: card, borderColor: lineSoft }}
            >
              <div
                className="h-1.5 w-1/2 rounded-xs"
                style={{ backgroundColor: lineColor }}
              />
              <div
                className="h-1 w-3/4 rounded-xs"
                style={{ backgroundColor: lineSoft }}
              />
            </div>
          </div>
        </div>
      </div>

      {/* Swatch color dots */}
      <div className="absolute bottom-1.5 right-1.5 flex items-center gap-1 rounded-full bg-black/35 px-1.5 py-0.5 backdrop-blur-xs">
        {[bg, sidebar, card, accent].map((hex, i) => (
          <span
            key={i}
            className="h-2 w-2 rounded-full ring-1 ring-white/25"
            style={{ backgroundColor: hex }}
          />
        ))}
      </div>
    </div>
  );
}

export function SettingsModal({
  currentTheme,
  userEmail,
  savingTheme = false,
  themeError = null,
  canInstallPwa = false,
  isPwaStandalone = false,
  installingPwa = false,
  onSelectTheme,
  onInstallPwa,
  onClose,
}: SettingsModalProps) {
  const [activeSection, setActiveSection] = useState<SettingsSectionId>("appearance");

  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        onClose();
      }
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [onClose]);

  const currentSection =
    SETTINGS_SECTIONS.find((s) => s.id === activeSection) ?? SETTINGS_SECTIONS[0];

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
      onClick={(e) => {
        if (e.target === e.currentTarget) {
          onClose();
        }
      }}
    >
      <div className="flex max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-3xl flex-col overflow-hidden rounded-2xl border border-subtle bg-card shadow-2xl">
        {/* Header */}
        <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
          <div className="flex items-center gap-2.5">
            <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
              <SettingsIcon className="h-4 w-4" />
            </div>
            <div>
              <h2 className="text-sm font-semibold text-primary">Settings</h2>
              <p className="text-xs text-muted">{userEmail}</p>
            </div>
          </div>

          <button
            type="button"
            onClick={onClose}
            title="Close settings"
            className="rounded-lg p-1.5 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        {/* Body with extensible sidebar sections */}
        <div className="flex min-h-0 flex-1 flex-col sm:flex-row">
          <nav className="shrink-0 border-b border-subtle bg-sidebar/60 p-3 sm:w-48 sm:border-b-0 sm:border-r">
            <div className="flex gap-1 sm:flex-col">
              {SETTINGS_SECTIONS.map((section) => {
                const Icon = section.icon;
                const isActive = section.id === activeSection;
                return (
                  <button
                    key={section.id}
                    type="button"
                    onClick={() => setActiveSection(section.id)}
                    className={`flex items-center gap-2.5 rounded-lg px-3 py-2 text-xs font-medium transition cursor-pointer ${
                      isActive
                        ? "bg-elevated text-primary ring-1 ring-accent/40"
                        : "text-secondary hover:bg-card-hover/60 hover:text-primary"
                    }`}
                  >
                    <Icon
                      className={`h-3.5 w-3.5 shrink-0 ${
                        isActive ? "text-accent-text" : "text-muted"
                      }`}
                    />
                    <span>{section.label}</span>
                  </button>
                );
              })}
            </div>
          </nav>

          <div className="flex-1 overflow-y-auto p-5">
            <div className="mb-4">
              <h3 className="text-sm font-semibold text-primary">
                {currentSection.label}
              </h3>
              <p className="mt-0.5 text-xs text-secondary">
                {currentSection.description}
              </p>
            </div>

            {activeSection === "appearance" && (
              <div className="space-y-4">
                <div className="flex items-center justify-between">
                  <div>
                    <h4 className="text-xs font-semibold uppercase tracking-wider text-muted">
                      Theme
                    </h4>
                    <p className="mt-0.5 text-xs text-secondary">
                      Saved to your account and synced across sessions.
                    </p>
                  </div>
                  {savingTheme && (
                    <span className="text-[11px] font-medium text-muted">
                      Saving...
                    </span>
                  )}
                </div>

                {themeError && (
                  <div className="rounded-lg border border-rose-500/30 bg-rose-500/10 px-3 py-2 text-xs text-rose-300">
                    {themeError}
                  </div>
                )}

                <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
                  {THEMES.map((theme) => {
                    const isSelected = theme.id === currentTheme;
                    return (
                      <button
                        key={theme.id}
                        type="button"
                        onClick={() => onSelectTheme(theme.id)}
                        aria-pressed={isSelected}
                        className={`group flex flex-col rounded-xl border p-2.5 text-left transition cursor-pointer ${
                          isSelected
                            ? "border-accent bg-accent/10 ring-2 ring-accent/30"
                            : "border-subtle bg-app/50 hover:border-strong hover:bg-card-hover/50"
                        }`}
                      >
                        <ThemePreviewSwatch theme={theme} />

                        <div className="mt-2.5 flex items-center justify-between gap-2">
                          <span className="text-xs font-semibold text-primary">
                            {theme.name}
                          </span>
                          <span
                            className={`flex h-4 w-4 shrink-0 items-center justify-center rounded-full transition ${
                              isSelected
                                ? "bg-accent text-white"
                                : "border border-strong bg-transparent"
                            }`}
                          >
                            {isSelected && <Check className="h-2.5 w-2.5 stroke-[3]" />}
                          </span>
                        </div>

                        <p className="mt-1 text-[11px] leading-relaxed text-secondary">
                          {theme.description}
                        </p>
                      </button>
                    );
                  })}
                </div>

                {/* Progressive Web App (PWA) Installation */}
                <div className="border-t border-subtle pt-5">
                  <div className="flex items-start justify-between gap-3">
                    <div className="flex items-start gap-2.5">
                      <div className="mt-0.5 flex h-7 w-7 shrink-0 items-center justify-center rounded-lg border border-subtle bg-elevated text-accent-text">
                        <Smartphone className="h-3.5 w-3.5" />
                      </div>
                      <div>
                        <h4 className="text-xs font-semibold uppercase tracking-wider text-muted">
                          Progressive Web App (PWA)
                        </h4>
                        <p className="mt-0.5 text-xs text-secondary">
                          Install SindriLab on your device for a dedicated app window and quick access.
                        </p>
                      </div>
                    </div>
                  </div>

                  <div className="mt-3 rounded-xl border border-subtle bg-app/50 p-3.5">
                    {isPwaStandalone ? (
                      <div className="flex items-center justify-between gap-3">
                        <span className="text-xs text-secondary">
                          SindriLab is currently running as an installed app.
                        </span>
                        <span className="inline-flex shrink-0 items-center gap-1.5 rounded-full border border-accent/30 bg-accent/10 px-2.5 py-1 text-[11px] font-medium text-accent-text">
                          <CheckCircle2 className="h-3.5 w-3.5 shrink-0" />
                          Installed (Standalone Mode)
                        </span>
                      </div>
                    ) : canInstallPwa && onInstallPwa ? (
                      <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
                        <span className="text-xs text-secondary">
                          Install SindriLab directly from your browser.
                        </span>
                        <button
                          type="button"
                          onClick={onInstallPwa}
                          disabled={installingPwa}
                          className="inline-flex shrink-0 items-center justify-center gap-2 rounded-lg bg-accent px-3.5 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                        >
                          <Download className="h-3.5 w-3.5 shrink-0" />
                          <span>
                            {installingPwa ? "Installing..." : "Install SindriLab App"}
                          </span>
                        </button>
                      </div>
                    ) : (
                      <p className="text-xs text-secondary">
                        To install on mobile or desktop, use your browser menu → &ldquo;Install App&rdquo; or &ldquo;Add to Home Screen&rdquo;
                      </p>
                    )}
                  </div>
                </div>
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
