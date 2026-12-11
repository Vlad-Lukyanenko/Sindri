import { KeyRound, ShieldCheck, Network, TerminalSquare, Server } from "lucide-react";
import { CodeBlock } from "../components/CodeBlock";

const REQUIRED_PORTS = [
  {
    port: "22 / TCP",
    service: "SSH Control Plane",
    required: "Required",
    badgeClass: "bg-accent/15 text-accent-text ring-accent/30",
    details:
      "All SindriLab operations (Docker, metrics, deployments, live logs, and terminal) run agentlessly over SSH. Custom SSH ports are supported.",
  },
  {
    port: "80 / TCP",
    service: "HTTP & ACME Challenge",
    required: "Auto-HTTPS",
    badgeClass: "bg-emerald-500/15 text-emerald-400 ring-emerald-500/30",
    details:
      "Used by Caddy for Let's Encrypt HTTP-01 domain verification and automatic HTTP → HTTPS redirects.",
  },
  {
    port: "443 / TCP",
    service: "HTTPS (TLS)",
    required: "Auto-HTTPS",
    badgeClass: "bg-emerald-500/15 text-emerald-400 ring-emerald-500/30",
    details:
      "Serves encrypted HTTPS traffic for all applications configured with a Custom Domain via Caddy.",
  },
] as const;

export function SshSetupDoc() {
  return (
    <div className="space-y-8">
      {/* Supported platforms */}
      <section className="space-y-3">
        <div className="flex items-center gap-2">
          <Server className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Supported Platforms &amp; Requirements
          </h3>
        </div>
        <div className="space-y-2 rounded-xl border border-accent/30 bg-accent/10 p-5 text-xs leading-relaxed text-secondary">
          <ul className="list-disc space-y-1 pl-4">
            <li>
              <span className="font-medium text-primary">Operating system:</span> Ubuntu 22.04 LTS,
              24.04 LTS, or Debian 12 / 13. Other Ubuntu versions and Debian-based distributions are{" "}
              <span className="font-medium text-warning">untested</span>: setup is allowed but not
              guaranteed.
            </li>
            <li>
              <span className="font-medium text-primary">Architecture:</span> x86_64 or ARM64.
            </li>
            <li>
              <span className="font-medium text-primary">Access:</span> SSH key authentication as{" "}
              <code className="font-mono text-primary">root</code> or a user with passwordless{" "}
              <code className="font-mono text-primary">sudo</code>.
            </li>
            <li>
              <span className="font-medium text-danger">Not supported:</span> Windows and non-Debian
              Linux families (RHEL, CentOS, Fedora, Alpine, Arch, etc.). Base Setup is blocked on them
              because it relies on <code className="font-mono text-primary">apt</code>,{" "}
              <code className="font-mono text-primary">systemd</code>,{" "}
              <code className="font-mono text-primary">ufw</code> and{" "}
              <code className="font-mono text-primary">fail2ban</code>.
            </li>
          </ul>
        </div>
      </section>
      {/* Step 1: Generate ed25519 key */}
      <section className="space-y-3">
        <div className="flex items-center gap-2">
          <KeyRound className="h-4 w-4 text-accent-text" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            1. Generate an SSH Key (ed25519)
          </h3>
        </div>
        <p className="text-sm leading-relaxed text-secondary">
          SindriLab connects to your Ubuntu servers using SSH key authentication and encrypts private keys at rest. Generate a dedicated{" "}
          <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-primary">
            ed25519
          </code>{" "}
          key pair on your local machine:
        </p>

        <CodeBlock
          title="Terminal"
          subtitle="Generate ed25519 key pair"
          code={`ssh-keygen -t ed25519 -C "sindri-deploy" -f ~/.ssh/sindri_ed25519`}
        />

        <p className="text-xs leading-relaxed text-secondary">
          This creates a private key (<code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">~/.ssh/sindri_ed25519</code>) to paste or upload into the <span className="font-medium text-primary">Add Server</span> modal, and a public key (<code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">~/.ssh/sindri_ed25519.pub</code>) to place on your VM.
        </p>
      </section>

      {/* Step 2: Authorize public key on the VM */}
      <section className="space-y-3">
        <div className="flex items-center gap-2">
          <TerminalSquare className="h-4 w-4 text-sky-400" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            2. Add Public Key to Target Server
          </h3>
        </div>
        <p className="text-sm leading-relaxed text-secondary">
          Copy the public key to the target user&apos;s{" "}
          <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-primary">
            ~/.ssh/authorized_keys
          </code>{" "}
          file. Use <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-primary">ssh-copy-id</code> or append it manually:
        </p>

        <CodeBlock
          title="Option A — ssh-copy-id"
          subtitle="Fastest method"
          code={`ssh-copy-id -i ~/.ssh/sindri_ed25519.pub ubuntu@YOUR_SERVER_IP`}
        />

        <CodeBlock
          title="Option B — Manual install on VM"
          subtitle="Run on the target server"
          code={`mkdir -p ~/.ssh && chmod 700 ~/.ssh
echo "ssh-ed25519 AAAA... sindri-deploy" >> ~/.ssh/authorized_keys
chmod 600 ~/.ssh/authorized_keys`}
        />
      </section>

      {/* Step 3: Sudo requirements */}
      <section className="space-y-3">
        <div className="flex items-center gap-2">
          <ShieldCheck className="h-4 w-4 text-emerald-400" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            3. User &amp; Passwordless Sudo Requirements
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-5 space-y-3">
          <p className="text-xs leading-relaxed text-secondary">
            You can connect as <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">root</code> or a non-root user (such as <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">ubuntu</code> or <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">debian</code>). Because SindriLab executes non-interactive SSH scripts to install Docker, configure Server Hardening (UFW, Fail2Ban, Swap), and manage <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">/opt/devopstools</code>, a non-root user must have <span className="font-medium text-primary">passwordless sudo</span>:
          </p>

          <CodeBlock
            title="/etc/sudoers.d/sindri"
            subtitle="Run as root on the target VM"
            code={`echo "ubuntu ALL=(ALL) NOPASSWD:ALL" | sudo tee /etc/sudoers.d/sindri
sudo chmod 440 /etc/sudoers.d/sindri`}
          />

          <p className="text-xs leading-relaxed text-secondary">
            Replace <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">ubuntu</code> with your SSH username. Verify it works without prompting by running <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">sudo -n true</code>.
          </p>
        </div>
      </section>

      {/* Step 4: Network Ports */}
      <section className="space-y-3">
        <div className="flex items-center gap-2">
          <Network className="h-4 w-4 text-amber-400" />
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            4. Ports Used by SindriLab
          </h3>
        </div>
        <p className="text-sm leading-relaxed text-secondary">
          Ensure your cloud firewall (Security Group) allows these inbound ports. SindriLab <span className="font-medium text-primary">never</span> exposes Docker TCP port <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-primary">2375</code>.
        </p>

        <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
          {REQUIRED_PORTS.map((item) => (
            <div
              key={item.port}
              className="rounded-xl border border-subtle bg-card p-4 transition hover:border-strong"
            >
              <div className="flex items-center justify-between gap-2">
                <span className="font-mono text-sm font-semibold text-primary">
                  {item.port}
                </span>
                <span
                  className={`rounded-full px-2 py-0.5 text-[10px] font-medium ring-1 ${item.badgeClass}`}
                >
                  {item.required}
                </span>
              </div>
              <p className="mt-1 text-xs font-medium text-primary">
                {item.service}
              </p>
              <p className="mt-1.5 text-xs leading-relaxed text-secondary">
                {item.details}
              </p>
            </div>
          ))}
        </div>
      </section>
    </div>
  );
}
