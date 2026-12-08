import type React from "react";
import {
  AlertOctagon,
  AlertTriangle,
  CheckCircle2,
  EyeOff,
  Filter,
  Globe,
  Info,
  Laptop,
  Lock,
  Network,
  PauseCircle,
  ShieldCheck,
  Smartphone,
  Split,
  Wand2,
} from "lucide-react";
import { CodeBlock } from "../components/CodeBlock";

function StepItem({
  step,
  children,
}: {
  step: number;
  children: React.ReactNode;
}) {
  return (
    <li className="flex items-start gap-3">
      <span className="mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-accent/15 text-xs font-semibold text-accent-text ring-1 ring-accent/30">
        {step}
      </span>
      <div className="min-w-0 flex-1 space-y-2.5 text-sm leading-relaxed text-secondary">
        {children}
      </div>
    </li>
  );
}

function InlineCode({ children }: { children: React.ReactNode }) {
  return (
    <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-primary">
      {children}
    </code>
  );
}

const ARCHITECTURE_NODES = [
  {
    component: "sindri-vpn-net",
    address: "172.28.0.0/24",
    exposure: "Isolated Bridge",
    badgeClass: "bg-sky-500/15 text-sky-400 ring-sky-500/30",
    role: "Dedicated private Docker bridge network connecting WireGuard and AdGuard Home internally.",
  },
  {
    component: "wg-easy",
    address: "172.28.0.2",
    exposure: "UDP Tunnel Only",
    badgeClass: "bg-accent/15 text-accent-text ring-accent/30",
    role: "Terminates encrypted WireGuard client tunnels and routes peer DNS queries to 172.28.0.10.",
  },
  {
    component: "adguardhome",
    address: "172.28.0.10",
    exposure: "Zero Public DNS",
    badgeClass: "bg-emerald-500/15 text-emerald-400 ring-emerald-500/30",
    role: "Private DNS sinkhole listening on internal port 53 (never bound to 0.0.0.0 on the host).",
  },
] as const;

export function AdGuardWireGuardDoc() {
  return (
    <div className="space-y-8">
      {/* 1. Architecture Overview (Zero Public DNS Exposure) */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Network className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Architecture Overview — Zero Public DNS Exposure
          </h3>
        </div>

        <p className="text-sm leading-relaxed text-secondary">
          Inside SindriLab&apos;s bunker architecture,{" "}
          <InlineCode>wg-easy</InlineCode> (<InlineCode>172.28.0.2</InlineCode>)
          and <InlineCode>adguardhome</InlineCode> (
          <InlineCode>172.28.0.10</InlineCode>) operate together as a private
          DNS sinkhole over an isolated Docker bridge network named{" "}
          <InlineCode>sindri-vpn-net</InlineCode> (
          <InlineCode>172.28.0.0/24</InlineCode>). All client traffic and DNS
          queries are encrypted inside the WireGuard tunnel before reaching your
          VPS.
        </p>

        <div className="overflow-x-auto rounded-xl border border-subtle bg-card">
          <table className="w-full text-left text-xs">
            <thead className="border-b border-subtle bg-sidebar/50 text-[11px] uppercase tracking-wider text-muted">
              <tr>
                <th className="px-4 py-2.5 font-semibold">Component</th>
                <th className="px-4 py-2.5 font-semibold">Private Address</th>
                <th className="px-4 py-2.5 font-semibold">Exposure</th>
                <th className="px-4 py-2.5 font-semibold">Role</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-subtle text-primary">
              {ARCHITECTURE_NODES.map((node) => (
                <tr key={node.component}>
                  <td className="px-4 py-3 font-mono font-semibold text-accent-text whitespace-nowrap">
                    {node.component}
                  </td>
                  <td className="px-4 py-3 font-mono whitespace-nowrap">
                    {node.address}
                  </td>
                  <td className="px-4 py-3 whitespace-nowrap">
                    <span
                      className={`inline-flex items-center rounded-full px-2 py-0.5 text-[10px] font-medium ring-1 ${node.badgeClass}`}
                    >
                      {node.exposure}
                    </span>
                  </td>
                  <td className="px-4 py-3 text-secondary leading-relaxed">
                    {node.role}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
          <div className="rounded-xl border border-subtle bg-card p-4">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-emerald-500/15 text-emerald-400 ring-1 ring-emerald-500/30">
                <ShieldCheck className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <h4 className="text-sm font-semibold text-primary">
                  Port 53 Never Published to Host
                </h4>
                <p className="text-xs leading-relaxed text-secondary">
                  SindriLab never binds DNS port <InlineCode>53</InlineCode> to{" "}
                  <InlineCode>0.0.0.0</InlineCode> on the VPS host. This
                  eliminates port conflicts with Ubuntu/Debian&apos;s{" "}
                  <InlineCode>systemd-resolved</InlineCode> stub listener and
                  completely prevents open DNS amplification attacks from the
                  public internet.
                </p>
              </div>
            </div>
          </div>

          <div className="rounded-xl border border-subtle bg-card p-4">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <Lock className="h-4 w-4" />
              </div>
              <div className="min-w-0 flex-1 space-y-1">
                <h4 className="text-sm font-semibold text-primary">
                  End-to-End Tunnel Encryption
                </h4>
                <p className="text-xs leading-relaxed text-secondary">
                  Every DNS lookup from your devices travels inside the
                  authenticated WireGuard UDP tunnel directly to{" "}
                  <InlineCode>172.28.0.10</InlineCode>, shielding your browsing
                  metadata on public Wi-Fi, mobile carriers, and local ISPs.
                </p>
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* 2. Step 1: Complete the First-Time AdGuard Setup Wizard (Mandatory) */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Wand2 className="h-4 w-4 text-amber-400" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Step 1: Complete the First-Time AdGuard Setup Wizard (Mandatory)
          </h3>
        </div>

        {/* Critical Warning Callout */}
        <div className="rounded-xl border border-rose-500/30 bg-rose-500/10 p-4">
          <div className="flex items-start gap-3">
            <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-rose-500/15 text-rose-400 ring-1 ring-rose-500/30">
              <AlertOctagon className="h-4 w-4" />
            </div>
            <div className="min-w-0 flex-1 space-y-1">
              <h4 className="text-sm font-semibold text-primary">
                Critical: Port 53 Is Inactive Until the Setup Wizard Finishes
              </h4>
              <p className="text-xs leading-relaxed text-secondary">
                On a fresh installation, AdGuard Home only listens on temporary
                setup port <InlineCode>3000</InlineCode> and does{" "}
                <span className="font-semibold text-primary">not</span> start
                its DNS server on port <InlineCode>53</InlineCode> until the
                initial wizard is completed. Any WireGuard client configured
                with <InlineCode>DNS = 172.28.0.10</InlineCode> before setup
                finishes will appear to have &ldquo;no internet&rdquo; due to
                DNS resolution failure.
              </p>
            </div>
          </div>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-5 space-y-5">
          <p className="text-xs leading-relaxed text-secondary">
            Connect to your WireGuard VPN first (SindriLab keeps existing WireGuard
            DNS untouched during initial AdGuard installation so your active
            connection stays online), then complete the initial wizard:
          </p>

          <ol className="space-y-5">
            <StepItem step={1}>
              <p>
                While connected to WireGuard, open the temporary setup wizard in
                your browser using plain <InlineCode>http://</InlineCode> (not{" "}
                <InlineCode>https://</InlineCode>):
              </p>
              <CodeBlock
                title="First-Time Setup Wizard URL"
                subtitle="Requires active WireGuard connection"
                code={`http://172.28.0.10:3000`}
              />
            </StepItem>

            <StepItem step={2}>
              <p>
                Under{" "}
                <span className="font-medium text-primary">
                  Admin Web Interface
                </span>
                , set{" "}
                <span className="font-medium text-primary">
                  Listen interface
                </span>{" "}
                to <InlineCode>All interfaces</InlineCode> and change the port
                from <InlineCode>3000</InlineCode> to{" "}
                <InlineCode>80</InlineCode>.
              </p>
            </StepItem>

            <StepItem step={3}>
              <p>
                Under{" "}
                <span className="font-medium text-primary">DNS Server</span>,
                keep{" "}
                <span className="font-medium text-primary">
                  Listen interface
                </span>{" "}
                on <InlineCode>All interfaces</InlineCode> and verify the port
                is set to <InlineCode>53</InlineCode>.
              </p>
            </StepItem>

            <StepItem step={4}>
              <p>
                Create your administrator username and strong password, then
                finish the wizard. Afterward, port{" "}
                <InlineCode>3000</InlineCode> closes automatically—access your
                dashboard at <InlineCode>http://172.28.0.10</InlineCode> (or via
                your custom Caddy HTTPS domain if configured) and click{" "}
                <span className="font-medium text-primary">
                  Link WireGuard DNS
                </span>{" "}
                on the AdGuard Home card in SindriLab.
              </p>
              <CodeBlock
                title="Permanent AdGuard Admin Dashboard URL"
                subtitle="Private VPN address after wizard completion"
                code={`http://172.28.0.10`}
              />
            </StepItem>
          </ol>
        </div>
      </section>

      {/* 3. Step 2: WireGuard Client Configuration & Device Rules */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Smartphone className="h-4 w-4 text-sky-400" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Step 2: WireGuard Client Configuration &amp; Device Rules
          </h3>
        </div>

        {/* One Peer Per Device Rule */}
        <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 p-4">
          <div className="flex items-start gap-3">
            <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-amber-500/15 text-amber-400 ring-1 ring-amber-500/30">
              <AlertTriangle className="h-4 w-4" />
            </div>
            <div className="min-w-0 flex-1 space-y-1">
              <h4 className="text-sm font-semibold text-primary">
                One Peer Per Device Rule
              </h4>
              <p className="text-xs leading-relaxed text-secondary">
                Every device (laptop, phone, tablet) requires its own unique
                WireGuard peer profile in <InlineCode>wg-easy</InlineCode>.
                Sharing a single profile across two active devices causes
                endpoint roaming conflicts, handshake resets, and intermittent
                packet drops.
              </p>
            </div>
          </div>
        </div>

        {/* New vs. Existing Peers */}
        <div className="rounded-xl border border-subtle bg-card p-5 space-y-4">
          <h4 className="text-sm font-semibold text-primary">
            New vs. Existing WireGuard Peers
          </h4>

          <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
            <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5 space-y-1.5">
              <div className="flex items-center gap-2 text-xs font-semibold text-primary">
                <CheckCircle2 className="h-3.5 w-3.5 text-emerald-400 shrink-0" />
                New Peers (Automatic)
              </div>
              <p className="text-xs leading-relaxed text-secondary">
                Once AdGuard Home is installed, configured, and linked to
                WireGuard, every new peer created in{" "}
                <InlineCode>wg-easy</InlineCode> automatically receives{" "}
                <InlineCode>DNS = 172.28.0.10</InlineCode> in its downloadable{" "}
                <InlineCode>.conf</InlineCode> file and QR code.
              </p>
            </div>

            <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5 space-y-1.5">
              <div className="flex items-center gap-2 text-xs font-semibold text-primary">
                <Laptop className="h-3.5 w-3.5 text-accent-text shrink-0" />
                Existing Peers (Manual Update)
              </div>
              <p className="text-xs leading-relaxed text-secondary">
                Peers exported before AdGuard Home was linked retain their
                previous DNS entry. Edit the tunnel inside each client app and
                update the <InlineCode>DNS</InlineCode> line manually to{" "}
                <InlineCode>172.28.0.10</InlineCode>.
              </p>
            </div>
          </div>

          <CodeBlock
            title="WireGuard Client Profile ([Interface])"
            subtitle="Set AdGuard Home as tunnel DNS"
            code={`[Interface]
DNS = 172.28.0.10`}
          />
        </div>

        {/* Preventing Client DNS Leaks */}
        <div className="rounded-xl border border-subtle bg-card p-5 space-y-4">
          <div className="space-y-1">
            <div className="flex items-center gap-2">
              <EyeOff className="h-4 w-4 text-accent-text" />
              <h4 className="text-sm font-semibold text-primary">
                Preventing Client DNS Leaks
              </h4>
            </div>
            <p className="text-xs leading-relaxed text-secondary">
              Modern mobile OSes and desktop browsers sometimes send encrypted
              DNS queries directly to external resolvers, bypassing your
              WireGuard tunnel&apos;s DNS setting and skipping AdGuard filtering:
            </p>
          </div>

          <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
            <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5 space-y-1.5">
              <div className="flex items-center gap-2 text-xs font-semibold text-primary">
                <Smartphone className="h-3.5 w-3.5 text-sky-400 shrink-0" />
                Android Private DNS
              </div>
              <p className="text-xs leading-relaxed text-secondary">
                Navigate to{" "}
                <span className="font-medium text-primary">
                  Settings &rarr; Connections &rarr; More connection settings
                  &rarr; Private DNS
                </span>{" "}
                (or{" "}
                <span className="font-medium text-primary">
                  Network &amp; internet &rarr; Private DNS
                </span>
                ) and set it to{" "}
                <span className="font-semibold text-primary">Automatic</span>{" "}
                (or <span className="font-semibold text-primary">Off</span>).
                Disable hardcoded hostnames such as{" "}
                <InlineCode>dns.google</InlineCode>.
              </p>
            </div>

            <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5 space-y-1.5">
              <div className="flex items-center gap-2 text-xs font-semibold text-primary">
                <Globe className="h-3.5 w-3.5 text-amber-400 shrink-0" />
                Browsers (Chrome / Brave / Edge)
              </div>
              <p className="text-xs leading-relaxed text-secondary">
                Open your browser&apos;s{" "}
                <span className="font-medium text-primary">
                  Privacy and security &rarr; Security
                </span>{" "}
                settings and disable{" "}
                <span className="font-semibold text-primary">
                  Use Secure DNS (DNS-over-HTTPS)
                </span>{" "}
                so the browser honors your OS WireGuard tunnel DNS instead of
                bypassing <InlineCode>172.28.0.10</InlineCode>.
              </p>
            </div>
          </div>
        </div>
      </section>

      {/* 4. Step 3: How to Pause or Bypass Ad Blocking Without Breaking VPN */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <PauseCircle className="h-4 w-4 text-emerald-400" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Step 3: How to Pause or Bypass Ad Blocking Without Breaking VPN
          </h3>
        </div>

        {/* Warning Callout */}
        <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 p-4">
          <div className="flex items-start gap-3">
            <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-amber-500/15 text-amber-400 ring-1 ring-amber-500/30">
              <AlertTriangle className="h-4 w-4" />
            </div>
            <div className="min-w-0 flex-1 space-y-1">
              <h4 className="text-sm font-semibold text-primary">
                Warning: Do Not Stop the <InlineCode>adguardhome</InlineCode>{" "}
                Container
              </h4>
              <p className="text-xs leading-relaxed text-secondary">
                Never stop the <InlineCode>adguardhome</InlineCode> container
                while WireGuard clients point to{" "}
                <InlineCode>172.28.0.10</InlineCode>, or DNS resolution will
                immediately fail across all connected devices. Use one of the
                safe methods below instead.
              </p>
            </div>
          </div>
        </div>

        <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
          {/* Global Temporary Pause */}
          <div className="rounded-xl border border-subtle bg-card p-5 space-y-3">
            <div className="flex items-center justify-between gap-2">
              <h4 className="text-sm font-semibold text-primary">
                Option A: Global Temporary Pause
              </h4>
              <span className="rounded-full bg-emerald-500/15 px-2 py-0.5 text-[10px] font-medium text-emerald-400 ring-1 ring-emerald-500/30">
                Recommended
              </span>
            </div>
            <p className="text-xs leading-relaxed text-secondary">
              Open <InlineCode>http://172.28.0.10</InlineCode> while connected
              to VPN and click{" "}
              <span className="font-semibold text-primary">
                Disable protection
              </span>{" "}
              in the top-left corner (choose{" "}
              <span className="font-medium text-primary">
                30s, 1m, 10m, 1h
              </span>
              , or until manually re-enabled). AdGuard continues answering DNS
              queries normally without applying blocklists.
            </p>
          </div>

          {/* Single-Device Bypass */}
          <div className="rounded-xl border border-subtle bg-card p-5 space-y-3">
            <div className="flex items-center justify-between gap-2">
              <h4 className="text-sm font-semibold text-primary">
                Option B: Single-Device Bypass
              </h4>
              <span className="rounded-full bg-sky-500/15 px-2 py-0.5 text-[10px] font-medium text-sky-400 ring-1 ring-sky-500/30">
                Per Client
              </span>
            </div>
            <p className="text-xs leading-relaxed text-secondary">
              To keep VPN routing active on one specific device while bypassing
              AdGuard filtering permanently or for testing, edit that
              device&apos;s WireGuard profile and change{" "}
              <InlineCode>DNS = 172.28.0.10</InlineCode> to{" "}
              <InlineCode>DNS = 1.1.1.1</InlineCode>:
            </p>
            <CodeBlock
              title="Single-Device DNS Bypass"
              subtitle="WireGuard [Interface]"
              code={`DNS = 1.1.1.1`}
            />
          </div>
        </div>
      </section>

      {/* 5. Step 4: Optional Split-Tunnel Mode (Ad Blocking Only, Local IP) */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Split className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Step 4: Optional Split-Tunnel Mode (Ad Blocking Only, Local IP)
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-5 space-y-4">
          <p className="text-sm leading-relaxed text-secondary">
            By default, <InlineCode>wg-easy</InlineCode> configures{" "}
            <InlineCode>AllowedIPs = 0.0.0.0/0, ::/0</InlineCode> (full tunnel),
            routing all internet traffic through your VPS. If you want
            system-wide AdGuard ad/tracker blocking everywhere (for example on
            mobile data) <span className="font-medium text-primary">without</span>{" "}
            routing general downloads, streaming, or web traffic through the
            VPS, create or edit a peer profile with{" "}
            <InlineCode>DNS = 172.28.0.10</InlineCode> and restrict{" "}
            <InlineCode>AllowedIPs</InlineCode> strictly to AdGuard&apos;s
            private IP:
          </p>

          <CodeBlock
            title="Split-Tunnel WireGuard Configuration"
            subtitle="DNS-only tunnel via AdGuard Home"
            code={`[Peer]
AllowedIPs = 172.28.0.10/32`}
          />

          <div className="rounded-lg border border-sky-500/30 bg-sky-500/10 p-3.5">
            <div className="flex items-start gap-2.5">
              <Info className="mt-0.5 h-4 w-4 shrink-0 text-sky-400" />
              <p className="text-xs leading-relaxed text-secondary">
                <span className="font-semibold text-primary">Trade-off:</span>{" "}
                In split-tunnel mode, only DNS queries travel through the
                encrypted WireGuard tunnel to{" "}
                <InlineCode>172.28.0.10</InlineCode>. Normal HTTP/HTTPS and app
                traffic exits directly via your local Wi-Fi or mobile ISP IP—preserving
                direct LAN access, local geo-location, and full ISP speeds while
                reducing VPS bandwidth usage to near zero, at the cost of not
                masking your public IP address on visited websites.
              </p>
            </div>
          </div>
        </div>
      </section>

      {/* 6. Step 5: Recommended Upstream DNS & Blocklists */}
      <section className="space-y-4">
        <div className="flex items-center gap-2">
          <Filter className="h-4 w-4 text-emerald-400" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Step 5: Recommended Upstream DNS &amp; Blocklists
          </h3>
        </div>

        {/* Encrypted Upstream DNS */}
        <div className="rounded-xl border border-subtle bg-card p-5 space-y-4">
          <div className="space-y-1">
            <h4 className="text-sm font-semibold text-primary">
              1. Encrypted Upstream &amp; Bootstrap Resolvers
            </h4>
            <p className="text-xs leading-relaxed text-secondary">
              In AdGuard Home, open{" "}
              <span className="font-medium text-primary">
                Settings &rarr; DNS settings
              </span>{" "}
              and replace plain UDP upstream resolvers with DNS-over-HTTPS
              (DoH) or DNS-over-QUIC (DoQ) endpoints so upstream queries leaving
              your VPS are also encrypted:
            </p>
          </div>

          <CodeBlock
            title="Upstream DNS servers"
            subtitle="Settings → DNS settings (one per line)"
            code={`https://dns.cloudflare.com/dns-query
quic://dns.cloudflare.com
https://dns.quad9.net/dns-query`}
          />

          <CodeBlock
            title="Bootstrap DNS servers"
            subtitle="Used once to resolve DoH / DoQ hostnames"
            code={`1.1.1.1
9.9.9.9`}
          />
        </div>

        {/* Recommended Blocklists */}
        <div className="rounded-xl border border-subtle bg-card p-5 space-y-4">
          <div className="space-y-1">
            <h4 className="text-sm font-semibold text-primary">
              2. Balanced, Low-False-Positive Blocklists
            </h4>
            <p className="text-xs leading-relaxed text-secondary">
              Navigate to{" "}
              <span className="font-medium text-primary">
                Filters &rarr; DNS blocklists
              </span>
              . Avoid stacking dozens of overlapping lists, which increases RAM
              usage and breaks legitimate apps. Combine the default base filter
              with <span className="font-medium text-primary">one</span>{" "}
              curated comprehensive list:
            </p>
          </div>

          <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
            <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5 space-y-1.5">
              <div className="flex items-center justify-between gap-2">
                <span className="text-xs font-semibold text-primary">
                  AdGuard DNS filter
                </span>
                <span className="rounded-full bg-emerald-500/15 px-2 py-0.5 text-[10px] font-medium text-emerald-400 ring-1 ring-emerald-500/30">
                  Enabled by Default
                </span>
              </div>
              <p className="text-xs leading-relaxed text-secondary">
                Maintained directly by AdGuard. Provides reliable baseline ad
                and tracker blocking across mobile apps and desktop websites.
              </p>
            </div>

            <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5 space-y-1.5">
              <div className="flex items-center justify-between gap-2">
                <span className="text-xs font-semibold text-primary">
                  HaGeZi&apos;s Multi PRO or OISD Big
                </span>
                <span className="rounded-full bg-accent/15 px-2 py-0.5 text-[10px] font-medium text-accent-text ring-1 ring-accent/30">
                  Recommended Add-On
                </span>
              </div>
              <p className="text-xs leading-relaxed text-secondary">
                Available directly under{" "}
                <span className="font-medium text-primary">
                  Add blocklist &rarr; Choose from the list
                </span>
                , or add one via custom URL below for broad telemetry, malware,
                and ad protection with minimal false positives.
              </p>
            </div>
          </div>

          <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
            <CodeBlock
              title="HaGeZi's Multi PRO"
              subtitle="Adblock syntax URL"
              code={`https://cdn.jsdelivr.net/gh/hagezi/dns-blocklists@latest/adblock/pro.txt`}
            />
            <CodeBlock
              title="OISD Big"
              subtitle="Adblock syntax URL"
              code={`https://big.oisd.nl`}
            />
          </div>
        </div>
      </section>
    </div>
  );
}
