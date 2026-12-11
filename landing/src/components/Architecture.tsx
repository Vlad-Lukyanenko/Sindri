import type { LucideIcon } from "lucide-react";
import { Box, Database, Globe, Lock, Server, ShieldCheck, Zap } from "lucide-react";
import { SectionHeading } from "./SectionHeading";

interface Tech {
  icon: LucideIcon;
  name: string;
  detail: string;
}

const TECH: Tech[] = [
  { icon: Server, name: ".NET 10", detail: "ASP.NET Core API and SignalR" },
  { icon: Database, name: "PostgreSQL", detail: "Panel state and audit history" },
  { icon: Globe, name: "React", detail: "TypeScript SPA and xterm.js terminal" },
  { icon: Box, name: "Docker", detail: "Application runtime on managed VMs" },
  { icon: Lock, name: "Caddy", detail: "Automatic HTTPS and reverse proxy" },
];

const FLOW = ["Browser", "Caddy HTTPS", ".NET 10 API", "SSH", "Ubuntu/Debian VM", "Docker"];

const PRINCIPLES = [
  {
    icon: Zap,
    title: "Low resource usage",
    description: "Agentless operations run over SSH; no resident agent is required on managed VMs.",
  },
  {
    icon: ShieldCheck,
    title: "Full data control",
    description: "You choose where the panel, application data and backup destinations live.",
  },
  {
    icon: Lock,
    title: "No third-party telemetry",
    description: "No analytics beacons or third-party usage reporting.",
  },
];

export function Architecture() {
  return (
    <section id="architecture" className="scroll-mt-28 lg:scroll-mt-20 border-t border-subtle">
      <div className="mx-auto w-full max-w-7xl px-4 py-12 sm:px-6 sm:py-16 lg:px-8">
        <SectionHeading
          eyebrow="Under the Hood"
          title="A lean, self-hosted control plane."
          description="A compact, well-understood stack that keeps the panel small and the data in your hands."
        />

        <div className="mt-8 grid grid-cols-2 gap-3 sm:grid-cols-6 lg:grid-cols-5">
          {TECH.map(({ icon: Icon, name, detail }, i) => (
            <div
              key={name}
              className={`${i === 3 ? "sm:col-start-2 lg:col-start-auto" : ""} ${i === 4 ? "col-span-2" : ""} sm:col-span-2 lg:col-span-1 flex flex-col items-center gap-3 rounded-2xl border border-subtle bg-card p-4 text-center`}
            >
              <span className="flex size-9 items-center justify-center rounded-lg border border-subtle bg-elevated text-accent-text">
                <Icon className="size-4.5" />
              </span>
              <div>
                <p className="text-sm font-semibold text-primary">{name}</p>
                <p className="mt-0.5 text-xs leading-relaxed text-secondary">{detail}</p>
              </div>
            </div>
          ))}
        </div>

        <div className="mt-8 rounded-2xl border border-subtle bg-card p-4">
          <div className="flex flex-wrap items-center justify-center gap-2">
            {FLOW.map((item, index) => (
              <div key={item} className="flex items-center gap-2">
                <span className="whitespace-nowrap rounded-lg border border-subtle bg-elevated px-3 py-1.5 font-mono text-xs text-primary">
                  {item}
                </span>
                {index < FLOW.length - 1 && (
                  <span className="text-muted" aria-hidden="true">
                    →
                  </span>
                )}
              </div>
            ))}
          </div>
        </div>

        <div className="mt-8 grid grid-cols-1 gap-4 md:grid-cols-3">
          {PRINCIPLES.map(({ icon: Icon, title, description }) => (
            <div key={title} className="flex flex-col items-center gap-3 text-center">
              <span className="flex size-9 items-center justify-center rounded-lg border border-subtle bg-card text-accent-text">
                <Icon className="size-4.5" />
              </span>
              <h3 className="text-sm font-semibold text-primary">{title}</h3>
              <p className="text-sm leading-relaxed text-secondary">{description}</p>
            </div>
          ))}
        </div>
      </div>
    </section>
  );
}