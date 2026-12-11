import { ArrowRight } from "lucide-react";
import { Logo } from "./Logo";
import { ThemeToggle } from "./ThemeToggle";
import { PANEL_URL } from "../config";

const NAV_LINKS = [
  { href: "#features", label: "Features" },
  { href: "#how-it-works", label: "How It Works" },
  { href: "#architecture", label: "Architecture" },
];

export function Header() {
  return (
    <header className="sticky top-0 z-50 border-b border-subtle bg-sidebar/90 backdrop-blur-md">
      <div className="mx-auto flex h-16 w-full max-w-7xl items-center justify-between gap-3 px-4 sm:px-6 lg:grid lg:grid-cols-[1fr_auto_1fr] lg:px-8">
        <a
          href="#top"
          className="flex min-w-0 items-center justify-start rounded-lg focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
        >
          <Logo showTagline />
        </a>

        <nav
          aria-label="Primary"
          className="hidden items-center justify-center gap-1 lg:flex"
        >
          {NAV_LINKS.map((link) => (
            <a
              key={link.href}
              href={link.href}
              className="rounded-lg px-3 py-2 text-sm font-medium text-secondary transition-colors hover:bg-card-hover hover:text-primary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
            >
              {link.label}
            </a>
          ))}
        </nav>

        <div className="flex items-center justify-end gap-2">
          <ThemeToggle />
          <a
            href={PANEL_URL}
            className="inline-flex min-h-10 items-center gap-1.5 rounded-lg border border-accent bg-accent px-3 py-2 text-sm font-medium text-accent-foreground shadow-sm transition-colors hover:border-accent-hover hover:bg-accent-hover focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent sm:px-4"
          >
            <span className="hidden sm:inline">Open Panel</span>
            <span className="sm:hidden">Panel</span>
            <ArrowRight className="size-4" />
          </a>
        </div>
      </div>
      <nav
        aria-label="Primary mobile"
        className="flex items-center justify-center gap-1 overflow-x-auto border-t border-subtle px-2 py-1 lg:hidden"
      >
        {NAV_LINKS.map((link) => (
          <a
            key={link.href}
            href={link.href}
            className="whitespace-nowrap rounded-lg px-3 py-1.5 text-xs font-medium text-secondary transition-colors hover:bg-card-hover hover:text-primary"
          >
            {link.label}
          </a>
        ))}
      </nav>
    </header>
  );
}