import type { AnchorHTMLAttributes, ReactNode } from "react";

const base =
  "inline-flex min-h-11 items-center justify-center gap-2 rounded-lg border px-4 py-2.5 text-sm font-medium shadow-sm transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent";

type LinkProps = AnchorHTMLAttributes<HTMLAnchorElement> & {
  children?: ReactNode;
  className?: string;
};

export function PrimaryLink({ className = "", children, ...props }: LinkProps) {
  return (
    <a
      {...props}
      className={`${base} border-accent bg-accent text-accent-foreground hover:border-accent-hover hover:bg-accent-hover ${className}`}
    >
      {children}
    </a>
  );
}

export function SecondaryLink({ className = "", children, ...props }: LinkProps) {
  return (
    <a
      {...props}
      className={`${base} border-strong bg-card text-primary hover:bg-card-hover ${className}`}
    >
      {children}
    </a>
  );
}