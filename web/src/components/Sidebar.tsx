import { Plus, Server as ServerIcon, Container, LogOut, LayoutGrid } from "lucide-react";
import type { Server } from "../types";

interface SidebarProps {
  servers: Server[];
  selectedServerId: string | null;
  onlineStatus: Record<string, "online" | "offline" | "unknown">;
  userEmail: string;
  loggingOut?: boolean;
  onSelectOverview: () => void;
  onSelect: (id: string) => void;
  onAddServer: () => void;
  onLogout: () => void;
}

export function Sidebar({
  servers,
  selectedServerId,
  onlineStatus,
  userEmail,
  loggingOut,
  onSelectOverview,
  onSelect,
  onAddServer,
  onLogout,
}: SidebarProps) {
  const isOverviewActive = selectedServerId === null;

  return (
    <aside className="flex h-screen w-72 shrink-0 flex-col border-r border-slate-800 bg-slate-900/80">
      <div className="flex items-center justify-between border-b border-slate-800 px-4 py-4">
        <button
          type="button"
          onClick={onSelectOverview}
          title="Go to Fleet Overview"
          className="flex items-center gap-2.5 text-left transition hover:opacity-90 cursor-pointer"
        >
          <svg
            xmlns="http://www.w3.org/2000/svg"
            viewBox="0 0 32 32"
            fill="none"
            className="h-8 w-8 shrink-0"
            aria-label="Sindri logo"
          >
            <rect width="32" height="32" rx="8" fill="#0F172A" />
            <rect
              x="0.75"
              y="0.75"
              width="30.5"
              height="30.5"
              rx="7.25"
              stroke="#334155"
              strokeWidth="1.5"
            />
            <path d="M16 5.5L18.2 8.8L16 12.1L13.8 8.8L16 5.5Z" fill="#F59E0B" />
            <path
              d="M6.5 14.5H25.5L22.5 18.5H19.5L21.5 24.5H10.5L12.5 18.5H9.5L6.5 14.5Z"
              fill="url(#sindri_sidebar_grad)"
            />
            <defs>
              <linearGradient
                id="sindri_sidebar_grad"
                x1="6.5"
                y1="14.5"
                x2="25.5"
                y2="24.5"
                gradientUnits="userSpaceOnUse"
              >
                <stop stopColor="#6366F1" />
                <stop offset="1" stopColor="#3B82F6" />
              </linearGradient>
            </defs>
          </svg>
          <div>
            <h1 className="text-sm font-semibold tracking-tight text-slate-100">
              Sindri
            </h1>
            <p className="text-[11px] text-slate-400">Infrastructure Forge</p>
          </div>
        </button>
      </div>

      <div className="space-y-2 p-3">
        <button
          type="button"
          onClick={onSelectOverview}
          className={`flex w-full items-center gap-2.5 rounded-lg px-3 py-2 text-sm font-medium transition cursor-pointer ${
            isOverviewActive
              ? "bg-slate-800 text-slate-100 ring-1 ring-indigo-500/40"
              : "text-slate-300 hover:bg-slate-800/50 hover:text-slate-100"
          }`}
        >
          <LayoutGrid
            className={`h-4 w-4 shrink-0 ${
              isOverviewActive ? "text-indigo-400" : "text-slate-400"
            }`}
          />
          <span>Overview</span>
        </button>

        <button
          onClick={onAddServer}
          className="flex w-full items-center justify-center gap-2 rounded-lg bg-indigo-600 px-3 py-2 text-sm font-medium text-white transition hover:bg-indigo-500 active:bg-indigo-700 cursor-pointer"
        >
          <Plus className="h-4 w-4" />
          Add Server
        </button>
      </div>

      <div className="px-4 pb-2 text-[11px] font-semibold uppercase tracking-wider text-slate-500">
        Registered VMs ({servers.length})
      </div>

      <nav className="flex-1 space-y-1 overflow-y-auto px-2 pb-4">
        {servers.length === 0 ? (
          <div className="rounded-lg border border-dashed border-slate-800 p-4 text-center text-xs text-slate-500">
            No servers added yet. Click &ldquo;Add Server&rdquo; to register your first Linux VM.
          </div>
        ) : (
          servers.map((server) => {
            const isSelected = server.id === selectedServerId;
            const status = onlineStatus[server.id] ?? "unknown";

            return (
              <button
                key={server.id}
                onClick={() => onSelect(server.id)}
                className={`group flex w-full flex-col gap-1.5 rounded-lg px-3 py-2.5 text-left transition cursor-pointer ${
                  isSelected
                    ? "bg-slate-800 text-slate-100 ring-1 ring-indigo-500/40"
                    : "text-slate-300 hover:bg-slate-800/50 hover:text-slate-100"
                }`}
              >
                <div className="flex items-center justify-between gap-2">
                  <div className="flex min-w-0 items-center gap-2">
                    <ServerIcon
                      className={`h-4 w-4 shrink-0 ${
                        isSelected ? "text-indigo-400" : "text-slate-400"
                      }`}
                    />
                    <span className="truncate text-sm font-medium">{server.name}</span>
                  </div>
                  <span
                    title={
                      status === "online"
                        ? "SSH Online"
                        : status === "offline"
                        ? "SSH Unreachable"
                        : "Not tested yet"
                    }
                    className={`h-2 w-2 shrink-0 rounded-full ${
                      status === "online"
                        ? "bg-emerald-400 shadow-[0_0_6px_rgba(52,211,153,0.7)]"
                        : status === "offline"
                        ? "bg-rose-500"
                        : "bg-slate-600"
                    }`}
                  />
                </div>

                <div className="flex items-center justify-between gap-2 pl-6 text-xs">
                  <span className="truncate font-mono text-[11px] text-slate-400">
                    {server.username}@{server.host}
                  </span>
                  {server.dockerInstalled ? (
                    <span className="inline-flex shrink-0 items-center gap-1 rounded bg-sky-500/15 px-1.5 py-0.5 text-[10px] font-medium text-sky-400 ring-1 ring-sky-500/30">
                      <Container className="h-3 w-3" />
                      Docker
                    </span>
                  ) : (
                    <span className="shrink-0 rounded bg-amber-500/10 px-1.5 py-0.5 text-[10px] font-medium text-amber-400 ring-1 ring-amber-500/20">
                      No Docker
                    </span>
                  )}
                </div>
              </button>
            );
          })
        )}
      </nav>

      <div className="border-t border-slate-800 bg-slate-900/95 px-3 py-3">
        <div className="flex items-center justify-between gap-2">
          <div className="min-w-0 flex-1">
            <p className="text-[10px] font-medium uppercase tracking-wider text-slate-500">
              Signed in
            </p>
            <p
              title={userEmail}
              className="truncate text-xs font-medium text-slate-200"
            >
              {userEmail}
            </p>
          </div>
          <button
            type="button"
            onClick={onLogout}
            disabled={loggingOut}
            title="Logout"
            className="inline-flex shrink-0 items-center gap-1.5 rounded-lg border border-slate-700 bg-slate-800/80 px-2.5 py-1.5 text-xs font-medium text-slate-300 transition hover:border-slate-600 hover:bg-slate-800 hover:text-slate-100 disabled:opacity-50 cursor-pointer"
          >
            <LogOut className="h-3.5 w-3.5" />
            Logout
          </button>
        </div>
      </div>
    </aside>
  );
}
