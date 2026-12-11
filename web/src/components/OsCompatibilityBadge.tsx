import { AlertTriangle, CheckCircle2, XCircle } from "lucide-react";
import type { OsCompatibility } from "../types";

export const UNSUPPORTED_OS_MESSAGE =
  "Unsupported OS: SindriLab currently supports only Ubuntu 22.04 / 24.04 LTS and Debian 12 / 13.";

export const UNTESTED_OS_MESSAGE =
  "This OS is not officially tested. Setup is allowed, but only Ubuntu (22.04 / 24.04 LTS) and Debian (12 / 13) are officially supported.";

/**
 * Single source of truth for interpreting the OS compatibility value reported by
 * the backend. Components should use these helpers instead of comparing the raw
 * string themselves, so there is exactly one place that maps a value to its state.
 */
export function isOsSupported(value?: OsCompatibility | null): boolean {
  return value === "Supported";
}

export function isOsUntested(value?: OsCompatibility | null): boolean {
  return value === "Untested";
}

export function isOsUnsupported(value?: OsCompatibility | null): boolean {
  return value === "Unsupported";
}

/** Compact header badge; renders nothing for Supported/unknown to avoid visual noise. */
export function OsCompatibilityBadge({ value }: { value?: OsCompatibility | null }) {
  if (!isOsUntested(value) && !isOsUnsupported(value)) return null;
  const unsupported = isOsUnsupported(value);
  return (
    <span
      title={unsupported ? UNSUPPORTED_OS_MESSAGE : UNTESTED_OS_MESSAGE}
      className={`inline-flex shrink-0 items-center gap-1 rounded-full px-2 py-0.5 text-[11px] font-medium ring-1 ${
        unsupported
          ? "bg-danger/15 text-danger ring-danger/30"
          : "bg-warning/15 text-warning ring-warning/30"
      }`}
    >
      {unsupported ? (
        <XCircle aria-hidden="true" className="h-3 w-3" />
      ) : (
        <AlertTriangle aria-hidden="true" className="h-3 w-3" />
      )}
      {value}
    </span>
  );
}

/** Full-width status line with the detected OS name and its compatibility. */
export function OsCompatibilityNotice({
  osInfo,
  value,
}: {
  osInfo?: string | null;
  value?: OsCompatibility | null;
}) {
  if (!value) return null;
  const supported = isOsSupported(value);
  const untested = isOsUntested(value);
  const style = supported
    ? "border-success/30 bg-success/10 text-success"
    : untested
      ? "border-warning/30 bg-warning/10 text-warning"
      : "border-danger/40 bg-danger/10 text-danger";
  const Icon = supported ? CheckCircle2 : untested ? AlertTriangle : XCircle;
  const text = supported
    ? "Supported OS."
    : untested
      ? UNTESTED_OS_MESSAGE
      : UNSUPPORTED_OS_MESSAGE;

  return (
    <div className={`flex items-start gap-2 rounded-lg border px-3 py-2 text-xs ${style}`}>
      <Icon aria-hidden="true" className="mt-0.5 h-3.5 w-3.5 shrink-0" />
      <span className="break-words">
        {osInfo && <span className="font-medium">{osInfo} · </span>}
        {text}
      </span>
    </div>
  );
}