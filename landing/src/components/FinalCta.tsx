import { ArrowRight } from "lucide-react";
import { PrimaryLink } from "./ButtonLink";
import { PANEL_URL } from "../config";

export function FinalCta() {
  return (
    <section className="border-t border-subtle">
      <div className="mx-auto w-full max-w-7xl px-4 py-12 sm:px-6 sm:py-16 lg:px-8">
        <div className="relative overflow-hidden rounded-2xl border border-accent/30 bg-card px-6 py-12 text-center shadow-[0_24px_80px_-40px_rgba(15,23,42,0.55)] sm:px-12">
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0 bg-[radial-gradient(50%_60%_at_50%_0%,color-mix(in_srgb,var(--accent)_12%,transparent),transparent_70%)]"
          />
          <div className="relative flex flex-col items-center gap-4">
            <h2 className="text-2xl font-semibold tracking-tight text-primary sm:text-3xl">
              Manage your infrastructure from one panel.
            </h2>
            <p className="max-w-md text-base text-secondary">
              Open the control panel to connect your first server.
            </p>
            <PrimaryLink href={PANEL_URL} className="mt-2">
              Go to SindriLab Panel
              <ArrowRight className="size-4" />
            </PrimaryLink>
          </div>
        </div>
      </div>
    </section>
  );
}