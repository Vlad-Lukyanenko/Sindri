import { ArrowRight, Check } from "lucide-react";
import { PrimaryLink } from "./ButtonLink";
import { PANEL_URL } from "../config";

const BADGES = ["Self-hosted", "Agentless", "Automatic HTTPS"];

export function FinalCta() {
  return (
    <section className="border-t border-subtle">
      <div className="mx-auto w-full max-w-7xl px-4 py-16 sm:px-6 sm:py-20 lg:px-8">
        <div className="relative overflow-hidden rounded-3xl border border-accent/30 bg-card px-6 py-16 text-center shadow-[0_24px_60px_-44px_rgba(15,23,42,0.35)] sm:px-12">
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0 bg-[radial-gradient(circle,color-mix(in_srgb,var(--accent-text)_18%,transparent)_1px,transparent_1px)] [background-size:22px_22px] [mask-image:radial-gradient(ellipse_at_center,black,transparent_70%)]"
          />
          <div
            aria-hidden="true"
            className="pointer-events-none absolute left-1/2 top-1/2 size-[22rem] -translate-x-1/2 -translate-y-1/2 rounded-full bg-accent/10 blur-3xl"
          />
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-x-0 top-0 h-px bg-gradient-to-r from-transparent via-accent-text/50 to-transparent"
          />

          <div className="relative flex flex-col items-center gap-5">
            <h2 className="max-w-2xl text-3xl font-semibold tracking-tight text-primary sm:text-4xl">
              Manage your infrastructure from{" "}
              <span className="bg-gradient-to-r from-accent-text to-accent bg-clip-text text-transparent">
                one&nbsp;panel
              </span>
              .
            </h2>
            <p className="max-w-md text-base text-secondary">
              Open the control panel to connect your first server.
            </p>
            <PrimaryLink
              href={PANEL_URL}
              className="group mt-2 px-6 shadow-md"
            >
              Go to SindriLab Panel
              <ArrowRight className="size-4 transition-transform group-hover:translate-x-1 motion-reduce:transition-none" />
            </PrimaryLink>
            <ul className="mt-2 flex flex-wrap justify-center gap-x-6 gap-y-2 text-xs text-secondary">
              {BADGES.map((badge) => (
                <li key={badge} className="inline-flex items-center gap-1.5">
                  <Check className="size-3.5 text-success" />
                  {badge}
                </li>
              ))}
            </ul>
          </div>
        </div>
      </div>
    </section>
  );
}
