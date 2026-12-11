import { useEffect, useRef, useState } from "react";
import {
  Plus,
  Server as ServerIcon,
  GripVertical,
  LogOut,
  LayoutGrid,
  BookOpen,
  ChevronDown,
  ChevronRight,
  ScrollText,
  Users,
  Search,
  Settings,
  X,
  AlertTriangle,
  Terminal,
} from "lucide-react";
import { THEMES, type ThemeId } from "../themes/themes";
import type { Server, UserRole } from "../types";

const DRAG_THRESHOLD_PX = 4;
const VM_LIST_STORAGE_KEY = "sindri.sidebar.vmsExpanded";

function readVmListExpanded() {
  try {
    return localStorage.getItem(VM_LIST_STORAGE_KEY) !== "false";
  } catch {
    return true;
  }
}

interface DragState {
  serverId: string;
  startIndex: number;
  dropIndex: number;
}

interface SidebarProps {
  servers: Server[];
  selectedServerId: string | null;
  activeView: "overview" | "servers" | "docs" | "audit" | "users" | "server";
  usersCount?: number | null;
  onSelectUsers?: () => void;
  onlineStatus: Record<string, "online" | "offline" | "unknown">;
  dockerDownServerId?: string | null;
  userEmail: string;
  userRole?: UserRole | null;
  loggingOut?: boolean;
  currentTheme: ThemeId;
  mobileOpen: boolean;
  onCloseMobile: () => void;
  onSelectTheme: (theme: ThemeId) => void;
  onSelectOverview: () => void;
  onSelectDocs: () => void;
  onSelectAudit: () => void;
  onSelect: (id: string) => void;
  onReorderServers: (orderedIds: string[]) => void;
  onAddServer: () => void;
  onOpenSettings: () => void;
  onLogout: () => void;
}

export function Sidebar({
  servers,
  selectedServerId,
  activeView,
  onlineStatus,
  dockerDownServerId,
  userEmail,
  userRole,
  loggingOut,
  currentTheme,
  mobileOpen,
  onCloseMobile,
  onSelectTheme,
  onSelectOverview,
  onSelectDocs,
  onSelectAudit,
  usersCount,
  onSelectUsers,
  onSelect,
  onReorderServers,
  onAddServer,
  onOpenSettings,
  onLogout,
}: SidebarProps) {
  const isOverviewActive = activeView === "overview";
  const isDocsActive = activeView === "docs";
  const isAuditActive = activeView === "audit";
  const isUsersActive = activeView === "users";

  const [listExpanded, setListExpanded] = useState(readVmListExpanded);
  const [serverQuery, setServerQuery] = useState("");
  const [dragState, setDragState] = useState<DragState | null>(null);
  const navRef = useRef<HTMLElement | null>(null);
  const itemRefs = useRef<Map<string, HTMLDivElement>>(new Map());
  const serversRef = useRef(servers);
  serversRef.current = servers;
  const onReorderRef = useRef(onReorderServers);
  onReorderRef.current = onReorderServers;
  const suppressClickRef = useRef(false);
  const cleanupDragListenersRef = useRef<(() => void) | null>(null);

  useEffect(() => {
    return () => {
      cleanupDragListenersRef.current?.();
    };
  }, []);

  useEffect(() => {
    if (!mobileOpen) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        onCloseMobile();
      }
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [mobileOpen, onCloseMobile]);

  const handleCardPointerDown = (
    e: React.PointerEvent<HTMLButtonElement>,
    serverId: string,
    startIndex: number
  ) => {
    // Only initiate drag-to-reorder on primary mouse pointer (avoid hijacking touch scroll on mobile)
    if (e.pointerType !== "mouse" || e.button !== 0 || serversRef.current.length < 2) {
      return;
    }

    cleanupDragListenersRef.current?.();

    const startX = e.clientX;
    const startY = e.clientY;
    let isDragging = false;
    let currentDropIndex = startIndex;

    const computeDropIndex = (clientY: number): number => {
      const currentServers = serversRef.current;
      for (let i = 0; i < currentServers.length; i++) {
        const el = itemRefs.current.get(currentServers[i].id);
        if (!el) continue;
        const rect = el.getBoundingClientRect();
        if (clientY < rect.top + rect.height / 2) {
          return i;
        }
      }
      return currentServers.length;
    };

    const cleanup = () => {
      window.removeEventListener("pointermove", handlePointerMove);
      window.removeEventListener("pointerup", handlePointerUp);
      window.removeEventListener("pointercancel", handlePointerCancel);
      window.removeEventListener("keydown", handleKeyDown);
      document.body.style.userSelect = "";
      document.body.style.cursor = "";
      cleanupDragListenersRef.current = null;
    };

    const handlePointerMove = (moveEvent: PointerEvent) => {
      if (!isDragging) {
        const dist = Math.hypot(
          moveEvent.clientX - startX,
          moveEvent.clientY - startY
        );
        if (dist <= DRAG_THRESHOLD_PX) return;

        isDragging = true;
        suppressClickRef.current = true;
        document.body.style.userSelect = "none";
        document.body.style.cursor = "grabbing";
        currentDropIndex = computeDropIndex(moveEvent.clientY);
        setDragState({
          serverId,
          startIndex,
          dropIndex: currentDropIndex,
        });
        return;
      }

      const navEl = navRef.current;
      if (navEl) {
        const navRect = navEl.getBoundingClientRect();
        const edgeThreshold = 36;
        if (moveEvent.clientY < navRect.top + edgeThreshold) {
          navEl.scrollTop -= 8;
        } else if (moveEvent.clientY > navRect.bottom - edgeThreshold) {
          navEl.scrollTop += 8;
        }
      }

      const nextDropIndex = computeDropIndex(moveEvent.clientY);
      if (nextDropIndex !== currentDropIndex) {
        currentDropIndex = nextDropIndex;
        setDragState({
          serverId,
          startIndex,
          dropIndex: nextDropIndex,
        });
      }
    };

    const handlePointerUp = () => {
      cleanup();
      if (!isDragging) return;

      setDragState(null);

      const targetIndex =
        currentDropIndex > startIndex
          ? currentDropIndex - 1
          : currentDropIndex;

      if (targetIndex !== startIndex) {
        const nextIds = serversRef.current.map((s) => s.id);
        const [movedId] = nextIds.splice(startIndex, 1);
        if (movedId) {
          nextIds.splice(targetIndex, 0, movedId);
          onReorderRef.current(nextIds);
        }
      }

      window.requestAnimationFrame(() => {
        suppressClickRef.current = false;
      });
    };

    const handlePointerCancel = () => {
      cleanup();
      if (isDragging) {
        setDragState(null);
        window.requestAnimationFrame(() => {
          suppressClickRef.current = false;
        });
      }
    };

    const handleKeyDown = (keyEvent: KeyboardEvent) => {
      if (keyEvent.key === "Escape") {
        handlePointerCancel();
      }
    };

    cleanupDragListenersRef.current = cleanup;
    window.addEventListener("pointermove", handlePointerMove);
    window.addEventListener("pointerup", handlePointerUp);
    window.addEventListener("pointercancel", handlePointerCancel);
    window.addEventListener("keydown", handleKeyDown);
  };

  const showDropIndicator =
    dragState !== null &&
    dragState.dropIndex !== dragState.startIndex &&
    dragState.dropIndex !== dragState.startIndex + 1;

  const showServerSearch = listExpanded && servers.length > 5;
  const search = showServerSearch ? serverQuery.trim().toLowerCase() : "";
  const visibleServers = search
    ? servers.filter((server) => [server.name, server.host].some((value) => value.toLowerCase().includes(search)))
    : servers;

  const toggleVmList = () => {
    const next = !listExpanded;
    setListExpanded(next);
    try {
      localStorage.setItem(VM_LIST_STORAGE_KEY, String(next));
    } catch {
      // The sidebar still works when storage is unavailable.
    }
  };

  const renderSidebarContent = (isDrawer: boolean) => (
    <>
      <div
        className={`flex shrink-0 items-center justify-between border-b border-subtle px-4 pb-4 ${
          isDrawer ? "pt-[max(1rem,env(safe-area-inset-top))] [@media(max-height:540px)]:pb-2 [@media(max-height:540px)]:pt-[max(0.5rem,env(safe-area-inset-top))]" : "pt-4"
        }`}
      >
        <button
          type="button"
          onClick={() => {
            onSelectOverview();
            if (isDrawer) onCloseMobile();
          }}
          title="Go to Fleet Overview"
          className="flex items-center gap-2.5 text-left transition hover:opacity-90 cursor-pointer"
        >
          <img src="/favicon.svg" alt="" className="size-8 shrink-0" />
          <div>
            <h1 className="flex items-center gap-1.5 text-sm font-semibold tracking-tight text-primary">
              <span>Sindri</span>
              <span className="rounded border border-accent/30 bg-accent/10 px-1.5 py-0.5 text-[10px] font-semibold uppercase leading-none tracking-wider text-accent-text">
                Lab
              </span>
            </h1>
            <p className="text-[11px] text-secondary">Infrastructure Forge</p>
          </div>
        </button>

        {isDrawer && (
          <button
            type="button"
            onClick={onCloseMobile}
            aria-label="Close navigation menu"
            className="inline-flex h-9 w-9 items-center justify-center rounded-lg border border-strong bg-elevated text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
          >
            <X className="h-4 w-4" />
          </button>
        )}
      </div>

      <div className={`shrink-0 space-y-2 p-3 ${
        isDrawer ? "[@media(max-height:540px)]:grid [@media(max-height:540px)]:grid-cols-2 [@media(max-height:540px)]:gap-2 [@media(max-height:540px)]:space-y-0 [@media(max-height:540px)]:py-2" : ""
      }`}>
        <button
          type="button"
          onClick={() => {
            onSelectOverview();
            if (isDrawer) onCloseMobile();
          }}
          className={`flex min-h-[38px] w-full items-center gap-2.5 rounded-lg px-3 py-2 text-sm font-medium transition cursor-pointer ${
            isOverviewActive
              ? "bg-elevated text-primary ring-1 ring-inset ring-accent/40"
              : "text-secondary hover:bg-card-hover/60 hover:text-primary"
          }`}
        >
          <LayoutGrid
            className={`h-4 w-4 shrink-0 ${
              isOverviewActive ? "text-accent-text" : "text-muted"
            }`}
          />
          <span>Overview</span>
        </button>

        <button
          type="button"
          onClick={() => {
            onAddServer();
            if (isDrawer) onCloseMobile();
          }}
          className="flex min-h-[38px] w-full items-center justify-center gap-2 rounded-lg bg-accent px-3 py-2 text-sm font-medium text-accent-foreground transition hover:bg-accent-hover cursor-pointer"
        >
          <Plus className="h-4 w-4" />
          Add Server
        </button>
      </div>

      <div className={`flex shrink-0 flex-col ${
        isDrawer ? "[@media(max-height:540px)]:flex-row [@media(max-height:540px)]:items-center" : ""
      }`}>
        <button
          type="button"
          aria-expanded={listExpanded}
          aria-controls={isDrawer ? "drawer-vm-list" : "sidebar-vm-list"}
          onClick={toggleVmList}
          className="mx-2 flex min-h-8 shrink-0 items-center justify-between gap-2 rounded-lg px-2 text-[11px] font-semibold uppercase tracking-wider text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
        >
          Registered VMs ({servers.length})
          {listExpanded ? <ChevronDown className="size-4" aria-hidden="true" /> : <ChevronRight className="size-4" aria-hidden="true" />}
        </button>

        {showServerSearch && (
          <label className={`mx-3 mb-2 mt-1 flex min-w-0 items-center gap-2 rounded-lg border border-strong bg-input px-2.5 focus-within:border-accent ${
            isDrawer ? "[@media(max-height:540px)]:ml-0 [@media(max-height:540px)]:flex-1" : ""
          }`}>
            <Search className="size-3.5 shrink-0 text-muted" aria-hidden="true" />
            <input
              type="search"
              aria-label="Filter registered VMs"
              autoComplete="off"
              value={serverQuery}
              onChange={(e) => setServerQuery(e.target.value)}
              placeholder="Name or IP"
              className="h-8 min-w-0 flex-1 text-xs text-primary placeholder:text-muted focus:outline-none"
            />
          </label>
        )}
      </div>

      <nav
        id={isDrawer ? "drawer-vm-list" : "sidebar-vm-list"}
        aria-label="Registered VMs"
        hidden={!listExpanded}
        ref={isDrawer ? undefined : navRef}
        className="min-h-0 flex-1 space-y-1 overflow-y-auto overscroll-contain px-2 pb-4 pt-0.5"
      >
        {servers.length === 0 ? (
          <div className="rounded-lg border border-dashed border-subtle p-4 text-center text-xs text-muted">
            No servers added yet. Click &ldquo;Add Server&rdquo; to register your first Linux VM.
          </div>
        ) : visibleServers.length === 0 ? (
          <p className="p-3 text-center text-xs text-muted">No matching servers.</p>
        ) : (
          visibleServers.map((server, index) => {
            const isSelected = server.id === selectedServerId;
            const status = onlineStatus[server.id] ?? "unknown";
            const canDrag = !isDrawer && !search && servers.length > 1;
            const isDraggingThis = canDrag && dragState?.serverId === server.id;
            const showIndicatorBefore =
              canDrag && showDropIndicator && dragState.dropIndex === index;
            const showIndicatorAfter =
              canDrag &&
              showDropIndicator &&
              index === servers.length - 1 &&
              dragState.dropIndex === servers.length;
            return (
              <div
                key={server.id}
                ref={(el) => {
                  if (isDrawer) return;
                  if (el) {
                    itemRefs.current.set(server.id, el);
                  } else {
                    itemRefs.current.delete(server.id);
                  }
                }}
                className="relative"
              >
                {showIndicatorBefore && (
                  <div
                    aria-hidden="true"
                    className="pointer-events-none absolute -top-1 left-2 right-2 z-10 flex items-center"
                  >
                    <span className="h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                    <span className="h-0.5 flex-1 rounded-full bg-accent" />
                  </div>
                )}

                <button
                  type="button"
                  onPointerDown={
                    canDrag
                      ? (e) => handleCardPointerDown(e, server.id, index)
                      : undefined
                  }
                  onClick={() => {
                    if (!isDrawer && suppressClickRef.current) {
                      suppressClickRef.current = false;
                      return;
                    }
                    onSelect(server.id);
                    if (isDrawer) onCloseMobile();
                  }}
                  className={`group flex w-full items-center gap-1 rounded-lg py-2.5 pr-3 text-left transition select-none ${
                    canDrag ? "pl-1.5" : "pl-3"
                  } ${
                    isDraggingThis
                      ? "opacity-80 bg-elevated text-primary ring-1 ring-inset ring-accent shadow-md cursor-grabbing"
                      : isSelected
                      ? "bg-elevated text-primary ring-1 ring-inset ring-accent/40 cursor-pointer"
                      : "text-secondary hover:bg-card-hover/60 hover:text-primary cursor-pointer"
                  }`}
                >
                  {canDrag && (
                    <span
                      aria-hidden="true"
                      title="Drag to reorder"
                      className={`flex w-4 shrink-0 items-center justify-center transition-opacity ${
                        isDraggingThis
                          ? "opacity-100 text-accent-text cursor-grabbing"
                          : "opacity-0 group-hover:opacity-100 text-muted hover:text-secondary cursor-grab active:cursor-grabbing"
                      }`}
                    >
                      <GripVertical className="h-3.5 w-3.5" />
                    </span>
                  )}

                  <div className="flex min-w-0 flex-1 flex-col gap-1.5">
                    <div className="flex items-center justify-between gap-2">
                      <div className="flex min-w-0 items-center gap-2">
                        <ServerIcon
                          className={`h-4 w-4 shrink-0 ${
                            isSelected ? "text-accent-text" : "text-muted"
                          }`}
                        />
                        <span className="truncate text-sm font-medium">{server.name}</span>
                      </div>
                      <div className="flex shrink-0 items-center gap-1.5">
                        {server.isPanelHost && (
                          <span
                            title="This VM hosts the SindriLab control panel"
                            className="shrink-0 rounded border border-indigo-500/20 bg-indigo-500/10 px-1 py-px text-[10px] font-semibold leading-tight text-indigo-600"
                          >
                            Host
                          </span>
                        )}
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
                              ? "bg-success shadow-[0_0_6px] shadow-success/70"
                              : status === "offline"
                              ? "bg-danger"
                              : "bg-muted"
                          }`}
                        />
                      </div>
                    </div>

                    <div className="flex items-center justify-between gap-2 pl-6 text-xs">
                      <span className="truncate font-mono text-[11px] text-secondary">
                        {server.username}@{server.host}
                      </span>
                      {(() => {
                        const os = server.osShort || server.osInfo;
                        const dockerDown =
                          status === "online" &&
                          server.dockerInstalled &&
                          (server.dockerStatus === "Stopped" || dockerDownServerId === server.id);
                        const noDocker =
                          status === "online" &&
                          (server.dockerStatus === "NotInstalled" || !server.dockerInstalled);
                        const dockerLabel = dockerDown
                          ? "Docker down"
                          : server.dockerInstalled
                          ? "Docker active"
                          : "Docker not installed";
                        const tip = `${server.osInfo ?? "OS not detected"} · ${dockerLabel}`;
                        const base = "inline-flex min-w-0 max-w-[50%] shrink-0 items-center gap-1 rounded px-1.5 py-0.5 text-[10px] font-medium ring-1";
                        if (dockerDown)
                          return (
                            <span title={tip} className={`${base} bg-danger/10 text-danger ring-danger/30`}>
                              <AlertTriangle className="h-3 w-3 shrink-0" />
                              <span className="truncate">Docker down</span>
                            </span>
                          );
                        if (noDocker)
                          return (
                            <span title={tip} className={`${base} bg-warning/10 text-warning ring-warning/30`}>
                              <AlertTriangle className="h-3 w-3 shrink-0" />
                              <span className="truncate">No Docker</span>
                            </span>
                          );
                        return (
                          <span
                            title={tip}
                            className={`${base} ${
                              os ? "bg-surface-2 text-secondary ring-subtle" : "bg-transparent text-muted ring-subtle"
                            }`}
                          >
                            <Terminal className="h-3 w-3 shrink-0" />
                            <span className="truncate">{os ?? "Untested"}</span>
                          </span>
                        );
                      })()}
                    </div>
                  </div>
                </button>

                {showIndicatorAfter && (
                  <div
                    aria-hidden="true"
                    className="pointer-events-none absolute -bottom-1 left-2 right-2 z-10 flex items-center"
                  >
                    <span className="h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                    <span className="h-0.5 flex-1 rounded-full bg-accent" />
                  </div>
                )}
              </div>
            );
          })
        )}
      </nav>

      <div className={`mt-auto shrink-0 space-y-1.5 border-t border-subtle px-3 py-2 ${
        isDrawer ? "[@media(max-height:540px)]:grid [@media(max-height:540px)]:grid-cols-2 [@media(max-height:540px)]:gap-1 [@media(max-height:540px)]:space-y-0" : ""
      }`}>
        {userRole === "Admin" && onSelectUsers && (
          <button
            type="button"
            onClick={() => {
              onSelectUsers();
              if (isDrawer) onCloseMobile();
            }}
            className={`flex min-h-[38px] w-full items-center gap-2.5 rounded-lg px-3 py-2 text-sm font-medium transition cursor-pointer ${
              isUsersActive
                ? "bg-elevated text-primary ring-1 ring-inset ring-accent/40"
                : "text-secondary hover:bg-card-hover/60 hover:text-primary"
            }`}
          >
            <Users
              className={`h-4 w-4 shrink-0 ${isUsersActive ? "text-accent-text" : "text-muted"}`}
            />
            <span>Users</span>
            {usersCount != null && (
              <span className="ml-auto rounded-full bg-elevated px-1.5 py-0.5 text-[10px] font-semibold text-muted ring-1 ring-subtle">
                {usersCount}
              </span>
            )}
          </button>
        )}

        <button
          type="button"
          onClick={() => {
            onSelectAudit();
            if (isDrawer) onCloseMobile();
          }}
          className={`flex min-h-[38px] w-full items-center gap-2.5 rounded-lg px-3 py-2 text-sm font-medium transition cursor-pointer ${
            isAuditActive
              ? "bg-elevated text-primary ring-1 ring-inset ring-accent/40"
              : "text-secondary hover:bg-card-hover/60 hover:text-primary"
          }`}
        >
          <ScrollText
            className={`h-4 w-4 shrink-0 ${
              isAuditActive ? "text-accent-text" : "text-muted"
            }`}
          />
          <span>Audit Log</span>
        </button>

        <button
          type="button"
          onClick={() => {
            onSelectDocs();
            if (isDrawer) onCloseMobile();
          }}
          className={`flex min-h-[38px] w-full items-center gap-2.5 rounded-lg px-3 py-2 text-sm font-medium transition cursor-pointer ${
            isDocsActive
              ? "bg-elevated text-primary ring-1 ring-inset ring-accent/40"
              : "text-secondary hover:bg-card-hover/60 hover:text-primary"
          }`}
        >
          <BookOpen
            className={`h-4 w-4 shrink-0 ${
              isDocsActive ? "text-accent-text" : "text-muted"
            }`}
          />
          <span>Docs</span>
        </button>

        {isDrawer && (
          <div className="pt-1 [@media(max-height:540px)]:col-span-2 [@media(max-height:540px)]:pt-0">
            <p className="mb-1.5 px-1 text-[10px] font-semibold uppercase tracking-wider text-muted [@media(max-height:540px)]:hidden">
              Theme
            </p>
            <div className="grid grid-cols-2 gap-1 rounded-lg border border-subtle bg-card/60 p-1 [@media(max-height:540px)]:grid-cols-4">
              {THEMES.map((t) => {
                const active = t.id === currentTheme;
                return (
                  <button
                    key={t.id}
                    type="button"
                    onClick={() => onSelectTheme(t.id)}
                    aria-pressed={active}
                    title={t.name}
                    className={`flex min-h-[34px] items-center justify-center gap-1 rounded-md px-2 py-1 text-[11px] font-medium transition cursor-pointer ${
                      active
                        ? "bg-elevated text-primary ring-1 ring-accent/40"
                        : "text-secondary hover:text-primary"
                    }`}
                  >
                    <t.icon className="size-3.5 shrink-0" aria-hidden="true" />
                    <span className="[@media(max-height:540px)]:sr-only">{t.id === "midnight" ? "Midnight" : t.name}</span>
                  </button>
                );
              })}
            </div>
          </div>
        )}
      </div>

      <div
        className={`shrink-0 border-t border-subtle bg-sidebar px-3 pt-3 ${
          isDrawer ? "pb-[max(0.75rem,env(safe-area-inset-bottom))]" : "pb-3"
        }`}
      >
        <div className="flex items-center justify-between gap-1.5">
          <div className="min-w-0 flex-1">
            <div className="flex items-center gap-1.5">
              <p className="text-[10px] font-medium uppercase tracking-wider text-muted">
                Signed in
              </p>
              {userRole === "Admin" && (
                <span className="inline-flex items-center rounded border border-accent/30 bg-accent/10 px-1.5 py-0.5 text-[9px] font-semibold uppercase leading-none tracking-wider text-accent-text">
                  Admin
                </span>
              )}
            </div>
            <p
              title={userEmail}
              className="mt-0.5 truncate text-xs font-medium text-primary"
            >
              {userEmail}
            </p>
          </div>
          <div className="flex shrink-0 items-center gap-1.5">
            <button
              type="button"
              onClick={() => {
                onOpenSettings();
                if (isDrawer) onCloseMobile();
              }}
              title="Settings"
              aria-label="Settings"
              className="inline-flex min-h-[34px] min-w-[34px] items-center justify-center rounded-lg border border-strong bg-elevated p-1.5 text-secondary transition hover:bg-card-hover hover:text-primary cursor-pointer"
            >
              <Settings className="h-3.5 w-3.5" />
            </button>
            <button
              type="button"
              onClick={() => {
                onLogout();
                if (isDrawer) onCloseMobile();
              }}
              disabled={loggingOut}
              title="Logout"
              className="inline-flex min-h-[34px] items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
            >
              <LogOut className="h-3.5 w-3.5" />
              Logout
            </button>
          </div>
        </div>
      </div>
    </>
  );

  return (
    <>
      {/* Desktop fixed left sidebar */}
      <aside className="hidden h-dvh w-72 shrink-0 flex-col border-r border-subtle bg-sidebar lg:flex">
        {renderSidebarContent(false)}
      </aside>

      {/* Mobile slide-over navigation drawer */}
      <div
        aria-hidden={!mobileOpen}
        inert={!mobileOpen}
        className={`fixed inset-0 z-50 lg:hidden transition-opacity duration-200 ${
          mobileOpen ? "pointer-events-auto opacity-100" : "pointer-events-none opacity-0"
        }`}
      >
        <div
          onClick={onCloseMobile}
          className="absolute inset-0 bg-[var(--overlay-backdrop)] backdrop-blur-xs"
        />
        <aside
          role="dialog"
          aria-modal="true"
          aria-label="Navigation menu"
          className={`relative flex h-full w-[min(19rem,86vw)] max-w-full flex-col border-r border-subtle bg-sidebar shadow-2xl transition-transform duration-200 ease-out ${
            mobileOpen ? "translate-x-0" : "-translate-x-full"
          }`}
        >
          {renderSidebarContent(true)}
        </aside>
      </div>
    </>
  );
}
