import type React from "react";
import {
  AlertTriangle,
  KeyRound,
  Lock,
  RefreshCw,
  Search,
  Server,
  ShieldAlert,
  SlidersHorizontal,
  Smartphone,
  UserPlus,
  Video,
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
    role: "Terminates Let's Encrypt HTTPS, proxies Matrix Client-Server API traffic, serves /.well-known/matrix/client & server discovery, and routes /livekit/* when calls are enabled.",
  },
  {
    component: "matrix-synapse",
    endpoint: "Internal port 8008",
    badge: "Private Container",
    role: "Runs matrixdotorg/synapse behind Caddy with enable_registration: false. Port 8008 is never published directly to the internet.",
  },
  {
    component: "matrix-livekit + matrix-lk-jwt",
    endpoint: "7881/tcp · 50100-50200/udp",
    badge: "Optional Calls",
    role: "Provides MatrixRTC SFU media relay and JWT token issuance for native Element X voice and video calls when enabled in Matrix Settings.",
  },
  {
    component: "Element X Client",
    endpoint: "iOS / Android / Desktop",
    badge: "E2EE Native",
    role: "Connects directly to your custom homeserver URL with end-to-end encrypted messaging, MatrixRTC calls, and device-verified recovery keys.",
  },
] as const;

export function MatrixSynapseDoc() {
  return (
    <div className="space-y-8">
      {/* 1. Overview & Centralized Management */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Server className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Overview &amp; Centralized Management
          </h3>
        </div>

        <p className="text-sm leading-relaxed text-secondary">
          SindriLab deploys a private{" "}
          <span className="font-medium text-primary">Matrix Synapse</span>{" "}
          homeserver at <InlineCode>matrix.&lt;your-domain&gt;</InlineCode>{" "}
          behind <span className="font-medium text-primary">Caddy Auto-HTTPS</span>{" "}
          for fast, encrypted messaging and calls with{" "}
          <span className="font-medium text-primary">Element X</span> mobile and
          desktop clients. Public self-registration is disabled by default (
          <InlineCode>enable_registration: false</InlineCode>), and Synapse&apos;s
          internal port <InlineCode>8008</InlineCode> is never exposed directly
          to the internet.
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
                  Invite-Only Registration Disabled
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
                <SlidersHorizontal className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <h4 className="text-sm font-semibold text-primary">
                  One-Click Matrix Settings
                </h4>
                <p className="text-xs leading-relaxed text-secondary">
                  User provisioning, directory discovery, federation privacy,
                  and LiveKit voice/video calls are all configured with one
                  click from{" "}
                  <span className="font-medium text-primary">
                    Applications &rarr; Matrix &rarr; Settings
                  </span>{" "}
                  without manual SSH edits.
                </p>
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* 2. Adding Family or Team Members */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <UserPlus className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Adding Family or Team Members
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-4 space-y-4 sm:p-5">
          <p className="text-xs leading-relaxed text-secondary sm:text-sm">
            Because the server runs in{" "}
            <span className="font-semibold text-primary">Invite-Only</span> mode
            (<InlineCode>enable_registration: false</InlineCode>), public
            sign-ups are disabled and new accounts are created from the host
            server via SSH (or via{" "}
            <span className="font-medium text-primary">
              Applications &rarr; Matrix &rarr; Settings
            </span>
            ):
          </p>

          <CodeBlock
            title="Register a new Matrix user via SSH"
            subtitle="Run on the host server"
            code={`docker exec -it matrix-synapse register_new_matrix_user -c /data/homeserver.yaml http://localhost:8008`}
          />

          <div className="space-y-2 text-xs leading-relaxed text-secondary sm:text-sm">
            <p className="font-medium text-primary">Interactive prompts:</p>
            <ul className="space-y-2">
              <li className="flex items-start gap-2.5">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <InlineCode>New user localpart</InlineCode> &mdash; the
                  username without <InlineCode>@</InlineCode> or the domain (for
                  example, <InlineCode>alice</InlineCode> creates{" "}
                  <InlineCode>@alice:matrix.&lt;your-domain&gt;</InlineCode>).
                </span>
              </li>
              <li className="flex items-start gap-2.5">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <InlineCode>Password</InlineCode> &mdash; the account password
                  (prompted twice to confirm).
                </span>
              </li>
              <li className="flex items-start gap-2.5">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <InlineCode>Make admin [no]</InlineCode> &mdash; press{" "}
                  <span className="font-medium text-primary">Enter</span> (or
                  type <InlineCode>no</InlineCode>) for regular family or team
                  members, or <InlineCode>yes</InlineCode> to grant homeserver
                  admin privileges.
                </span>
              </li>
            </ul>
          </div>
        </div>
      </section>

      {/* 3. Onboarding Family / Team Members in Element X */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Smartphone className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Onboarding Family &amp; Team Members in Element X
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
            <StepItem step={1} title="Provision Account">
              <p>
                Open{" "}
                <span className="font-medium text-primary">
                  Applications &rarr; Matrix &rarr; Settings
                </span>
                , create the new user account, and copy the generated
                credentials (username, full Matrix ID, and generated password).
              </p>
            </StepItem>

            <StepItem step={2} title="Sign In (Not Create Account)">
              <p>
                In <span className="font-medium text-primary">Element X</span>,
                tap <span className="font-semibold text-primary">Sign in</span>{" "}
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

            <StepItem step={3} title="Back Up Recovery Key">
              <p>
                Immediately save the End-to-End Encryption (E2EE){" "}
                <span className="font-semibold text-primary">Recovery Key</span>{" "}
                in a password manager before signing out or changing devices.
              </p>
              <div className="rounded-lg border border-accent/30 bg-accent/10 p-3.5">
                <div className="flex items-start gap-2.5">
                  <KeyRound className="mt-0.5 h-4 w-4 shrink-0 text-accent-text" />
                  <p className="text-xs leading-relaxed text-secondary">
                    <span className="font-semibold text-primary">
                      Important:
                    </span>{" "}
                    Without the Recovery Key (or another verified active
                    session), encrypted message history cannot be recovered if
                    you sign out, reinstall Element X, or replace your device.
                  </p>
                </div>
              </div>
            </StepItem>
          </ol>
        </div>
      </section>

      {/* 4. Discovery & Federation Privacy Controls */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <SlidersHorizontal className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Discovery &amp; Federation Privacy Controls
          </h3>
        </div>

        <p className="text-sm leading-relaxed text-secondary">
          Manage local user discovery and external federation directly from{" "}
          <span className="font-medium text-primary">
            Applications &rarr; Matrix &rarr; Settings
          </span>
          . Toggling either switch updates{" "}
          <InlineCode>/data/homeserver.yaml</InlineCode> and restarts Synapse
          automatically:
        </p>

        <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
          <div className="rounded-xl border border-subtle bg-card p-4 space-y-3 sm:p-5">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <Search className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <h4 className="text-sm font-semibold text-primary">
                  Local User Directory Search
                </h4>
                <InlineCode>search_all_users: true</InlineCode>
              </div>
            </div>
            <p className="text-xs leading-relaxed text-secondary sm:text-sm">
              Allows local users to find each other by short username without
              typing the full Matrix ID (
              <InlineCode>@username:matrix.&lt;your-domain&gt;</InlineCode>).
              Without this enabled, Synapse only returns users who already share
              a room.
            </p>
          </div>

          <div className="rounded-xl border border-subtle bg-card p-4 space-y-3 sm:p-5">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <ShieldAlert className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <h4 className="text-sm font-semibold text-primary">
                  Private Server Mode
                </h4>
                <InlineCode>federation_domain_whitelist: []</InlineCode>
              </div>
            </div>
            <p className="text-xs leading-relaxed text-secondary sm:text-sm">
              Disables external federation so invites with mistyped domains or
              missing <InlineCode>matrix.</InlineCode> subdomains (for example,{" "}
              <InlineCode>@user:example.com</InlineCode> instead of{" "}
              <InlineCode>@user:matrix.example.com</InlineCode>) do not hang for
              30 seconds trying to reach remote port{" "}
              <InlineCode>8448</InlineCode>.
            </p>
          </div>
        </div>
      </section>

      {/* 5. Voice & Video Calls (Element X / MatrixRTC + LiveKit) */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Video className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Voice &amp; Video Calls (Element X / MatrixRTC + LiveKit)
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-4 space-y-4 sm:p-5">
          <p className="text-xs leading-relaxed text-secondary sm:text-sm">
            <span className="font-medium text-primary">Element X</span> uses{" "}
            <span className="font-medium text-primary">MatrixRTC</span> (
            <InlineCode>livekit-server</InlineCode> +{" "}
            <InlineCode>lk-jwt-service</InlineCode>) rather than legacy
            peer-to-peer WebRTC. Clicking{" "}
            <span className="font-semibold text-primary">
              Enable Video Calls
            </span>{" "}
            in{" "}
            <span className="font-medium text-primary">
              Applications &rarr; Matrix &rarr; Settings
            </span>{" "}
            automates the entire server-side stack:
          </p>

          <ul className="space-y-2.5 text-xs leading-relaxed text-secondary sm:text-sm">
            <li className="flex items-start gap-2.5">
              <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
              <span>
                Enables the required Synapse experimental MSC flags (
                <InlineCode>msc3266</InlineCode>,{" "}
                <InlineCode>msc4222</InlineCode>, and{" "}
                <InlineCode>msc4140</InlineCode>) and restarts Synapse.
              </span>
            </li>
            <li className="flex items-start gap-2.5">
              <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
              <span>
                Deploys the <InlineCode>matrix-livekit</InlineCode> SFU and{" "}
                <InlineCode>matrix-lk-jwt</InlineCode> authentication service
                containers.
              </span>
            </li>
            <li className="flex items-start gap-2.5">
              <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
              <span>
                Opens the required UFW firewall ports (
                <InlineCode>7881/tcp</InlineCode> and{" "}
                <InlineCode>50100-50200/udp</InlineCode>) for WebRTC media
                traffic.
              </span>
            </li>
            <li className="flex items-start gap-2.5">
              <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
              <span>
                Configures{" "}
                <InlineCode>/.well-known/matrix/client</InlineCode> (advertising{" "}
                <InlineCode>org.matrix.msc4143.rtc_foci</InlineCode>) and{" "}
                <InlineCode>/livekit/*</InlineCode> reverse-proxy routes in
                Caddy.
              </span>
            </li>
          </ul>

          {/* Client .well-known Cache Pitfall */}
          <div className="rounded-lg border border-accent/30 bg-accent/10 p-3.5 sm:p-4">
            <div className="flex items-start gap-2.5">
              <RefreshCw className="mt-0.5 h-4 w-4 shrink-0 text-accent-text" />
              <div className="min-w-0 flex-1 space-y-1.5 text-xs leading-relaxed text-secondary">
                <p className="font-semibold text-primary">
                  Client <InlineCode>.well-known</InlineCode> Cache Pitfall
                </p>
                <p>
                  Element X caches{" "}
                  <InlineCode>.well-known/matrix/client</InlineCode>{" "}
                  aggressively. If the call button still says calls are disabled
                  after enabling LiveKit on the server, tapping{" "}
                  <span className="italic text-primary">Clear Cache</span> alone
                  may not refresh <InlineCode>.well-known</InlineCode>.
                </p>
                <p>
                  Verify your{" "}
                  <span className="font-semibold text-primary">
                    Recovery Key
                  </span>{" "}
                  is safely backed up, then{" "}
                  <span className="font-semibold text-primary">Sign out</span>{" "}
                  and <span className="font-semibold text-primary">Sign in</span>{" "}
                  again on each phone to load the updated server capabilities.
                </p>
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* 6. Web Terminal Troubleshooting Note */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <AlertTriangle className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Web Terminal Note
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-4 space-y-4 sm:p-5">
          <div className="flex items-start gap-3">
            <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
              <WifiOff className="h-4 w-4" />
            </div>
            <div className="min-w-0 flex-1 space-y-1">
              <h4 className="text-sm font-semibold text-primary">
                Web Terminal Disconnect (<InlineCode>WebSocket 1001</InlineCode>
                ) on Container Restart
              </h4>
              <p className="text-xs leading-relaxed text-secondary sm:text-sm">
                Running <InlineCode>docker restart matrix-synapse</InlineCode>{" "}
                inside SindriLab&apos;s browser terminal may disconnect the
                active WebSocket session (
                <InlineCode>status code: 1001</InlineCode>) while Docker
                finishes restarting the container in the background or your
                mobile screen sleeps.
              </p>
            </div>
          </div>

          <div className="space-y-2.5 text-xs leading-relaxed text-secondary sm:text-sm">
            <p>
              This is normal browser session behavior—the restart still
              completes on the server. Reload the terminal tab and verify that
              Synapse (and LiveKit containers, if enabled) are running:
            </p>
            <CodeBlock
              title="Verify Matrix container status"
              subtitle="Run after reloading the terminal"
              code={`docker ps`}
            />
          </div>
        </div>
      </section>
    </div>
  );
}
