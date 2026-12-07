import { useState } from "react";
import { Check, Copy, Terminal } from "lucide-react";

interface CodeBlockProps {
  code: string;
  title?: string;
  subtitle?: string;
}

export function CodeBlock({ code, title, subtitle }: CodeBlockProps) {
  const [copied, setCopied] = useState(false);

  const handleCopy = async () => {
    try {
      await navigator.clipboard.writeText(code);
      setCopied(true);
      window.setTimeout(() => {
        setCopied(false);
      }, 2000);
    } catch {
      // Ignore clipboard errors in restricted contexts
    }
  };

  return (
    <div className="terminal-surface">
      <div className="overflow-hidden rounded-lg border border-code-border bg-code">
        <div className="flex items-center justify-between gap-2 border-b border-code-border bg-code-header px-3.5 py-2">
          <div className="flex min-w-0 items-center gap-2 text-xs text-code-muted">
            <Terminal className="h-3.5 w-3.5 shrink-0 text-accent-text" />
            {title && (
              <span className="truncate font-mono font-medium text-code-text">
                {title}
              </span>
            )}
            {subtitle && (
              <span className="truncate text-[11px] text-code-muted">
                • {subtitle}
              </span>
            )}
          </div>

          <button
            type="button"
            onClick={() => void handleCopy()}
            className={`inline-flex shrink-0 items-center gap-1.5 rounded-md px-2.5 py-1 text-xs font-medium transition cursor-pointer ${
              copied
                ? "bg-emerald-500/20 text-emerald-300 ring-1 ring-emerald-500/40"
                : "bg-code text-code-muted ring-1 ring-code-border hover:text-code-text"
            }`}
          >
            {copied ? (
              <>
                <Check className="h-3.5 w-3.5" />
                Copied!
              </>
            ) : (
              <>
                <Copy className="h-3.5 w-3.5" />
                Copy
              </>
            )}
          </button>
        </div>

        <pre className="overflow-x-auto p-4 font-mono text-xs leading-relaxed text-code-text">
          <code>{code}</code>
        </pre>
      </div>
    </div>
  );
}
