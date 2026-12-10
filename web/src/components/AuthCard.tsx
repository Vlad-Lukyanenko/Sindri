import type { ReactNode } from "react";

export function AuthCard({ children }: { children: ReactNode }) {
  return (
    <main className="flex min-h-[100dvh] items-center justify-center bg-app px-4 pt-[max(1.5rem,env(safe-area-inset-top))] pb-[max(1.5rem,env(safe-area-inset-bottom))] text-primary sm:py-10">
      <div className="w-full max-w-md rounded-2xl border border-subtle bg-card p-5 shadow-2xl sm:p-7">
        <SindriLabLogo />
        {children}
      </div>
    </main>
  );
}

function SindriLabLogo() {
  return (
    <div className="mb-6 flex flex-col items-center text-center">
      <svg
        xmlns="http://www.w3.org/2000/svg"
        viewBox="0 0 32 32"
        fill="none"
        className="mb-3 h-12 w-12"
        aria-label="SindriLab logo"
      >
        <rect width="32" height="32" rx="8" className="fill-card" />
        <rect
          x="0.75"
          y="0.75"
          width="30.5"
          height="30.5"
          rx="7.25"
          className="stroke-strong"
          strokeWidth="1.5"
        />
        <path d="M16 5.5L18.2 8.8L16 12.1L13.8 8.8L16 5.5Z" className="fill-warning" />
        <path
          d="M6.5 14.5H25.5L22.5 18.5H19.5L21.5 24.5H10.5L12.5 18.5H9.5L6.5 14.5Z"
          fill="url(#sindri_auth_grad)"
        />
        <defs>
          <linearGradient
            id="sindri_auth_grad"
            x1="6.5"
            y1="14.5"
            x2="25.5"
            y2="24.5"
            gradientUnits="userSpaceOnUse"
          >
            <stop stopColor="var(--accent-hover)" />
            <stop offset="1" stopColor="var(--status-info)" />
          </linearGradient>
        </defs>
      </svg>
      <h1 className="flex items-center justify-center gap-2 text-xl font-semibold tracking-tight text-primary">
        <span>Sindri</span>
        <span className="rounded-md border border-accent/30 bg-accent/10 px-2 py-0.5 text-xs font-semibold uppercase leading-none tracking-wider text-accent-text">
          Lab
        </span>
      </h1>
      <p className="mt-1 text-xs text-secondary">Infrastructure Forge</p>
    </div>
  );
}
