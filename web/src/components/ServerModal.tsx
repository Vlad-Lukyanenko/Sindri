import { useState, type ChangeEvent, type FormEvent } from "react";
import { X, Upload, KeyRound } from "lucide-react";
import type { CreateServerRequest, Server, UpdateServerRequest } from "../types";

interface ServerModalProps {
  server?: Server | null;
  onClose: () => void;
  onSave: (data: CreateServerRequest | UpdateServerRequest, existingId?: string) => Promise<void>;
}

export function ServerModal({ server, onClose, onSave }: ServerModalProps) {
  const isEdit = Boolean(server);

  const [name, setName] = useState(server?.name ?? "");
  const [host, setHost] = useState(server?.host ?? "");
  const [port, setPort] = useState(String(server?.port ?? 22));
  const [username, setUsername] = useState(server?.username ?? "root");
  const [privateKey, setPrivateKey] = useState("");
  const [passphrase, setPassphrase] = useState("");
  const [clearPassphrase, setClearPassphrase] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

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

    const parsedPort = Number(port);
    if (!Number.isInteger(parsedPort) || parsedPort < 1 || parsedPort > 65535) {
      setError("Port must be a valid number between 1 and 65535.");
      return;
    }

    if (!isEdit && !privateKey.trim()) {
      setError("SSH Private Key is required.");
      return;
    }

    setSaving(true);
    try {
      if (isEdit && server) {
        const payload: UpdateServerRequest = {
          name: name.trim(),
          host: host.trim(),
          port: parsedPort,
          username: username.trim(),
          privateKey: privateKey.trim() || undefined,
          passphrase: clearPassphrase ? undefined : passphrase || undefined,
          clearPassphrase,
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
        };
        await onSave(payload);
      }
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to save server.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs">
      <div className="w-full max-w-lg rounded-xl border border-slate-800 bg-slate-900 shadow-2xl">
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4">
          <div className="flex items-center gap-2">
            <KeyRound className="h-4 w-4 text-indigo-400" />
            <h2 className="text-base font-semibold text-slate-100">
              {isEdit ? "Edit Server" : "Add Linux Server"}
            </h2>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg p-1 text-slate-400 hover:bg-slate-800 hover:text-slate-200 cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="space-y-4 p-5">
          {error && (
            <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-3 py-2 text-xs text-rose-300">
              {error}
            </div>
          )}

          <div>
            <label className="mb-1 block text-xs font-medium text-slate-300">
              Server Name
            </label>
            <input
              type="text"
              required
              value={name}
              onChange={(e) => setName(e.target.value)}
              placeholder="e.g. prod-eu-1"
              className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
            />
          </div>

          <div className="grid grid-cols-3 gap-3">
            <div className="col-span-2">
              <label className="mb-1 block text-xs font-medium text-slate-300">
                Host / IP
              </label>
              <input
                type="text"
                required
                value={host}
                onChange={(e) => setHost(e.target.value)}
                placeholder="192.168.1.50 or vm.example.com"
                className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
              />
            </div>
            <div>
              <label className="mb-1 block text-xs font-medium text-slate-300">
                SSH Port
              </label>
              <input
                type="number"
                required
                min={1}
                max={65535}
                value={port}
                onChange={(e) => setPort(e.target.value)}
                className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 focus:border-indigo-500 focus:outline-none"
              />
            </div>
          </div>

          <div>
            <label className="mb-1 block text-xs font-medium text-slate-300">
              Username
            </label>
            <input
              type="text"
              required
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              placeholder="root or ubuntu"
              className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none"
            />
          </div>

          <div>
            <div className="mb-1 flex items-center justify-between">
              <label className="text-xs font-medium text-slate-300">
                SSH Private Key {isEdit && "(leave blank to keep existing)"}
              </label>
              <label className="inline-flex cursor-pointer items-center gap-1 text-xs font-medium text-indigo-400 hover:text-indigo-300">
                <Upload className="h-3.5 w-3.5" />
                Load file
                <input
                  type="file"
                  className="hidden"
                  onChange={handleKeyFileUpload}
                />
              </label>
            </div>
            <textarea
              rows={5}
              required={!isEdit}
              value={privateKey}
              onChange={(e) => setPrivateKey(e.target.value)}
              placeholder="-----BEGIN OPENSSH PRIVATE KEY-----&#10;..."
              className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-xs text-slate-100 placeholder-slate-600 focus:border-indigo-500 focus:outline-none"
            />
          </div>

          <div>
            <label className="mb-1 block text-xs font-medium text-slate-300">
              Key Passphrase (optional)
            </label>
            <input
              type="password"
              disabled={clearPassphrase}
              value={passphrase}
              onChange={(e) => setPassphrase(e.target.value)}
              placeholder={
                isEdit && server?.hasPassphrase
                  ? "•••••••• (leave blank to keep existing)"
                  : "Optional passphrase"
              }
              className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder-slate-500 focus:border-indigo-500 focus:outline-none disabled:opacity-50"
            />
            {isEdit && server?.hasPassphrase && (
              <label className="mt-2 inline-flex items-center gap-2 text-xs text-slate-400">
                <input
                  type="checkbox"
                  checked={clearPassphrase}
                  onChange={(e) => setClearPassphrase(e.target.checked)}
                  className="rounded border-slate-700 bg-slate-950"
                />
                Remove saved passphrase
              </label>
            )}
          </div>

          <div className="flex items-center justify-end gap-2 pt-2">
            <button
              type="button"
              onClick={onClose}
              className="rounded-lg border border-slate-700 px-4 py-2 text-sm font-medium text-slate-300 hover:bg-slate-800 cursor-pointer"
            >
              Cancel
            </button>
            <button
              type="submit"
              disabled={saving}
              className="rounded-lg bg-indigo-600 px-4 py-2 text-sm font-medium text-white hover:bg-indigo-500 disabled:opacity-50 cursor-pointer"
            >
              {saving ? "Saving..." : isEdit ? "Save Changes" : "Add Server"}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
