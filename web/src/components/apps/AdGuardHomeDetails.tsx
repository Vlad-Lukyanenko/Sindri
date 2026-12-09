import {
  Check,
  Copy,
  ExternalLink,
  Link2,
  Loader2,
  Lock,
  RefreshCw,
  Unlink,
} from "lucide-react";
import { useConfirm } from "../ConfirmDialog";
import type { AdGuardMetadata, WebApp } from "../../types";

interface AdGuardHomeDetailsProps {
  app: WebApp;
  adGuardMeta: AdGuardMetadata;
  copiedUrl: string | null;
  onCopy: (url: string) => void;
  hasWgEasyOnServer: boolean;
  isLinkingAdGuard: boolean;
  isRestarting: boolean;
  isStopping: boolean;
  isCheckingStatus: boolean;
  onRefresh?: () => void;
  onLink?: (app: WebApp) => void;
  onUnlink?: (app: WebApp) => void;
}

export function AdGuardHomeDetails({
  app,
  adGuardMeta,
  copiedUrl,
  onCopy,
  hasWgEasyOnServer,
  isLinkingAdGuard,
  isRestarting,
  isStopping,
  isCheckingStatus,
  onRefresh,
  onLink,
  onUnlink,
}: AdGuardHomeDetailsProps) {
  const confirm = useConfirm();

  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
      <div className="space-y-1.5">
        {!adGuardMeta.isConfigured ? (
          <>
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
                <span className="inline-flex shrink-0 items-center gap-1 font-medium text-primary">
                  <Lock className="h-3 w-3 text-emerald-400" />
                  Setup Wizard
                </span>
                <a
                  href={adGuardMeta.setupUrl}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="inline-flex items-center gap-1 font-mono text-xs text-accent-text hover:underline"
                >
                  {adGuardMeta.setupUrl}
                  <ExternalLink className="h-3 w-3 shrink-0" />
                </a>
              </div>
              <button
                type="button"
                onClick={() => void onCopy(adGuardMeta.setupUrl)}
                title="Copy Setup Wizard URL"
                className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
              >
                {copiedUrl === adGuardMeta.setupUrl ? (
                  <>
                    <Check className="h-3 w-3 text-emerald-400" />
                    Copied
                  </>
                ) : (
                  <>
                    <Copy className="h-3 w-3" />
                    Copy
                  </>
                )}
              </button>
            </div>
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
                <span className="inline-flex shrink-0 items-center gap-1 font-medium text-secondary">
                  Admin Dashboard (after setup)
                </span>
                <a
                  href={adGuardMeta.adminUrl}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="inline-flex items-center gap-1 font-mono text-xs text-secondary hover:text-primary hover:underline"
                >
                  {adGuardMeta.adminUrl}
                  <ExternalLink className="h-3 w-3 shrink-0" />
                </a>
              </div>
              <button
                type="button"
                onClick={() => void onCopy(adGuardMeta.adminUrl)}
                title="Copy Admin Dashboard URL"
                className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
              >
                {copiedUrl === adGuardMeta.adminUrl ? (
                  <>
                    <Check className="h-3 w-3 text-emerald-400" />
                    Copied
                  </>
                ) : (
                  <>
                    <Copy className="h-3 w-3" />
                    Copy
                  </>
                )}
              </button>
            </div>
          </>
        ) : (
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
              <span className="inline-flex shrink-0 items-center gap-1 font-medium text-primary">
                <Lock className="h-3 w-3 text-emerald-400" />
                Admin Dashboard
              </span>
              <a
                href={adGuardMeta.adminUrl}
                target="_blank"
                rel="noopener noreferrer"
                className="inline-flex items-center gap-1 font-mono text-xs text-accent-text hover:underline"
              >
                {adGuardMeta.adminUrl}
                <ExternalLink className="h-3 w-3 shrink-0" />
              </a>
            </div>
            <button
              type="button"
              onClick={() => void onCopy(adGuardMeta.adminUrl)}
              title="Copy Admin Dashboard URL"
              className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary cursor-pointer"
            >
              {copiedUrl === adGuardMeta.adminUrl ? (
                <>
                  <Check className="h-3 w-3 text-emerald-400" />
                  Copied
                </>
              ) : (
                <>
                  <Copy className="h-3 w-3" />
                  Copy
                </>
              )}
            </button>
          </div>
        )}
      </div>

      <div className="space-y-2 border-t border-subtle pt-2 text-[11px] leading-relaxed text-secondary">
        {!adGuardMeta.isConfigured ? (
          <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="min-w-0 flex-1">
              Complete the setup wizard at{" "}
              <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                {adGuardMeta.setupUrl}
              </code>{" "}
              over VPN first so port 53 becomes active (WireGuard stays untouched so your internet
              does not drop).
            </p>
            {onRefresh && (
              <button
                type="button"
                disabled={isCheckingStatus}
                onClick={() => onRefresh()}
                className="inline-flex shrink-0 items-center gap-1 rounded-md border border-strong bg-card px-2 py-1 text-[11px] font-medium text-primary transition hover:border-accent/50 hover:bg-card-hover disabled:opacity-50 cursor-pointer"
              >
                <RefreshCw
                  className={`h-3 w-3 text-accent-text ${isCheckingStatus ? "animate-spin" : ""}`}
                />
                {isCheckingStatus ? "Checking..." : "Check Status"}
              </button>
            )}
          </div>
        ) : !adGuardMeta.isWgEasyLinked ? (
          <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="min-w-0 flex-1">
              AdGuard Home is configured and ready.
              {hasWgEasyOnServer
                ? " Link it to WireGuard so new VPN clients automatically receive "
                : " Point WireGuard clients to "}
              <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                DNS = {adGuardMeta.vpnDnsIp}
              </code>
              .
            </p>
            {hasWgEasyOnServer && onLink && (
              <button
                type="button"
                disabled={isLinkingAdGuard || isRestarting || isStopping}
                onClick={async () => {
                  const confirmed = await confirm({
                    title: "Link WireGuard DNS to AdGuard Home?",
                    description: `This sets WG_DEFAULT_DNS=${adGuardMeta.vpnDnsIp} and recreates the WireGuard container without losing existing peers or keys. Active VPN sessions will briefly disconnect — if you are connected via this VPN right now, toggle your VPN off and back on afterward.`,
                    confirmLabel: "Link WireGuard DNS",
                    cancelLabel: "Cancel",
                  });
                  if (confirmed) {
                    onLink(app);
                  }
                }}
                className="inline-flex shrink-0 items-center gap-1.5 rounded-md bg-emerald-600 px-2.5 py-1 text-[11px] font-medium text-white transition hover:bg-emerald-500 disabled:opacity-50 cursor-pointer"
              >
                {isLinkingAdGuard ? (
                  <Loader2 className="h-3 w-3 animate-spin" />
                ) : (
                  <Link2 className="h-3 w-3" />
                )}
                {isLinkingAdGuard ? "Linking..." : "Link WireGuard DNS"}
              </button>
            )}
          </div>
        ) : (
          <>
            <div className="flex flex-wrap items-center justify-between gap-2">
              <p className="min-w-0 flex-1">
                New WireGuard peers automatically use{" "}
                <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                  DNS = {adGuardMeta.vpnDnsIp}
                </code>
                . Update existing peers manually if needed.
              </p>
              {onUnlink && (
                <button
                  type="button"
                  disabled={isLinkingAdGuard || isRestarting || isStopping}
                  onClick={async () => {
                    const confirmed = await confirm({
                      title: "Unlink WireGuard DNS?",
                      description: `This reverts WG_DEFAULT_DNS back to 1.1.1.1 and recreates the WireGuard container without losing peers or keys. If you are connected via this VPN right now, toggle your VPN off and back on afterward.`,
                      confirmLabel: "Unlink DNS",
                      cancelLabel: "Cancel",
                    });
                    if (confirmed) {
                      onUnlink(app);
                    }
                  }}
                  className="inline-flex shrink-0 items-center gap-1 rounded-md border border-strong bg-card px-2 py-1 text-[11px] font-medium text-secondary transition hover:border-amber-500/40 hover:text-amber-300 disabled:opacity-50 cursor-pointer"
                >
                  {isLinkingAdGuard ? (
                    <Loader2 className="h-3 w-3 animate-spin" />
                  ) : (
                    <Unlink className="h-3 w-3" />
                  )}
                  {isLinkingAdGuard ? "Updating..." : "Unlink DNS"}
                </button>
              )}
            </div>
            <p>
              To pause filtering without breaking VPN DNS, use{" "}
              <strong className="font-medium text-primary">Disable protection</strong> inside AdGuard
              (
              <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                {adGuardMeta.adminUrl}
              </code>
              ) or set{" "}
              <code className="rounded bg-card px-1 py-0.5 font-mono text-primary">
                DNS = 1.1.1.1
              </code>{" "}
              on a specific client.
            </p>
          </>
        )}
      </div>
    </div>
  );
}
