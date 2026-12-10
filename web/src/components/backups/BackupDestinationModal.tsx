import { useState, type FormEvent } from "react";
import { HardDrive, Loader2, X } from "lucide-react";
import { backupsApi } from "../../api";
import type { BackupDestination, BackupProviderType, UpsertBackupDestinationRequest } from "../../types";

const PROVIDERS: { id: BackupProviderType; label: string }[] = [
  { id: "GoogleDrive", label: "Google Drive" },
  { id: "S3", label: "S3" },
  { id: "Sftp", label: "SFTP" },
  { id: "WebDav", label: "WebDAV" },
];

interface BackupDestinationModalProps {
  destination?: BackupDestination | null;
  onClose: () => void;
  onSaved: (d: BackupDestination) => void;
}

export function BackupDestinationModal({ destination, onClose, onSaved }: BackupDestinationModalProps) {
  const [name, setName] = useState(destination?.name ?? "");
  const [provider, setProvider] = useState<BackupProviderType>(destination?.providerType ?? "S3");
  const [basePath, setBasePath] = useState(destination?.basePath ?? "");
  const [s3Bucket, setS3Bucket] = useState(destination?.publicConfig.bucket ?? "");
  const [s3Region, setS3Region] = useState(destination?.publicConfig.region ?? "");
  const [s3Endpoint, setS3Endpoint] = useState(destination?.publicConfig.endpoint ?? "");
  const [s3AccessKey, setS3AccessKey] = useState("");
  const [s3Secret, setS3Secret] = useState("");
  const [sftpHost, setSftpHost] = useState(destination?.publicConfig.host ?? "");
  const [sftpPort, setSftpPort] = useState(destination?.publicConfig.port ? String(destination.publicConfig.port) : "22");
  const [sftpUser, setSftpUser] = useState(destination?.publicConfig.username ?? "");
  const [sftpPassword, setSftpPassword] = useState("");
  const [sftpKey, setSftpKey] = useState("");
  const [webdavUrl, setWebdavUrl] = useState(destination?.publicConfig.url ?? "");
  const [webdavUser, setWebdavUser] = useState(destination?.publicConfig.username ?? "");
  const [webdavPassword, setWebdavPassword] = useState("");
  const [webdavToken, setWebdavToken] = useState("");

  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const buildRequest = (): UpsertBackupDestinationRequest => ({
    name: name.trim(),
    providerType: provider,
    basePath: basePath.trim() || null,
    bucket: provider === "S3" ? s3Bucket.trim() || null : null,
    region: provider === "S3" ? s3Region.trim() || null : null,
    endpoint: provider === "S3" ? s3Endpoint.trim() || null : null,
    accessKeyId: provider === "S3" ? s3AccessKey.trim() || null : null,
    secretAccessKey: provider === "S3" ? s3Secret || null : null,
    host: provider === "Sftp" ? sftpHost.trim() || null : null,
    port: provider === "Sftp" ? Number(sftpPort) || 22 : null,
    username: provider === "Sftp" ? sftpUser.trim() || null : provider === "WebDav" ? webdavUser.trim() || null : null,
    password:
      provider === "Sftp" ? sftpPassword || null : provider === "WebDav" ? webdavPassword || null : null,
    privateKey: provider === "Sftp" ? sftpKey || null : null,
    url: provider === "WebDav" ? webdavUrl.trim() || null : null,
    bearerToken: provider === "WebDav" ? webdavToken || null : null,
  });

  const save = async (): Promise<BackupDestination | null> => {
    setError(null);
    setSaving(true);
    try {
      const request = buildRequest();
      const saved = destination
        ? await backupsApi.updateDestination(destination.id, request)
        : await backupsApi.createDestination(request);
      return saved;
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to save destination.");
      return null;
    } finally {
      setSaving(false);
    }
  };

  const handleSave = async (e: FormEvent) => {
    e.preventDefault();
    const saved = await save();
    if (saved) onSaved(saved);
  };

  const handleConnectGoogle = async () => {
    const saved = await save();
    if (!saved) return;
    try {
      const { authUrl } = await backupsApi.googleAuthUrl(saved.id);
      window.location.assign(authUrl);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to start Google authorization.");
    }
  };

  return (
    <div className="fixed inset-0 z-[60] flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 backdrop-blur-xs">
      <form onSubmit={(e) => void handleSave(e)} className="flex max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-lg flex-col overflow-hidden rounded-2xl border border-subtle bg-card shadow-2xl">
        <div className="flex items-center justify-between border-b border-subtle px-5 py-4">
          <div className="flex items-center gap-2.5">
            <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
              <HardDrive className="h-4 w-4" />
            </div>
            <h2 className="text-sm font-semibold text-primary">{destination ? "Edit Destination" : "Add Destination"}</h2>
          </div>
          <button type="button" onClick={onClose} className="rounded-lg p-1.5 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer">
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="min-h-0 flex-1 space-y-4 overflow-y-auto p-5">
          <div className="grid grid-cols-2 gap-3">
            <div>
              <label className="mb-1 block text-[11px] font-medium text-secondary">Name</label>
              <input value={name} onChange={(e) => setName(e.target.value)} placeholder='My Google Drive' className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" />
            </div>
            <div>
              <label className="mb-1 block text-[11px] font-medium text-secondary">Base Path (optional)</label>
              <input value={basePath} onChange={(e) => setBasePath(e.target.value)} placeholder="SindriBackups" className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" />
            </div>
          </div>

          <div>
            <label className="mb-1 block text-[11px] font-medium text-secondary">Provider</label>
            <div className="grid grid-cols-4 gap-2">
              {PROVIDERS.map((p) => (
                <button
                  key={p.id}
                  type="button"
                  onClick={() => setProvider(p.id)}
                  disabled={Boolean(destination)}
                  className={`rounded-md border px-2 py-1.5 text-[11px] font-medium transition cursor-pointer disabled:opacity-60 ${provider === p.id ? "border-accent/40 bg-accent/10 text-accent-text" : "border-strong bg-elevated text-secondary hover:bg-card-hover"}`}
                >
                  {p.label}
                </button>
              ))}
            </div>
          </div>

          {provider === "GoogleDrive" && (
            <div className="space-y-3 rounded-lg border border-subtle bg-app/40 p-3.5">
              <p className="text-xs text-secondary">
                Google Drive uses your personal OAuth account with{" "}
                <code className="rounded bg-elevated px-1 py-0.5 font-mono text-[10px]">drive.file</code> scope —
                SindriLab only sees files it created itself.
              </p>
              <button type="button" onClick={() => void handleConnectGoogle()} disabled={saving} className="inline-flex items-center gap-2 rounded-lg bg-accent px-4 py-2 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer">
                {saving ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <HardDrive className="h-3.5 w-3.5" />}
                Connect Google Drive
              </button>
            </div>
          )}

          {provider === "S3" && (
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <div><label className="mb-1 block text-[11px] font-medium text-secondary">Bucket</label><input value={s3Bucket} onChange={(e) => setS3Bucket(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div><label className="mb-1 block text-[11px] font-medium text-secondary">Region</label><input value={s3Region} onChange={(e) => setS3Region(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div className="sm:col-span-2"><label className="mb-1 block text-[11px] font-medium text-secondary">Endpoint (optional, e.g. MinIO)</label><input value={s3Endpoint} onChange={(e) => setS3Endpoint(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div><label className="mb-1 block text-[11px] font-medium text-secondary">Access Key</label><input value={s3AccessKey} onChange={(e) => setS3AccessKey(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div><label className="mb-1 block text-[11px] font-medium text-secondary">Secret Key</label><input type="password" value={s3Secret} onChange={(e) => setS3Secret(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary focus:border-accent focus:outline-none" /></div>
            </div>
          )}

          {provider === "Sftp" && (
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <div><label className="mb-1 block text-[11px] font-medium text-secondary">Host</label><input value={sftpHost} onChange={(e) => setSftpHost(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div><label className="mb-1 block text-[11px] font-medium text-secondary">Port</label><input value={sftpPort} onChange={(e) => setSftpPort(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div className="sm:col-span-2"><label className="mb-1 block text-[11px] font-medium text-secondary">Username</label><input value={sftpUser} onChange={(e) => setSftpUser(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div><label className="mb-1 block text-[11px] font-medium text-secondary">Password</label><input type="password" value={sftpPassword} onChange={(e) => setSftpPassword(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div className="sm:col-span-2"><label className="mb-1 block text-[11px] font-medium text-secondary">Private Key (PEM, instead of password)</label><textarea value={sftpKey} onChange={(e) => setSftpKey(e.target.value)} rows={3} className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-[11px] text-primary focus:border-accent focus:outline-none" /></div>
            </div>
          )}

          {provider === "WebDav" && (
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <div className="sm:col-span-2"><label className="mb-1 block text-[11px] font-medium text-secondary">URL</label><input value={webdavUrl} onChange={(e) => setWebdavUrl(e.target.value)} placeholder="https://dav.example.com/remote.php/dav/files/user/" className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div><label className="mb-1 block text-[11px] font-medium text-secondary">Username</label><input value={webdavUser} onChange={(e) => setWebdavUser(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div><label className="mb-1 block text-[11px] font-medium text-secondary">Password</label><input type="password" value={webdavPassword} onChange={(e) => setWebdavPassword(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary focus:border-accent focus:outline-none" /></div>
              <div className="sm:col-span-2"><label className="mb-1 block text-[11px] font-medium text-secondary">Bearer Token (instead of username/password)</label><input value={webdavToken} onChange={(e) => setWebdavToken(e.target.value)} className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary focus:border-accent focus:outline-none" /></div>
            </div>
          )}

          {error && (
            <div className="rounded-lg border border-danger/30 bg-danger/10 px-3 py-2 text-xs text-danger">{error}</div>
          )}
        </div>

        <div className="flex items-center justify-end gap-2 border-t border-subtle px-5 py-3">
          <button type="button" onClick={onClose} className="rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs font-medium text-primary hover:bg-card-hover cursor-pointer">Cancel</button>
          {provider !== "GoogleDrive" && (
            <button type="submit" disabled={saving} className="inline-flex items-center gap-2 rounded-lg bg-accent px-4 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover disabled:opacity-50 cursor-pointer">
              {saving && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
              {destination ? "Save Changes" : "Add Destination"}
            </button>
          )}
        </div>
      </form>
    </div>
  );
}