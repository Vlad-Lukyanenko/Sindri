# Sindri LAB — Infrastructure Forge

SindriLab is a lightweight, self-hosted panel for managing Linux servers over SSH without installing an agent on them.

- Deploy and manage Docker Compose stacks, inspect containers, and stream logs.
- Open an SSH terminal in your browser and run server setup tasks.
- Back up and restore applications using Google Drive, S3, SFTP, or WebDAV.
- Monitor server resources and configure alerts.

## Quick Start (Linux)

### Option 1 — Docker (Recommended)

Install Docker Engine, the Docker Compose plugin, and OpenSSL. Run:

```bash
git clone https://github.com/Vlad-Lukyanenko/Sindri.git
cd Sindri
./scripts/start-docker.sh
```

Open [http://localhost:8080](http://localhost:8080). The script creates `.env` on first run, generating a random `JWT_SECRET` and a random `POSTGRES_PASSWORD` for the bundled PostgreSQL container. You can also run `docker compose up -d --build` directly, but you must set `POSTGRES_PASSWORD` (and optionally `POSTGRES_DB`/`POSTGRES_USER`) in `.env` first. PostgreSQL data persists in the named volume `sindri_pgdata`; Data Protection keys and the JWT secret persist in `./data`.

### Option 2 — Run from Source (.NET 10 + Node.js)

Install the .NET 10 SDK and Node.js 22 with npm. From the repository root, run:

```bash
./scripts/start-local.sh
```

The script starts (or reuses) a local `postgres:17-alpine` container for the database, builds the frontend, and serves it from the API at [http://localhost:5080](http://localhost:5080). If Docker is unavailable, point `ConnectionStrings__DefaultConnection` at an existing PostgreSQL instance.

For development with hot reload, run:

```bash
./scripts/start-local.sh --dev
```

Open [http://localhost:5173](http://localhost:5173). Vite proxies API and SignalR requests to port 5000. Press Ctrl+C to stop both processes.

## First-Time Setup (Initial Setup Wizard)

1. Open the panel on port **8080** for Docker, **5080** for a source build, or **5173** for development.
2. On **Create Administrator Account**, enter an email and a password, confirm the password, and click **Continue**.
3. On **Workspace Preferences**, choose **Midnight**, **Graphite**, **Obsidian**, or **Light**. Choose whether to allow public registration. To enable Google sign-in, expand **Optional: Google Sign-In** and enter a **Google Client ID**. Click **Complete Setup**.

## Connecting Your First Server (Including Local VMs)

Use an Ubuntu 22.04 / 24.04 LTS or Debian 12 / 13 VM with an SSH server running and an SSH key authorized for a user with passwordless `sudo`. Automated server setup is officially tested and supported on Ubuntu 22.04 and 24.04 LTS, plus Debian 12 and 13. Other Ubuntu and Debian releases are classified as untested.

| VM networking | Panel running from source | Panel running in Docker |
| --- | --- | --- |
| VirtualBox **Bridged Adapter** or a KVM bridge | Use the guest LAN IP and port `22`. | Use the same guest LAN IP and port `22`. |
| NAT with SSH port forwarding | Forward host port `2222` to guest port `22`. Use `127.0.0.1:2222` if the forward listens on host loopback. | Make the host forward listen on an address reachable from the Docker bridge. Use `host.docker.internal:2222` when it listens on the host gateway address. |

In VirtualBox, add the TCP forward under **Network → Adapter → Advanced → Port Forwarding**. With KVM/libvirt NAT, you can use the guest's private IP directly if it is reachable from the panel. Otherwise, set up a TCP forward on the host. Docker Compose configures `host.docker.internal` on Linux. That name points to the host gateway, so it only reaches the guest through a host-side forward.

In SindriLab, click **Add Server**, enter the host, SSH port, username, and private key, then use **Test Connection** before saving.

## Configuration & Project Structure

Local startup requires no manual configuration. Set an optional override in the repository's `.env` when you need it.

| Variable | Purpose | Default |
| --- | --- | --- |
| `SINDRI_PORT` | Docker's published port on host loopback | `8080` |
| `JWT_SECRET` | Override the generated startup secret | Backend generates and reuses `./data/.jwt_secret` when unset |
| `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD` | PostgreSQL database credentials; `POSTGRES_PASSWORD` is randomized into `.env` on first Docker run | `sindri` / `sindri` / generated |
| `ConnectionStrings__DefaultConnection` | Full PostgreSQL connection string override (e.g. `ConnectionStrings__DefaultConnection` env var) | `Host=postgres;Port=5432;Database=sindri;Username=sindri;Password=<generated>` (Docker) or `Host=localhost;Port=5432;...` (source) |
| `SINDRI_PUBLIC_URL` | Public URL for integrations and email links | URL for the selected startup mode |
| `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET` | Google OAuth credentials for sign-in and Drive integration | Unset |
| `SINDRI_ALLOW_REGISTRATION` | Docker default for public registration until an administrator sets a preference | `true` |
| `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD`, `SMTP_FROM_EMAIL` | Outbound email settings for Docker | SMTP port `587`, credentials unset |

The PostgreSQL database stores panel state (servers, apps, users, settings, audit logs). `./data` persists ASP.NET Core Data Protection keys used for sign-in cookies and stored credentials. See [DEPLOY.md](DEPLOY.md) for a VPS deployment with Caddy and HTTPS.

| Path | Contents |
| --- | --- |
| `api/Sindri.Core` | Domain entities, models, and interfaces |
| `api/Sindri.Infrastructure` | PostgreSQL/Npgsql and migrations, SSH, Docker integration, backups, and credential protection |
| `api/Sindri.Application` | Use cases and background jobs |
| `api/Sindri.Api` | ASP.NET Core endpoints, SignalR hubs, and startup |
| `web/` | React, TypeScript, and Vite frontend |
| `scripts/` | Linux startup scripts |
