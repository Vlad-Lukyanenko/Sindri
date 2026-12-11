import { DEFAULT_DOC_ID, getDocArticle, isValidDocId } from "./docs/docsRegistry";

export type ServerTab = "applications" | "services" | "containers" | "terminal";

const VALID_SERVER_TABS = new Set<ServerTab>([
  "applications",
  "services",
  "containers",
  "terminal",
]);

const AUTH_PATHS = new Set([
  "/setup",
  "/login",
  "/register",
  "/verify-email",
  "/forgot-password",
  "/reset-password",
]);

export type AppRoute =
  | { kind: "overview"; canonicalPath: "/overview" }
  | { kind: "servers"; canonicalPath: "/servers" }
  | {
      kind: "server";
      serverId: string;
      tab: ServerTab;
      canonicalPath: string;
    }
  | {
      kind: "docs";
      docId: string;
      canonicalPath: string;
    }
  | { kind: "audit"; canonicalPath: "/audit" }
  | { kind: "users"; canonicalPath: "/users" }
  | { kind: "auth"; pathname: string }
  | { kind: "redirect"; to: "/overview" };

function decodeSegment(segment: string): string {
  try {
    return decodeURIComponent(segment);
  } catch {
    return segment;
  }
}

export function buildServerPath(
  serverId: string,
  tab: ServerTab = "applications"
): string {
  return `/servers/${encodeURIComponent(serverId)}/${tab}`;
}

export function buildDocsPath(docId?: string | null): string {
  if (!docId) {
    return "/docs";
  }
  const article = getDocArticle(docId);
  return `/docs/${encodeURIComponent(article.id)}`;
}

export function parseAppRoute(pathname: string): AppRoute {
  const cleanPath = pathname.replace(/\/+$/, "") || "/";

  if (cleanPath === "/") {
    return { kind: "redirect", to: "/overview" };
  }

  if (cleanPath === "/overview") {
    return { kind: "overview", canonicalPath: "/overview" };
  }

  if (cleanPath === "/servers") {
    return { kind: "servers", canonicalPath: "/servers" };
  }

  if (cleanPath === "/users") {
    return { kind: "users", canonicalPath: "/users" };
  }

  if (cleanPath === "/audit") {
    return { kind: "audit", canonicalPath: "/audit" };
  }

  if (AUTH_PATHS.has(cleanPath)) {
    return { kind: "auth", pathname: cleanPath };
  }

  if (cleanPath === "/docs") {
    return { kind: "docs", docId: DEFAULT_DOC_ID, canonicalPath: "/docs" };
  }

  if (cleanPath.startsWith("/docs/")) {
    const segments = cleanPath.split("/").filter(Boolean);
    const slug = segments[1] ? decodeSegment(segments[1]) : "";
    if (segments.length === 2 && isValidDocId(slug)) {
      return {
        kind: "docs",
        docId: slug,
        canonicalPath: `/docs/${encodeURIComponent(slug)}`,
      };
    }
    return { kind: "docs", docId: DEFAULT_DOC_ID, canonicalPath: "/docs" };
  }

  if (cleanPath.startsWith("/servers/")) {
    const segments = cleanPath.split("/").filter(Boolean);
    const serverId = segments[1] ? decodeSegment(segments[1]).trim() : "";
    if (!serverId) {
      return { kind: "redirect", to: "/overview" };
    }

    const rawTab = segments[2] ? decodeSegment(segments[2]).toLowerCase() : "";
    const normalizedTab = rawTab === "apps" ? "applications" : rawTab;
    const tab: ServerTab =
      segments.length === 3 && VALID_SERVER_TABS.has(normalizedTab as ServerTab)
        ? (normalizedTab as ServerTab)
        : "applications";

    return {
      kind: "server",
      serverId,
      tab,
      canonicalPath: buildServerPath(serverId, tab),
    };
  }

  return { kind: "redirect", to: "/overview" };
}
