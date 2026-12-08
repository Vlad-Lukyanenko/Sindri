import { useState } from "react";
import {
  FileCode2,
  FolderRoot,
  Globe,
  KeyRound,
  Link2,
  Network,
  Play,
} from "lucide-react";
import { CodeBlock } from "../components/CodeBlock";

interface DockerfileTemplate {
  id: string;
  label: string;
  internalPort: number;
  summary: string;
  code: string;
}

const DOCKERFILE_TEMPLATES: readonly DockerfileTemplate[] = [
  {
    id: "dotnet",
    label: ".NET 9/10 Web API",
    internalPort: 8080,
    summary:
      "Multi-stage build using the .NET SDK and lightweight ASP.NET Core runtime.",
    code: `# Stage 1: Build & publish
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Paths are relative to the repository root
COPY MyApi/MyApi.csproj MyApi/
RUN dotnet restore MyApi/MyApi.csproj

COPY . .
RUN dotnet publish MyApi/MyApi.csproj -c Release -o /app/publish --no-restore

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Listen on all interfaces (0.0.0.0) on port 8080
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "MyApi.dll"]`,
  },
  {
    id: "react-vite",
    label: "React / Vite (SPA)",
    internalPort: 80,
    summary:
      "Compiles static assets with Node and serves them via Nginx with SPA fallback routing.",
    code: `# Stage 1: Build static bundle
FROM node:22-alpine AS build
WORKDIR /app

COPY package*.json ./
RUN npm ci

COPY . .
RUN npm run build

# Stage 2: Serve with Nginx
FROM nginx:alpine AS runtime

# Enable SPA client-side routing via try_files so deep links fall back to /index.html
# (or COPY your own nginx.conf to /etc/nginx/conf.d/default.conf)
RUN printf 'server {\\n\\
  listen 80;\\n\\
  root /usr/share/nginx/html;\\n\\
  index index.html;\\n\\
  location / {\\n\\
    try_files $uri $uri/ /index.html;\\n\\
  }\\n\\
}\\n' > /etc/nginx/conf.d/default.conf

COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80

# Keep Nginx in the foreground
CMD ["nginx", "-g", "daemon off;"]`,
  },
  {
    id: "nodejs",
    label: "Node.js / Express",
    internalPort: 3000,
    summary:
      "Production dependency install on Alpine Linux bound to 0.0.0.0:3000.",
    code: `FROM node:22-alpine
WORKDIR /app

COPY package*.json ./
RUN npm ci --omit=dev

COPY . .

# Make sure your server binds to process.env.HOST || "0.0.0.0"
ENV NODE_ENV=production
ENV HOST=0.0.0.0
ENV PORT=3000
EXPOSE 3000

CMD ["node", "index.js"]`,
  },
  {
    id: "python-fastapi",
    label: "Python (FastAPI)",
    internalPort: 8000,
    summary:
      "Slim Python image running Uvicorn in the foreground on 0.0.0.0:8000.",
    code: `FROM python:3.12-slim
WORKDIR /app

COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt

COPY . .

EXPOSE 8000
CMD ["uvicorn", "main:app", "--host", "0.0.0.0", "--port", "8000"]`,
  },
] as const;

const MANDATORY_RULES = [
  {
    number: "01",
    title: "Listen on 0.0.0.0, not localhost",
    icon: Globe,
    iconBg: "bg-sky-500/15 text-sky-400 ring-sky-500/30",
    description: (
      <>
        Your application must bind to{" "}
        <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
          0.0.0.0
        </code>{" "}
        inside the container. Listening on{" "}
        <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
          127.0.0.1
        </code>{" "}
        or{" "}
        <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
          localhost
        </code>{" "}
        makes the service unreachable from outside — both via Host Port and
        Caddy Auto-HTTPS.
      </>
    ),
  },
  {
    number: "02",
    title: "Match Container Internal Port",
    icon: Network,
    iconBg: "bg-emerald-500/15 text-emerald-400 ring-emerald-500/30",
    description: (
      <>
        The port your app actually listens on must match the{" "}
        <span className="font-medium text-primary">
          Container Internal Port
        </span>{" "}
        field in the deploy form. Note that{" "}
        <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
          EXPOSE
        </code>{" "}
        in a Dockerfile is metadata only and does not open ports on its own.
      </>
    ),
  },
  {
    number: "03",
    title: "Run in Foreground",
    icon: Play,
    iconBg: "bg-amber-500/15 text-amber-400 ring-amber-500/30",
    description: (
      <>
        The main process started by{" "}
        <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
          CMD
        </code>{" "}
        or{" "}
        <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
          ENTRYPOINT
        </code>{" "}
        must stay in the foreground. If it daemonizes or backgrounds itself,
        Docker treats the container as exited and stops it immediately.
      </>
    ),
  },
  {
    number: "04",
    title: "Build Context = Repo Root",
    icon: FolderRoot,
    iconBg: "bg-violet-500/15 text-violet-400 ring-violet-500/30",
    description: (
      <>
        SindriLab always runs{" "}
        <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
          docker build
        </code>{" "}
        from the root of your repository. Even if{" "}
        <span className="font-medium text-primary">Dockerfile Path</span> is set
        to{" "}
        <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
          src/Api/Dockerfile
        </code>
        , all{" "}
        <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-primary">
          COPY
        </code>{" "}
        paths must be written relative to the repo root.
      </>
    ),
  },
] as const;

export function DeploymentGuideDoc() {
  const [selectedTemplateId, setSelectedTemplateId] = useState<string>(
    DOCKERFILE_TEMPLATES[0].id
  );

  const activeTemplate =
    DOCKERFILE_TEMPLATES.find((t) => t.id === selectedTemplateId) ??
    DOCKERFILE_TEMPLATES[0];

  return (
    <div className="space-y-8">
      {/* Section 1 — 4 Mandatory Rules */}
      <section className="space-y-3">
        <div>
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Essential Rules
          </h3>
          <p className="mt-1 text-sm text-secondary">
            Follow these four rules so your container builds cleanly and
            receives traffic on the first deploy.
          </p>
        </div>

        <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
          {MANDATORY_RULES.map((rule) => {
            const Icon = rule.icon;
            return (
              <div
                key={rule.number}
                className="rounded-xl border border-subtle bg-card p-4 transition hover:border-strong"
              >
                <div className="flex items-start gap-3">
                  <div
                    className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-lg ring-1 ${rule.iconBg}`}
                  >
                    <Icon className="h-4 w-4" />
                  </div>
                  <div className="min-w-0 flex-1">
                    <div className="flex items-center gap-2">
                      <span className="font-mono text-[11px] font-semibold text-muted">
                        {rule.number}
                      </span>
                      <h4 className="text-sm font-semibold text-primary">
                        {rule.title}
                      </h4>
                    </div>
                    <p className="mt-1.5 text-xs leading-relaxed text-secondary">
                      {rule.description}
                    </p>
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      </section>

      {/* Section 2 — Ready-to-Use Dockerfile Templates */}
      <section className="space-y-3">
        <div>
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Dockerfile Templates
          </h3>
          <p className="mt-1 text-sm text-secondary">
            Copy a starter{" "}
            <code className="rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-primary">
              Dockerfile
            </code>{" "}
            into your repository root and adjust file or project names as
            needed.
          </p>
        </div>

        <div className="overflow-hidden rounded-xl border border-subtle bg-card">
          {/* Stack Tabs */}
          <div className="flex flex-wrap items-center gap-1 border-b border-subtle bg-sidebar/50 px-3 pt-2.5">
            {DOCKERFILE_TEMPLATES.map((template) => {
              const isActive = template.id === activeTemplate.id;
              return (
                <button
                  key={template.id}
                  type="button"
                  onClick={() => setSelectedTemplateId(template.id)}
                  className={`inline-flex items-center gap-2 border-b-2 px-3 py-2 text-xs font-medium transition cursor-pointer ${
                    isActive
                      ? "border-accent text-accent-text"
                      : "border-transparent text-secondary hover:text-primary"
                  }`}
                >
                  <FileCode2 className="h-3.5 w-3.5" />
                  {template.label}
                </button>
              );
            })}
          </div>

          {/* Template description & recommended port */}
          <div className="flex flex-wrap items-center justify-between gap-2 border-b border-subtle px-4 py-3">
            <p className="text-xs text-secondary">{activeTemplate.summary}</p>
            <span className="inline-flex items-center gap-1.5 rounded-full bg-accent/15 px-2.5 py-1 text-[11px] font-medium text-accent-text ring-1 ring-accent/30">
              Container Internal Port:
              <span className="font-mono font-semibold">
                {activeTemplate.internalPort}
              </span>
            </span>
          </div>

          {/* High-contrast code block */}
          <div className="p-4">
            <CodeBlock
              key={activeTemplate.id}
              title="Dockerfile"
              subtitle={activeTemplate.label}
              code={activeTemplate.code}
            />
          </div>
        </div>
      </section>

      {/* Section 3 — Environment Variables & 1-Click Service Linking */}
      <section className="space-y-3">
        <div>
          <h3 className="text-xs font-semibold uppercase tracking-wider text-muted">
            Configuration &amp; Networking
          </h3>
        </div>

        <div className="rounded-xl border border-subtle bg-card p-5">
          <div className="flex items-start gap-3">
            <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text ring-1 ring-accent/30">
              <Link2 className="h-4.5 w-4.5" />
            </div>
            <div className="min-w-0 flex-1 space-y-3">
              <div>
                <h4 className="text-sm font-semibold text-primary">
                  Environment Variables &amp; 1-Click Service Linking
                </h4>
                <p className="mt-1 text-xs leading-relaxed text-secondary">
                  Never hardcode secrets or database URLs in your repository or
                  Docker image. SindriLab manages runtime configuration and
                  internal container networking for you.
                </p>
              </div>

              <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
                <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5">
                  <div className="flex items-center gap-2 text-xs font-semibold text-primary">
                    <KeyRound className="h-3.5 w-3.5 text-emerald-400" />
                    Automatic <code className="font-mono">.env</code> Injection
                  </div>
                  <p className="mt-1.5 text-xs leading-relaxed text-secondary">
                    Variables entered in the{" "}
                    <span className="font-medium text-primary">
                      Environment Variables (`.env`)
                    </span>{" "}
                    field are encrypted at rest and automatically injected into
                    your container at startup. Updating them only requires{" "}
                    <span className="font-medium text-primary">
                      Save &amp; Apply
                    </span>{" "}
                    — no rebuild needed.
                  </p>
                </div>

                <div className="rounded-lg border border-subtle bg-elevated/50 p-3.5">
                  <div className="flex items-center gap-2 text-xs font-semibold text-primary">
                    <Link2 className="h-3.5 w-3.5 text-accent-text" />
                    Internal Docker Network &amp;{" "}
                    <span className="font-mono">+ Link Service</span>
                  </div>
                  <p className="mt-1.5 text-xs leading-relaxed text-secondary">
                    Managed databases and caches from the{" "}
                    <span className="font-medium text-primary">Services</span>{" "}
                    tab share a Docker network with your apps. Connect using the
                    service&apos;s container name as the host (for example,{" "}
                    <code className="rounded bg-card px-1.5 py-0.5 font-mono text-[11px] text-primary">
                      Host=pg-main;Port=5432
                    </code>
                    ), or click{" "}
                    <span className="inline-flex items-center gap-0.5 rounded bg-accent/15 px-1.5 py-0.5 font-mono text-[11px] font-medium text-accent-text">
                      + Link Service
                    </span>{" "}
                    in the deploy form to insert ready-to-use connection
                    variables in one click.
                  </p>
                </div>
              </div>
            </div>
          </div>
        </div>
      </section>
    </div>
  );
}
