import { useCallback, useEffect, useMemo, useState } from "react";
import {
  AlertTriangle,
  Link2,
  Loader2,
  Search,
  ShieldCheck,
  ShieldOff,
  Trash2,
  UserCheck,
  UserX,
  Users,
} from "lucide-react";
import { adminApi } from "../api";
import type { AdminUser } from "../types";
import { InviteLinksSection } from "./InviteLinksSection";
import { useConfirm } from "./ConfirmDialog";

type Tab = "users" | "invites";
type RoleFilter = "all" | "Admin" | "User";

const controlClass =
  "h-9 rounded-lg border border-strong bg-input text-sm text-primary placeholder:text-muted transition focus:border-accent focus:outline-none";

function initials(user: AdminUser): string {
  const source = (user.displayName?.trim() || user.email.split("@")[0] || "?").replace(/[^\p{L}\p{N} ]/gu, " ");
  const parts = source.split(/\s+/).filter(Boolean);
  const letters = parts.length > 1 ? parts[0][0] + parts[1][0] : (parts[0] ?? "?").slice(0, 2);
  return letters.toUpperCase();
}

function relativeTime(iso: string | null): string {
  if (!iso) return "Never";
  const diff = Date.now() - new Date(iso).getTime();
  const minutes = Math.floor(diff / 60000);
  if (minutes < 1) return "Just now";
  if (minutes < 60) return `${minutes}m ago`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours}h ago`;
  const days = Math.floor(hours / 24);
  if (days < 30) return `${days}d ago`;
  return new Date(iso).toLocaleDateString();
}

function Badge({ children, tone }: { children: React.ReactNode; tone: "accent" | "muted" | "success" | "danger" }) {
  const styles = {
    accent: "bg-accent/15 text-accent-text ring-accent/30",
    muted: "bg-elevated text-secondary ring-subtle",
    success: "bg-success/15 text-success ring-success/30",
    danger: "bg-danger/15 text-danger ring-danger/30",
  }[tone];
  return (
    <span className={`inline-flex items-center rounded-full px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide ring-1 ${styles}`}>
      {children}
    </span>
  );
}

function UserRow({
  user,
  isSelf,
  busy,
  onToggleAdmin,
  onToggleActive,
  onDelete,
}: {
  user: AdminUser;
  isSelf: boolean;
  busy: boolean;
  onToggleAdmin: () => void;
  onToggleActive: () => void;
  onDelete: () => void;
}) {
  const actionClass =
    "inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-[11px] font-medium text-primary transition hover:bg-card-hover disabled:cursor-not-allowed disabled:opacity-40 cursor-pointer";
  const isAdmin = user.role === "Admin";
  const lock = isSelf || busy;
  return (
    <li className="grid gap-3 rounded-xl border border-subtle bg-card/60 p-3 lg:grid-cols-[minmax(0,2fr)_minmax(0,1.1fr)_minmax(0,1.2fr)_minmax(0,1fr)_minmax(0,1fr)_auto] lg:items-center lg:gap-4">
      <div className="flex min-w-0 items-center gap-3">
        <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-accent/15 text-xs font-semibold text-accent-text ring-1 ring-accent/30">
          {initials(user)}
        </div>
        <div className="min-w-0">
          <p className="flex items-center gap-2 truncate text-sm font-medium text-primary">
            <span className="truncate">{user.displayName || user.email.split("@")[0]}</span>
            {isSelf && <Badge tone="accent">You</Badge>}
          </p>
          <p className="truncate text-xs text-secondary">{user.email}</p>
        </div>
      </div>

      <div className="flex flex-wrap items-center gap-1.5">
        <Badge tone={isAdmin ? "accent" : "muted"}>{isAdmin ? "Admin" : "User"}</Badge>
        <Badge tone={user.isActive ? "success" : "danger"}>{user.isActive ? "Active" : "Suspended"}</Badge>
      </div>

      <div className="min-w-0 text-xs">
        <p className="font-medium text-primary">{user.authProvider === "Google" ? "Google" : "Email"}</p>
        <p className="truncate text-muted">
          {user.invitedByLink ? `Invite: ${user.inviteNote || "no note"}` : "Public"}
        </p>
      </div>

      <div className="text-xs text-secondary">
        {user.serversCount} {user.serversCount === 1 ? "server" : "servers"} · {user.appsCount}{" "}
        {user.appsCount === 1 ? "app" : "apps"}
      </div>

      <div className="text-xs">
        <p className="text-primary">Last active: {relativeTime(user.lastLoginAt)}</p>
        <p className="text-muted">Joined {new Date(user.createdAt).toLocaleDateString()}</p>
      </div>

      <div className="flex flex-wrap gap-1.5 lg:justify-end">
        <button type="button" className={actionClass} disabled={lock} onClick={onToggleAdmin}
          title={isSelf ? "You cannot change your own account" : undefined}>
          {isAdmin ? <ShieldOff className="h-3.5 w-3.5 text-muted" /> : <ShieldCheck className="h-3.5 w-3.5 text-accent-text" />}
          {isAdmin ? "Revoke Admin" : "Make Admin"}
        </button>
        <button type="button" className={actionClass} disabled={lock} onClick={onToggleActive}
          title={isSelf ? "You cannot change your own account" : undefined}>
          {user.isActive ? <UserX className="h-3.5 w-3.5 text-warning" /> : <UserCheck className="h-3.5 w-3.5 text-success" />}
          {user.isActive ? "Suspend" : "Activate"}
        </button>
        <button type="button" disabled={lock} onClick={onDelete}
          className="inline-flex items-center gap-1.5 rounded-lg border border-danger/30 bg-danger/10 px-2.5 py-1.5 text-[11px] font-medium text-danger transition hover:bg-danger/20 disabled:cursor-not-allowed disabled:opacity-40 cursor-pointer">
          <Trash2 className="h-3.5 w-3.5" /> Delete
        </button>
      </div>
    </li>
  );
}

export function UsersPage({
  isAdmin,
  currentEmail,
  onCountChange,
}: {
  isAdmin: boolean;
  currentEmail: string;
  onCountChange?: (count: number) => void;
}) {
  const confirm = useConfirm();
  const [tab, setTab] = useState<Tab>("users");
  const [users, setUsers] = useState<AdminUser[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [search, setSearch] = useState("");
  const [roleFilter, setRoleFilter] = useState<RoleFilter>("all");

  const load = useCallback(async () => {
    try {
      const list = await adminApi.listUsers();
      setUsers(list);
      onCountChange?.(list.length);
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to load users.");
    } finally {
      setLoading(false);
    }
  }, [onCountChange]);

  useEffect(() => {
    if (isAdmin) void load();
  }, [isAdmin, load]);

  const filtered = useMemo(() => {
    const term = search.trim().toLowerCase();
    return users.filter((u) => {
      if (roleFilter !== "all" && u.role !== roleFilter) return false;
      if (!term) return true;
      return u.email.toLowerCase().includes(term) || (u.displayName ?? "").toLowerCase().includes(term);
    });
  }, [users, search, roleFilter]);

  const activeCount = users.filter((u) => u.isActive).length;

  const run = async (user: AdminUser, action: () => Promise<unknown>) => {
    setBusyId(user.id);
    setError(null);
    try {
      await action();
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Action failed.");
    } finally {
      setBusyId(null);
    }
  };

  const toggleAdmin = (user: AdminUser) =>
    run(user, () => adminApi.updateUser(user.id, { role: user.role === "Admin" ? "User" : "Admin" }));

  const toggleActive = async (user: AdminUser) => {
    if (user.isActive) {
      const ok = await confirm({
        title: "Suspend account?",
        description: `${user.email} will be signed out and unable to sign in until reactivated.`,
        confirmLabel: "Suspend",
        variant: "warning",
      });
      if (!ok) return;
    }
    await run(user, () => adminApi.updateUser(user.id, { isActive: !user.isActive }));
  };

  const remove = async (user: AdminUser) => {
    const ok = await confirm({
      title: "Delete account?",
      description: `${user.email} and all of their registered servers and apps will be permanently removed from SindriLab. Remote servers are not touched.`,
      confirmLabel: "Delete",
      variant: "danger",
    });
    if (ok) await run(user, () => adminApi.deleteUser(user.id));
  };

  const tabClass = (t: Tab) =>
    `inline-flex items-center gap-2 border-b-2 px-3 py-2 text-sm font-medium transition cursor-pointer ${
      tab === t ? "border-accent text-primary" : "border-transparent text-secondary hover:text-primary"
    }`;

  return (
    <div className="flex flex-1 flex-col overflow-y-auto md:min-h-0">
      <header className="shrink-0 border-b border-subtle bg-card/50 px-4 pt-4 sm:px-6">
        <div className="flex min-w-0 items-center gap-3">
          <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-accent/15 text-accent-text ring-1 ring-accent/30">
            <Users className="h-4.5 w-4.5" />
          </div>
          <div className="min-w-0">
            <h2 className="text-lg font-semibold tracking-tight text-primary">Users &amp; Access</h2>
            <p className="mt-0.5 text-xs text-secondary">Manage accounts, roles and registration invite links</p>
          </div>
        </div>
        <div className="mt-3 flex gap-1" role="tablist">
          <button type="button" role="tab" aria-selected={tab === "users"} className={tabClass("users")} onClick={() => setTab("users")}>
            <Users className="h-4 w-4" /> Registered Users
          </button>
          <button type="button" role="tab" aria-selected={tab === "invites"} className={tabClass("invites")} onClick={() => setTab("invites")}>
            <Link2 className="h-4 w-4" /> Invite Links
          </button>
        </div>
      </header>

      <div className="mx-auto w-full max-w-6xl space-y-4 px-4 py-4 sm:px-6">
        {!isAdmin ? (
          <p className="text-sm text-secondary">This page requires the Admin role.</p>
        ) : tab === "invites" ? (
          <InviteLinksSection />
        ) : (
          <>
            <div className="flex flex-wrap items-center gap-2">
              <div className="relative min-w-[200px] flex-1 sm:max-w-sm">
                <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
                <input
                  type="search"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                  placeholder="Search by email or name"
                  className={`${controlClass} w-full pl-9 pr-3`}
                />
              </div>
              <select
                value={roleFilter}
                onChange={(e) => setRoleFilter(e.target.value as RoleFilter)}
                aria-label="Filter by role"
                className={`${controlClass} px-3`}
              >
                <option value="all">All</option>
                <option value="Admin">Admins</option>
                <option value="User">Users</option>
              </select>
              <span className="ml-auto text-xs text-secondary">
                {activeCount} active of {users.length}
              </span>
            </div>

            {error && (
              <div className="flex items-center gap-2 rounded-lg border border-danger/30 bg-danger/10 px-3 py-2 text-xs text-danger">
                <AlertTriangle className="h-3.5 w-3.5 shrink-0" />
                <span className="break-words">{error}</span>
              </div>
            )}

            {loading ? (
              <div className="flex items-center gap-2 py-6 text-sm text-secondary">
                <Loader2 className="h-4 w-4 animate-spin text-accent-text" /> Loading users...
              </div>
            ) : filtered.length === 0 ? (
              <p className="py-6 text-sm text-muted">No users match your filters.</p>
            ) : (
              <>
                <div className="hidden grid-cols-[minmax(0,2fr)_minmax(0,1.1fr)_minmax(0,1.2fr)_minmax(0,1fr)_minmax(0,1fr)_auto] gap-4 px-3 text-[10px] font-semibold uppercase tracking-wider text-muted lg:grid">
                  <span>User</span>
                  <span>Role &amp; Status</span>
                  <span>Auth &amp; Source</span>
                  <span>Resources</span>
                  <span>Activity</span>
                  <span className="text-right">Actions</span>
                </div>
                <ul className="space-y-2">
                  {filtered.map((u) => (
                    <UserRow
                      key={u.id}
                      user={u}
                      isSelf={u.email.toLowerCase() === currentEmail.toLowerCase()}
                      busy={busyId === u.id}
                      onToggleAdmin={() => void toggleAdmin(u)}
                      onToggleActive={() => void toggleActive(u)}
                      onDelete={() => void remove(u)}
                    />
                  ))}
                </ul>
              </>
            )}
          </>
        )}
      </div>
    </div>
  );
}
