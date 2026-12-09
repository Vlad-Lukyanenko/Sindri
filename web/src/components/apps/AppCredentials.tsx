import { useState } from "react";
import { Check, Copy, KeyRound, Lock, ShieldCheck } from "lucide-react";
import { appsApi } from "../../api";
import type { WebApp } from "../../types";

const credentialButtonClass =
  "inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary disabled:opacity-50 cursor-pointer";

export function PicoShareDetails({ app }: { app: WebApp }) {
  const [passphrase, setPassphrase] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState("");

  async function accessPassphrase(copy: boolean) {
    setBusy(true);
    setStatus("");
    try {
      const value =
        passphrase ?? (await appsApi.getPicoSharePassphrase(app.serverId, app.id)).passphrase;
      if (copy) {
        await navigator.clipboard.writeText(value);
        setStatus("Copied");
      } else {
        setPassphrase(value);
      }
    } catch (error) {
      setStatus(error instanceof Error ? error.message : "Could not access the passphrase.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-2">
          <span className="inline-flex items-center gap-1 font-medium text-secondary">
            <KeyRound className="h-3 w-3 text-accent-text" />
            Admin Passphrase
          </span>
          <code className="min-w-0 break-all rounded border border-subtle bg-card px-1.5 py-0.5 font-mono text-primary">
            {passphrase ?? "••••••••"}
          </code>
        </div>
        <div className="flex gap-1">
          <button
            type="button"
            className={credentialButtonClass}
            disabled={busy}
            onClick={() => {
              if (passphrase !== null) setPassphrase(null);
              else void accessPassphrase(false);
            }}
          >
            {passphrase === null ? "Show" : "Hide"}
          </button>
          <button
            type="button"
            className={credentialButtonClass}
            disabled={busy}
            onClick={() => void accessPassphrase(true)}
          >
            <Copy className="h-3 w-3" />
            Copy
          </button>
        </div>
      </div>
      {status && (
        <p role="status" className="text-secondary">
          {status}
        </p>
      )}
    </div>
  );
}

function CredentialRow({
  label,
  value,
  getValue,
}: {
  label: string;
  value: string;
  getValue?: () => Promise<string>;
}) {
  const [status, setStatus] = useState("");
  const [busy, setBusy] = useState(false);

  async function copy() {
    setBusy(true);
    setStatus("");
    try {
      await navigator.clipboard.writeText(getValue ? await getValue() : value);
      setStatus("Copied");
    } catch (error) {
      setStatus(error instanceof Error ? error.message : "Could not copy the value.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-2">
          <span className="font-medium text-secondary">{label}</span>
          <code className="min-w-0 break-all rounded border border-subtle bg-card px-1.5 py-0.5 font-mono text-primary">
            {value}
          </code>
        </div>
        <button
          type="button"
          className={credentialButtonClass}
          disabled={busy}
          aria-label={`Copy ${label}`}
          onClick={() => void copy()}
        >
          <Copy className="h-3 w-3" />
          Copy
        </button>
      </div>
      {status && (
        <p role="status" className="mt-1 text-secondary">
          {status}
        </p>
      )}
    </div>
  );
}

export function DeveloperToolDetails({ app }: { app: WebApp }) {
  const sshPort = app.extraPorts.find(
    (port) => port.internalPort === 22 && port.protocol === "tcp"
  )?.hostPort;
  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
      {app.templateId === "forgejo" ? (
        <>
          {app.forgejoAdminUsername && (
            <CredentialRow label="Admin Username" value={app.forgejoAdminUsername} />
          )}
          <CredentialRow
            label="Admin Password"
            value="••••••••"
            getValue={async () =>
              (await appsApi.getForgejoAdminPassword(app.serverId, app.id)).password
            }
          />
          {app.domain && sshPort && (
            <CredentialRow
              label="SSH Clone Base"
              value={`ssh://git@${app.domain}:${sshPort}/`}
            />
          )}
        </>
      ) : (
        app.domain && (
          <>
            <CredentialRow label="Instance Admin Setup" value={`https://${app.domain}/god-mode/`} />
            <p className="text-secondary">
              Create your first instance admin at this address, then disable public signups in God
              Mode → Authentication.
            </p>
          </>
        )
      )}
    </div>
  );
}

export function OpenClawDetails({ app }: { app: WebApp }) {
  const [status, setStatus] = useState<string>("");

  const copyGatewayToken = async (a: WebApp) => {
    setStatus("Copying…");
    try {
      if (!navigator.clipboard) throw new Error("Open SindriLab over HTTPS to copy the token.");
      const { token } = await appsApi.getOpenClawToken(a.serverId, a.id);
      await navigator.clipboard.writeText(token);
      setStatus("Copied");
    } catch (error) {
      setStatus(error instanceof Error ? error.message : "Could not copy the token.");
    }
  };

  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs">
      <div className="flex flex-wrap gap-2">
        <span className="inline-flex items-center gap-1 rounded-full bg-accent/15 px-2 py-0.5 text-accent-text">
          <ShieldCheck className="h-3 w-3" /> Sandboxed Network
        </span>
        <span className="inline-flex items-center gap-1 rounded-full border border-subtle px-2 py-0.5 text-secondary">
          <Lock className="h-3 w-3" /> No Docker Socket
        </span>
      </div>
      <div className="flex flex-wrap items-center justify-between gap-2 border-t border-subtle pt-2">
        <span className="inline-flex items-center gap-1 font-medium text-secondary">
          <KeyRound className="h-3 w-3 text-accent-text" />
          Gateway Token
          <code
            aria-hidden="true"
            className="rounded border border-subtle bg-card px-1.5 py-0.5 font-mono text-primary"
          >
            ••••••••
          </code>
        </span>
        <button
          type="button"
          disabled={status === "Copying…"}
          onClick={() => void copyGatewayToken(app)}
          aria-label="Copy OpenClaw Gateway Token"
          className="inline-flex items-center gap-1 rounded border border-strong bg-card px-1.5 py-0.5 text-[11px] text-secondary transition hover:text-primary disabled:opacity-50 cursor-pointer"
        >
          {status === "Copied" ? (
            <Check className="h-3 w-3 text-accent-text" />
          ) : (
            <Copy className="h-3 w-3" />
          )}
          {status === "Copied" ? "Copied" : "Copy"}
        </button>
      </div>
      {status && status !== "Copied" && (
        <p role="status" className="text-secondary">
          {status}
        </p>
      )}
    </div>
  );
}

export function ZiplineDetails({
  copiedUrl,
  onCopy,
}: {
  copiedUrl: string | null;
  onCopy: (url: string) => void;
}) {
  return (
    <div className="space-y-2 rounded-lg border border-subtle bg-elevated/60 p-2.5 text-xs text-secondary">
      <p>Create your administrator account on the Zipline setup screen on first visit.</p>
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-medium">Zipline v3 initial login</span>
        {[
          { label: "username", value: "administrator" },
          { label: "password", value: "password" },
        ].map(({ label, value }) => (
          <button
            key={label}
            type="button"
            aria-label={`Copy Zipline v3 ${label}`}
            className={credentialButtonClass}
            onClick={() => void onCopy(value)}
          >
            <code className="text-primary">{value}</code>
            {copiedUrl === value ? (
              <Check className="h-3 w-3 text-accent-text" />
            ) : (
              <Copy className="h-3 w-3" />
            )}
          </button>
        ))}
      </div>
      <p>If you sign in with the v3 default password, change it immediately.</p>
    </div>
  );
}
