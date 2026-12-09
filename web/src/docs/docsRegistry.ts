import type React from "react";
import {
  Activity,
  Bot,
  FileCode2,
  Globe,
  GitBranch,
  Image,
  KeyRound,
  MessageCircle,
  Shield,
  ShieldCheck,
  type LucideIcon,
} from "lucide-react";
import { SshSetupDoc } from "./articles/SshSetupDoc";
import { DeploymentGuideDoc } from "./articles/DeploymentGuideDoc";
import { CustomDomainsDoc } from "./articles/CustomDomainsDoc";
import { WireGuardGuideDoc } from "./articles/WireGuardGuideDoc";
import { AdGuardWireGuardDoc } from "./articles/AdGuardWireGuardDoc";
import { MatrixSynapseDoc } from "./articles/MatrixSynapseDoc";
import { UptimeKumaDoc } from "./articles/UptimeKumaDoc";
import { OpenClawDoc } from "./articles/OpenClawDoc";
import { ScreenshotSharingDoc } from "./articles/ScreenshotSharingDoc";
import { CreativeToolsDoc } from "./articles/CreativeToolsDoc";
import { DeveloperToolsDoc } from "./articles/DeveloperToolsDoc";

export const WIREGUARD_DOC_ID = "wireguard-vpn";
export const ADGUARD_DOC_ID = "adguard-wireguard-dns";
export const MATRIX_DOC_ID = "matrix-synapse-element-x";
export const UPTIME_KUMA_DOC_ID = "uptime-kuma-monitoring";
export const OPENCLAW_DOC_ID = "openclaw";
export const SCREENSHOT_SHARING_DOC_ID = "screenshot-file-sharing";
export const CREATIVE_TOOLS_DOC_ID = "image-editor-whiteboard";

export const DEVELOPER_TOOLS_DOC_ID = "forgejo-plane";

export type DocCategory =
  | "Getting Started"
  | "Deployments"
  | "Networking"
  | "Services"
  | "AI & Automation"
  | "Monitoring";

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
  "AI & Automation",
  "Monitoring",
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
      "How SindriLab clones, builds, and runs Git repositories via Docker containers on your VMs.",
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
  {
    id: WIREGUARD_DOC_ID,
    category: "Networking",
    title: "Connecting to WireGuard VPN",
    description:
      "Step-by-step setup instructions for mobile and desktop devices.",
    icon: Shield,
    component: WireGuardGuideDoc,
  },
  {
    id: ADGUARD_DOC_ID,
    category: "Networking",
    title: "AdGuard Home & WireGuard DNS",
    description:
      "Operate AdGuard Home and WireGuard (wg-easy) together as an encrypted, zero-exposure private DNS sinkhole inside SindriLab.",
    icon: ShieldCheck,
    component: AdGuardWireGuardDoc,
  },
  {
    id: MATRIX_DOC_ID,
    category: "Services",
    title: "Matrix (Synapse) & Element X",
    description:
      "Manage users, discovery, federation privacy, and LiveKit voice/video calls from Matrix Settings, and onboard Element X clients.",
    icon: MessageCircle,
    component: MatrixSynapseDoc,
  },
  {
    id: SCREENSHOT_SHARING_DOC_ID,
    category: "Services",
    title: "Screenshot & File Sharing (Zipline, PicoShare & ShotShare)",
    description: "Set up file sharing, connect screenshot hotkeys, and manage shared links.",
    icon: Image,
    component: ScreenshotSharingDoc,
  },
  {
    id: CREATIVE_TOOLS_DOC_ID,
    category: "Services",
    title: "Image Editor & Whiteboard (miniPaint & Excalidraw)",
    description: "Edit screenshots in miniPaint and create, save, and reopen diagrams in Excalidraw.",
    icon: Image,
    component: CreativeToolsDoc,
  },
  {
    id: DEVELOPER_TOOLS_DOC_ID,
    category: "Services",
    title: "Self-Hosted Git & Project Tracking (Forgejo & Plane)",
    description: "Set up Git over SSH, deploy private container images, and manage projects in Plane.",
    icon: GitBranch,
    component: DeveloperToolsDoc,
  },
  {
    id: OPENCLAW_DOC_ID,
    category: "AI & Automation",
    title: "AI Assistant with OpenClaw",
    description: "Connect your own model, open the Control UI, and restrict Telegram access.",
    icon: Bot,
    component: OpenClawDoc,
  },
  {
    id: UPTIME_KUMA_DOC_ID,
    category: "Monitoring",
    title: "Monitoring with Uptime Kuma",
    description:
      "Set up your admin account, configure HTTP(s), SSL certificate expiry, and TCP port monitors, and connect Telegram alerts.",
    icon: Activity,
    component: UptimeKumaDoc,
  },
] as const;

export const DEFAULT_DOC_ID = DOCS_REGISTRY[0].id;

const DOC_MAP: Record<string, DocArticle> = Object.fromEntries(
  DOCS_REGISTRY.map((doc) => [doc.id, doc])
);

export function isValidDocId(docId?: string | null): docId is string {
  return Boolean(docId && docId in DOC_MAP);
}

export function getDocArticle(docId?: string | null): DocArticle {
  if (isValidDocId(docId)) {
    return DOC_MAP[docId];
  }
  return DOCS_REGISTRY[0];
}
