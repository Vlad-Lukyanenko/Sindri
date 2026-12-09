import { useEffect, useRef, useState } from "react";
import { ChevronDown, SquareTerminal } from "lucide-react";
import type { ContainerItem } from "../../types";

interface AppShellActionProps {
  containers: ContainerItem[];
  disabled?: boolean;
  onSelect: (container: ContainerItem) => void;
}

function normalizeName(name: string): string {
  return name.replace(/^\/+/, "").trim();
}

export function AppShellAction({
  containers,
  disabled = false,
  onSelect,
}: AppShellActionProps) {
  const [open, setOpen] = useState(false);
  const buttonRef = useRef<HTMLButtonElement | null>(null);
  const popoverRef = useRef<HTMLDivElement | null>(null);

  const running = containers.filter(
    (c) => c.state.toLowerCase() === "running"
  );

  useEffect(() => {
    if (!open) return;

    const handlePointerDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (
        popoverRef.current?.contains(target) ||
        buttonRef.current?.contains(target)
      ) {
        return;
      }
      setOpen(false);
    };

    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setOpen(false);
      }
    };

    document.addEventListener("mousedown", handlePointerDown);
    document.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handlePointerDown);
      document.removeEventListener("keydown", handleKeyDown);
    };
  }, [open]);

  if (running.length === 0) {
    return null;
  }

  const handleSelect = (container: ContainerItem) => {
    setOpen(false);
    onSelect(container);
  };

  if (running.length === 1) {
    return (
      <button
        type="button"
        disabled={disabled}
        onClick={() => handleSelect(running[0])}
        title={`Open shell in ${normalizeName(running[0].names)}`}
        className="inline-flex min-h-[36px] items-center gap-1.5 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
      >
        <SquareTerminal className="h-3.5 w-3.5 text-info" />
        Shell
      </button>
    );
  }

  return (
    <div className="relative">
      <button
        ref={buttonRef}
        type="button"
        disabled={disabled}
        onClick={() => setOpen((prev) => !prev)}
        aria-haspopup="menu"
        aria-expanded={open}
        className="inline-flex min-h-[36px] items-center gap-1 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
      >
        <SquareTerminal className="h-3.5 w-3.5 text-info" />
        Shell
        <ChevronDown className={`h-3.5 w-3.5 transition ${open ? "rotate-180" : ""}`} />
      </button>

      {open && (
        <div
          ref={popoverRef}
          role="menu"
          className="absolute bottom-full right-0 z-30 mb-2 w-72 rounded-xl border border-strong bg-card p-1.5 shadow-2xl"
        >
          <p className="px-2 py-1.5 text-[11px] font-semibold uppercase tracking-wider text-muted">
            Choose a container
          </p>
          {running.map((container) => {
            const primaryName = container.names
              .split(",")
              .map(normalizeName)[0];
            const label =
              container.composeService ||
              primaryName ||
              container.id.slice(0, 12);

            return (
              <button
                key={container.id}
                type="button"
                role="menuitem"
                onClick={() => handleSelect(container)}
                className="flex w-full items-center justify-between gap-2 rounded-lg px-2 py-2 text-left text-xs transition hover:bg-card-hover cursor-pointer"
              >
                <span className="flex min-w-0 items-center gap-2">
                  <span className="h-1.5 w-1.5 shrink-0 rounded-full bg-emerald-400" />
                  <span className="min-w-0">
                    <span className="block truncate font-medium text-primary">
                      {label}
                    </span>
                    {container.composeService && primaryName && primaryName !== container.composeService && (
                      <span className="block truncate font-mono text-[11px] text-muted">
                        {primaryName}
                      </span>
                    )}
                  </span>
                </span>
                <span className="shrink-0 text-[11px] text-secondary">
                  {container.status || container.state}
                </span>
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}
