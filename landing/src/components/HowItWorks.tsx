import { SectionHeading } from "./SectionHeading";

const STEPS = [
  {
    number: "01",
    title: "Connect Your VPS",
    description: "Add its SSH details and authorize a dedicated Ed25519 key.",
  },
  {
    number: "02",
    title: "Bootstrap the Stack",
    description:
      "Run Base Setup to install Docker, configure firewall rules and prepare Caddy for automatic HTTPS.",
  },
  {
    number: "03",
    title: "Deploy & Operate",
    description:
      "Install a catalog app or deploy from Git, then use logs, terminals, metrics and backups from the same panel.",
  },
];

export function HowItWorks() {
  return (
    <section id="how-it-works" className="scroll-mt-28 lg:scroll-mt-20 border-t border-subtle">
      <div className="mx-auto w-full max-w-7xl px-4 py-12 sm:px-6 sm:py-16 lg:px-8">
        <SectionHeading
          eyebrow="How It Works"
          title="From bare metal to running apps in three steps."
          description="No resident agents, no vendor-managed infrastructure. Everything runs on servers you already own."
        />

        <ol className="mt-8 grid grid-cols-1 gap-4 md:grid-cols-3">
          {STEPS.map((step) => (
            <li
              key={step.number}
              className="flex flex-col gap-4 rounded-2xl border border-subtle bg-card p-6"
            >
              <span className="font-mono text-2xl font-semibold text-accent-text">
                {step.number}
              </span>
              <div>
                <h3 className="text-base font-semibold tracking-tight text-primary">
                  {step.title}
                </h3>
                <p className="mt-2 text-sm leading-relaxed text-secondary">
                  {step.description}
                </p>
              </div>
            </li>
          ))}
        </ol>
      </div>
    </section>
  );
}