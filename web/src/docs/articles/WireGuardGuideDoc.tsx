import { useState } from "react";
import {
  AlertTriangle,
  ExternalLink,
  Info,
  Laptop,
  Monitor,
  QrCode,
  Smartphone,
  Terminal,
  type LucideIcon,
} from "lucide-react";
import { CodeBlock } from "../components/CodeBlock";

type PlatformId = "mobile" | "windows" | "macos" | "linux";

interface PlatformTab {
  id: PlatformId;
  label: string;
  subtitle: string;
  icon: LucideIcon;
}

const PLATFORMS: readonly PlatformTab[] = [
  {
    id: "mobile",
    label: "iOS & Android",
    subtitle: "QR Code",
    icon: Smartphone,
  },
  {
    id: "windows",
    label: "Windows",
    subtitle: ".conf File",
    icon: Monitor,
  },
  {
    id: "macos",
    label: "macOS",
    subtitle: "Menu Bar",
    icon: Laptop,
  },
  {
    id: "linux",
    label: "Linux",
    subtitle: "NetworkManager / CLI",
    icon: Terminal,
  },
] as const;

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

export function WireGuardGuideDoc() {
  const [activePlatform, setActivePlatform] = useState<PlatformId>("mobile");

  return (
    <div className="space-y-6">
      {/* Important Callout: 1 Device = 1 Profile */}
      <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 p-4">
        <div className="flex items-start gap-3">
          <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-amber-500/15 text-amber-400 ring-1 ring-amber-500/30">
            <AlertTriangle className="h-4 w-4" />
          </div>
          <div className="min-w-0 flex-1 space-y-1">
            <h3 className="text-sm font-semibold text-primary">
              Important: 1 Device = 1 Profile
            </h3>
            <p className="text-xs leading-relaxed text-secondary">
              Create a separate client profile (<InlineCode>+ New</InlineCode>)
              in the <InlineCode>wg-easy</InlineCode> web dashboard for each
              phone, tablet, or computer. Sharing a single configuration file
              across two active devices at the same time will cause frequent
              connection drops.
            </p>
          </div>
        </div>
      </div>

      {/* Tip Callout: Accessing wg-easy Web UI while VPN is active */}
      <div className="rounded-xl border border-sky-500/30 bg-sky-500/10 p-4">
        <div className="flex items-start gap-3">
          <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-sky-500/15 text-sky-400 ring-1 ring-sky-500/30">
            <Info className="h-4 w-4" />
          </div>
          <div className="min-w-0 flex-1 space-y-1">
            <h3 className="text-sm font-semibold text-primary">
              Tip: Accessing the Web UI while connected to VPN
            </h3>
            <p className="text-xs leading-relaxed text-secondary">
              While your WireGuard VPN tunnel is active, open the{" "}
              <InlineCode>wg-easy</InlineCode> dashboard using the internal
              tunnel address <InlineCode>http://10.8.0.1:51821</InlineCode>{" "}
              (also available as{" "}
              <span className="font-medium text-primary">VPN Internal UI</span>{" "}
              on the app card). The server&apos;s public IP is unreachable from
              inside the active tunnel due to Docker Hairpin NAT.
            </p>
          </div>
        </div>
      </div>

      {/* Platform Tabs */}
      <div className="space-y-4">
        <div
          role="tablist"
          aria-label="Select operating system"
          className="grid grid-cols-2 gap-1.5 rounded-xl border border-subtle bg-sidebar/60 p-1.5 sm:grid-cols-4"
        >
          {PLATFORMS.map((platform) => {
            const Icon = platform.icon;
            const isActive = activePlatform === platform.id;
            return (
              <button
                key={platform.id}
                type="button"
                role="tab"
                aria-selected={isActive}
                onClick={() => setActivePlatform(platform.id)}
                className={`flex items-center gap-2.5 rounded-lg px-3 py-2.5 text-left transition cursor-pointer ${
                  isActive
                    ? "bg-card text-primary shadow-xs ring-1 ring-accent/40"
                    : "text-secondary hover:bg-card-hover/60 hover:text-primary"
                }`}
              >
                <Icon
                  className={`h-4 w-4 shrink-0 ${
                    isActive ? "text-accent-text" : "text-muted"
                  }`}
                />
                <div className="min-w-0">
                  <div className="truncate text-xs font-semibold">
                    {platform.label}
                  </div>
                  <div className="truncate text-[11px] text-muted">
                    {platform.subtitle}
                  </div>
                </div>
              </button>
            );
          })}
        </div>

        {/* iOS & Android */}
        {activePlatform === "mobile" && (
          <section
            role="tabpanel"
            className="rounded-xl border border-subtle bg-card p-5 space-y-5"
          >
            <div className="flex items-start justify-between gap-3 border-b border-subtle pb-4">
              <div className="flex items-center gap-3">
                <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                  <Smartphone className="h-4 w-4" />
                </div>
                <div>
                  <h3 className="text-base font-semibold text-primary">
                    iOS &amp; Android
                  </h3>
                  <p className="text-xs text-secondary">
                    Quick setup by scanning a QR code from the{" "}
                    <span className="font-mono">wg-easy</span> dashboard
                  </p>
                </div>
              </div>
              <span className="hidden items-center gap-1 rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-[11px] font-medium text-emerald-400 ring-1 ring-emerald-500/30 sm:inline-flex">
                <QrCode className="h-3 w-3" />
                QR Code
              </span>
            </div>

            <ol className="space-y-4">
              <StepItem step={1}>
                <p>
                  Install the official{" "}
                  <span className="font-medium text-primary">WireGuard</span>{" "}
                  app from the{" "}
                  <span className="font-medium text-primary">App Store</span>{" "}
                  (iOS/iPadOS) or{" "}
                  <span className="font-medium text-primary">Google Play</span>{" "}
                  (Android).
                </p>
              </StepItem>

              <StepItem step={2}>
                <p>
                  Open your WireGuard web dashboard (accessible via the link on
                  the app card in{" "}
                  <span className="font-medium text-primary">Applications</span>
                  ), click <InlineCode>+ New</InlineCode>, and create a client
                  profile for your device (e.g., <InlineCode>iPhone</InlineCode>{" "}
                  or <InlineCode>Pixel</InlineCode>).
                </p>
              </StepItem>

              <StepItem step={3}>
                <p>
                  Click the{" "}
                  <span className="font-medium text-primary">QR Code</span> icon
                  next to the newly created client.
                </p>
              </StepItem>

              <StepItem step={4}>
                <p>
                  Open the WireGuard app on your phone, tap{" "}
                  <InlineCode>+</InlineCode> →{" "}
                  <span className="font-medium text-primary">
                    Create from QR code
                  </span>
                  , scan the code on your screen, and give the tunnel a name.
                </p>
              </StepItem>

              <StepItem step={5}>
                <p>
                  Toggle the tunnel{" "}
                  <span className="font-medium text-primary">ON</span> — all
                  traffic (including ad blocking if AdGuard Home is linked) will
                  immediately route through your server.
                </p>
              </StepItem>
            </ol>
          </section>
        )}

        {/* Windows */}
        {activePlatform === "windows" && (
          <section
            role="tabpanel"
            className="rounded-xl border border-subtle bg-card p-5 space-y-5"
          >
            <div className="flex items-center gap-3 border-b border-subtle pb-4">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <Monitor className="h-4 w-4" />
              </div>
              <div>
                <h3 className="text-base font-semibold text-primary">
                  Windows
                </h3>
                <p className="text-xs text-secondary">
                  Official WireGuard client using an exported{" "}
                  <span className="font-mono">.conf</span> file
                </p>
              </div>
            </div>

            <ol className="space-y-4">
              <StepItem step={1}>
                <p>
                  Download and install the official client from{" "}
                  <a
                    href="https://www.wireguard.com/install/"
                    target="_blank"
                    rel="noreferrer"
                    className="inline-flex items-center gap-1 font-medium text-accent-text hover:underline"
                  >
                    wireguard.com/install
                    <ExternalLink className="h-3 w-3" />
                  </a>
                  .
                </p>
              </StepItem>

              <StepItem step={2}>
                <p>
                  In the <InlineCode>wg-easy</InlineCode> web dashboard, create
                  a new client (<InlineCode>+ New</InlineCode>) and download its{" "}
                  <InlineCode>.conf</InlineCode> configuration file.
                </p>
              </StepItem>

              <StepItem step={3}>
                <p>
                  Open the WireGuard app on Windows, click{" "}
                  <span className="font-medium text-primary">
                    Import tunnel(s) from file
                  </span>
                  , and select the downloaded <InlineCode>.conf</InlineCode>{" "}
                  file.
                </p>
              </StepItem>

              <StepItem step={4}>
                <p>
                  Click{" "}
                  <span className="font-medium text-primary">Activate</span> to
                  connect.
                </p>
              </StepItem>
            </ol>
          </section>
        )}

        {/* macOS */}
        {activePlatform === "macos" && (
          <section
            role="tabpanel"
            className="rounded-xl border border-subtle bg-card p-5 space-y-5"
          >
            <div className="flex items-center gap-3 border-b border-subtle pb-4">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
                <Laptop className="h-4 w-4" />
              </div>
              <div>
                <h3 className="text-base font-semibold text-primary">macOS</h3>
                <p className="text-xs text-secondary">
                  Official Mac App Store client with quick Menu Bar toggle
                </p>
              </div>
            </div>

            <ol className="space-y-4">
              <StepItem step={1}>
                <p>
                  Install the official{" "}
                  <span className="font-medium text-primary">WireGuard</span>{" "}
                  app from the{" "}
                  <span className="font-medium text-primary">
                    Mac App Store
                  </span>
                  .
                </p>
              </StepItem>

              <StepItem step={2}>
                <p>
                  In the <InlineCode>wg-easy</InlineCode> web dashboard, create
                  a client profile for your Mac and download the{" "}
                  <InlineCode>.conf</InlineCode> file.
                </p>
              </StepItem>

              <StepItem step={3}>
                <p>
                  Open the WireGuard app, click{" "}
                  <span className="font-medium text-primary">
                    Import tunnel(s) from file
                  </span>
                  , select the <InlineCode>.conf</InlineCode> file, and allow
                  macOS to add the VPN configuration.
                </p>
              </StepItem>

              <StepItem step={4}>
                <p>
                  Toggle the VPN on or off anytime from the app window or the
                  WireGuard icon in the top Menu Bar.
                </p>
              </StepItem>
            </ol>
          </section>
        )}

        {/* Linux */}
        {activePlatform === "linux" && (
          <section role="tabpanel" className="space-y-4">
            {/* Note about Snap Store vs native NetworkManager */}
            <div className="rounded-xl border border-sky-500/30 bg-sky-500/10 p-4">
              <div className="flex items-start gap-3">
                <div className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-sky-500/15 text-sky-400 ring-1 ring-sky-500/30">
                  <Info className="h-4 w-4" />
                </div>
                <div className="min-w-0 flex-1 text-xs leading-relaxed text-secondary">
                  <span className="font-semibold text-primary">
                    Note (Ubuntu, Zorin OS, Debian, Fedora):
                  </span>{" "}
                  Avoid unofficial third-party WireGuard packages from the Snap
                  Store. Modern Linux distributions include native WireGuard
                  kernel support managed directly by{" "}
                  <span className="font-medium text-primary">
                    NetworkManager
                  </span>
                  .
                </div>
              </div>
            </div>

            {/* Method 1: NetworkManager */}
            <div className="rounded-xl border border-subtle bg-card p-5 space-y-5">
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-subtle pb-4">
                <div className="flex items-center gap-3">
                  <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-emerald-500/15 text-emerald-400 ring-1 ring-emerald-500/30">
                    <Terminal className="h-4 w-4" />
                  </div>
                  <div>
                    <h3 className="text-sm font-semibold text-primary">
                      Method 1: System NetworkManager
                    </h3>
                    <p className="text-xs text-secondary">
                      Adds a native toggle to your system tray next to Wi-Fi
                    </p>
                  </div>
                </div>
                <span className="inline-flex items-center rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-[11px] font-medium text-emerald-400 ring-1 ring-emerald-500/30">
                  Recommended
                </span>
              </div>

              <ol className="space-y-5">
                <StepItem step={1}>
                  <p>
                    Download your <InlineCode>.conf</InlineCode> file from{" "}
                    <InlineCode>wg-easy</InlineCode> and import it into
                    NetworkManager:
                  </p>
                  <CodeBlock
                    title="Import profile into NetworkManager"
                    subtitle="bash"
                    code={`nmcli connection import type wireguard file ~/Downloads/your-config.conf`}
                  />
                </StepItem>

                <StepItem step={2}>
                  <p>
                    Disable automatic connection on boot (enabled by default on
                    import):
                  </p>
                  <CodeBlock
                    title="Disable autoconnect on boot"
                    subtitle="bash"
                    code={`nmcli connection modify your-config connection.autoconnect no`}
                  />
                </StepItem>

                <StepItem step={3}>
                  <p>
                    Toggle the VPN on or off with a single click from your
                    desktop network menu (next to Wi-Fi), or via terminal:
                  </p>
                  <CodeBlock
                    title="Control tunnel from terminal"
                    subtitle="bash"
                    code={`nmcli connection up your-config
nmcli connection down your-config`}
                  />
                </StepItem>
              </ol>
            </div>

            {/* Method 2: wg-quick */}
            <div className="rounded-xl border border-subtle bg-card p-5 space-y-5">
              <div className="flex items-center gap-3 border-b border-subtle pb-4">
                <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-elevated text-accent-text ring-1 ring-subtle">
                  <Terminal className="h-4 w-4" />
                </div>
                <div>
                  <h3 className="text-sm font-semibold text-primary">
                    Method 2: CLI via <InlineCode>wg-quick</InlineCode>
                  </h3>
                  <p className="text-xs text-secondary">
                    Ideal for headless servers or manual terminal control
                  </p>
                </div>
              </div>

              <ol className="space-y-5">
                <StepItem step={1}>
                  <p>Install the official WireGuard tools:</p>
                  <CodeBlock
                    title="Install wireguard-tools"
                    subtitle="Debian / Ubuntu"
                    code={`sudo apt update && sudo apt install -y wireguard-tools`}
                  />
                </StepItem>

                <StepItem step={2}>
                  <p>Bring the tunnel up or down manually:</p>
                  <CodeBlock
                    title="Start or stop the tunnel"
                    subtitle="wg-quick"
                    code={`sudo wg-quick up ~/Downloads/your-config.conf
sudo wg-quick down ~/Downloads/your-config.conf`}
                  />
                </StepItem>
              </ol>
            </div>
          </section>
        )}
      </div>
    </div>
  );
}
