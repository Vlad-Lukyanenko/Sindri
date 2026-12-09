import { Plus } from "lucide-react";

interface CatalogInstallButtonProps {
  label: "Install App" | "Install Service";
  onClick: () => void;
}

export function CatalogInstallButton({ label, onClick }: CatalogInstallButtonProps) {
  return (
    <button
      type="button"
      onClick={onClick}
      className="inline-flex min-h-[36px] items-center gap-1.5 rounded-lg bg-accent px-3 py-1.5 text-xs font-medium text-white transition hover:bg-accent-hover focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent cursor-pointer"
    >
      <Plus aria-hidden="true" className="h-3.5 w-3.5 shrink-0" />
      {label}
    </button>
  );
}
