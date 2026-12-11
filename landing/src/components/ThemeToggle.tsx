import { useState } from "react";
import { Moon, Sun } from "lucide-react";

type Theme = "midnight" | "light";

function readCurrentTheme(): Theme {
  if (
    typeof document !== "undefined" &&
    document.documentElement.dataset.theme === "light"
  ) {
    return "light";
  }
  return "midnight";
}

export function ThemeToggle() {
  const [theme, setTheme] = useState<Theme>(readCurrentTheme);

  function applyTheme(next: Theme) {
    const isDark = next === "midnight";
    document.documentElement.dataset.theme = next;
    document.documentElement.classList.toggle("dark", isDark);

    const meta = document.querySelector<HTMLMetaElement>('meta[name="theme-color"]');
    if (meta) {
      meta.content = isDark ? "#0b1222" : "#f1f5f9";
    }

    try {
      localStorage.setItem("sindri.theme", next);
    } catch {
      // Ignore storage errors; the visual toggle still applies.
    }

    setTheme(next);
  }

  const toggle = () => applyTheme(theme === "midnight" ? "light" : "midnight");

  return (
    <button
      type="button"
      onClick={toggle}
      aria-label={theme === "midnight" ? "Switch to light theme" : "Switch to dark theme"}
      className="inline-flex size-10 items-center justify-center rounded-lg border border-strong bg-card text-secondary transition-colors hover:bg-card-hover hover:text-primary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
    >
      {theme === "midnight" ? (
        <Sun className="size-[18px]" />
      ) : (
        <Moon className="size-[18px]" />
      )}
    </button>
  );
}