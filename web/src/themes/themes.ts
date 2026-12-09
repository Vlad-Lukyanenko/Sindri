import { Gem, Monitor, Moon, Sun, type LucideIcon } from "lucide-react";

export type ThemeId = "midnight" | "graphite" | "obsidian" | "light";

export interface ThemeDefinition {
  id: ThemeId;
  name: string;
  description: string;
  isDark: boolean;
  themeColor: string;
  icon: LucideIcon;
}

export const THEME_STORAGE_KEY = "sindri.theme";
export const DEFAULT_THEME_ID: ThemeId = "midnight";

export const THEMES: readonly ThemeDefinition[] = [
  {
    id: "midnight",
    name: "Midnight Blue",
    description: "Deep navy-slate palette — the classic SindriLab look.",
    isDark: true,
    themeColor: "#0b1222",
    icon: Moon,
  },
  {
    id: "graphite",
    name: "Graphite",
    description: "Balanced medium-gray palette with soft contrast for daytime comfort.",
    isDark: true,
    themeColor: "#2c2f36",
    icon: Monitor,
  },
  {
    id: "obsidian",
    name: "Obsidian",
    description: "Charcoal surfaces with muted text and Darcula-inspired status colors.",
    isDark: true,
    themeColor: "#2b2d30",
    icon: Gem,
  },
  {
    id: "light",
    name: "Light",
    description: "Clean light palette with crisp contrast and soft borders.",
    isDark: false,
    themeColor: "#f1f5f9",
    icon: Sun,
  },
] as const;

const THEME_MAP: Record<string, ThemeDefinition> = Object.fromEntries(
  THEMES.map((theme) => [theme.id, theme])
);

export function isValidThemeId(value: unknown): value is ThemeId {
  return typeof value === "string" && Object.hasOwn(THEME_MAP, value);
}

export function resolveThemeId(value: unknown): ThemeId {
  return isValidThemeId(value) ? value : DEFAULT_THEME_ID;
}

export function getThemeDefinition(themeId: ThemeId): ThemeDefinition {
  return THEME_MAP[themeId] ?? THEMES[0];
}

export function getStoredTheme(): ThemeId {
  try {
    return resolveThemeId(window.localStorage.getItem(THEME_STORAGE_KEY));
  } catch {
    return DEFAULT_THEME_ID;
  }
}

export function applyTheme(themeId: ThemeId, persist = true): ThemeId {
  const resolved = resolveThemeId(themeId);
  const def = getThemeDefinition(resolved);

  document.documentElement.dataset.theme = resolved;
  document.documentElement.classList.toggle("dark", def.isDark);

  let themeColorMeta = document.querySelector<HTMLMetaElement>(
    'meta[name="theme-color"]'
  );
  if (!themeColorMeta) {
    themeColorMeta = document.createElement("meta");
    themeColorMeta.name = "theme-color";
    document.head.appendChild(themeColorMeta);
  }
  themeColorMeta.content = def.themeColor;

  if (persist) {
    try {
      window.localStorage.setItem(THEME_STORAGE_KEY, resolved);
    } catch {
      // Ignore storage errors (e.g., private browsing quota)
    }
  }

  return resolved;
}

export function initTheme(): ThemeId {
  return applyTheme(getStoredTheme(), false);
}
