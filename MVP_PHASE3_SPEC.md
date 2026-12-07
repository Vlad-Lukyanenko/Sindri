# MVP Phase 3 Specification: Git App Deployments, .env Management & Auto-HTTPS (Caddy)

## Goal
Enable deploying custom web applications directly from Git repositories (public or private) onto any Docker-ready VM, managing `.env` variables securely, and routing custom domains with automatic Let's Encrypt HTTPS via `caddy-docker-proxy`.

## Architecture & Conventions
- Follow all rules from `.antigravity.md` (flat feature folder `/Features/Apps`, direct EF Core `DbContext`, no unnecessary abstractions).
- Reuse the existing SignalR `TerminalHub` and frontend Terminal component (with neutral `text-slate-300` stderr styling and `--progress plain`).
- Never leak Git tokens or `.env` secrets into SignalR terminal logs or API responses.

## Infrastructure Foundation: Shared Network & Caddy Auto-HTTPS

### 1. Shared Docker Network (`devopstools-net`)
- Before deploying Caddy or any Application, ensure an external bridge network exists on the target VM:
  `docker network inspect devopstools-net >/dev/null 2>&1 || docker network create devopstools-net`
- Update Phase 2 service templates (or attach on deploy) so managed services can also be reached on `devopstools-net` by container name if needed, while keeping host ports working as before.

### 2. One-Click Caddy Reverse Proxy (`POST /api/servers/{id}/caddy/enable`)
- Deploys `lucaslorentz/caddy-docker-proxy:ci-alpine` into `/opt/devopstools/system/caddy/docker-compose.yml`:
  - Ports: `80:80` and `443:443`
  - Volumes: `/var/run/docker.sock:/var/run/docker.sock` and `caddy_data:/data`
  - Network: `devopstools-net` (external)
  - Restart policy: `unless-stopped`
- Add `CaddyEnabled` (bool) field to `Server` entity (also detected during `Test Connection` by checking if container `devopstools-caddy` is running).

## Data Model Addition (SQLite)

### `WebApp`
- `Id` (Guid, PK)
- `ServerId` (Guid, FK -> `Server`, cascade delete)
- `Name` (string, required — validated with `^[a-z0-9-]+$`, unique per server)
- `RepoUrl` (string, required — HTTPS Git URL, e.g. `https://github.com/user/repo.git`)
- `Branch` (string, default `"main"`)
- `EncryptedGitToken` (string, nullable — Personal Access Token for private repos)
- `DockerfilePath` (string, default `"Dockerfile"`)
- `InternalPort` (int, default `8080` — port the app listens on inside the container)
- `Domain` (string, nullable — e.g. `app.example.com`; validated hostname regex)
- `HostPort` (int, nullable — used to expose `<HostPort>:<InternalPort>` only when `Domain` is empty)
- `EncryptedEnvVars` (string, nullable — raw `KEY=VALUE` multiline text encrypted via Data Protection API)
- `LastDeployStatus` (string — `"Pending"`, `"Building"`, `"Running"`, `"Failed"`)
- `LastDeployedAt` (DateTime, nullable)
- `CreatedAt` (DateTime)

## Functional Requirements

### 1. WebApp CRUD (`/api/servers/{id}/apps`)
- **Create / Update App:** Save configuration, encrypting `GitToken` and `EnvVars` at rest. Do not overwrite existing secrets on edit if the user leaves secret fields blank/unchanged.
- **Get App Details (`GET /api/servers/{id}/apps/{appId}`):** Returns decrypted `EnvVars` so the user can edit them in the UI, while masking `GitToken` (`hasGitToken: bool`).
- **Delete App (`DELETE /api/servers/{id}/apps/{appId}`):** Runs `docker compose -f /opt/devopstools/apps/<name>/docker-compose.devopstools.yml down --rmi local` and deletes `/opt/devopstools/apps/<name>` over SSH, then removes the DB record.

### 2. Git Build & Deploy Pipeline (SignalR `TerminalHub` -> `DeployApp(serverId, appId)`)
Executes over SSH with real-time log streaming to the Terminal modal:
1. **Prerequisites check:** Verify `git` is installed (`command -v git >/dev/null 2>&1 || (sudo apt-get update && sudo apt-get install -y git)`), ensure `devopstools-net` exists, and ensure `/opt/devopstools/apps/<name>` exists and is owned by the SSH user.
2. **Fetch source code:**
   - Construct authenticated clone URL in memory if `EncryptedGitToken` is set (`https://oauth2:<token>@github.com/...`), ensuring any log lines sent to SignalR redact the token (`***`).
   - If `/opt/devopstools/apps/<name>/.git` does not exist: run `git clone --branch <branch> --single-branch <authUrl> /opt/devopstools/apps/<name>`.
   - If it already exists: update remote URL (`git remote set-url origin <authUrl>`), run `git fetch origin <branch> && git reset --hard origin/<branch>`.
3. **Write `.env` file:**
   - Base64-encode decrypted `EnvVars` (or empty string) and write to `/opt/devopstools/apps/<name>/.env` (`chmod 600 .env`).
4. **Generate `docker-compose.devopstools.yml`:**
   - Service name: `<name>`, `container_name: <name>`, `restart: unless-stopped`
   - `build: { context: ., dockerfile: <DockerfilePath> }`
   - `env_file: [ .env ]`
   - `networks: [ devopstools-net ]`
   - **Routing config:**
     - If `Domain` is set: add Docker labels:
       ```yaml
       labels:
         caddy: "<Domain>"
         caddy.reverse_proxy: "{{upstreams <InternalPort>}}"
       ```
     - If `Domain` is empty and `HostPort` is set: add `ports: [ "<HostPort>:<InternalPort>" ]`.
5. **Build & Run:**
   - Execute `docker compose --progress plain -f /opt/devopstools/apps/<name>/docker-compose.devopstools.yml up -d --build`.
   - On exit code `0`, update `LastDeployStatus = "Running"` and `LastDeployedAt = DateTime.UtcNow`. On failure, set `LastDeployStatus = "Failed"`.

## UI/UX Requirements
- **Server Header:** Add a **"Caddy Auto-HTTPS"** status badge/button (`Enable Auto-HTTPS` when inactive, green `HTTPS Proxy Active` badge when running).
- **Dashboard Navigation:** Organize the selected server view into clean tabs or sections:
  - **Applications** (new primary tab with **"+ Deploy App"** button)
  - **Services** (Phase 2 managed databases/brokers)
  - **Containers** (raw Docker container list & live logs)
- **App Card / Table Row:**
  - Displays App Name, Git Repo + Branch, clickable URL (`https://<Domain>` or `http://<ServerHost>:<HostPort>`), status badge (`Running` / `Failed` / `Pending`), and last deploy timestamp.
  - Action buttons: **Deploy / Redeploy**, **Logs** (reuses existing live log stream for container `<name>`), **Settings / .env**, and **Delete**.
- **Create / Edit App Modal:**
  - Clean form with Name, Git Repo URL, Branch, optional Git Access Token, Dockerfile Path, Internal Port, Domain (with helper note: *"Point your domain's A-record to `<ServerHost>` for automatic SSL"*), fallback Host Port (shown when Domain is empty), and a monospace textarea for `.env` variables.

## Acceptance Criteria
1. User can enable Caddy Auto-HTTPS on a VM in one click.
2. User can register a Git repository with a `Dockerfile`, set `.env` variables, and deploy it watching live build logs.
3. Clicking **Redeploy** pulls latest commits from Git and rebuilds the container.
4. When a Domain is configured and DNS points to the VM, Caddy automatically issues an SSL certificate and routes `https://<Domain>` to the container's `InternalPort`.