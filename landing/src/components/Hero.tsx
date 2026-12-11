import { ArrowRight, MousePointerClick } from "lucide-react";
import { PrimaryLink, SecondaryLink } from "./ButtonLink";
import { HeroMockup } from "./HeroMockup";
import { PANEL_URL } from "../config";

export function Hero() {
  return (
    <section className="relative overflow-hidden">
      <div
        aria-hidden="true"
        className="pointer-events-none absolute inset-0 bg-[radial-gradient(60%_50%_at_50%_0%,color-mix(in_srgb,var(--accent)_14%,transparent),transparent_70%)]"
      />

      <div className="mx-auto w-full max-w-7xl px-4 sm:px-6 lg:px-8">
        <div className="grid items-center gap-10 py-10 sm:py-14 lg:grid-cols-[minmax(0,0.9fr)_minmax(0,1.1fr)] lg:py-16">
          <div className="flex flex-col items-start gap-6">
            <span className="inline-flex items-center gap-2 rounded-full border border-subtle bg-card px-3 py-1 text-xs font-medium text-secondary">
              <span className="size-1.5 rounded-full bg-accent-text" aria-hidden="true" />
              Self-Hosted Server &amp; Docker Control Plane
            </span>

            <h1 className="text-4xl font-semibold tracking-tight text-primary sm:text-5xl lg:text-6xl">
              Your servers, your rules.{" "}
              <span className="text-accent-text">Zero cloud bloat.</span>
            </h1>

            <p className="max-w-xl text-base leading-relaxed text-secondary sm:text-lg">
              Connect Ubuntu or Debian VPS instances over SSH. Bootstrap Docker, UFW and
              HTTPS, then manage applications, terminals, metrics and backups from one
              self-hosted control panel.
            </p>

            <div className="flex w-full flex-col gap-3 sm:w-auto sm:flex-row">
              <PrimaryLink href={PANEL_URL}>
                Launch Control Panel
                <ArrowRight className="size-4" />
              </PrimaryLink>
              <SecondaryLink href="#features">
                <MousePointerClick className="size-4" />
                Explore Capabilities
              </SecondaryLink>
            </div>

            <p className="text-xs font-medium uppercase tracking-wider text-muted">
              Ubuntu 22.04 / 24.04 · Debian 12 / 13 · Agentless SSH
            </p>
          </div>

          <div className="lg:pl-4">
            <HeroMockup />
          </div>
        </div>
      </div>
    </section>
  );
}