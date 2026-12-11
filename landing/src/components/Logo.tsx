import { useId } from "react";

interface LogoProps {
  showTagline?: boolean;
  markClassName?: string;
}

export function Logo({ showTagline = false, markClassName = "h-7 w-7" }: LogoProps) {
  const gradientId = useId();

  return (
    <span className="inline-flex items-center gap-2.5">
      <svg
        xmlns="http://www.w3.org/2000/svg"
        viewBox="0 0 32 32"
        fill="none"
        className={`shrink-0 ${markClassName}`}
        aria-hidden="true"
      >
        <rect width="32" height="32" rx="8" fill="var(--bg-card)" />
        <rect
          x="0.75"
          y="0.75"
          width="30.5"
          height="30.5"
          rx="7.25"
          stroke="var(--border-strong)"
          strokeWidth="1.5"
        />
        <path d="M16 5.5L18.2 8.8L16 12.1L13.8 8.8L16 5.5Z" fill="var(--status-warning)" />
        <path
          d="M6.5 14.5H25.5L22.5 18.5H19.5L21.5 24.5H10.5L12.5 18.5H9.5L6.5 14.5Z"
          fill={`url(#${gradientId})`}
        />
        <defs>
          <linearGradient
            id={gradientId}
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
      <span className="flex flex-col">
        <span className="flex items-center gap-1.5 text-[15px] font-semibold leading-none tracking-tight text-primary">
          <span>Sindri</span>
          <span className="rounded border border-accent/30 bg-accent/10 px-1 py-0.5 text-[9px] font-semibold uppercase leading-none tracking-wider text-accent-text">
            Lab
          </span>
        </span>
        {showTagline && (
          <span className="mt-1 hidden text-[10px] font-semibold uppercase tracking-[0.18em] text-secondary sm:block">
            Infrastructure Forge
          </span>
        )}
      </span>
    </span>
  );
}