import { useRef, useState, type ChangeEvent, type FormEvent } from "react";
import { X, Upload, KeyRound, BookOpen, Bell, Info, PlugZap, Loader2, Sparkles, ShieldAlert } from "lucide-react";
import { DuplicateServerError, serversApi, sshKeysApi } from "../api";
import { PrivateKeyField, PublicKeyField, sshKeyFileName } from "./SshKeyParts";
import { SshAccessSection } from "./SshAccessSection";
import { OsCompatibilityNotice } from "./OsCompatibilityBadge";
import type {
  BootstrapSshKeyResponse,
  CreateServerRequest,
  Server,
  TestConnectionResponse,
  UpdateServerRequest,
} from "../types";

interface ServerModalProps {
  server?: Server | null;
  onClose: () => void;
  onOpenServer: (id: string) => void;
  onOpenDocs?: (docId?: string) => void;
  onBootstrapped?: (server: Server) => Promise<void>;
  onSave: (data: CreateServerRequest | UpdateServerRequest, existingId?: string) => Promise<void>;
}

export function ServerModal({ server, onClose, onOpenServer, onOpenDocs, onBootstrapped, onSave }: ServerModalProps) {
  const isEdit = Boolean(server);

  const [name, setName] = useState(server?.name ?? "");
  const [host, setHost] = useState(server?.host ?? "");
  const [port, setPort] = useState(String(server?.port ?? 22));
  const [username, setUsername] = useState(server?.username ?? "root");
  const [privateKey, setPrivateKey] = useState("");
  const [passphrase, setPassphrase] = useState("");
  const [clearPassphrase, setClearPassphrase] = useState(false);
  const [isMonitoringEnabled, setIsMonitoringEnabled] = useState(
    server?.isMonitoringEnabled ?? false
  );
  const [authMode, setAuthMode] = useState<"key" | "password">("key");
  const [temporaryPassword, setTemporaryPassword] = useState("");
  const [generating, setGenerating] = useState(false);
  const [generatedPublicKey, setGeneratedPublicKey] = useState<string | null>(null);
  const [bootstrapResult, setBootstrapResult] = useState<BootstrapSshKeyResponse | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [duplicate, setDuplicate] = useState<DuplicateServerError | null>(null);
  const [testing, setTesting] = useState(false);
  const [testResult, setTestResult] = useState<TestConnectionResponse | null>(null);
  const modalBodyRef = useRef<HTMLDivElement | null>(null);

  const scrollToTop = () => {
    modalBodyRef.current?.scrollTo({ top: 0, behavior: "smooth" });
  };

  const showRequestError = (err: unknown, fallback: string) => {
    if (err instanceof DuplicateServerError) {
      setDuplicate(err);
    } else {
      setError(err instanceof Error ? err.message : fallback);
    }
    scrollToTop();
  };

  const handleTest = async () => {
    if (!server) return;
    setTesting(true);
    setTestResult(null);
    setError(null);
    setDuplicate(null);
    try {
      setTestResult(await serversApi.testConnection(server.id));
    } catch (err) {
      showRequestError(err, "Connection test failed.");
    } finally {
      setTesting(false);
    }
  };

  const handleGenerate = async () => {
    setGenerating(true);
    setError(null);
    try {
      const key = await sshKeysApi.generate(name.trim() || undefined);
      setPrivateKey(key.privateKey);
      setGeneratedPublicKey(key.publicKey);
      setPassphrase("");
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to generate key.");
    } finally {
      setGenerating(false);
    }
  };

  const finishBootstrap = async () => {
    if (bootstrapResult) {
      await onBootstrapped?.(bootstrapResult.server);
    }
    onClose();
  };

  const handleKeyFileUpload = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    const text = await file.text();
    setPrivateKey(text);
    e.target.value = "";
  };

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setDuplicate(null);

    const parsedPort = Number(port);
    if (!Number.isInteger(parsedPort) || parsedPort < 1 || parsedPort > 65535) {
      setError("Port must be a valid number between 1 and 65535.");
      return;
    }

    const passwordMode = !isEdit && authMode === "password";
    if (passwordMode && !temporaryPassword) {
      setError("Temporary password is required.");
      return;
    }

    if (!isEdit && !passwordMode && !privateKey.trim()) {
      setError("SSH Private Key is required.");
      return;
    }

    setSaving(true);
    try {
      if (passwordMode) {
        const result = await serversApi.bootstrapSshKey({
          name: name.trim(),
          host: host.trim(),
          port: parsedPort,
          username: username.trim() || "root",
          temporaryPassword,
          isMonitoringEnabled,
        });
        setTemporaryPassword("");
        setBootstrapResult(result);
        return;
      }
      if (isEdit && server) {
        const payload: UpdateServerRequest = {
          name: name.trim(),
          host: host.trim(),
          port: parsedPort,
          username: username.trim(),
          privateKey: privateKey.trim() || undefined,
          passphrase: clearPassphrase ? undefined : passphrase || undefined,
          clearPassphrase,
          isMonitoringEnabled,
        };
        await onSave(payload, server.id);
      } else {
        const payload: CreateServerRequest = {
          name: name.trim(),
          host: host.trim(),
          port: parsedPort,
          username: username.trim(),
          privateKey: privateKey.trim(),
          passphrase: passphrase || undefined,
          isMonitoringEnabled,
        };
        await onSave(payload);
      }
      onClose();
    } catch (err) {
      showRequestError(err, "Failed to save server.");
    } finally {
      setSaving(false);
    }
  };

  if (bootstrapResult) {
    return (
      <div className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs">
        <div className="max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-lg overflow-y-auto rounded-xl border border-subtle bg-card shadow-2xl">
          <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
            <div className="flex items-center gap-2">
              <KeyRound className="h-4 w-4 text-success" />
              <h2 className="text-base font-semibold text-primary">SSH Key Configured — Save Backup</h2>
            </div>
          </div>
          <div className="space-y-4 p-5">
            <p className="text-xs text-secondary">
              Server <span className="font-medium text-primary">{bootstrapResult.server.name}</span> was added. The
              temporary password was used once and has not been stored.
            </p>
            <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-xs">
              <dt className="text-secondary">Key type</dt>
              <dd className="font-mono text-primary">{bootstrapResult.keyType}</dd>
              <dt className="text-secondary">Fingerprint</dt>
              <dd className="break-all font-mono text-primary">{bootstrapResult.fingerprint}</dd>
            </dl>
            <PublicKeyField value={bootstrapResult.publicKey} />
            <PrivateKeyField
              fileName={sshKeyFileName(bootstrapResult.server.name)}
              loadKey={async () => bootstrapResult.privateKey}
            />
            <div className="flex items-start gap-2 rounded-lg border border-warning/40 bg-warning/10 px-3 py-2 text-xs text-warning">
              <ShieldAlert className="mt-0.5 h-3.5 w-3.5 shrink-0" />
              <span>
                Store the private key in a safe place (password manager or encrypted storage). You will need it to
                access this server if SindriLab is reinstalled.
              </span>
            </div>
            <div className="flex justify-end">
              <button
                type="button"
                onClick={() => void finishBootstrap()}
                className="rounded-lg bg-accent px-4 py-2 text-sm font-medium text-white hover:bg-accent-hover cursor-pointer"
              >
                I saved the key — Done
              </button>
            </div>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs">
      <div
        ref={modalBodyRef}
        className="max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-lg overflow-y-auto rounded-xl border border-subtle bg-card shadow-2xl"
      >
        <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
          <div className="flex items-center gap-2">
            <KeyRound className="h-4 w-4 text-accent-text" />
            <h2 className="text-base font-semibold text-primary">
              {isEdit ? "Edit Server" : "Add Linux Server"}
            </h2>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg p-1 text-secondary hover:bg-elevated hover:text-primary cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <form onSubmit={handleSubmit} autoComplete="off" className="space-y-4 p-5">
          {duplicate && (
            <div className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-warning/40 bg-warning/10 px-3 py-2 text-xs">
              <p role="status" className="text-primary">
                This VM is already registered as <strong>{duplicate.existingServerName}</strong>.
              </p>
              <button
                type="button"
                className="cursor-pointer rounded-lg border border-strong bg-elevated px-3 py-1.5 font-medium text-primary hover:bg-card-hover"
                onClick={() => {
                  onClose();
                  onOpenServer(duplicate.existingServerId);
                }}
              >
                Open {duplicate.existingServerName}
              </button>
            </div>
          )}

          {error && (
            <div className="rounded-lg border border-danger/40 bg-danger/10 px-3 py-2 text-xs text-danger">
              {error}
            </div>
          )}

          <div className="flex items-start gap-2 rounded-lg border border-accent/30 bg-accent/10 px-3 py-2 text-xs text-secondary">
            <Info aria-hidden="true" className="mt-0.5 h-3.5 w-3.5 shrink-0 text-accent-text" />
            <span>
              <span className="font-medium text-primary">System requirements:</span> Ubuntu{" "}
              <span className="font-medium text-primary">22.04 / 24.04 LTS</span> or Debian{" "}
              <span className="font-medium text-primary">12 / 13</span> (x86_64 / ARM64) with
              SSH access as <code className="font-mono text-primary">root</code> or a user with{" "}
              <code className="font-mono text-primary">sudo</code>. Windows and non-Debian Linux
              distributions are not supported.
            </span>
          </div>

          {isEdit && (
            <div className="space-y-2">
              <button
                type="button"
                onClick={() => void handleTest()}
                disabled={testing}
                className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary transition hover:bg-card-hover disabled:opacity-50 cursor-pointer"
              >
                {testing ? (
                  <Loader2 className="h-3.5 w-3.5 animate-spin" />
                ) : (
                  <PlugZap className="h-3.5 w-3.5" />
                )}
                {testing ? "Testing..." : "Test Connection"}
              </button>
              {testResult && !testResult.success && (
                <div className="rounded-lg border border-danger/40 bg-danger/10 px-3 py-2 text-xs text-danger">
                  {testResult.message}
                </div>
              )}
              {testResult?.success && (
                <OsCompatibilityNotice
                  osInfo={testResult.osInfo}
                  value={testResult.osCompatibility}
                />
              )}
            </div>
          )}

          {!isEdit && (
            <div className="grid grid-cols-2 gap-1 rounded-lg border border-subtle bg-app/50 p-1 text-xs font-medium">
              {([
                ["key", "SSH Private Key"],
                ["password", "Temporary Password (Auto-setup)"],
              ] as const).map(([mode, label]) => (
                <button
                  key={mode}
                  type="button"
                  onClick={() => setAuthMode(mode)}
                  className={`rounded-md px-2 py-1.5 transition cursor-pointer ${
                    authMode === mode
                      ? "bg-elevated text-primary shadow-sm"
                      : "text-secondary hover:text-primary"
                  }`}
                >
                  {label}
                </button>
              ))}
            </div>
          )}

          <div>
            <label className="mb-1 block text-xs font-medium text-secondary">
              Server Name
            </label>
            <input
              type="text"
              name="vm_display_name"
              autoComplete="off"
              data-1p-ignore="true"
              data-lpignore="true"
              required
              value={name}
              onChange={(e) => setName(e.target.value)}
              placeholder="e.g. prod-eu-1"
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
            />
          </div>

          <div className="grid grid-cols-3 gap-3">
            <div className="col-span-2">
              <label className="mb-1 block text-xs font-medium text-secondary">
                Host / IP
              </label>
              <input
                type="text"
                name="vm_ssh_host"
                autoComplete="off"
                data-1p-ignore="true"
                data-lpignore="true"
                required
                value={host}
                onChange={(e) => setHost(e.target.value)}
                placeholder="192.168.1.50 or vm.example.com"
                className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
              />
            </div>
            <div>
              <label className="mb-1 block text-xs font-medium text-secondary">
                SSH Port
              </label>
              <input
                type="number"
                name="vm_ssh_port"
                autoComplete="off"
                required
                min={1}
                max={65535}
                value={port}
                onChange={(e) => setPort(e.target.value)}
                className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary focus:border-accent focus:outline-none"
              />
            </div>
          </div>

          <div>
            <label className="mb-1 block text-xs font-medium text-secondary">
              Username
            </label>
            <input
              type="text"
              name="vm_ssh_user"
              autoComplete="off"
              data-1p-ignore="true"
              data-lpignore="true"
              required
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              placeholder="root or ubuntu"
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
            />
          </div>

          {!isEdit && authMode === "password" && (
            <div>
              <label className="mb-1 block text-xs font-medium text-secondary">Temporary Password</label>
              <input
                type="password"
                name="vm_temp_password"
                autoComplete="new-password"
                data-1p-ignore="true"
                data-lpignore="true"
                required
                value={temporaryPassword}
                onChange={(e) => setTemporaryPassword(e.target.value)}
                className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
              />
              <p className="mt-1.5 flex items-start gap-1.5 text-[11px] text-secondary">
                <Info aria-hidden="true" className="mt-0.5 h-3 w-3 shrink-0 text-accent-text" />
                <span>
                  SindriLab will generate an <code className="font-mono text-primary">ed25519</code> key, install it
                  on the server and verify key login. The password is used once and is never stored.
                </span>
              </p>
            </div>
          )}

          {(isEdit || authMode === "key") && (
            <>
          <div>
            <div className="mb-1 flex items-center justify-between gap-2">
              <label className="text-xs font-medium text-secondary">
                SSH Private Key {isEdit && "(leave blank to keep existing)"}
              </label>
              <div className="flex items-center gap-3">
                {onOpenDocs && (
                  <button
                    type="button"
                    onClick={() => onOpenDocs("ssh-setup")}
                    className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text transition hover:underline cursor-pointer"
                  >
                    <BookOpen className="h-3 w-3" />
                    SSH key guide
                  </button>
                )}
                <button
                  type="button"
                  onClick={() => void handleGenerate()}
                  disabled={generating}
                  className="inline-flex items-center gap-1 text-xs font-medium text-accent-text hover:underline disabled:opacity-50 cursor-pointer"
                >
                  {generating ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Sparkles className="h-3.5 w-3.5" />}
                  Generate New Key
                </button>
                <label className="inline-flex cursor-pointer items-center gap-1 text-xs font-medium text-accent-text hover:underline">
                  <Upload className="h-3.5 w-3.5" />
                  Load file
                  <input
                    type="file"
                    className="hidden"
                    onChange={handleKeyFileUpload}
                  />
                </label>
              </div>
            </div>
            {generatedPublicKey && (
              <div className="mb-2 space-y-1">
                <PublicKeyField value={generatedPublicKey} />
                <p className="text-[11px] text-secondary">
                  Add this public key to <code className="font-mono text-primary">authorized_keys</code> on the
                  server (or in your hosting panel) before connecting.
                </p>
              </div>
            )}
            <textarea
              rows={5}
              name="vm_ssh_private_key"
              autoComplete="off"
              data-1p-ignore="true"
              data-lpignore="true"
              required={!isEdit}
              value={privateKey}
              onChange={(e) => setPrivateKey(e.target.value)}
              placeholder="-----BEGIN OPENSSH PRIVATE KEY-----&#10;..."
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
            />
          </div>

          <div>
            <label className="mb-1 block text-xs font-medium text-secondary">
              Key Passphrase (optional)
            </label>
            <input
              type="password"
              name="vm_ssh_passphrase"
              autoComplete="new-password"
              data-1p-ignore="true"
              data-lpignore="true"
              disabled={clearPassphrase}
              value={passphrase}
              onChange={(e) => setPassphrase(e.target.value)}
              placeholder={
                isEdit && server?.hasPassphrase
                  ? "•••••••• (leave blank to keep existing)"
                  : "Optional passphrase"
              }
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-50"
            />
            {isEdit && server?.hasPassphrase && (
              <label className="mt-2 inline-flex items-center gap-2 text-xs text-secondary">
                <input
                  type="checkbox"
                  checked={clearPassphrase}
                  onChange={(e) => setClearPassphrase(e.target.checked)}
                  className="rounded border-strong bg-input"
                />
                Remove saved passphrase
              </label>
            )}
          </div>
            </>
          )}

          {isEdit && server && <SshAccessSection server={server} />}

          <div
            className={`flex items-start justify-between gap-3 rounded-xl border p-3.5 transition ${
              isMonitoringEnabled
                ? "border-accent/40 bg-accent/10"
                : "border-subtle bg-app/50"
            }`}
          >
            <div className="flex min-w-0 items-start gap-2.5">
              <div className="mt-0.5 flex h-7 w-7 shrink-0 items-center justify-center rounded-lg border border-subtle bg-elevated text-accent-text">
                <Bell className="h-3.5 w-3.5" />
              </div>
              <div className="min-w-0">
                <div className="text-xs font-semibold text-primary">
                  Monitor this VM
                </div>
                <p className="mt-0.5 text-[11px] leading-relaxed text-secondary">
                  Opt in to background SSH health, disk/CPU/RAM, and container checks when global monitoring is enabled in Settings.
                </p>
              </div>
            </div>

            <button
              type="button"
              role="switch"
              aria-checked={isMonitoringEnabled}
              aria-label="Monitor this VM"
              onClick={() => setIsMonitoringEnabled((prev) => !prev)}
              className={`relative mt-0.5 inline-flex h-6 w-11 shrink-0 items-center rounded-full border transition cursor-pointer ${
                isMonitoringEnabled
                  ? "border-accent bg-accent"
                  : "border-strong bg-elevated"
              }`}
            >
              <span
                className={`inline-block h-4 w-4 rounded-full shadow-xs transition-transform ${
                  isMonitoringEnabled
                    ? "translate-x-[23px] bg-white"
                    : "translate-x-[3px] bg-secondary"
                }`}
              />
            </button>
          </div>

          <div className="flex items-center justify-end gap-2 pt-2">
            <button
              type="button"
              onClick={onClose}
              className="rounded-lg border border-strong px-4 py-2 text-sm font-medium text-secondary hover:bg-elevated cursor-pointer"
            >
              Cancel
            </button>
            <button
              type="submit"
              disabled={saving}
              className="rounded-lg bg-accent px-4 py-2 text-sm font-medium text-white hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
            >
              {saving
                ? authMode === "password" && !isEdit
                  ? "Configuring SSH key..."
                  : "Saving..."
                : isEdit
                  ? "Save Changes"
                  : authMode === "password"
                    ? "Connect & Set Up Key"
                    : "Add Server"}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
