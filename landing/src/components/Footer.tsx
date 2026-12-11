import { ArrowUpRight } from "lucide-react";
import { Logo } from "./Logo";
import { PANEL_URL, PRODUCT_VERSION } from "../config";

export function Footer() {
  return (
    <footer className="border-t border-subtle">
      <div className="mx-auto flex w-full max-w-7xl flex-col gap-4 px-4 py-8 sm:flex-row sm:items-center sm:justify-between sm:px-6 lg:px-8">
        <Logo showTagline markClassName="h-6 w-6" />

        <div className="flex flex-col gap-2 text-sm text-secondary sm:flex-row sm:items-center sm:gap-5">
          <a
            href={PANEL_URL}
            className="inline-flex items-center gap-1 transition-colors hover:text-primary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
          >
            Control Panel
            <ArrowUpRight className="size-3.5" />
          </a>
          <span className="font-mono text-xs text-muted">{PRODUCT_VERSION}</span>
          <span className="text-xs text-muted">© 2026 SindriLab</span>
        </div>
      </div>
    </footer>
  );
}