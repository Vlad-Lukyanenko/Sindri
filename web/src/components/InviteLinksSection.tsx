import { useCallback, useEffect, useState } from "react";
import { AlertTriangle, Check, Copy, Link2, Loader2, Plus, Trash2 } from "lucide-react";
import { adminApi } from "../api";
import type { InviteLink } from "../types";

const USES_OPTIONS = [
  { label: "Single use (1)", value: 1 },
  { label: "5 uses", value: 5 },
  { label: "Unlimited", value: null },
] as const;

const EXPIRATION_OPTIONS = [
  { label: "24 hours", value: 24 },
  { label: "7 days", value: 24 * 7 },
  { label: "30 days", value: 24 * 30 },
  { label: "Never", value: null },
] as const;

const STATUS_STYLES: Record<InviteLink["status"], string> = {
  Active: "bg-success/15 text-success ring-1 ring-success/30",
  Used: "bg-elevated text-muted ring-1 ring-subtle",
  Expired: "bg-warning/15 text-warning ring-1 ring-warning/30",
  Revoked: "bg-danger/15 text-danger ring-1 ring-danger/30",
};

const selectClass =
  "w-full rounded-lg border border-strong bg-input px-3 py-2 text-xs text-primary focus:border-accent focus:outline-none";

export function InviteLinksSection() {
  const [invites, setInvites] = useState<InviteLink[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [showForm, setShowForm] = useState(false);
  const [usesIndex, setUsesIndex] = useState(0);
  const [expiryIndex, setExpiryIndex] = useState(1);
  const [note, setNote] = useState("");
  const [creating, setCreating] = useState(false);
  const [copiedId, setCopiedId] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setInvites(await adminApi.listInvites());
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to load invite links.");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const handleCreate = async () => {
    setCreating(true);
    setError(null);
    try {
      const uses = USES_OPTIONS[usesIndex].value;
      const hours = EXPIRATION_OPTIONS[expiryIndex].value;
      await adminApi.createInvite({
        note: note.trim() || undefined,
        maxUses: uses ?? undefined,
        expiresInHours: hours ?? undefined,
      });
      setNote("");
      setShowForm(false);
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to create invite link.");
    } finally {
      setCreating(false);
    }
  };

  const handleCopy = async (invite: InviteLink) => {
    try {
      await navigator.clipboard.writeText(
        `${window.location.origin}/register?invite=${invite.token}`
      );
      setCopiedId(invite.id);
      window.setTimeout(() => setCopiedId((id) => (id === invite.id ? null : id)), 1500);
    } catch {
      // Clipboard access can be blocked outside secure contexts; no-op.
    }
  };

  const handleRevoke = async (invite: InviteLink) => {
    if (!window.confirm("Revoke this invite link? It will stop working immediately.")) return;
    try {
      await adminApi.revokeInvite(invite.id);
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to revoke invite link.");
    }
  };

  return (
    <div className="space-y-3 rounded-xl border border-subtle bg-app/40 p-4">
      <div className="flex items-center justify-between gap-2">
        <h4 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wider text-muted">
          <Link2 className="h-3.5 w-3.5" /> Invite Links
        </h4>
        <button
          type="button"
          onClick={() => setShowForm((v) => !v)}
          className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-[11px] font-medium text-primary transition hover:bg-card-hover cursor-pointer"
        >
          <Plus className="h-3.5 w-3.5 text-accent-text" /> New invite link
        </button>
      </div>

      {showForm && (
        <div className="space-y-3 rounded-lg border border-subtle bg-elevated/40 p-3">
          <div className="grid gap-3 sm:grid-cols-2">
            <label className="space-y-1 text-[11px] font-medium text-secondary">
              Uses
              <select className={selectClass} value={usesIndex}
                onChange={(e) => setUsesIndex(Number(e.target.value))}>
                {USES_OPTIONS.map((o, i) => (
                  <option key={o.label} value={i}>{o.label}</option>
                ))}
              </select>
            </label>
            <label className="space-y-1 text-[11px] font-medium text-secondary">
              Expiration
              <select className={selectClass} value={expiryIndex}
                onChange={(e) => setExpiryIndex(Number(e.target.value))}>
                {EXPIRATION_OPTIONS.map((o, i) => (
                  <option key={o.label} value={i}>{o.label}</option>
                ))}
              </select>
            </label>
          </div>
          <label className="block space-y-1 text-[11px] font-medium text-secondary">
            Note (optional)
            <input type="text" maxLength={200} value={note} onChange={(e) => setNote(e.target.value)}
              placeholder="e.g. For Alex" className={selectClass} />
          </label>
          <div className="flex justify-end gap-2">
            <button type="button" onClick={() => setShowForm(false)}
              className="rounded-lg border border-strong bg-elevated px-3 py-1.5 text-xs text-primary cursor-pointer">
              Cancel
            </button>
            <button type="button" disabled={creating} onClick={() => void handleCreate()}
              className="inline-flex items-center gap-2 rounded-lg bg-accent px-3 py-1.5 text-xs font-medium text-white hover:bg-accent-hover disabled:opacity-50 cursor-pointer">
              {creating && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
              Create link
            </button>
          </div>
        </div>
      )}

      {error && (
        <div className="flex items-center gap-2 rounded-lg border border-danger/30 bg-danger/10 px-3 py-2 text-xs text-danger">
          <AlertTriangle className="h-3.5 w-3.5 shrink-0" />
          <span className="break-words">{error}</span>
        </div>
      )}

      {loading ? (
        <div className="flex items-center gap-2 py-3 text-xs text-secondary">
          <Loader2 className="h-4 w-4 animate-spin text-accent-text" /> Loading invite links...
        </div>
      ) : invites.length === 0 ? (
        <p className="text-[11px] text-muted">No invite links yet.</p>
      ) : (
        <ul className="space-y-2">
          {invites.map((invite) => (
            <li key={invite.id}
              className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-subtle bg-elevated/30 p-3">
              <div className="min-w-0 space-y-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className={`rounded-full px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide ${STATUS_STYLES[invite.status]}`}>
                    {invite.status}
                  </span>
                  <span className="text-xs font-medium text-primary">
                    {invite.usedCount} / {invite.maxUses ?? "∞"} uses
                  </span>
                  {invite.note && (
                    <span className="truncate text-xs text-secondary">· {invite.note}</span>
                  )}
                </div>
                <p className="text-[11px] text-muted">
                  Created {new Date(invite.createdAt).toLocaleDateString()} ·{" "}
                  {invite.expiresAt
                    ? `Expires ${new Date(invite.expiresAt).toLocaleString()}`
                    : "Never expires"}
                </p>
              </div>
              <div className="flex items-center gap-2">
                <button type="button" onClick={() => void handleCopy(invite)}
                  disabled={invite.status !== "Active"}
                  className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-[11px] font-medium text-primary hover:bg-card-hover disabled:opacity-40 cursor-pointer">
                  {copiedId === invite.id ? (
                    <Check className="h-3.5 w-3.5 text-success" />
                  ) : (
                    <Copy className="h-3.5 w-3.5 text-accent-text" />
                  )}
                  {copiedId === invite.id ? "Copied" : "Copy Link"}
                </button>
                <button type="button" onClick={() => void handleRevoke(invite)}
                  disabled={invite.status === "Revoked"}
                  className="inline-flex items-center gap-1.5 rounded-lg border border-danger/30 bg-danger/10 px-2.5 py-1.5 text-[11px] font-medium text-danger hover:bg-danger/20 disabled:opacity-40 cursor-pointer">
                  <Trash2 className="h-3.5 w-3.5" /> Revoke
                </button>
              </div>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
