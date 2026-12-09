import { CodeBlock } from "../components/CodeBlock";

export function OpenClawDoc() {
  const section = "space-y-3";
  const heading = "text-base font-semibold text-primary";
  const link = "text-accent-text underline underline-offset-2";
  return (
    <article className="space-y-7 text-sm leading-relaxed text-secondary">
      <section className={section}>
        <h2 className={heading}>Install and connect a model</h2>
        <p>
          In <strong className="text-primary">Applications → Install App → OpenClaw</strong>, choose
          OpenRouter, OpenAI, Anthropic, Google Gemini, DeepSeek, or a custom OpenAI-compatible provider.
          The preset fills in a suggested API base URL and model. You can edit both before installing.
          Use the exact model ID your provider lists and a dedicated API key with access to that model.
          Native Anthropic uses the Messages API and can use a blank base URL. Choose the custom preset
          for gateways that implement the OpenAI Chat Completions API.
        </p>
        <p>
          Use an HTTPS endpoint reachable from the VM over public IPv4. OpenClaw cannot connect directly
          to a private model endpoint or a sibling Matrix server. Matrix channel setup is separate from
          installation and requires a homeserver reachable through an allowed public endpoint.
        </p>
        <p>
          Send <code>/model</code> to list or select configured models. Use <code>/model byo/MODEL_ID</code>{" "}
          to switch the current session to a specific model on the configured provider. For the
          Anthropic preset, use <code>/model anthropic/MODEL_ID</code>. To make more models available,
          add their IDs to <code>models.providers.byo.models</code> (or <code>models.providers.anthropic.models</code>) and{" "}
          <code>agents.defaults.models</code> in <code>data/openclaw.json</code> on the VM. Restart the
          OpenClaw container from SindriLab after editing the file. The{" "}
          <a className={link} href="https://docs.openclaw.ai/concepts/models" target="_blank" rel="noreferrer">OpenClaw model guide</a>{" "}
          covers model selection and routes.
        </p>
      </section>
      <section className={section}>
        <h2 className={heading}>Open the Control UI</h2>
        <ol className="list-decimal space-y-2 pl-5">
          <li>
            For HTTPS, enable Auto-HTTPS on the VM and point your domain to it before installing.
            Open the URL shown on the app card. Caddy proxies the gateway without publishing port 18789.
          </li>
          <li>
            For private access, connect to WireGuard and open <code>http://10.8.0.1:18789</code> if that
            address is shown on the card. If the card shows <code>http://127.0.0.1:18789</code>, run
            the SSH tunnel below from your computer and then open that URL.
          </li>
          <li>
            Copy the <strong className="text-primary">Gateway Token</strong> on the app card. Paste
            it into the Control UI connection settings. If the browser requests device approval,
            review the request on the VM with <code>docker exec openclaw node dist/index.js devices list</code>{" "}
            and approve the matching ID with <code>docker exec openclaw node dist/index.js devices approve REQUEST_ID</code>.
            Replace <code>openclaw</code> with your app name in shell commands.
          </li>
        </ol>
        <CodeBlock title="SSH tunnel for loopback installations" code={"ssh -N -L 18789:127.0.0.1:18789 user@your-vm"} />
      </section>
      <section className={section}>
        <h2 className={heading}>Pair Telegram and restrict access</h2>
        <p>
          Create a bot with <code>@BotFather</code> and enter its token during installation.
          If you already know your numeric Telegram sender ID, enter it as the <strong className="text-primary">Allowed Telegram User ID</strong>.
          Only that account can send direct messages to the bot.
        </p>
        <p>
          To pair first, leave the ID blank, send the bot a direct message, and compare the pairing
          code and sender ID before approving the request. Then set <code>channels.telegram.dmPolicy</code>{" "}
          to <code>allowlist</code> and <code>channels.telegram.allowFrom</code> to an array containing
          just your numeric ID as a string in <code>data/openclaw.json</code>. Restart the app after editing
          it and keep <code>groupPolicy</code> set to <code>disabled</code>.
        </p>
        <CodeBlock title="List and approve a Telegram pairing request on the VM" code={
          "docker exec openclaw node dist/index.js pairing list telegram\n" +
          "docker exec openclaw node dist/index.js pairing approve telegram YOUR_PAIRING_CODE"
        } />
      </section>
      <section className={section}>
        <h2 className={heading}>Security and spending</h2>
        <ul className="list-disc space-y-2 pl-5">
          <li>Give the app its own API key. Start with a $5 monthly cap where supported, such as OpenRouter’s key limit with a monthly reset. If your provider lacks a hard key cap, use a small prepaid balance with auto top-up disabled where available.</li>
          <li>Keep SSH keys, passwords, and API keys out of prompts and chat messages. Keep the gateway token private and protect backups of the state directory and <code>.env</code>.</li>
          <li>The VM needs a systemd-managed Docker service and nftables. The app has an isolated bridge, a read-only container filesystem with one writable state directory, and a 2 GB memory limit. Host firewall rules block new connections to the VM and private networks while allowing requests to public model and Telegram endpoints. Installers and VM administrators should preserve those rules.</li>
        </ul>
      </section>
    </article>
  );
}
