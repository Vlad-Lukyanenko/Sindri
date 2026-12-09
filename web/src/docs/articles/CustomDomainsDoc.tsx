import { Globe, Lock, Network, Radio, Server } from "lucide-react";
import { CodeBlock } from "../components/CodeBlock";

const EXPOSURE_MODES = [
  {
    name: "Custom Domain",
    badge: "Recommended",
    badgeClass: "bg-success/15 text-success ring-success/30",
    icon: Lock,
    iconClass: "bg-success/15 text-success ring-success/30",
    config: "Set Custom Domain (e.g. api.example.com)",
    behavior:
      "Caddy terminates HTTPS on ports 80/443 with an automatic Let's Encrypt certificate and proxies requests internally to your container's internal port. No raw host port is exposed.",
    bestFor: "Production web apps, APIs, SPAs, and webhooks.",
  },
  {
    name: "Fallback Host Port",
    badge: "Direct HTTP",
    badgeClass: "bg-warning/15 text-warning ring-warning/30",
    icon: Radio,
    iconClass: "bg-warning/15 text-warning ring-warning/30",
    config: "Leave Custom Domain empty + set Fallback Host Port",
    behavior:
      "Docker binds the specified port directly on the VM host (http://<VM_IP>:<hostPort>). Traffic is plain HTTP without TLS, and you must allow the port in UFW if the firewall is enabled.",
    bestFor: "Quick staging tests or access when you do not have a domain yet.",
  },
  {
    name: "Internal Only",
    badge: "Private",
    badgeClass: "bg-accent/15 text-accent-text ring-accent/30",
    icon: Network,
    iconClass: "bg-accent/15 text-accent-text ring-accent/30",
    config: "Leave both Custom Domain and Fallback Host Port empty",
    behavior:
      "The container is unreachable from the public internet. Other apps and services on the same VM can reach it over the shared Docker network via http://<app-name>:<internalPort>.",
    bestFor: "Background workers, schedulers, and internal microservices.",
  },
] as const;

export function CustomDomainsDoc() {
  return (
    <div className="space-y-8">
      {/* Step 1: DNS records */}
      <section className="space-y-3">
        <div className="flex items-center gap-2">
          <Globe className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            1. Point Your Domain to Your VM
          </h3>
        </div>
        <p className="text-sm leading-relaxed text-secondary">
          In your DNS provider (Cloudflare, Route 53, Namecheap, DigitalOcean,
          etc.), create an{" "}
          <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-primary">
            A
          </code>{" "}
          record pointing your domain or subdomain to the public IPv4 address of
          your SindriLab VM. Use an AAAA record for the VM&apos;s public IPv6 address.
        </p>

        <div className="overflow-x-auto rounded-xl border border-subtle bg-card">
          <table className="w-full text-left text-xs">
            <thead className="border-b border-subtle bg-sidebar/50 text-[11px] uppercase tracking-wider text-muted">
              <tr>
                <th className="px-4 py-2.5 font-semibold">Type</th>
                <th className="px-4 py-2.5 font-semibold">Host / Name</th>
                <th className="px-4 py-2.5 font-semibold">Value</th>
                <th className="px-4 py-2.5 font-semibold">TTL</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-subtle font-mono text-primary">
              <tr>
                <td className="px-4 py-2.5 font-semibold text-accent-text">A</td>
                <td className="px-4 py-2.5">app.example.com</td>
                <td className="px-4 py-2.5">&lt;YOUR_VM_PUBLIC_IP&gt;</td>
                <td className="px-4 py-2.5 text-secondary">Auto / 300s</td>
              </tr>
            </tbody>
          </table>
        </div>

        <p className="text-sm leading-relaxed text-secondary">
          SindriLab automatically checks public A and AAAA records against the
          server IP before configuring HTTPS for a new or changed domain.
          Use <span className="font-medium text-primary">Check DNS</span> to
          recheck after an update. If DNS is missing or points somewhere else,
          SindriLab shows the expected and actual IPs and asks you to confirm
          before proceeding. This lets you continue with an intentional CDN or
          proxy setup.
        </p>

        <CodeBlock
          title="Verify DNS propagation"
          subtitle="Optional public DNS check"
          code={`dig @1.1.1.1 +short app.example.com A\ndig @8.8.8.8 +short app.example.com AAAA`}
        />

        <p className="text-xs leading-relaxed text-secondary">
          If you use Cloudflare, set the record to{" "}
          <span className="font-medium text-primary">DNS only</span> (grey
          cloud) while Caddy issues the initial Let&apos;s Encrypt certificate,
          or use <span className="font-medium text-primary">Full (strict)</span>{" "}
          SSL mode once active.
        </p>
      </section>

      {/* Step 2: Automatic Let's Encrypt via Caddy */}
      <section className="space-y-3">
        <div className="flex items-center gap-2">
          <Lock className="h-4 w-4 text-success" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            2. Automatic Let&apos;s Encrypt SSL via Caddy
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-5 space-y-3">
          <div className="flex items-start gap-3">
            <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-success/15 text-success ring-1 ring-success/30">
              <Server className="h-4 w-4" />
            </div>
            <div className="min-w-0 flex-1 space-y-2 text-xs leading-relaxed text-secondary">
              <p>
                Click{" "}
                <span className="font-medium text-primary">
                  Enable Auto-HTTPS
                </span>{" "}
                in the server header once per VM. SindriLab deploys a lightweight{" "}
                <span className="font-medium text-primary">Caddy</span> reverse
                proxy container listening on ports{" "}
                <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
                  80
                </code>{" "}
                and{" "}
                <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
                  443
                </code>{" "}
                attached to the shared Docker network.
              </p>
              <p>
                Whenever you deploy or update an app with a{" "}
                <span className="font-medium text-primary">Custom Domain</span>,
                SindriLab attaches Caddy routing labels and Caddy automatically
                completes the ACME challenge with Let&apos;s Encrypt, provisions
                your TLS certificate, redirects HTTP to HTTPS, and renews the
                certificate before it expires.
              </p>
            </div>
          </div>
        </div>
      </section>

      {/* Step 3: Exposure Modes Comparison */}
      <section className="space-y-3">
        <div>
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            3. Exposure Modes Compared
          </h3>
          <p className="mt-1 text-sm text-secondary">
            Choose how your application is exposed in the{" "}
            <span className="font-medium text-primary">
              Deploy Git Application
            </span>{" "}
            modal:
          </p>
        </div>

        <div className="grid grid-cols-1 gap-4">
          {EXPOSURE_MODES.map((mode) => {
            const Icon = mode.icon;
            return (
              <div
                key={mode.name}
                className="rounded-xl border border-subtle bg-card p-4 transition hover:border-strong"
              >
                <div className="flex items-start gap-3">
                  <div
                    className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-lg ring-1 ${mode.iconClass}`}
                  >
                    <Icon className="h-4 w-4" />
                  </div>
                  <div className="min-w-0 flex-1 space-y-1.5">
                    <div className="flex flex-wrap items-center gap-2">
                      <h4 className="text-sm font-semibold text-primary">
                        {mode.name}
                      </h4>
                      <span
                        className={`rounded-full px-2 py-0.5 text-[10px] font-medium ring-1 ${mode.badgeClass}`}
                      >
                        {mode.badge}
                      </span>
                    </div>
                    <p className="font-mono text-[11px] text-accent-text">
                      {mode.config}
                    </p>
                    <p className="text-xs leading-relaxed text-secondary">
                      {mode.behavior}
                    </p>
                    <p className="text-[11px] text-muted">
                      <span className="font-medium text-secondary">
                        Best for:
                      </span>{" "}
                      {mode.bestFor}
                    </p>
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      </section>
    </div>
  );
}
