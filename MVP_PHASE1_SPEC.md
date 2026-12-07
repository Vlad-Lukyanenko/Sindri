# MVP Phase 1 Specification: Core Server & Container Control

## Goal
Build a working local web application to register Linux VMs via SSH, install Docker on them with one click, view all running/stopped containers, control container lifecycle, and stream live logs.

## Assumptions for Phase 1
- Target Linux VMs are accessed via SSH key as `root` or a user with passwordless `sudo`.
- Single-user local tool (no authentication/login screen needed in Phase 1).

## Data Model (SQLite)
### `Server`
- `Id` (Guid, PK)
- `Name` (string, required)
- `Host` (string, IP or hostname, required)
- `Port` (int, default 22)
- `Username` (string, required)
- `EncryptedPrivateKey` (string, required)
- `EncryptedPassphrase` (string, nullable)
- `DockerInstalled` (bool, default false)
- `OsInfo` (string, nullable — e.g., "Ubuntu 24.04")
- `CreatedAt` (DateTime)

## Functional Requirements

### 1. Server Management (`/api/servers`)
- **CRUD:** Add, list, edit, delete servers.
- **Test Connection (`POST /api/servers/{id}/test`):**
  - Connects via SSH.
  - Checks OS version (`/etc/os-release`) and Docker availability (`docker --version`).
  - Updates `OsInfo` and `DockerInstalled` in DB and returns connection status + error message if failed.

### 2. One-Click Docker Installation
- **Endpoint / SignalR Hub (`TerminalHub`):**
  - If `DockerInstalled == false`, UI shows an **"Install Docker"** button.
  - Executes `curl -fsSL https://get.docker.com | sh` (with `sudo` if username != `root`).
  - Streams `stdout` and `stderr` line-by-line in real time to the frontend via SignalR.
  - On exit code `0`, re-checks `docker --version` and updates `DockerInstalled = true`.

### 3. Container Dashboard (`/api/servers/{id}/containers`)
- **List Containers (`GET`):**
  - Runs `docker ps -a --format '{{json .}}'` over SSH.
  - Parses NDJSON output into a typed list: `Id`, `Names`, `Image`, `State`, `Status`, `Ports`, `CreatedAt`.
- **Container Actions (`POST /api/servers/{id}/containers/{containerId}/{action}`):**
  - Supported actions: `start`, `stop`, `restart`, `remove` (`docker rm -f`).
  - Validate `containerId` strictly before execution.
  - Refresh container list automatically after action completes.

### 4. Live Container Logs (SignalR)
- Clicking **"Logs"** on a container opens a terminal modal/drawer.
- Backend runs `docker logs -f --tail 100 <containerId>` over SSH and streams output via SignalR.
- Closing the modal cancels the stream and terminates the remote SSH command cleanly.

## UI/UX Requirements
- Clean dark-mode DevOps dashboard layout:
  - **Left Sidebar:** List of registered VMs (with online/Docker status badges) + "+ Add Server" button.
  - **Main Panel:** Selected server header (Host, OS info, "Test Connection", "Install Docker" if needed, "Refresh") + Containers table with status badges (green = running, gray/red = exited) and action buttons.
  - **Terminal Component:** Monospace dark console with auto-scroll and clear/close buttons, reused for both Docker installation output and live container logs.

## Explicitly Out of Scope (Phase 2+)
- User authentication / RBAC
- 1-Click Service Catalog (PostgreSQL, RabbitMQ, Redis templates)
- Git repository deployment & CI/CD
- Reverse proxy / automatic HTTPS (Caddy/Traefik)
- Host CPU/RAM metrics charts

## Deliverables & Acceptance Criteria
1. Backend runs via `dotnet run` and auto-initializes SQLite DB.
2. Frontend runs via `npm run dev` (proxying `/api` and SignalR hub to backend).
3. User can add a VM, test SSH connection, install Docker watching live output, view containers, start/stop/restart/remove a container, and watch live logs without hanging connections.