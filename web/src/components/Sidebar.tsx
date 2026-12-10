import { useEffect, useRef, useState } from "react";
import {
  Plus,
  Server as ServerIcon,
  Container,
  GripVertical,
  LogOut,
  LayoutGrid,
  BookOpen,
  ScrollText,
  Settings,
  X,
} from "lucide-react";
import { THEMES, type ThemeId } from "../themes/themes";
import type { Server, UserRole } from "../types";

const DRAG_THRESHOLD_PX = 4;

interface DragState {
  serverId: string;
  startIndex: number;
  dropIndex: number;
}

interface SidebarProps {
  servers: Server[];
  selectedServerId: string | null;
  activeView: "overview" | "docs" | "audit" | "server";
  onlineStatus: Record<string, "online" | "offline" | "unknown">;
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
  onSelect,
  onReorderServers,
  onAddServer,
  onOpenSettings,
  onLogout,
}: SidebarProps) {
  const isOverviewActive = activeView === "overview";
  const isDocsActive = activeView === "docs";
  const isAuditActive = activeView === "audit";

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

  const renderSidebarContent = (isDrawer: boolean) => (
    <>
      <div
        className={`flex items-center justify-between border-b border-subtle px-4 pb-4 ${
          isDrawer ? "pt-[max(1rem,env(safe-area-inset-top))]" : "pt-4"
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
          <svg
            xmlns="http://www.w3.org/2000/svg"
            viewBox="0 0 32 32"
            fill="none"
            className="h-8 w-8 shrink-0"
            aria-label="SindriLab logo"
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
              fill={isDrawer ? "url(#sindri_drawer_grad)" : "url(#sindri_sidebar_grad)"}
            />
            <defs>
              <linearGradient
                id={isDrawer ? "sindri_drawer_grad" : "sindri_sidebar_grad"}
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

      <div className="space-y-2 p-3">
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
          className="flex min-h-[38px] w-full items-center justify-center gap-2 rounded-lg bg-accent px-3 py-2 text-sm font-medium text-white transition hover:bg-accent-hover cursor-pointer"
        >
          <Plus className="h-4 w-4" />
          Add Server
        </button>
      </div>

      <div className="px-4 pb-2 text-[11px] font-semibold uppercase tracking-wider text-muted">
        Registered VMs ({servers.length})
      </div>

      <nav
        ref={isDrawer ? undefined : navRef}
        className="flex-1 space-y-1 overflow-y-auto px-2 pt-0.5 pb-4"
      >
        {servers.length === 0 ? (
          <div className="rounded-lg border border-dashed border-subtle p-4 text-center text-xs text-muted">
            No servers added yet. Click &ldquo;Add Server&rdquo; to register your first Linux VM.
          </div>
        ) : (
          servers.map((server, index) => {
            const isSelected = server.id === selectedServerId;
            const status = onlineStatus[server.id] ?? "unknown";
            const isDraggingThis = !isDrawer && dragState?.serverId === server.id;
            const showIndicatorBefore =
              !isDrawer && showDropIndicator && dragState.dropIndex === index;
            const showIndicatorAfter =
              !isDrawer &&
              showDropIndicator &&
              index === servers.length - 1 &&
              dragState.dropIndex === servers.length;
            const canDrag = !isDrawer && servers.length > 1;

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
                    isDrawer
                      ? undefined
                      : (e) => handleCardPointerDown(e, server.id, index)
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
                            ? "bg-emerald-400 shadow-[0_0_6px] shadow-emerald-400/70"
                            : status === "offline"
                            ? "bg-rose-500"
                            : "bg-muted"
                        }`}
                      />
                    </div>

                    <div className="flex items-center justify-between gap-2 pl-6 text-xs">
                      <span className="truncate font-mono text-[11px] text-secondary">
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

      <div className="space-y-1.5 border-t border-subtle px-3 py-2">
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
          <div className="pt-1">
            <p className="mb-1.5 px-1 text-[10px] font-semibold uppercase tracking-wider text-muted">
              Theme
            </p>
            <div className="grid grid-cols-2 gap-1 rounded-lg border border-subtle bg-card/60 p-1">
              {THEMES.map((t) => {
                const active = t.id === currentTheme;
                return (
                  <button
                    key={t.id}
                    type="button"
                    onClick={() => onSelectTheme(t.id)}
                    aria-pressed={active}
                    className={`flex min-h-[34px] items-center justify-center gap-1 rounded-md px-2 py-1 text-[11px] font-medium transition cursor-pointer ${
                      active
                        ? "bg-elevated text-primary ring-1 ring-accent/40"
                        : "text-secondary hover:text-primary"
                    }`}
                  >
                    <t.icon className="size-3.5 shrink-0" aria-hidden="true" />
                    <span>{t.id === "midnight" ? "Midnight" : t.name}</span>
                  </button>
                );
              })}
            </div>
          </div>
        )}
      </div>

      <div
        className={`border-t border-subtle bg-sidebar px-3 pt-3 ${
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
      <aside className="hidden h-full w-72 shrink-0 flex-col border-r border-subtle bg-sidebar lg:flex">
        {renderSidebarContent(false)}
      </aside>

      {/* Mobile slide-over navigation drawer */}
      <div
        aria-hidden={!mobileOpen}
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
