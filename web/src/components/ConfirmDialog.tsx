import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useId,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { AlertTriangle, Info, Trash2 } from "lucide-react";

export type ConfirmVariant = "danger" | "warning" | "default";

export interface ConfirmOptions {
  title: string;
  description: ReactNode;
  confirmLabel?: string;
  cancelLabel?: string;
  variant?: ConfirmVariant;
  hideCancel?: boolean;
}

interface ConfirmRequest {
  options: ConfirmOptions;
  resolve: (confirmed: boolean) => void;
}

type ConfirmFn = (options: ConfirmOptions) => Promise<boolean>;

const ConfirmContext = createContext<ConfirmFn | null>(null);

interface ConfirmDialogProps {
  options: ConfirmOptions;
  onConfirm: () => void;
  onCancel: () => void;
}

const VARIANT_STYLES: Record<
  ConfirmVariant,
  {
    iconBg: string;
    confirmButton: string;
    Icon: typeof Trash2;
  }
> = {
  danger: {
    iconBg: "bg-rose-500/15 text-rose-400 ring-1 ring-rose-500/30",
    confirmButton:
      "bg-rose-600 text-white hover:bg-rose-500 focus-visible:ring-rose-500/50",
    Icon: Trash2,
  },
  warning: {
    iconBg: "bg-amber-500/15 text-amber-400 ring-1 ring-amber-500/30",
    confirmButton:
      "bg-amber-600 text-white hover:bg-amber-500 focus-visible:ring-amber-500/50",
    Icon: AlertTriangle,
  },
  default: {
    iconBg: "bg-accent/15 text-accent-text ring-1 ring-accent/30",
    confirmButton:
      "bg-accent text-white hover:bg-accent-hover focus-visible:ring-accent/50",
    Icon: Info,
  },
};

export function ConfirmDialog({
  options,
  onConfirm,
  onCancel,
}: ConfirmDialogProps) {
  const titleId = useId();
  const descId = useId();
  const cancelButtonRef = useRef<HTMLButtonElement | null>(null);
  const confirmButtonRef = useRef<HTMLButtonElement | null>(null);

  const variant: ConfirmVariant = options.variant ?? "default";
  const { iconBg, confirmButton, Icon } = VARIANT_STYLES[variant];
  const confirmLabel = options.confirmLabel ?? (options.hideCancel ? "OK" : "Confirm");
  const cancelLabel = options.cancelLabel ?? "Cancel";

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.preventDefault();
        onCancel();
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [onCancel]);

  useEffect(() => {
    if (variant === "danger" && !options.hideCancel) {
      cancelButtonRef.current?.focus();
    } else {
      confirmButtonRef.current?.focus();
    }
  }, [variant, options.hideCancel]);

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby={titleId}
      aria-describedby={descId}
      className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-sm transition-opacity"
      onClick={(e) => {
        if (e.target === e.currentTarget) {
          onCancel();
        }
      }}
    >
      <div className="max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-md overflow-y-auto rounded-2xl border border-subtle bg-card p-5 sm:p-6 shadow-2xl">
        <div className="flex items-start gap-3.5">
          <div
            className={`flex h-10 w-10 shrink-0 items-center justify-center rounded-full ${iconBg}`}
          >
            <Icon className="h-5 w-5" />
          </div>

          <div className="min-w-0 flex-1">
            <h2 id={titleId} className="text-sm font-semibold text-primary">
              {options.title}
            </h2>
            <p
              id={descId}
              className="mt-1.5 text-xs leading-relaxed text-secondary break-words"
            >
              {options.description}
            </p>
          </div>
        </div>

        <div className="mt-6 flex items-center justify-end gap-2">
          {!options.hideCancel && (
            <button
              ref={cancelButtonRef}
              type="button"
              onClick={onCancel}
              className="rounded-lg border border-strong bg-elevated px-4 py-2 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-strong cursor-pointer"
            >
              {cancelLabel}
            </button>
          )}
          <button
            ref={confirmButtonRef}
            type="button"
            onClick={onConfirm}
            className={`rounded-lg px-4 py-2 text-xs font-medium transition focus-visible:outline-none focus-visible:ring-2 cursor-pointer ${confirmButton}`}
          >
            {confirmLabel}
          </button>
        </div>
      </div>
    </div>
  );
}

export function ConfirmProvider({ children }: { children: ReactNode }) {
  const [queue, setQueue] = useState<ConfirmRequest[]>([]);
  const queueRef = useRef<ConfirmRequest[]>([]);
  queueRef.current = queue;

  const confirm = useCallback<ConfirmFn>((options) => {
    return new Promise<boolean>((resolve) => {
      setQueue((prev) => [...prev, { options, resolve }]);
    });
  }, []);

  const settleCurrent = useCallback((result: boolean) => {
    setQueue((prev) => {
      if (prev.length === 0) return prev;
      const [current, ...rest] = prev;
      current.resolve(result);
      return rest;
    });
  }, []);

  useEffect(() => {
    return () => {
      for (const req of queueRef.current) {
        req.resolve(false);
      }
    };
  }, []);

  const current = queue[0] ?? null;

  return (
    <ConfirmContext.Provider value={confirm}>
      {children}
      {current && (
        <ConfirmDialog
          options={current.options}
          onConfirm={() => settleCurrent(true)}
          onCancel={() => settleCurrent(false)}
        />
      )}
    </ConfirmContext.Provider>
  );
}

export function useConfirm(): ConfirmFn {
  const confirm = useContext(ConfirmContext);
  if (!confirm) {
    throw new Error("useConfirm must be used within a ConfirmProvider");
  }
  return confirm;
}
