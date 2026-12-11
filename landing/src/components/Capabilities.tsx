import {
  Activity,
  Blocks,
  GitBranch,
  ServerCog,
  ShieldCheck,
  SquareTerminal,
  type LucideIcon,
} from "lucide-react";
import { SectionHeading } from "./SectionHeading";
import {
  BackupIllustration,
  BootstrapIllustration,
  CatalogIllustration,
  FleetIllustration,
  GitIllustration,
  TerminalIllustration,
} from "./CapabilityIllustrations";

interface Capability {
  icon: LucideIcon;
  title: string;
  description: string;
  span: string;
  Illustration: () => React.JSX.Element;
}

const CAPABILITIES: Capability[] = [
  {
    icon: ServerCog,
    title: "One-Click Server Bootstrap",
    description:
      "Run Base Setup over SSH to install Docker, configure UFW, Fail2Ban and swap, and prepare the server for applications.",
    span: "lg:col-span-4",
    Illustration: BootstrapIllustration,
  },
  {
    icon: Activity,
    title: "Multi-VM Fleet & Telemetry",
    description:
      "See online state, CPU, memory, disk and container health across every registered VM.",
    span: "lg:col-span-2",
    Illustration: FleetIllustration,
  },
  {
    icon: Blocks,
    title: "Curated App Catalog & Auto-Linking",
    description:
      "Deploy preconfigured services and inject connection settings into dependent applications.",
    span: "lg:col-span-2",
    Illustration: CatalogIllustration,
  },
  {
    icon: GitBranch,
    title: "Git-to-Docker Deployments",
    description:
      "Build a Dockerfile from a Git repository, stream deployment logs and update containers over SSH.",
    span: "lg:col-span-4",
    Illustration: GitIllustration,
  },
  {
    icon: SquareTerminal,
    title: "Browser Web Terminal",
    description:
      "Run commands in an xterm.js terminal without leaving the control panel.",
    span: "lg:col-span-3",
    Illustration: TerminalIllustration,
  },
  {
    icon: ShieldCheck,
    title: "Encrypted Keys, Backups & Audit Log",
    description:
      "Protect SSH credentials with Data Protection, manage app backups and review administrative actions.",
    span: "lg:col-span-3",
    Illustration: BackupIllustration,
  },
];

export function Capabilities() {
  return (
    <section id="features" className="scroll-mt-28 lg:scroll-mt-20">
      <div className="mx-auto w-full max-w-7xl px-4 py-12 sm:px-6 sm:py-16 lg:px-8">
        <SectionHeading
          eyebrow="Core Capabilities"
          title="Provision, deploy and operate."
          description="Everything you need to run a self-hosted stack without assembling a separate toolchain for every VM."
        />

        <div className="mt-8 grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-6">
          {CAPABILITIES.map(({ icon: Icon, title, description, span, Illustration }) => (
            <article
              key={title}
              className={`flex flex-col gap-5 rounded-2xl border border-subtle bg-card p-5 transition-colors hover:border-strong ${span}`}
            >
              <div className="flex items-start gap-3">
                <span className="flex size-10 shrink-0 items-center justify-center rounded-xl border border-subtle bg-elevated text-accent-text">
                  <Icon className="size-5" />
                </span>
                <h3 className="pt-1 text-base font-semibold tracking-tight text-primary">
                  {title}
                </h3>
              </div>
              <p className="text-sm leading-relaxed text-secondary">{description}</p>
              <div className="mt-auto">
                <Illustration />
              </div>
            </article>
          ))}
        </div>
      </div>
    </section>
  );
}