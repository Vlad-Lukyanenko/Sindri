import { useState } from "react";
import { Check, Copy, Download, Eye, EyeOff, Loader2 } from "lucide-react";

const MASK = "••••••••";

const btn =
  "inline-flex items-center gap-1 rounded-lg border border-strong bg-elevated px-2.5 py-1 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer";

export function downloadTextFile(filename: string, content: string) {
  const blob = new Blob([content], { type: "application/octet-stream" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  a.remove();
  URL.revokeObjectURL(url);
}

export function sshKeyFileName(serverName: string) {
  const safe = serverName.trim().replace(/[^A-Za-z0-9._-]+/g, "-").replace(/^-+|-+$/g, "") || "server";
  return `sindri-${safe}-ed25519`;
}

export function CopyButton({ getText, label = "Copy", disabled }: {
  getText: () => Promise<string> | string;
  label?: string;
  disabled?: boolean;
}) {
  const [state, setState] = useState<"idle" | "busy" | "done">("idle");

  const handle = async () => {
    setState("busy");
    try {
      await navigator.clipboard.writeText(await getText());
      setState("done");
      window.setTimeout(() => setState("idle"), 1500);
    } catch {
      setState("idle");
    }
  };

  return (
    <button type="button" onClick={() => void handle()} disabled={disabled || state === "busy"} className={btn}>
      {state === "busy" ? (
        <Loader2 className="h-3.5 w-3.5 animate-spin" />
      ) : state === "done" ? (
        <Check className="h-3.5 w-3.5 text-success" />
      ) : (
        <Copy className="h-3.5 w-3.5" />
      )}
      {state === "done" ? "Copied" : label}
    </button>
  );
}

export function PublicKeyField({ value }: { value: string }) {
  return (
    <div>
      <div className="mb-1 flex items-center justify-between gap-2">
        <span className="text-xs font-medium text-secondary">Public Key</span>
        <CopyButton getText={() => value} />
      </div>
      <textarea
        readOnly
        rows={3}
        value={value}
        onFocus={(e) => e.currentTarget.select()}
        className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary focus:border-accent focus:outline-none"
      />
    </div>
  );
}

/**
 * Private key viewer: masked by default. `loadKey` is called lazily (on reveal / copy / download)
 * so key-bearing requests (and audit entries) only happen when the user actually asks.
 */
export function PrivateKeyField({ loadKey, fileName }: {
  loadKey: () => Promise<string>;
  fileName: string;
}) {
  const [value, setValue] = useState<string | null>(null);
  const [visible, setVisible] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const ensure = async () => {
    if (value !== null) return value;
    const loaded = await loadKey();
    setValue(loaded);
    return loaded;
  };

  const toggle = async () => {
    if (visible) {
      setVisible(false);
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await ensure();
      setVisible(true);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to load the private key.");
    } finally {
      setBusy(false);
    }
  };

  const download = async () => {
    setBusy(true);
    setError(null);
    try {
      const text = await ensure();
      downloadTextFile(fileName, text.endsWith("\n") ? text : `${text}\n`);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to load the private key.");
    } finally {
      setBusy(false);
    }
  };

  return (
    <div>
      <div className="mb-1 flex flex-wrap items-center justify-between gap-2">
        <span className="text-xs font-medium text-secondary">Private Key</span>
        <div className="flex flex-wrap items-center gap-1.5">
          <button type="button" onClick={() => void toggle()} disabled={busy} className={btn}>
            {busy ? (
              <Loader2 className="h-3.5 w-3.5 animate-spin" />
            ) : visible ? (
              <EyeOff className="h-3.5 w-3.5" />
            ) : (
              <Eye className="h-3.5 w-3.5" />
            )}
            {visible ? "Hide" : "Show"}
          </button>
          <CopyButton getText={ensure} />
          <button type="button" onClick={() => void download()} disabled={busy} className={btn}>
            <Download className="h-3.5 w-3.5" />
            Download Key
          </button>
        </div>
      </div>
      <textarea
        readOnly
        rows={visible ? 6 : 1}
        value={visible && value ? value : MASK}
        className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary focus:border-accent focus:outline-none"
      />
      {error && <p className="mt-1 text-xs text-danger">{error}</p>}
    </div>
  );
}
