import { AlertTriangle, Cpu, HardDrive, Layers, MemoryStick } from "lucide-react";
import type { LucideIcon } from "lucide-react";
import type { CatalogResources, ServerMetrics } from "../types";

const BYTES_PER_MB = 1024 * 1024;
const BYTES_PER_GB = BYTES_PER_MB * 1024;
const WARNING_COLORS = "border-amber-400/40 bg-amber-400/10 text-amber-200";

function formatRam(mb: number): string {
  return mb < 1024
    ? `${Math.floor(mb)} MB`
    : `${(mb / 1024).toFixed(1).replace(/\.0$/, "")} GB`;
}

function getAvailableRamMb(metrics: ServerMetrics | null): number | null {
  if (!metrics || metrics.ramTotalBytes <= 0) return null;
  return Math.max(0, metrics.ramTotalBytes - metrics.ramUsedBytes) / BYTES_PER_MB;
}

function ResourcePill({ icon: Icon, label, warning }: {
  icon: LucideIcon;
  label: string;
  warning?: string;
}) {
  const colors = warning ? WARNING_COLORS : "border-strong bg-elevated text-secondary";
  return (
    <span
      title={warning}
      className={`inline-flex items-center gap-1 whitespace-nowrap rounded-full border px-2 py-0.5 text-[11px] font-medium ${colors}`}
    >
      <Icon aria-hidden="true" className="h-3 w-3" />
      {label}
      {warning && <span className="sr-only">. {warning}</span>}
    </span>
  );
}

interface CatalogResourceProps {
  template: CatalogResources;
  metrics: ServerMetrics | null;
}

export function CatalogResourceBadges({ template, metrics }: CatalogResourceProps) {
  const { minCpuCores, minRamMb, minDiskGb, containerCount } = template;
  const availableRamMb = getAvailableRamMb(metrics);
  const availableDiskGb = metrics?.diskAvailableBytes == null ? null : metrics.diskAvailableBytes / BYTES_PER_GB;
  const ram = `${formatRam(minRamMb)} RAM`;
  const disk = `${minDiskGb} GB Disk`;
  const ramWarning = availableRamMb !== null && availableRamMb < minRamMb
    ? `Requires ${ram} (server has ${formatRam(availableRamMb)} available)`
    : undefined;
  const diskWarning = availableDiskGb !== null && availableDiskGb < minDiskGb
    ? `Requires ${disk} (server has ${formatDiskGb(availableDiskGb)} free)`
    : undefined;

  return (
    <span className="flex flex-wrap items-center gap-1.5">
      <ResourcePill icon={Cpu} label={`${minCpuCores} vCPU`} />
      <ResourcePill icon={MemoryStick} label={ram} warning={ramWarning} />
      <ResourcePill icon={HardDrive} label={disk} warning={diskWarning} />
      {containerCount > 1 && <ResourcePill icon={Layers} label={`${containerCount} containers`} />}
    </span>
  );
}

function formatDiskGb(gb: number): string {
  return `${gb.toFixed(1).replace(/\.0$/, "")} GB`;
}

export function CatalogResourceSummary({ template, metrics }: CatalogResourceProps) {
  const availableRamMb = getAvailableRamMb(metrics);
  const availableDiskGb = metrics?.diskAvailableBytes == null ? null : metrics.diskAvailableBytes / BYTES_PER_GB;
  const resources = [
    metrics && `${metrics.cpuCores} vCPU`,
    availableRamMb !== null && `${formatRam(availableRamMb)} RAM available`,
    availableDiskGb !== null && `${formatDiskGb(availableDiskGb)} disk free`,
  ].filter(Boolean);

  return (
    <div className="flex flex-wrap items-center gap-x-4 gap-y-2 rounded-lg border border-subtle bg-input/60 px-3 py-2 text-xs text-secondary">
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-medium text-primary">System requirements</span>
        <CatalogResourceBadges template={template} metrics={metrics} />
      </div>
      <p>{resources.length ? `Target VM · ${resources.join(" · ")}` : "Target VM metrics unavailable"}</p>
    </div>
  );
}

interface CatalogMemoryWarningProps {
  template: Pick<CatalogResources, "minRamMb"> & { name: string };
  serverName: string;
  metrics: ServerMetrics | null;
}

export function CatalogMemoryWarning({ template, serverName, metrics }: CatalogMemoryWarningProps) {
  const availableRamMb = getAvailableRamMb(metrics);
  if (!metrics || availableRamMb === null || availableRamMb >= template.minRamMb) return null;

  const totalRamMb = metrics.ramTotalBytes / BYTES_PER_MB;

  return (
    <div role="alert" className={`flex items-start gap-2 rounded-lg border px-3 py-2 text-xs leading-relaxed ${WARNING_COLORS}`}>
      <AlertTriangle aria-hidden="true" className="mt-0.5 h-4 w-4 shrink-0" />
      <p>
        <strong>Low Memory Warning:</strong> {template.name} requires at least {formatRam(template.minRamMb)} of RAM, while {serverName} currently has {formatRam(availableRamMb)} available ({formatRam(totalRamMb)} total). Deployment may fail or trigger OOM kills unless swap space is configured.
      </p>
    </div>
  );
}
