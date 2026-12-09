import { BookOpen, Globe } from "lucide-react";
import { DomainDnsCheck, useDomainDnsCheck } from "../DomainDnsCheck";
import type { Server } from "../../types";
import { DNS_OVERRIDE_LABELS, type SaveMode } from "./types";

interface DomainSettingsFieldsProps {
  server: Server;
  domain: string;
  onDomainChange: (value: string) => void;
  normalizedDomain: string | null;
  busy: boolean;
  isPrivateVpnApp: boolean;
  isMatrixApp: boolean;
  isCompose: boolean;
  hostPort: string;
  onHostPortChange: (value: string) => void;
  dns: ReturnType<typeof useDomainDnsCheck>;
  pendingDnsMode: SaveMode | null;
  onDnsContinue: () => void;
  onOpenDocs?: (docId?: string) => void;
}

export function DomainSettingsFields({
  server,
  domain,
  onDomainChange,
  normalizedDomain,
  busy,
  isPrivateVpnApp,
  isMatrixApp,
  isCompose,
  hostPort,
  onHostPortChange,
  dns,
  pendingDnsMode,
  onDnsContinue,
  onOpenDocs,
}: DomainSettingsFieldsProps) {
  return (
    <div className="rounded-lg border border-subtle bg-input/60 p-3.5 space-y-3">
      <div>
        <div className="mb-1 flex items-center justify-between gap-2">
          <label className="flex items-center gap-1.5 text-xs font-medium text-secondary">
            <Globe className="h-3.5 w-3.5 text-accent-text" />
            Custom Domain (Auto-HTTPS via Caddy)
          </label>
          {onOpenDocs && (
            <button
              type="button"
              onClick={() => onOpenDocs("custom-domains")}
              className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text transition hover:underline cursor-pointer"
            >
              <BookOpen className="h-3 w-3" />
              DNS &amp; HTTPS guide
            </button>
          )}
        </div>
        <input
          type="text"
          name="app_custom_domain"
          autoComplete="off"
          required={isMatrixApp}
          disabled={busy}
          value={domain}
          onChange={(e) => {
            onDomainChange(e.target.value);
          }}
          placeholder={
            isPrivateVpnApp
              ? "adguard.example.com (leave empty for VPN-only access)"
              : isMatrixApp
              ? "matrix.sindrilab.dev (required for Element X & HTTPS discovery)"
              : isCompose
              ? "app.example.com (optional)"
              : "app.example.com (leave empty to expose a host port)"
          }
          className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
        />
        <p className="mt-1.5 text-[11px] text-secondary">
          {isPrivateVpnApp ? (
            <>
              Leave blank to keep AdGuard Home private inside the WireGuard VPN (
              <span className="font-mono text-primary">172.28.0.10</span>). Provide a domain
              pointing to <span className="font-mono text-primary">{server.host}</span> for Caddy
              HTTPS proxy to <span className="font-mono text-primary">172.28.0.10:80</span>.
            </>
          ) : (
            <>
              Point your domain&apos;s A-record to{" "}
              <span className="font-mono text-primary">{server.host}</span> for automatic
              Let&apos;s Encrypt SSL.
            </>
          )}
          {!server.caddyEnabled && domain.trim() && (
            <span className="ml-1 text-warning">
              Remember to click &ldquo;Enable Auto-HTTPS&rdquo; in the server header.
            </span>
          )}
        </p>
        {domain.trim() && (
          <DomainDnsCheck
            dns={dns}
            disabled={busy || !normalizedDomain}
            confirmation={
              pendingDnsMode
                ? {
                    label: DNS_OVERRIDE_LABELS[pendingDnsMode],
                    onContinue: onDnsContinue,
                  }
                : undefined
            }
          />
        )}
      </div>

      {isCompose && !domain.trim() && (
        <p className="text-[11px] text-muted">
          Publish ports in your Compose file to access services directly.
        </p>
      )}
      {!isCompose && !isPrivateVpnApp && !isMatrixApp && !domain.trim() && (
        <div>
          <label className="mb-1 block text-xs font-medium text-secondary">
            Fallback Host Port (optional)
          </label>
          <input
            type="number"
            min={1}
            max={65535}
            value={hostPort}
            onChange={(e) => onHostPortChange(e.target.value)}
            placeholder="e.g. 8080"
            className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
          />
        </div>
      )}
    </div>
  );
}