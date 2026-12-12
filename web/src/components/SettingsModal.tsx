import { useCallback, useEffect, useState, type FormEvent } from "react";
import {
  AlertTriangle,
  Bell,
  Check,
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  Download,
  Eye,
  EyeOff,
  Loader2,
  Lock,
  Palette,
  RefreshCw,
  Rocket,
  Send,
  Settings as SettingsIcon,
  ShieldCheck,
  SlidersHorizontal,
  Smartphone,
  X,
} from "lucide-react";
import { alertsApi } from "../api";
import { THEMES, type ThemeDefinition, type ThemeId } from "../themes/themes";
import type { ActiveIncident, AlertSettings, UserRole } from "../types";
import { AuthenticationSettingsSection } from "./AuthenticationSettingsSection";
import { SecuritySettingsSection } from "./SecuritySettingsSection";
import { BackupDestinationsSection } from "./backups/BackupDestinationsSection";
import { DatabaseBackup } from "lucide-react";

export type SettingsSectionId = "appearance" | "security" | "alerts" | "backups" | "self-host" | "authentication";

interface SettingsSection {
  id: SettingsSectionId;
  label: string;
  description: string;
  icon: typeof Palette;
  adminOnly?: boolean;
}

const SETTINGS_SECTIONS: readonly SettingsSection[] = [
  {
    id: "appearance",
    label: "Appearance",
    description: "Customize the color theme and visual style of SindriLab.",
    icon: Palette,
  },
  {
    id: "security",
    label: "Security",
    description: "Manage two-factor authentication (2FA) and single-use recovery codes.",
    icon: Lock,
  },
  {
    id: "alerts",
    label: "Alerts & Monitoring",
    description:
      "Configure opt-in background VM & container health checks, Telegram notifications, and Dead Man's Switch pings.",
    icon: Bell,
  },
  {
    id: "backups",
    label: "Backup Destinations",
    description:
      "Connect Google Drive, S3, SFTP or WebDAV storage, and export/import the infrastructure blueprint.",
    icon: DatabaseBackup,
  },
  {
    id: "authentication",
    label: "Authentication & Access",
    description:
      "Manage Google Sign-In and which accounts are granted the Admin role.",
    icon: ShieldCheck,
    adminOnly: true,
  },
  {
    id: "self-host",
    label: "Self-Host Panel",
    description:
      "Deploy or update the SindriLab control panel itself onto a registered VM.",
    icon: Rocket,
  },
] as const;

interface SettingsModalProps {
  currentTheme: ThemeId;
  userEmail: string;
  userRole?: UserRole | null;
  initialSection?: SettingsSectionId;
  monitoredServersCount?: number;
  totalServersCount?: number;
  savingTheme?: boolean;
  themeError?: string | null;
  canInstallPwa?: boolean;
  isPwaStandalone?: boolean;
  installingPwa?: boolean;
  onSelectTheme: (themeId: ThemeId) => void;
  onInstallPwa?: () => void;
  onOpenSelfHost: () => void;
  onManageUsers?: () => void;
  onTwoFactorChanged?: () => void;
  onClose: () => void;
}

function ThemePreviewSwatch({ theme }: { theme: ThemeDefinition }) {
  return (
    <div
      data-theme={theme.id}
      className="flex h-24 w-full overflow-hidden rounded-lg border border-strong bg-app"
      aria-hidden="true"
    >
      <div className="w-1/4 space-y-1.5 border-r border-subtle bg-sidebar p-2">
        <div className="h-2 w-3/4 rounded-xs bg-accent" />
        <div className="h-1.5 rounded-xs bg-strong" />
        <div className="h-1.5 w-4/5 rounded-xs bg-subtle" />
      </div>
      <div className="flex flex-1 flex-col gap-2 p-2.5">
        <div className="flex items-center justify-between">
          <div className="h-2 w-1/3 rounded-xs bg-secondary" />
          <div className="h-2.5 w-8 rounded-xs bg-accent" />
        </div>
        <div className="flex flex-1 flex-col justify-between rounded border border-subtle bg-card p-1.5">
          <div className="h-1.5 w-2/3 rounded-xs bg-strong" />
          <div className="flex gap-1">
            <span className="size-2 rounded-full bg-success" />
            <span className="size-2 rounded-full bg-warning" />
            <span className="size-2 rounded-full bg-danger" />
            <span className="size-2 rounded-full bg-info" />
          </div>
        </div>
      </div>
    </div>
  );
}

function formatIncidentTimestamp(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return d.toLocaleString(undefined, {
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  });
}

export function SettingsModal({
  currentTheme,
  userEmail,
  userRole,
  initialSection = "appearance",
  monitoredServersCount = 0,
  totalServersCount = 0,
  savingTheme = false,
  themeError = null,
  canInstallPwa = false,
  isPwaStandalone = false,
  installingPwa = false,
  onSelectTheme,
  onInstallPwa,
  onOpenSelfHost,
  onManageUsers,
  onTwoFactorChanged,
  onClose,
}: SettingsModalProps) {
  const [activeSection, setActiveSection] = useState<SettingsSectionId>(initialSection);

  // Alerts & Monitoring state
  const [loadingAlerts, setLoadingAlerts] = useState(false);
  const [alertsLoaded, setAlertsLoaded] = useState(false);
  const [alertsLoadError, setAlertsLoadError] = useState<string | null>(null);

  const [isEnabled, setIsEnabled] = useState(false);
  const [hasSavedToken, setHasSavedToken] = useState(false);
  const [maskedToken, setMaskedToken] = useState<string | null>(null);
  const [telegramBotToken, setTelegramBotToken] = useState("");
  const [showBotToken, setShowBotToken] = useState(false);
  const [clearTelegramBotToken, setClearTelegramBotToken] = useState(false);
  const [telegramChatId, setTelegramChatId] = useState("");
  const [deadManSwitchUrl, setDeadManSwitchUrl] = useState("");
  const [checkIntervalSeconds, setCheckIntervalSeconds] = useState("60");
  const [diskThresholdPercent, setDiskThresholdPercent] = useState("85");
  const [cpuThresholdPercent, setCpuThresholdPercent] = useState("90");
  const [ramThresholdPercent, setRamThresholdPercent] = useState("90");
  const [sustainedMinutes, setSustainedMinutes] = useState("5");

  const [thresholdsOpen, setThresholdsOpen] = useState(false);
  const [incidentsOpen, setIncidentsOpen] = useState(false);
  const [incidents, setIncidents] = useState<ActiveIncident[]>([]);
  const [loadingIncidents, setLoadingIncidents] = useState(false);

  const [savingAlerts, setSavingAlerts] = useState(false);
  const [saveFeedback, setSaveFeedback] = useState<{
    type: "success" | "error";
    message: string;
  } | null>(null);

  const [sendingTest, setSendingTest] = useState(false);
  const [testFeedback, setTestFeedback] = useState<{
    type: "success" | "error";
    message: string;
  } | null>(null);

  const applySettingsToForm = useCallback((settings: AlertSettings) => {
    setIsEnabled(settings.isEnabled);
    setHasSavedToken(settings.hasTelegramBotToken);
    setMaskedToken(settings.telegramBotTokenMasked);
    setTelegramBotToken("");
    setClearTelegramBotToken(false);
    setTelegramChatId(settings.telegramChatId ?? "");
    setDeadManSwitchUrl(settings.deadManSwitchUrl ?? "");
    setCheckIntervalSeconds(String(settings.checkIntervalSeconds));
    setDiskThresholdPercent(String(settings.diskThresholdPercent));
    setCpuThresholdPercent(String(settings.cpuThresholdPercent));
    setRamThresholdPercent(String(settings.ramThresholdPercent));
    setSustainedMinutes(String(settings.sustainedMinutes));
  }, []);

  const loadIncidents = useCallback(async () => {
    setLoadingIncidents(true);
    try {
      const list = await alertsApi.getIncidents({ limit: 20 });
      setIncidents(list);
      if (list.some((i) => i.isActive)) {
        setIncidentsOpen(true);
      }
    } catch {
      // Non-fatal if incidents fail to load
    } finally {
      setLoadingIncidents(false);
    }
  }, []);

  const loadAlertSettings = useCallback(async () => {
    setLoadingAlerts(true);
    setAlertsLoadError(null);
    try {
      const [settings, incidentList] = await Promise.all([
        alertsApi.getSettings(),
        alertsApi.getIncidents({ limit: 20 }).catch(() => [] as ActiveIncident[]),
      ]);
      applySettingsToForm(settings);
      setIncidents(incidentList);
      if (incidentList.some((i) => i.isActive)) {
        setIncidentsOpen(true);
      }
      setAlertsLoaded(true);
    } catch (err) {
      setAlertsLoadError(
        err instanceof Error ? err.message : "Failed to load alert settings."
      );
    } finally {
      setLoadingAlerts(false);
    }
  }, [applySettingsToForm]);

  useEffect(() => {
    if (activeSection === "alerts" && !alertsLoaded && !loadingAlerts) {
      void loadAlertSettings();
    }
  }, [activeSection, alertsLoaded, loadingAlerts, loadAlertSettings]);

  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        onClose();
      }
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [onClose]);

  const handleSendTestAlert = async () => {
    setTestFeedback(null);
    setSendingTest(true);
    try {
      const res = await alertsApi.sendTest({
        telegramBotToken: clearTelegramBotToken
          ? ""
          : telegramBotToken.trim() || undefined,
        telegramChatId: telegramChatId.trim() || undefined,
      });
      setTestFeedback({
        type: "success",
        message: res.message || "Test alert sent to Telegram successfully.",
      });
    } catch (err) {
      setTestFeedback({
        type: "error",
        message:
          err instanceof Error ? err.message : "Failed to send test alert.",
      });
    } finally {
      setSendingTest(false);
    }
  };

  const handleSaveAlerts = async (e: FormEvent) => {
    e.preventDefault();
    setSaveFeedback(null);

    const parsedInterval = Number(checkIntervalSeconds);
    const parsedDisk = Number(diskThresholdPercent);
    const parsedCpu = Number(cpuThresholdPercent);
    const parsedRam = Number(ramThresholdPercent);
    const parsedSustained = Number(sustainedMinutes);

    if (!Number.isInteger(parsedDisk) || parsedDisk < 10 || parsedDisk > 99) {
      setSaveFeedback({
        type: "error",
        message: "Disk % threshold must be an integer between 10 and 99.",
      });
      setThresholdsOpen(true);
      return;
    }
    if (!Number.isInteger(parsedCpu) || parsedCpu < 10 || parsedCpu > 100) {
      setSaveFeedback({
        type: "error",
        message: "CPU % threshold must be an integer between 10 and 100.",
      });
      setThresholdsOpen(true);
      return;
    }
    if (!Number.isInteger(parsedRam) || parsedRam < 10 || parsedRam > 100) {
      setSaveFeedback({
        type: "error",
        message: "RAM % threshold must be an integer between 10 and 100.",
      });
      setThresholdsOpen(true);
      return;
    }
    if (!Number.isInteger(parsedSustained) || parsedSustained < 1 || parsedSustained > 120) {
      setSaveFeedback({
        type: "error",
        message: "Sustained Minutes must be between 1 and 120.",
      });
      setThresholdsOpen(true);
      return;
    }
    if (!Number.isInteger(parsedInterval) || parsedInterval < 15 || parsedInterval > 3600) {
      setSaveFeedback({
        type: "error",
        message: "Check Interval must be between 15 and 3600 seconds.",
      });
      setThresholdsOpen(true);
      return;
    }

    setSavingAlerts(true);
    try {
      const updated = await alertsApi.updateSettings({
        isEnabled,
        telegramBotToken: clearTelegramBotToken
          ? undefined
          : telegramBotToken.trim() || undefined,
        clearTelegramBotToken,
        telegramChatId: telegramChatId.trim() || null,
        deadManSwitchUrl: deadManSwitchUrl.trim() || null,
        checkIntervalSeconds: parsedInterval,
        diskThresholdPercent: parsedDisk,
        cpuThresholdPercent: parsedCpu,
        ramThresholdPercent: parsedRam,
        sustainedMinutes: parsedSustained,
      });
      applySettingsToForm(updated);
      setSaveFeedback({
        type: "success",
        message: updated.isEnabled
          ? "Alert & monitoring settings saved. Background polling is active for opted-in VMs."
          : "Alert & monitoring settings saved (background monitoring is disabled).",
      });
    } catch (err) {
      setSaveFeedback({
        type: "error",
        message:
          err instanceof Error ? err.message : "Failed to save alert settings.",
      });
    } finally {
      setSavingAlerts(false);
    }
  };

  const isAdmin = userRole === "Admin";
  const visibleSections = SETTINGS_SECTIONS.filter((s) => !s.adminOnly || isAdmin);
  const currentSection =
    visibleSections.find((s) => s.id === activeSection) ?? visibleSections[0];

  const activeIncidentsCount = incidents.filter((i) => i.isActive).length;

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
              <div className="flex items-center gap-1.5">
                <p className="text-xs text-muted">{userEmail}</p>
                {userRole === "Admin" && (
                  <span className="inline-flex items-center rounded border border-accent/30 bg-accent/10 px-1.5 py-0.5 text-[9px] font-semibold uppercase leading-none tracking-wider text-accent-text">
                    Admin
                  </span>
                )}
              </div>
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
          <nav
            aria-label="Settings sections"
            className="shrink-0 space-y-1 border-b border-subtle bg-sidebar/60 p-3 sm:w-56 sm:border-b-0 sm:border-r"
          >
            {visibleSections.map((section) => {
              const Icon = section.icon;
              const isActive = section.id === activeSection;
              return (
                <button
                  key={section.id}
                  type="button"
                  onClick={() => setActiveSection(section.id)}
                  className={`flex w-full items-center gap-2.5 rounded-lg border px-3 py-2 text-left text-xs font-medium transition cursor-pointer ${
                    isActive
                      ? "border-accent/40 bg-accent/10 text-primary"
                      : "border-transparent text-secondary hover:bg-card-hover/60 hover:text-primary"
                  }`}
                >
                  <Icon
                    className={`h-3.5 w-3.5 shrink-0 ${
                      isActive ? "text-accent-text" : "text-muted"
                    }`}
                  />
                  <span className="truncate">{section.label}</span>
                </button>
              );
            })}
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

                <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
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
                          <span className="flex items-center gap-1.5 text-xs font-semibold text-primary">
                            <theme.icon className="size-3.5 shrink-0" aria-hidden="true" />
                            {theme.name}
                          </span>
                          <span
                            className={`flex h-4 w-4 shrink-0 items-center justify-center rounded-full transition ${
                              isSelected
                                ? "bg-accent text-accent-foreground"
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

            {activeSection === "security" && (
              <SecuritySettingsSection onTwoFactorChanged={onTwoFactorChanged} />
            )}

            {activeSection === "alerts" && (
              <div>
                {loadingAlerts ? (
                  <div className="flex items-center justify-center py-12 text-xs text-secondary">
                    <Loader2 className="mr-2 h-4 w-4 animate-spin text-accent-text" />
                    Loading alert settings...
                  </div>
                ) : alertsLoadError ? (
                  <div className="space-y-3 rounded-xl border border-rose-500/30 bg-rose-500/10 p-4 text-xs text-rose-300">
                    <div className="flex items-center gap-2 font-medium">
                      <AlertTriangle className="h-4 w-4 shrink-0 text-rose-400" />
                      <span>{alertsLoadError}</span>
                    </div>
                    <button
                      type="button"
                      onClick={() => void loadAlertSettings()}
                      className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary hover:bg-card-hover cursor-pointer"
                    >
                      <RefreshCw className="h-3.5 w-3.5" />
                      Retry
                    </button>
                  </div>
                ) : (
                  <form onSubmit={handleSaveAlerts} className="space-y-4">
                    {/* Top Master Switch */}
                    <div
                      className={`flex items-start justify-between gap-4 rounded-xl border p-3.5 transition ${
                        isEnabled
                          ? "border-accent/40 bg-accent/10"
                          : "border-subtle bg-app/50"
                      }`}
                    >
                      <div className="min-w-0 space-y-1">
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="text-xs font-semibold text-primary">
                            Enable Background Monitoring &amp; Alerts
                          </span>
                          <span
                            className={`rounded-full px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide ${
                              isEnabled
                                ? "bg-emerald-500/15 text-emerald-400 ring-1 ring-emerald-500/30"
                                : "bg-elevated text-muted ring-1 ring-subtle"
                            }`}
                          >
                            {isEnabled ? "Active" : "Disabled"}
                          </span>
                        </div>
                        <p className="text-xs leading-relaxed text-secondary">
                          Disabled by default. Polls opted-in VMs via SSH and sends state-change alerts to Telegram.
                        </p>
                        <p className="text-[11px] text-muted">
                          {totalServersCount === 0
                            ? "No VMs registered yet."
                            : `${monitoredServersCount} of ${totalServersCount} registered ${
                                totalServersCount === 1 ? "VM" : "VMs"
                              } opted in via "Monitor this VM".`}
                        </p>
                      </div>

                      <button
                        type="button"
                        role="switch"
                        aria-checked={isEnabled}
                        aria-label="Enable Background Monitoring & Alerts"
                        onClick={() => {
                          setIsEnabled((prev) => !prev);
                          setSaveFeedback(null);
                        }}
                        className={`relative mt-0.5 inline-flex h-6 w-11 shrink-0 items-center rounded-full border transition cursor-pointer ${
                          isEnabled
                            ? "border-accent bg-accent"
                            : "border-strong bg-elevated"
                        }`}
                      >
                        <span
                          className={`inline-block h-4 w-4 rounded-full shadow-xs transition-transform ${
                            isEnabled
                              ? "translate-x-[23px] bg-white"
                              : "translate-x-[3px] bg-secondary"
                          }`}
                        />
                      </button>
                    </div>

                    {/* Telegram Configuration */}
                    <div className="space-y-3 rounded-xl border border-subtle bg-app/40 p-4">
                      <div className="flex items-center justify-between gap-2">
                        <h4 className="text-xs font-semibold uppercase tracking-wider text-muted">
                          Telegram Notifications
                        </h4>
                        {hasSavedToken && !clearTelegramBotToken && (
                          <span className="inline-flex items-center gap-1 rounded-full bg-emerald-500/15 px-2 py-0.5 text-[10px] font-medium text-emerald-400 ring-1 ring-emerald-500/30">
                            <CheckCircle2 className="h-3 w-3" />
                            Token Saved
                          </span>
                        )}
                      </div>

                      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                        <div>
                          <label className="mb-1 block text-xs font-medium text-secondary">
                            Telegram Bot Token
                          </label>
                          <div className="relative">
                            <input
                              type={showBotToken ? "text" : "password"}
                              name="telegram_bot_token"
                              autoComplete="new-password"
                              data-1p-ignore="true"
                              data-lpignore="true"
                              disabled={clearTelegramBotToken}
                              value={telegramBotToken}
                              onChange={(e) => {
                                setTelegramBotToken(e.target.value);
                                setSaveFeedback(null);
                                setTestFeedback(null);
                              }}
                              placeholder={
                                hasSavedToken && !clearTelegramBotToken
                                  ? `${maskedToken ?? "••••••••"} (keep saved)`
                                  : "123456789:ABCdefGHIjklMNO..."
                              }
                              className="w-full rounded-lg border border-strong bg-input py-2 pl-3 pr-9 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-50"
                            />
                            <button
                              type="button"
                              onClick={() => setShowBotToken((v) => !v)}
                              disabled={clearTelegramBotToken}
                              title={showBotToken ? "Hide token" : "Show token"}
                              className="absolute right-2 top-1/2 -translate-y-1/2 rounded p-1 text-muted transition hover:text-primary disabled:opacity-40 cursor-pointer"
                            >
                              {showBotToken ? (
                                <EyeOff className="h-3.5 w-3.5" />
                              ) : (
                                <Eye className="h-3.5 w-3.5" />
                              )}
                            </button>
                          </div>
                          {hasSavedToken && (
                            <label className="mt-1.5 inline-flex items-center gap-1.5 text-[11px] text-secondary cursor-pointer">
                              <input
                                type="checkbox"
                                checked={clearTelegramBotToken}
                                onChange={(e) => {
                                  setClearTelegramBotToken(e.target.checked);
                                  setSaveFeedback(null);
                                }}
                                className="rounded border-strong bg-input"
                              />
                              Remove saved bot token
                            </label>
                          )}
                        </div>

                        <div>
                          <label className="mb-1 block text-xs font-medium text-secondary">
                            Telegram Chat ID
                          </label>
                          <input
                            type="text"
                            name="telegram_chat_id"
                            autoComplete="off"
                            data-1p-ignore="true"
                            data-lpignore="true"
                            value={telegramChatId}
                            onChange={(e) => {
                              setTelegramChatId(e.target.value);
                              setSaveFeedback(null);
                              setTestFeedback(null);
                            }}
                            placeholder="-1001234567890 or 123456789"
                            className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
                          />
                        </div>
                      </div>

                      <div className="flex flex-wrap items-center justify-between gap-2 pt-1">
                        <p className="text-[11px] text-muted">
                          Alerts only fire on state changes (🚨 FIRING and ✅ RESOLVED).
                        </p>
                        <button
                          type="button"
                          onClick={() => void handleSendTestAlert()}
                          disabled={sendingTest}
                          className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
                        >
                          {sendingTest ? (
                            <Loader2 className="h-3.5 w-3.5 animate-spin text-accent-text" />
                          ) : (
                            <Send className="h-3.5 w-3.5 text-accent-text" />
                          )}
                          <span>{sendingTest ? "Sending..." : "Send Test Alert"}</span>
                        </button>
                      </div>

                      {testFeedback && (
                        <div
                          className={`flex items-center gap-2 rounded-lg border px-3 py-2 text-xs ${
                            testFeedback.type === "success"
                              ? "border-emerald-500/30 bg-emerald-500/10 text-emerald-300"
                              : "border-rose-500/30 bg-rose-500/10 text-rose-300"
                          }`}
                        >
                          {testFeedback.type === "success" ? (
                            <CheckCircle2 className="h-3.5 w-3.5 shrink-0 text-emerald-400" />
                          ) : (
                            <AlertTriangle className="h-3.5 w-3.5 shrink-0 text-rose-400" />
                          )}
                          <span className="break-words">{testFeedback.message}</span>
                        </div>
                      )}
                    </div>

                    {/* Dead Man's Switch */}
                    <div className="rounded-xl border border-subtle bg-app/40 p-4">
                      <label className="mb-1 block text-xs font-medium text-secondary">
                        Dead Man&apos;s Switch URL (optional)
                      </label>
                      <input
                        type="url"
                        name="dead_man_switch_url"
                        autoComplete="off"
                        value={deadManSwitchUrl}
                        onChange={(e) => {
                          setDeadManSwitchUrl(e.target.value);
                          setSaveFeedback(null);
                        }}
                        placeholder="https://hc-ping.com/your-uuid"
                        className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
                      />
                      <p className="mt-1.5 text-[11px] text-muted">
                        Sends an HTTP GET heartbeat at the end of every completed monitoring cycle (Healthchecks.io, Uptime Kuma, Cronitor).
                      </p>
                    </div>

                    {/* Collapsible Thresholds & Interval */}
                    <div className="overflow-hidden rounded-xl border border-subtle bg-app/40">
                      <button
                        type="button"
                        onClick={() => setThresholdsOpen((open) => !open)}
                        aria-expanded={thresholdsOpen}
                        className="flex w-full items-center justify-between gap-2 px-4 py-3 text-left transition hover:bg-card-hover/50 cursor-pointer"
                      >
                        <div className="flex min-w-0 items-center gap-2">
                          <SlidersHorizontal className="h-3.5 w-3.5 shrink-0 text-accent-text" />
                          <span className="text-xs font-medium text-primary">
                            Thresholds &amp; Polling Interval
                          </span>
                        </div>
                        <div className="flex items-center gap-2">
                          <span className="hidden font-mono text-[11px] text-muted sm:inline">
                            Disk {diskThresholdPercent}% · CPU {cpuThresholdPercent}% · RAM {ramThresholdPercent}% · {sustainedMinutes}m
                          </span>
                          {thresholdsOpen ? (
                            <ChevronUp className="h-3.5 w-3.5 text-muted" />
                          ) : (
                            <ChevronDown className="h-3.5 w-3.5 text-muted" />
                          )}
                        </div>
                      </button>

                      {thresholdsOpen && (
                        <div className="border-t border-subtle px-4 pb-4 pt-3">
                          <div className="grid grid-cols-2 gap-3 sm:grid-cols-5">
                            <div>
                              <label className="mb-1 block text-[11px] font-medium text-secondary">
                                Disk %
                              </label>
                              <input
                                type="number"
                                min={10}
                                max={99}
                                value={diskThresholdPercent}
                                onChange={(e) => {
                                  setDiskThresholdPercent(e.target.value);
                                  setSaveFeedback(null);
                                }}
                                className="w-full rounded-lg border border-strong bg-input px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none"
                              />
                            </div>

                            <div>
                              <label className="mb-1 block text-[11px] font-medium text-secondary">
                                CPU %
                              </label>
                              <input
                                type="number"
                                min={10}
                                max={100}
                                value={cpuThresholdPercent}
                                onChange={(e) => {
                                  setCpuThresholdPercent(e.target.value);
                                  setSaveFeedback(null);
                                }}
                                className="w-full rounded-lg border border-strong bg-input px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none"
                              />
                            </div>

                            <div>
                              <label className="mb-1 block text-[11px] font-medium text-secondary">
                                RAM %
                              </label>
                              <input
                                type="number"
                                min={10}
                                max={100}
                                value={ramThresholdPercent}
                                onChange={(e) => {
                                  setRamThresholdPercent(e.target.value);
                                  setSaveFeedback(null);
                                }}
                                className="w-full rounded-lg border border-strong bg-input px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none"
                              />
                            </div>

                            <div>
                              <label className="mb-1 block text-[11px] font-medium text-secondary">
                                Sustained Minutes
                              </label>
                              <input
                                type="number"
                                min={1}
                                max={120}
                                value={sustainedMinutes}
                                onChange={(e) => {
                                  setSustainedMinutes(e.target.value);
                                  setSaveFeedback(null);
                                }}
                                className="w-full rounded-lg border border-strong bg-input px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none"
                              />
                            </div>

                            <div className="col-span-2 sm:col-span-1">
                              <label className="mb-1 block text-[11px] font-medium text-secondary">
                                Interval (sec)
                              </label>
                              <input
                                type="number"
                                min={15}
                                max={3600}
                                value={checkIntervalSeconds}
                                onChange={(e) => {
                                  setCheckIntervalSeconds(e.target.value);
                                  setSaveFeedback(null);
                                }}
                                className="w-full rounded-lg border border-strong bg-input px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none"
                              />
                            </div>
                          </div>

                          <p className="mt-2.5 text-[11px] leading-relaxed text-muted">
                            CPU &amp; RAM fire only after breaching continuously for Sustained Minutes. Resource alerts clear once usage drops 5% below threshold; VM offline fires after 2 consecutive failed SSH checks.
                          </p>
                        </div>
                      )}
                    </div>

                    {saveFeedback && (
                      <div
                        className={`flex items-center gap-2 rounded-lg border px-3 py-2 text-xs ${
                          saveFeedback.type === "success"
                            ? "border-emerald-500/30 bg-emerald-500/10 text-emerald-300"
                            : "border-rose-500/30 bg-rose-500/10 text-rose-300"
                        }`}
                      >
                        {saveFeedback.type === "success" ? (
                          <CheckCircle2 className="h-3.5 w-3.5 shrink-0 text-emerald-400" />
                        ) : (
                          <AlertTriangle className="h-3.5 w-3.5 shrink-0 text-rose-400" />
                        )}
                        <span>{saveFeedback.message}</span>
                      </div>
                    )}

                    <div className="flex items-center justify-end">
                      <button
                        type="submit"
                        disabled={savingAlerts}
                        className="inline-flex items-center gap-2 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                      >
                        {savingAlerts && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                        <span>{savingAlerts ? "Saving..." : "Save Alert Settings"}</span>
                      </button>
                    </div>

                    {/* Recent / Active Incidents */}
                    <div className="overflow-hidden rounded-xl border border-subtle bg-app/40">
                      <div className="flex items-center justify-between gap-2 px-4 py-2.5">
                        <button
                          type="button"
                          onClick={() => setIncidentsOpen((open) => !open)}
                          className="flex min-w-0 flex-1 items-center gap-2 text-left cursor-pointer"
                        >
                          <span className="text-xs font-medium text-primary">
                            Recent &amp; Active Incidents
                          </span>
                          {activeIncidentsCount > 0 ? (
                            <span className="rounded-full bg-rose-500/15 px-2 py-0.5 text-[10px] font-semibold text-rose-400 ring-1 ring-rose-500/30">
                              {activeIncidentsCount} active
                            </span>
                          ) : (
                            <span className="rounded-full bg-elevated px-2 py-0.5 text-[10px] text-muted">
                              {incidents.length}
                            </span>
                          )}
                          {incidentsOpen ? (
                            <ChevronUp className="ml-auto h-3.5 w-3.5 text-muted" />
                          ) : (
                            <ChevronDown className="ml-auto h-3.5 w-3.5 text-muted" />
                          )}
                        </button>

                        <button
                          type="button"
                          onClick={() => void loadIncidents()}
                          disabled={loadingIncidents}
                          title="Refresh incidents"
                          className="rounded-md p-1 text-muted transition hover:bg-elevated hover:text-primary disabled:opacity-50 cursor-pointer"
                        >
                          <RefreshCw
                            className={`h-3.5 w-3.5 ${loadingIncidents ? "animate-spin" : ""}`}
                          />
                        </button>
                      </div>

                      {incidentsOpen && (
                        <div className="border-t border-subtle px-4 py-3">
                          {incidents.length === 0 ? (
                            <p className="text-xs text-muted">
                              No incidents recorded yet.
                            </p>
                          ) : (
                            <div className="max-h-52 space-y-2 overflow-y-auto pr-1">
                              {incidents.map((inc) => (
                                <div
                                  key={inc.id}
                                  className="rounded-lg border border-subtle bg-card/70 px-3 py-2 text-xs"
                                >
                                  <div className="flex flex-wrap items-center justify-between gap-2">
                                    <div className="flex items-center gap-2">
                                      <span
                                        className={`inline-flex items-center rounded px-1.5 py-0.5 text-[10px] font-semibold uppercase ${
                                          inc.isActive
                                            ? "bg-rose-500/15 text-rose-400 ring-1 ring-rose-500/30"
                                            : "bg-emerald-500/15 text-emerald-400 ring-1 ring-emerald-500/30"
                                        }`}
                                      >
                                        {inc.isActive ? "Firing" : "Resolved"}
                                      </span>
                                      <span className="font-medium text-primary">
                                        {inc.serverName}
                                      </span>
                                      <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[10px] text-secondary">
                                        {inc.incidentKey}
                                      </code>
                                    </div>
                                    <span className="text-[10px] text-muted">
                                      {inc.isActive
                                        ? `Fired ${formatIncidentTimestamp(inc.firedAtUtc)}`
                                        : `Resolved ${formatIncidentTimestamp(
                                            inc.resolvedAtUtc ?? inc.firedAtUtc
                                          )}`}
                                    </span>
                                  </div>
                                  <p className="mt-1 text-[11px] text-secondary">
                                    {inc.summary}
                                  </p>
                                </div>
                              ))}
                            </div>
                          )}
                        </div>
                      )}
                    </div>
                  </form>
                )}
              </div>
            )}

            {activeSection === "backups" && <BackupDestinationsSection />}

            {activeSection === "self-host" && (
              <div className="space-y-4">
                <div className="rounded-xl border border-subtle bg-app/50 p-4">
                  <div className="flex items-start gap-3">
                    <div className="mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                      <Rocket className="h-4 w-4" />
                    </div>
                    <div className="min-w-0 space-y-1.5">
                      <p className="text-xs leading-relaxed text-secondary">
                        Deploy or update the{" "}
                        <span className="font-medium text-primary">
                          SindriLab control panel
                        </span>{" "}
                        itself onto a registered VM. This clones or updates the
                        source into{" "}
                        <code className="rounded bg-elevated px-1 py-0.5 font-mono text-[11px] text-primary">
                          /opt/sindrilab
                        </code>
                        , builds the{" "}
                        <code className="rounded bg-elevated px-1 py-0.5 font-mono text-[11px] text-primary">
                          sindrilab-panel
                        </code>{" "}
                        container with persistent PostgreSQL storage, and configures
                        Caddy Auto-HTTPS for your domain.
                      </p>
                      <p className="text-[11px] text-muted">
                        {totalServersCount === 0
                          ? "No VMs registered yet — add a server first."
                          : `${totalServersCount} registered ${
                              totalServersCount === 1 ? "VM" : "VMs"
                            } available as a deployment target.`}
                      </p>
                    </div>
                  </div>
                </div>

                <div className="flex items-center justify-end">
                  <button
                    type="button"
                    onClick={onOpenSelfHost}
                    disabled={totalServersCount === 0}
                    className="inline-flex items-center gap-2 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                  >
                    <Rocket className="h-3.5 w-3.5" />
                    Configure &amp; Deploy
                  </button>
                </div>
              </div>
            )}

            {isAdmin && activeSection === "authentication" && (
              <AuthenticationSettingsSection onManageUsers={onManageUsers} />
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
