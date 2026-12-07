import type React from "react";
import { FileCode2, Globe, KeyRound, type LucideIcon } from "lucide-react";
import { SshSetupDoc } from "./articles/SshSetupDoc";
import { DeploymentGuideDoc } from "./articles/DeploymentGuideDoc";
import { CustomDomainsDoc } from "./articles/CustomDomainsDoc";

export type DocCategory =
  | "Getting Started"
  | "Deployments"
  | "Networking"
  | "Services";

export interface DocArticle {
  id: string;
  category: DocCategory;
  title: string;
  description: string;
  icon: LucideIcon;
  component: React.ComponentType;
}

export const DOC_CATEGORIES: readonly DocCategory[] = [
  "Getting Started",
  "Deployments",
  "Networking",
  "Services",
] as const;

export const DOCS_REGISTRY: readonly DocArticle[] = [
  {
    id: "ssh-setup",
    category: "Getting Started",
    title: "SSH & Server Setup",
    description:
      "Generate an ed25519 SSH key, authorize it on your Linux VM, configure passwordless sudo, and verify required ports.",
    icon: KeyRound,
    component: SshSetupDoc,
  },
  {
    id: "deployment-guide",
    category: "Deployments",
    title: "Dockerfile & Git Deploy",
    description:
      "How Sindri clones, builds, and runs Git repositories via Docker containers on your VMs.",
    icon: FileCode2,
    component: DeploymentGuideDoc,
  },
  {
    id: "custom-domains",
    category: "Networking",
    title: "Custom Domains & Auto-HTTPS",
    description:
      "Point your DNS A-record to your VM, issue automatic Let's Encrypt SSL via Caddy, and compare app exposure modes.",
    icon: Globe,
    component: CustomDomainsDoc,
  },
] as const;

export const DEFAULT_DOC_ID = DOCS_REGISTRY[0].id;

const DOC_MAP: Record<string, DocArticle> = Object.fromEntries(
  DOCS_REGISTRY.map((doc) => [doc.id, doc])
);

export function getDocArticle(docId?: string | null): DocArticle {
  if (docId && docId in DOC_MAP) {
    return DOC_MAP[docId];
  }
  return DOCS_REGISTRY[0];
}
