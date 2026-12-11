import { Check, Rocket, Server, Terminal } from "lucide-react";
import type { ReactNode } from "react";
import { SectionHeading } from "./SectionHeading";

const STEPS: {
  number: string;
  title: string;
  description: string;
  icon: ReactNode;
  preview: ReactNode;
}[] = [
  {
    number: "01",
    title: "Connect Your VPS",
    description: "Add its SSH details and authorize a dedicated Ed25519 key.",
    icon: <Server className="size-5" />,
    preview: (
      <>
        <p>
          <span className="text-code-muted">$</span> ssh-keygen -t ed25519
        </p>
        <p className="text-success">
          <Check className="mr-1 inline size-3" />
          key authorized on 203.0.113.10
        </p>
      </>
    ),
  },
  {
    number: "02",
    title: "Bootstrap the Stack",
    description:
      "Run Base Setup to install Docker, configure firewall rules and prepare Caddy for automatic HTTPS.",
    icon: <Terminal className="size-5" />,
    preview: (
      <>
        {["docker", "ufw firewall", "caddy · auto HTTPS"].map((item) => (
          <p key={item}>
            <Check className="mr-1 inline size-3 text-success" />
            {item}
          </p>
        ))}
      </>
    ),
  },
  {
    number: "03",
    title: "Deploy & Operate",
    description:
      "Install a catalog app or deploy from Git, then use logs, terminals, metrics and backups from the same panel.",
    icon: <Rocket className="size-5" />,
    preview: (
      <>
        <p className="flex items-center justify-between">
          <span>my-app</span>
          <span className="inline-flex items-center gap-1.5 text-success">
            <span className="size-1.5 rounded-full bg-success" />
            Running
          </span>
        </p>
        <p className="text-code-muted">https://app.example.com</p>
      </>
    ),
  },
];

export function HowItWorks() {
  return (
    <section id="how-it-works" className="scroll-mt-28 lg:scroll-mt-20 border-t border-subtle">
      <div className="mx-auto w-full max-w-7xl px-4 py-16 sm:px-6 sm:py-20 lg:px-8">
        <SectionHeading
          eyebrow="How It Works"
          title="From bare metal to running apps in three steps."
          description="No resident agents, no vendor-managed infrastructure. Everything runs on servers you already own."
        />

        <ol className="relative mt-12 grid grid-cols-1 gap-5 md:grid-cols-3">
          <div
            aria-hidden="true"
            className="pointer-events-none absolute left-[16%] right-[16%] top-[3.25rem] hidden border-t border-dashed border-accent/40 md:block"
          />
          {STEPS.map((step) => (
            <li
              key={step.number}
              className="group relative flex flex-col gap-5 overflow-hidden rounded-2xl border border-subtle bg-card p-6 transition duration-300 hover:-translate-y-1 hover:border-accent/50 hover:shadow-[0_16px_40px_-28px_rgba(15,23,42,0.4)] motion-reduce:transition-none motion-reduce:hover:translate-y-0"
            >
              <div
                aria-hidden="true"
                className="pointer-events-none absolute inset-x-0 top-0 h-px bg-gradient-to-r from-transparent via-accent to-transparent opacity-30"
              />
              <span
                aria-hidden="true"
                className="pointer-events-none absolute -right-2 -top-4 select-none font-mono text-8xl font-bold text-accent-text opacity-[0.07]"
              >
                {step.number}
              </span>

              <div className="relative flex items-center gap-3">
                <span className="flex size-11 items-center justify-center rounded-xl border border-accent/40 bg-accent/10 text-accent-text ">
                  {step.icon}
                </span>
                <span className="font-mono text-sm font-semibold text-accent-text">
                  Step {step.number}
                </span>
              </div>

              <div className="relative">
                <h3 className="text-base font-semibold tracking-tight text-primary">
                  {step.title}
                </h3>
                <p className="mt-2 text-sm leading-relaxed text-secondary">
                  {step.description}
                </p>
              </div>

              <div className="relative mt-auto space-y-1 rounded-lg border border-code-border bg-code px-3 py-2.5 font-mono text-xs text-code-text">
                {step.preview}
              </div>
            </li>
          ))}
        </ol>
      </div>
    </section>
  );
}
