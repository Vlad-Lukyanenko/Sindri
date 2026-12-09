import type React from "react";
import {
  Activity,
  Bell,
  Globe,
  Info,
  Lock,
  Network,
  Server,
  ShieldCheck,
  UserPlus,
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
        <div className="space-y-2 text-xs leading-relaxed text-secondary sm:text-sm">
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

export function UptimeKumaDoc() {
  return (
    <div className="space-y-8">
      {/* Architectural Resilience Tip */}
      <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 p-4">
        <div className="flex items-start gap-3">
          <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-amber-500/15 text-amber-400 ring-1 ring-amber-500/30">
            <Server className="h-4 w-4" />
          </div>
          <div className="min-w-0 flex-1 space-y-1">
            <h3 className="text-sm font-semibold text-primary">
              Architectural Tip: Run Uptime Kuma on a Separate Node for External Resilience
            </h3>
            <p className="text-xs leading-relaxed text-secondary">
              Deploying Uptime Kuma on the same server as your applications is great
              for monitoring individual containers, endpoints, and SSL certificates.
              However, if your primary server loses network connectivity, runs out of
              memory, or suffers a host-level outage, an Uptime Kuma container on
              that same VM will go offline with it and cannot send alerts. For full
              resilience, add a small secondary VPS in SindriLab and install Uptime
              Kuma there to monitor your primary server externally.
            </p>
          </div>
        </div>
      </div>

      {/* 1. First Launch & Creating the Admin Account */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <UserPlus className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            1. First Launch &amp; Admin Account Setup
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-4 space-y-5 sm:p-5">
          <p className="text-xs leading-relaxed text-secondary sm:text-sm">
            Uptime Kuma runs as a single lightweight container (
            <InlineCode>louislam/uptime-kuma:latest</InlineCode>) listening on
            internal port <InlineCode>3001</InlineCode>, with all SQLite monitor
            history and settings persisted on the host in{" "}
            <InlineCode>/opt/devopstools/apps/&lt;app-name&gt;/data</InlineCode>.
          </p>

          <ol className="space-y-5">
            <StepItem step={1} title="Open the Uptime Kuma Web UI">
              <p>
                In <span className="font-medium text-primary">Applications</span>,
                click the URL on your installed{" "}
                <InlineCode>uptime-kuma</InlineCode> card:
              </p>
              <ul className="space-y-1.5">
                <li className="flex items-start gap-2">
                  <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                  <span>
                    <span className="font-medium text-primary">
                      Custom Domain (recommended):
                    </span>{" "}
                    <InlineCode>https://status.example.com</InlineCode> —
                    reverse-proxied automatically via Caddy with Let&apos;s
                    Encrypt TLS and WebSocket support, keeping host port{" "}
                    <InlineCode>3001</InlineCode> unexposed.
                  </span>
                </li>
                <li className="flex items-start gap-2">
                  <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                  <span>
                    <span className="font-medium text-primary">
                      Fallback Host Port:
                    </span>{" "}
                    <InlineCode>http://&lt;server-ip&gt;:3001</InlineCode> —
                    exposed only when no custom domain is configured.
                  </span>
                </li>
              </ul>
            </StepItem>

            <StepItem step={2} title="Create Your Administrator Account">
              <p>
                On its very first launch, Uptime Kuma presents the{" "}
                <span className="font-semibold text-primary">
                  Create your admin account
                </span>{" "}
                setup screen. Select your preferred interface language, enter an
                admin <span className="font-medium text-primary">Username</span>{" "}
                and a strong{" "}
                <span className="font-medium text-primary">Password</span>{" "}
                (confirming it in <span className="italic text-primary">Repeat Password</span>),
                and click <span className="font-semibold text-primary">Create</span>.
              </p>
              <div className="rounded-lg border border-sky-500/30 bg-sky-500/10 p-3">
                <div className="flex items-start gap-2.5">
                  <Info className="mt-0.5 h-4 w-4 shrink-0 text-sky-400" />
                  <p className="text-xs leading-relaxed text-secondary">
                    <span className="font-semibold text-primary">
                      Security Recommendation:
                    </span>{" "}
                    Complete the initial admin creation right after installing
                    the app, especially when exposed publicly. Once signed in,
                    you can enable TOTP Two-Factor Authentication under{" "}
                    <InlineCode>Settings &rarr; Security &rarr; 2FA Settings</InlineCode>.
                  </p>
                </div>
              </div>
            </StepItem>
          </ol>
        </div>
      </section>

      {/* 2. Adding HTTP(s), SSL Expiry, and TCP Port Monitors */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Activity className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            2. Configuring HTTP(s), SSL Expiry &amp; TCP Port Monitors
          </h3>
        </div>

        <p className="text-sm leading-relaxed text-secondary">
          Click <InlineCode>+ Add New Monitor</InlineCode> in the top-left corner
          of the Uptime Kuma dashboard to start tracking web endpoints, TLS
          certificates, and infrastructure ports.
        </p>

        <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
          {/* HTTP(s) + SSL Certificate Expiry Card */}
          <div className="rounded-xl border border-subtle bg-card p-4 space-y-3.5 sm:p-5">
            <div className="flex items-start justify-between gap-2 border-b border-subtle pb-3">
              <div className="flex items-center gap-2.5">
                <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-emerald-500/15 text-emerald-400 ring-1 ring-emerald-500/30">
                  <Globe className="h-4 w-4" />
                </div>
                <div>
                  <h4 className="text-sm font-semibold text-primary">
                    HTTP(s) &amp; SSL Expiry Monitor
                  </h4>
                  <p className="text-[11px] text-muted">
                    Web apps, APIs &amp; TLS certificates
                  </p>
                </div>
              </div>
              <span className="inline-flex items-center gap-1 rounded-full bg-emerald-500/15 px-2 py-0.5 text-[10px] font-medium text-emerald-400 ring-1 ring-emerald-500/30">
                <Lock className="h-2.5 w-2.5" />
                Auto-SSL Check
              </span>
            </div>

            <ul className="space-y-2 text-xs leading-relaxed text-secondary">
              <li className="flex items-start gap-2">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <span className="font-medium text-primary">Monitor Type:</span>{" "}
                  Select <InlineCode>HTTP(s)</InlineCode> (or{" "}
                  <InlineCode>HTTP(s) - Keyword</InlineCode> to assert specific
                  response text/JSON).
                </span>
              </li>
              <li className="flex items-start gap-2">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <span className="font-medium text-primary">URL:</span> Enter
                  your full HTTPS endpoint, e.g.{" "}
                  <InlineCode>https://app.example.com/health</InlineCode>.
                </span>
              </li>
              <li className="flex items-start gap-2">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <span className="font-medium text-primary">
                    Heartbeat &amp; Retries:
                  </span>{" "}
                  Set <InlineCode>Heartbeat Interval</InlineCode> to{" "}
                  <InlineCode>60</InlineCode> seconds and{" "}
                  <InlineCode>Retries</InlineCode> to <InlineCode>2</InlineCode>{" "}
                  or <InlineCode>3</InlineCode> to prevent transient false alarms.
                </span>
              </li>
              <li className="flex items-start gap-2">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-emerald-400" />
                <span>
                  <span className="font-semibold text-primary">
                    Certificate Expiry Notification:
                  </span>{" "}
                  Toggle <InlineCode>Certificate Expiry Notification</InlineCode>{" "}
                  <span className="font-medium text-primary">ON</span>. Uptime
                  Kuma inspects the TLS certificate automatically and alerts you
                  before it expires (by default at{" "}
                  <InlineCode>21</InlineCode>, <InlineCode>14</InlineCode>, and{" "}
                  <InlineCode>7</InlineCode> days remaining—customizable under{" "}
                  <InlineCode>
                    Settings &rarr; Notifications &rarr; TLS Certificate Expiry
                  </InlineCode>
                  ).
                </span>
              </li>
            </ul>
          </div>

          {/* TCP Port Monitor Card */}
          <div className="rounded-xl border border-subtle bg-card p-4 space-y-3.5 sm:p-5">
            <div className="flex items-start justify-between gap-2 border-b border-subtle pb-3">
              <div className="flex items-center gap-2.5">
                <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                  <Network className="h-4 w-4" />
                </div>
                <div>
                  <h4 className="text-sm font-semibold text-primary">
                    TCP Port Monitor
                  </h4>
                  <p className="text-[11px] text-muted">
                    SSH, databases &amp; non-HTTP daemons
                  </p>
                </div>
              </div>
              <span className="inline-flex items-center rounded-full bg-accent/15 px-2 py-0.5 text-[10px] font-medium text-accent-text ring-1 ring-accent/30">
                Socket Check
              </span>
            </div>

            <ul className="space-y-2 text-xs leading-relaxed text-secondary">
              <li className="flex items-start gap-2">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <span className="font-medium text-primary">Monitor Type:</span>{" "}
                  Select <InlineCode>TCP Port</InlineCode>.
                </span>
              </li>
              <li className="flex items-start gap-2">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <span className="font-medium text-primary">Hostname:</span>{" "}
                  Enter a public IP/domain (e.g.{" "}
                  <InlineCode>203.0.113.10</InlineCode>) to test external
                  reachability, or a Docker container name on{" "}
                  <InlineCode>devopstools-net</InlineCode> to probe an internal
                  service privately.
                </span>
              </li>
              <li className="flex items-start gap-2">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <span className="font-medium text-primary">Port:</span> Enter
                  the target TCP port—for example <InlineCode>22</InlineCode>{" "}
                  (SSH), <InlineCode>443</InlineCode> (HTTPS/TLS),{" "}
                  <InlineCode>5432</InlineCode> (PostgreSQL), or{" "}
                  <InlineCode>6379</InlineCode> (Redis).
                </span>
              </li>
              <li className="flex items-start gap-2">
                <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                <span>
                  <span className="font-medium text-primary">Use Case:</span>{" "}
                  Verifies that a daemon accepts TCP handshakes even when it does
                  not speak HTTP.
                </span>
              </li>
            </ul>
          </div>
        </div>
      </section>

      {/* 3. Connecting Telegram Notifications */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Bell className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            3. Connecting Telegram Notifications
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-4 space-y-5 sm:p-5">
          <p className="text-xs leading-relaxed text-secondary sm:text-sm">
            Receive instant downtime, recovery, and SSL expiry alerts on your
            phone or team channel by connecting a Telegram bot inside{" "}
            <InlineCode>Settings &rarr; Notifications &rarr; Telegram</InlineCode>:
          </p>

          <ol className="space-y-5">
            <StepItem step={1} title="Create a Telegram Bot via @BotFather">
              <p>
                Open Telegram, message{" "}
                <InlineCode>@BotFather</InlineCode>, and send{" "}
                <InlineCode>/newbot</InlineCode>. Follow the prompts to name your
                bot and copy the generated{" "}
                <span className="font-medium text-primary">HTTP API Bot Token</span>:
              </p>
              <CodeBlock
                title="Example BotFather HTTP API Token"
                subtitle="Telegram"
                code={`1234567890:AAHfiqksKZ8WmR2zExampleTokenString`}
              />
            </StepItem>

            <StepItem step={2} title="Send an Initial Message to Your Bot">
              <p>
                Open a direct chat with your newly created bot and press{" "}
                <span className="font-medium text-primary">Start</span> (or add
                the bot to a Telegram group/channel and post a short message like{" "}
                <InlineCode>hello</InlineCode>). Telegram only exposes the Chat
                ID via <InlineCode>getUpdates</InlineCode> after at least one
                message has been sent.
              </p>
            </StepItem>

            <StepItem
              step={3}
              title="Configure Telegram in Uptime Kuma"
            >
              <p>
                In Uptime Kuma, click your{" "}
                <span className="font-medium text-primary">profile avatar</span>{" "}
                in the top-right corner and navigate to{" "}
                <InlineCode>
                  Settings &rarr; Notifications &rarr; Setup Notification
                </InlineCode>
                :
              </p>
              <ul className="space-y-1.5">
                <li className="flex items-start gap-2">
                  <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                  <span>
                    <span className="font-medium text-primary">
                      Notification Type:
                    </span>{" "}
                    <InlineCode>Telegram</InlineCode>
                  </span>
                </li>
                <li className="flex items-start gap-2">
                  <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                  <span>
                    <span className="font-medium text-primary">
                      Friendly Name:
                    </span>{" "}
                    e.g. <InlineCode>Telegram Alerts</InlineCode>
                  </span>
                </li>
                <li className="flex items-start gap-2">
                  <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                  <span>
                    <span className="font-medium text-primary">Bot Token:</span>{" "}
                    Paste the token from <InlineCode>@BotFather</InlineCode>.
                  </span>
                </li>
                <li className="flex items-start gap-2">
                  <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-accent" />
                  <span>
                    <span className="font-medium text-primary">Chat ID:</span>{" "}
                    Click <InlineCode>Auto Get</InlineCode> to fetch your Chat ID
                    automatically from your recent message, or paste a numeric
                    Chat ID / group ID (e.g.{" "}
                    <InlineCode>-1001234567890</InlineCode>).
                  </span>
                </li>
              </ul>
            </StepItem>

            <StepItem step={4} title="Enable by Default, Test & Save">
              <p>
                Toggle <InlineCode>Default enabled</InlineCode> (and{" "}
                <InlineCode>Apply on all existing monitors</InlineCode> if you
                already created monitors) so every new monitor alerts Telegram
                automatically. Click <InlineCode>Test</InlineCode> to confirm a
                test notification arrives in Telegram, then click{" "}
                <InlineCode>Save</InlineCode>.
              </p>
            </StepItem>
          </ol>

          <div className="rounded-lg border border-subtle bg-elevated/60 p-3.5">
            <div className="flex items-start gap-2.5">
              <ShieldCheck className="mt-0.5 h-4 w-4 shrink-0 text-emerald-400" />
              <p className="text-xs leading-relaxed text-secondary">
                <span className="font-semibold text-primary">
                  Public Status Pages:
                </span>{" "}
                Once your monitors are running, click{" "}
                <InlineCode>Status Pages</InlineCode> in the top navigation bar to
                publish a clean, read-only status page (for example at{" "}
                <InlineCode>https://status.example.com/status/main</InlineCode>)
                without exposing your admin dashboard.
              </p>
            </div>
          </div>
        </div>
      </section>
    </div>
  );
}
