# Deploying SindriLab on Ubuntu VPS (Docker + Caddy HTTPS)

This guide covers deploying **SindriLab** to `/opt/sindrilab` on an Ubuntu VPS (e.g. `77.216.223.7`) behind Caddy Auto-HTTPS (`panel.sindrilab.com`), with persistent PostgreSQL storage and self-protection enabled.

---

## 1. Prerequisites

- Ubuntu/Debian VPS with **Docker Engine** and **Docker Compose v2** installed.
- DNS `A` record pointing `panel.sindrilab.com` to `77.216.223.7`.
- Caddy running on the shared external Docker network `devopstools-net`.

### Backup/restore prerequisites

- The SindriLab container image installs `rclone`; the **managed VMs** stream backups through a one-shot `rclone/rclone` container, so they need Docker and network egress to the chosen destination.
- Managed VMs need GNU `tar` with `--zstd` (Ubuntu/Debian) and `zstd`. For `.env`/`.sqlite` dumps of *managed apps*, `sqlite3` is optional (best-effort); `rsync` is used for volume restore when available.
- Google Drive backups need a Google OAuth Client ID/Secret (Settings → Authentication & Access) and the **redirect URI** registered in Google Cloud:
  `https://panel.sindrilab.com/api/backups/destinations/google/callback`

If `devopstools-net` does not exist yet on the VPS, create it once:

```bash
docker network create devopstools-net
```

---

## 2. Clone the Repository to `/opt/sindrilab`

SSH into the VPS and clone SindriLab:

```bash
sudo mkdir -p /opt/sindrilab
sudo chown "$USER:$USER" /opt/sindrilab
git clone <YOUR_REPO_URL> /opt/sindrilab
cd /opt/sindrilab
mkdir -p /opt/sindrilab/data
```

Optionally create `/opt/sindrilab/.env` to customize settings. For a direct
Compose run you **must** supply a `POSTGRES_PASSWORD` before the first start (the
`.env` is preserved untouched across later updates):

```env
SINDRI_DOMAIN=panel.sindrilab.com
SINDRI_PUBLIC_URL=https://panel.sindrilab.com
# Required: random PostgreSQL password for the bundled database. Generate with:
#   openssl rand -hex 24
POSTGRES_PASSWORD=<random-secret>
# Set to true only for initial account creation if starting with an empty DB
SINDRI_ALLOW_REGISTRATION=false
```

> **Password change on an initialized database:** changing `POSTGRES_PASSWORD` later
> only changes the variable the container receives, **not** the password of the already
> initialized PostgreSQL role inside the `sindri_pgdata` volume. To actually rotate the
> password after first boot, run `ALTER ROLE` inside the `sindrilab-postgres` container
> and then update `.env` to match.

---

## 3. Migrate an Existing Local SQLite Database (Optional)

This release moves the panel database from SQLite to PostgreSQL. The EF Core initial
migration is recreated for PostgreSQL, so an existing SQLite database is **not**
automatically migrated. If you previously configured servers and users locally and
want to preserve them, export a blueprint before upgrading (Servers view → export) and
import it into the new PostgreSQL-backed panel, or perform a one-time manual
export/import. Because SindriLab encrypts stored SSH private keys and passphrases with
ASP.NET Core Data Protection, also copy your local data directory's `keys/` into
`/opt/sindrilab/data/keys/` so existing secrets remain decryptable: from your local
machine:

```bash
scp -r data/keys root@77.216.223.7:/opt/sindrilab/data/keys
```

---

## 4. Configure Caddy Auto-HTTPS

### Option A: Standalone Caddy (`Caddyfile`)

Ensure your Caddy container is attached to `devopstools-net` and add the following site block to your `Caddyfile`:

```caddyfile
panel.sindrilab.com {
    reverse_proxy sindrilab-panel:8080 {
        flush_interval -1
        header_up Host {host}
        header_up X-Real-IP {remote_host}
        header_up X-Forwarded-For {remote_host}
        header_up X-Forwarded-Proto {scheme}
    }
}
```

- `flush_interval -1` disables response buffering so Server-Sent Events (SSE) and SignalR streams flush immediately.
- Caddy v2 automatically proxies WebSocket upgrades (`Connection: Upgrade` / `Upgrade: websocket`) for live logs and interactive SSH terminals.

Reload Caddy after updating the `Caddyfile`:

```bash
docker exec <caddy-container-name> caddy reload --config /etc/caddy/Caddyfile
```

### Option B: SindriLab Built-in `caddy-docker-proxy`

If the VPS already runs SindriLab's `devopstools-caddy` (`lucaslorentz/caddy-docker-proxy`) on `devopstools-net`, it reads the Caddy labels from `docker-compose.production.yml`.

---

## 5. Build and Start SindriLab

```bash
cd /opt/sindrilab
docker compose -f docker-compose.yml -f docker-compose.production.yml up -d --build
```

The production file joins Caddy's shared network and disables the host port published by the base Compose file. PostgreSQL data persists in the `sindri_pgdata` volume, and the panel's `.env`, Data Protection keys and `.jwt_secret` persist in `/opt/sindrilab/data`.

Verify the container is healthy:

```bash
docker ps --filter name=sindrilab-panel
docker logs -f --tail 100 sindrilab-panel
```

Open `https://panel.sindrilab.com` in your browser.

### Managing the Host VPS from Inside the Container

`docker-compose.yml` maps `host.docker.internal` to the host gateway (`host-gateway`). When adding the host VPS itself inside SindriLab, you can connect over SSH using either `host.docker.internal` or the VPS public IP (`77.216.223.7`).

### Self-Protection

`sindrilab-panel` carries the label `sindri.protected=true`. In the **Containers** table, it displays a **Protected · Core** badge, and both the UI and backend API block **Stop** and **Remove** actions so you cannot accidentally take down the running panel from inside itself.

---

## 6. Updating SindriLab

The in-panel **Self-Host / redeploy** flow builds the new panel image under `/tmp/sindri-redeploy-<id>` (Build-Before-Swap) and switches containers only in `/opt/sindrilab`. It preserves the existing `/opt/sindrilab/.env`, appends only newly-introduced keys (e.g. a generated `POSTGRES_PASSWORD` on first PostgreSQL deploy) without rewriting values, and keeps the `sindri_pgdata` volume and `./data` untracked.

To pull the latest changes and rebuild with zero data loss:

```bash
cd /opt/sindrilab
git pull && docker compose -f docker-compose.yml -f docker-compose.production.yml up -d --build
```
