export type ThemeId = "midnight" | "graphite" | "light";

export interface ThemePreview {
  bg: string;
  sidebar: string;
  card: string;
  accent: string;
}

export interface ThemeDefinition {
  id: ThemeId;
  name: string;
  description: string;
  isDark: boolean;
  themeColor: string;
  preview: ThemePreview;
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
    preview: {
      bg: "#020617",
      sidebar: "#0b1222",
      card: "#0f172a",
      accent: "#4f46e5",
    },
  },
  {
    id: "graphite",
    name: "Graphite",
    description: "Neutral dark gray palette inspired by JetBrains Rider.",
    isDark: true,
    themeColor: "#2b2d30",
    preview: {
      bg: "#1e1f22",
      sidebar: "#2b2d30",
      card: "#313338",
      accent: "#3574f0",
    },
  },
  {
    id: "light",
    name: "Light",
    description: "Clean light palette with crisp contrast and soft borders.",
    isDark: false,
    themeColor: "#f1f5f9",
    preview: {
      bg: "#f8fafc",
      sidebar: "#f1f5f9",
      card: "#ffffff",
      accent: "#4f46e5",
    },
  },
] as const;

const THEME_MAP: Record<string, ThemeDefinition> = Object.fromEntries(
  THEMES.map((theme) => [theme.id, theme])
);

export function isValidThemeId(value: unknown): value is ThemeId {
  return typeof value === "string" && value in THEME_MAP;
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
