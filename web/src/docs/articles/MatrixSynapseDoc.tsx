import type React from "react";
import {
  AlertTriangle,
  KeyRound,
  Lock,
  MessageCircle,
  Search,
  Server,
  ShieldAlert,
  Smartphone,
  Users,
  WifiOff,
} from "lucide-react";
import { CodeBlock } from "../components/CodeBlock";

function StepItem({
  step,
  title,
  children,
}: {
  step: number;
  title: string;
  children: React.ReactNode;
}) {
  return (
    <li className="flex items-start gap-3">
      <span className="mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-accent/15 text-xs font-semibold text-accent-text ring-1 ring-accent/30">
        {step}
      </span>
      <div className="min-w-0 flex-1 space-y-2 text-sm leading-relaxed text-secondary">
        <h4 className="text-sm font-semibold text-primary">{title}</h4>
        <div className="space-y-2.5 text-xs leading-relaxed text-secondary sm:text-sm">
          {children}
        </div>
      </div>
    </li>
  );
}

function InlineCode({ children }: { children: React.ReactNode }) {
  return (
    <code className="break-all rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-primary sm:break-normal">
      {children}
    </code>
  );
}

const ARCHITECTURE_ITEMS = [
  {
    component: "Caddy Auto-HTTPS",
    endpoint: "https://matrix.<your-domain>",
    badge: "Public TLS",
    role: "Terminates Let's Encrypt HTTPS, proxies Matrix Client-Server API traffic, and serves /.well-known/matrix/client & server discovery.",
  },
  {
    component: "matrix-synapse",
    endpoint: "Internal port 8008",
    badge: "Private Container",
    role: "Runs matrixdotorg/synapse behind Caddy with enable_registration: false. Port 8008 is never published directly to the internet.",
  },
  {
    component: "Element X Client",
    endpoint: "iOS / Android / Desktop",
    badge: "E2EE Native",
    role: "Connects directly to your custom homeserver URL with end-to-end encrypted messaging and device-verified recovery keys.",
  },
] as const;

export function MatrixSynapseDoc() {
  return (
    <div className="space-y-8">
      {/* 1. Overview & Private Server Model */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Server className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Overview &amp; Private Server Model
          </h3>
        </div>

        <p className="text-sm leading-relaxed text-secondary">
          SindriLab deploys a private{" "}
          <span className="font-medium text-primary">Matrix Synapse</span>{" "}
          homeserver at <InlineCode>matrix.&lt;your-domain&gt;</InlineCode>{" "}
          behind <span className="font-medium text-primary">Caddy Auto-HTTPS</span>{" "}
          for fast, encrypted messaging with{" "}
          <span className="font-medium text-primary">Element X</span> mobile and
          desktop clients. Caddy handles automatic Let&apos;s Encrypt TLS
          certificates and serves the required{" "}
          <InlineCode>/.well-known/matrix/client</InlineCode> discovery endpoint
          while keeping Synapse&apos;s internal port{" "}
          <InlineCode>8008</InlineCode> unexposed.
        </p>

        <div className="overflow-x-auto rounded-xl border border-subtle bg-card">
          <table className="w-full text-left text-xs">
            <thead className="border-b border-subtle bg-sidebar/50 text-[11px] uppercase tracking-wider text-muted">
              <tr>
                <th className="px-4 py-2.5 font-semibold">Component</th>
                <th className="px-4 py-2.5 font-semibold">Endpoint</th>
                <th className="px-4 py-2.5 font-semibold">Mode</th>
                <th className="px-4 py-2.5 font-semibold">Role</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-subtle text-primary">
              {ARCHITECTURE_ITEMS.map((item) => (
                <tr key={item.component}>
                  <td className="px-4 py-3 font-mono font-semibold text-accent-text whitespace-nowrap">
                    {item.component}
                  </td>
                  <td className="px-4 py-3 font-mono whitespace-nowrap">
                    {item.endpoint}
                  </td>
                  <td className="px-4 py-3 whitespace-nowrap">
                    <span className="inline-flex items-center rounded-full bg-accent/15 px-2 py-0.5 text-[10px] font-medium text-accent-text ring-1 ring-accent/30">
                      {item.badge}
                    </span>
                  </td>
                  <td className="min-w-[220px] px-4 py-3 leading-relaxed text-secondary">
                    {item.role}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
          <div className="rounded-xl border border-subtle bg-card p-4">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <Lock className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <h4 className="text-sm font-semibold text-primary">
                  Invite-Only Registration Disabled by Default
                </h4>
                <p className="text-xs leading-relaxed text-secondary">
                  Public self-registration is strictly disabled (
                  <InlineCode>enable_registration: false</InlineCode>) so
                  external strangers or bots cannot sign up on your VPS.
                </p>
              </div>
            </div>
          </div>

          <div className="rounded-xl border border-subtle bg-card p-4">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-elevated text-accent-text ring-1 ring-subtle">
                <Users className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <h4 className="text-sm font-semibold text-primary">
                  Admin-Provisioned Accounts
                </h4>
                <p className="text-xs leading-relaxed text-secondary">
                  All family or team accounts are provisioned by the server
                  administrator via the Matrix card&apos;s{" "}
                  <span className="font-medium text-primary">Users</span> modal
                  in SindriLab.
                </p>
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* 2. Client Onboarding Guide (Element X) */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Smartphone className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Client Onboarding Guide (Element X)
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-4 space-y-5 sm:p-5">
          <p className="text-xs leading-relaxed text-secondary sm:text-sm">
            Follow these steps to onboard each family member or teammate onto
            your private homeserver using{" "}
            <span className="font-medium text-primary">Element X</span> (iOS,
            Android, or desktop):
          </p>

          <ol className="space-y-5">
            <StepItem step={1} title="Step 1 — Provision User">
              <p>
                Open SindriLab, navigate to{" "}
                <span className="font-medium text-primary">
                  Applications &rarr; Matrix &rarr; Users
                </span>
                , create the new user account, and copy the generated
                credentials (username, full Matrix ID, and temporary or
                generated password).
              </p>
            </StepItem>

            <StepItem step={2} title="Step 2 — Custom Homeserver Login">
              <p>
                Open <span className="font-medium text-primary">Element X</span>{" "}
                and tap <span className="font-semibold text-primary">Sign in</span>{" "}
                (do <span className="font-semibold text-primary">not</span> tap{" "}
                <span className="italic text-primary">Create account</span>,
                because public registration is disabled).
              </p>
              <p>
                Tap{" "}
                <span className="font-medium text-primary">
                  Change account provider
                </span>
                , enter your full Matrix subdomain (not the root domain), and
                sign in with the credentials from Step 1:
              </p>
              <CodeBlock
                title="Element X Account Provider"
                subtitle="Use the matrix. subdomain, not the root domain"
                code={`matrix.<your-domain>`}
              />
            </StepItem>

            <StepItem step={3} title="Step 3 — Save Recovery Key">
              <p>
                Immediately save the End-to-End Encryption (E2EE){" "}
                <span className="font-semibold text-primary">Recovery Key</span>{" "}
                in a password manager upon first sign-in.
              </p>
              <div className="rounded-lg border border-accent/30 bg-accent/10 p-3.5">
                <div className="flex items-start gap-2.5">
                  <KeyRound className="mt-0.5 h-4 w-4 shrink-0 text-accent-text" />
                  <p className="text-xs leading-relaxed text-secondary">
                    <span className="font-semibold text-primary">
                      Important:
                    </span>{" "}
                    Without the Recovery Key (or another verified active
                    session), encrypted message history cannot be decrypted if
                    Element X is reinstalled or the device is replaced.
                  </p>
                </div>
              </div>
            </StepItem>
          </ol>
        </div>
      </section>

      {/* 3. Known Pitfalls & Troubleshooting */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <AlertTriangle className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Known Pitfalls &amp; Troubleshooting
          </h3>
        </div>

        <p className="text-sm leading-relaxed text-secondary">
          Common operational issues encountered when running a private
          family/team Synapse server behind Caddy, along with their exact fixes:
        </p>

        <div className="space-y-4">
          {/* Pitfall 1 */}
          <div className="rounded-xl border border-subtle bg-card p-4 space-y-4 sm:p-5">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <Search className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="rounded-full bg-elevated px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wider text-muted ring-1 ring-subtle">
                    Pitfall 1
                  </span>
                  <h4 className="text-sm font-semibold text-primary">
                    &ldquo;No results&rdquo; When Searching for Users
                  </h4>
                </div>
              </div>
            </div>

            <div className="space-y-3 text-xs leading-relaxed text-secondary sm:text-sm">
              <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5">
                <p>
                  <span className="font-semibold text-primary">Cause:</span> By
                  default, Synapse only searches users who already share a room,
                  and Element X requires the leading{" "}
                  <InlineCode>@</InlineCode> and full domain (
                  <InlineCode>@username:matrix.&lt;your-domain&gt;</InlineCode>)
                  to trigger a direct invite.
                </p>
              </div>

              <div className="space-y-2.5">
                <p>
                  <span className="font-semibold text-primary">Fix:</span>{" "}
                  Either enter the complete Matrix ID including{" "}
                  <InlineCode>@</InlineCode> and tap{" "}
                  <span className="font-medium text-primary">Invite</span> in
                  the top-right corner, or enable global local directory search
                  in <InlineCode>/data/homeserver.yaml</InlineCode> and restart
                  the container:
                </p>
                <CodeBlock
                  title="/data/homeserver.yaml"
                  subtitle="Enable local user directory search"
                  code={`user_directory:
  enabled: true
  search_all_users: true`}
                />
              </div>
            </div>
          </div>

          {/* Pitfall 2 */}
          <div className="rounded-xl border border-subtle bg-card p-4 space-y-4 sm:p-5">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <ShieldAlert className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="rounded-full bg-elevated px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wider text-muted ring-1 ring-subtle">
                    Pitfall 2
                  </span>
                  <h4 className="text-sm font-semibold text-primary">
                    Hanging Invites &amp; Federation Timeouts (Port{" "}
                    <InlineCode>8448</InlineCode>)
                  </h4>
                </div>
              </div>
            </div>

            <div className="space-y-3 text-xs leading-relaxed text-secondary sm:text-sm">
              <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5">
                <p>
                  <span className="font-semibold text-primary">Cause:</span>{" "}
                  Sending an invite with a mistyped domain or omitting the{" "}
                  <InlineCode>matrix.</InlineCode> subdomain (for example,{" "}
                  <InlineCode>@user:sindrilab.com</InlineCode> instead of{" "}
                  <InlineCode>@user:matrix.sindrilab.com</InlineCode>) causes
                  Synapse to treat the target as a remote federated server and
                  repeatedly time out trying to reach port{" "}
                  <InlineCode>8448</InlineCode>.
                </p>
              </div>

              <div className="space-y-2.5">
                <p>
                  <span className="font-semibold text-primary">Fix:</span> Lock
                  a private family/team server to local-only delivery by
                  disabling external federation in{" "}
                  <InlineCode>/data/homeserver.yaml</InlineCode> and restarting
                  the container:
                </p>
                <CodeBlock
                  title="/data/homeserver.yaml"
                  subtitle="Disable external federation (local-only mode)"
                  code={`federation_domain_whitelist: []`}
                />
              </div>
            </div>
          </div>

          {/* Pitfall 3 */}
          <div className="rounded-xl border border-subtle bg-card p-4 space-y-4 sm:p-5">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <WifiOff className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="rounded-full bg-elevated px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wider text-muted ring-1 ring-subtle">
                    Pitfall 3
                  </span>
                  <h4 className="text-sm font-semibold text-primary">
                    Web Terminal Disconnect (<InlineCode>WebSocket 1001</InlineCode>)
                    on Container Restart
                  </h4>
                </div>
              </div>
            </div>

            <div className="space-y-3 text-xs leading-relaxed text-secondary sm:text-sm">
              <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5">
                <p>
                  <span className="font-semibold text-primary">Cause:</span>{" "}
                  Running <InlineCode>docker restart matrix-synapse</InlineCode>{" "}
                  inside SindriLab&apos;s browser terminal may close the active
                  WebSocket connection (<InlineCode>status code: 1001</InlineCode>
                  ) while the container cycles or your mobile screen sleeps.
                </p>
              </div>

              <div className="space-y-2.5">
                <p>
                  <span className="font-semibold text-primary">Fix:</span> This
                  is normal browser session behavior—the background Docker
                  command still completes on the server. Reload the terminal tab
                  and verify the container status:
                </p>
                <CodeBlock
                  title="Verify Synapse container status"
                  subtitle="Run after reloading the terminal"
                  code={`docker ps`}
                />
              </div>
            </div>
          </div>
        </div>

        {/* Summary Tip */}
        <div className="rounded-xl border border-accent/30 bg-accent/10 p-4">
          <div className="flex items-start gap-3">
            <div className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
              <MessageCircle className="h-4 w-4" />
            </div>
            <div className="min-w-0 flex-1 space-y-1 text-xs leading-relaxed text-secondary">
              <p className="font-semibold text-primary">
                Applying <InlineCode>homeserver.yaml</InlineCode> Changes
              </p>
              <p>
                After editing <InlineCode>/data/homeserver.yaml</InlineCode>,
                restart Synapse so the updated directory or federation settings
                take effect:
              </p>
              <div className="pt-1">
                <CodeBlock
                  title="Restart Matrix Synapse"
                  subtitle="SSH or SindriLab Web Terminal"
                  code={`docker restart matrix-synapse`}
                />
              </div>
            </div>
          </div>
        </div>
      </section>
    </div>
  );
}
