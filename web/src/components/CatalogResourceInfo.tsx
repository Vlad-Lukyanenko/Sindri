import { AlertTriangle, MemoryStick } from "lucide-react";
import type { CatalogResources, ServerMetrics } from "../types";

const BYTES_PER_MB = 1024 * 1024;
const PILL_CLASS = "inline-flex items-center gap-1 rounded-full border border-strong bg-elevated px-2 py-0.5 text-[11px] font-medium text-secondary";

function formatRam(mb: number): string {
  return mb < 1024
    ? `${Math.floor(mb)} MB`
    : `${(mb / 1024).toFixed(1).replace(/\.0$/, "")} GB`;
}

export function CatalogResourceBadges({
  minRamMb,
  containerCount,
}: Pick<CatalogResources, "minRamMb" | "containerCount">) {
  return (
    <div className="mt-3 flex flex-wrap items-center gap-1.5">
      <span className={PILL_CLASS}>
        <MemoryStick aria-hidden="true" className="h-3 w-3" />
        ~{formatRam(minRamMb)} RAM
      </span>
      <span className={PILL_CLASS}>
        {containerCount === 1 ? "Single Container" : `Stack (${containerCount} containers)`}
      </span>
    </div>
  );
}

interface CatalogMemoryWarningProps {
  template: Pick<CatalogResources, "minRamMb"> & { name: string };
  serverName: string;
  metrics: ServerMetrics | null;
}

export function CatalogMemoryWarning({ template, serverName, metrics }: CatalogMemoryWarningProps) {
  if (!metrics || metrics.ramTotalBytes <= 0) return null;

  const totalRamMb = metrics.ramTotalBytes / BYTES_PER_MB;
  const availableRamMb = Math.max(0, metrics.ramTotalBytes - metrics.ramUsedBytes) / BYTES_PER_MB;
  if (availableRamMb >= template.minRamMb && totalRamMb >= template.minRamMb) return null;

  return (
    <div role="alert" className="flex items-start gap-2 rounded-lg border border-amber-400/40 bg-amber-400/10 px-3 py-2 text-xs leading-relaxed text-amber-200">
      <AlertTriangle aria-hidden="true" className="mt-0.5 h-4 w-4 shrink-0" />
      <p>
        <strong>Low Memory Warning:</strong> {template.name} requires at least {formatRam(template.minRamMb)} of RAM, while {serverName} currently has {formatRam(availableRamMb)} available ({formatRam(totalRamMb)} total). Deployment may fail or trigger OOM kills unless swap space is configured.
      </p>
    </div>
  );
}
