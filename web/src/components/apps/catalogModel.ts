import type { CatalogAppTemplate, Server } from "../../types";

export const CATEGORY_ORDER = [
  "Networking & Privacy",
  "Storage & Productivity",
  "Communication & Collaboration",
  "Developer Tools",
  "Media & Sharing",
  "AI & Automation",
  "Monitoring",
];

export function architectureCompatibility(template: CatalogAppTemplate, server: Server) {
  if (!template.architectures?.length) return null;

  const supported = template.architectures.map((value) => {
    const architecture = value.trim().toLowerCase();
    if (architecture === "amd64") return "x86_64";
    if (architecture === "aarch64") return "arm64";
    return architecture;
  });

  if (!server.architecture) {
    return {
      blocked: false,
      message: `Supports ${supported.join(", ")}. Server architecture will be verified at install.`,
    };
  }

  const blocked = !supported.includes(server.architecture);
  return {
    blocked,
    message: blocked
      ? `Supports ${supported.join(", ")}. This server uses ${server.architecture}.`
      : `Supports ${supported.join(", ")}`,
  };
}