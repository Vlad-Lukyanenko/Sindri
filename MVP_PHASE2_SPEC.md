# MVP Phase 2 Specification: 1-Click Service Catalog

## Goal
Allow the user to deploy popular infrastructure services (databases, message brokers, caches, dev tools) onto any Docker-ready VM in one click using `docker compose` templates, stream deployment logs, and view/copy ready-to-use connection strings.

## Architecture & Conventions
- Follow all rules from `.antigravity.md` (flat feature folders `/Features/Services`, direct EF Core `DbContext`, no unnecessary abstractions).
- Reuse the existing SignalR `TerminalHub` and frontend Terminal modal for streaming `docker compose up -d` output.

## Built-in Service Catalog (Hardcoded C# Definitions)
Define a clean, extensible in-memory catalog of service templates (`GET /api/catalog`):
1. **PostgreSQL 17** (`postgres:17-alpine`)
   - Default port: `5432`
   - Params: `InstanceName`, `HostPort`, `Database`, `Username`, `Password` (auto-generated random 16-char alphanumeric)
   - Volume: `<instanceName>_data:/var/lib/postgresql/data`
   - Connection string format: `Host={host};Port={port};Database={db};Username={user};Password={pass}`
2. **RabbitMQ 4 (Management)** (`rabbitmq:4-management-alpine`)
   - Default ports: `5672` (AMQP), `15672` (Management UI)
   - Params: `InstanceName`, `AmqpPort`, `ManagementPort`, `Username`, `Password`
   - Volume: `<instanceName>_data:/var/lib/rabbitmq`
   - Connection string format: `amqp://{user}:{pass}@{host}:{amqpPort}/` + UI URL `http://{host}:{mgmtPort}`
3. **Redis 7** (`redis:7-alpine`)
   - Default port: `6379`
   - Params: `InstanceName`, `HostPort`, `Password`
   - Command: `redis-server --appendonly yes --requirepass {Password}`
   - Volume: `<instanceName>_data:/data`
   - Connection string format: `{host}:{port},password={pass}`
4. **MinIO (S3 Storage)** (`minio/minio:latest`)
   - Default ports: `9000` (API), `9001` (Console UI)
   - Params: `InstanceName`, `ApiPort`, `ConsolePort`, `RootUser`, `RootPassword`
   - Volume: `<instanceName>_data:/data`
   - Connection info: Endpoint `http://{host}:{apiPort}`, Console `http://{host}:{consolePort}`
5. **Seq (Structured Logs)** (`datalust/seq:latest`)
   - Default port: `5341`
   - Params: `InstanceName`, `HostPort`, `AdminPassword` (hashed via `seq config hash` or `ACCEPT_EULA=Y`)
   - Volume: `<instanceName>_data:/data`
   - Connection info: Ingestion & UI URL `http://{host}:{port}`

## Data Model Addition (SQLite)
### `DeployedService`
- `Id` (Guid, PK)
- `ServerId` (Guid, FK -> `Server`, cascade delete)
- `ServiceType` (string — e.g., `"postgres"`, `"rabbitmq"`, `"redis"`, `"minio"`, `"seq"`)
- `InstanceName` (string, required — validated with `^[a-z0-9-]+$`)
- `InstallPath` (string — e.g., `"/opt/devopstools/services/pg-main"`)
- `EncryptedConnectionInfo` (string — JSON with credentials & connection string encrypted via Data Protection API)
- `CreatedAt` (DateTime)

## Functional Requirements

### 1. Service Deployment Flow (SignalR `TerminalHub`)
- User selects a service template and submits parameters (`POST /api/servers/{id}/services/validate` or direct SignalR invocation `DeployService(serverId, serviceType, instanceName, parameters)`).
- Backend validates `instanceName` (`^[a-z0-9-]+$`) and checks that `InstanceName` is unique on that server.
- Backend generates a valid `docker-compose.yml` with `restart: unless-stopped` and Docker labels:
  - `devopstools.managed=true`
  - `devopstools.service=<serviceType>`
  - `devopstools.instance=<instanceName>`
- Over SSH:
  1. Creates directory `sudo mkdir -p /opt/devopstools/services/<instanceName>` and sets ownership to the SSH user.
  2. Writes `docker-compose.yml` cleanly (e.g., via SFTP or base64-encoded write to avoid shell escaping issues).
  3. Runs `docker compose -f /opt/devopstools/services/<instanceName>/docker-compose.yml up -d` while streaming stdout/stderr live to the UI Terminal modal.
- On exit code `0`, saves `DeployedService` to SQLite and refreshes the server's container list.

### 2. Connection Info & Service Removal
- **Get Connection Info (`GET /api/servers/{id}/services/{serviceId}/connection`):**
  - Decrypts and returns credentials, URLs, and copy-ready connection strings.
- **Remove Service (`DELETE /api/servers/{id}/services/{serviceId}`):**
  - Runs `docker compose -f <installPath>/docker-compose.yml down -v` (optional `removeVolumes` query param) and removes `<installPath>` over SSH, then deletes the DB record.

## UI/UX Requirements
- **Top Toolbar Button:** When `DockerInstalled == true`, show a primary **"+ Deploy Service"** button in the server header next to `Test Connection` and `Refresh`.
- **Service Catalog Modal:**
  - Step 1: Grid of service cards with icons, short descriptions, and default ports.
  - Step 2: Configuration form for the chosen service with auto-generated strong passwords (and a "Regenerate" button), editable ports/instance name, and a **"Deploy"** button that transitions directly into the live Terminal log view.
- **Connection Info UI:**
  - Add a **"Services"** section above or alongside **Containers** (or show a **"Connection"** key icon button on managed containers) that opens a clean modal with one-click **Copy** buttons for connection strings, passwords, and web UI links.

## Acceptance Criteria
1. Clicking "+ Deploy Service" opens the catalog modal.
2. Deploying PostgreSQL or RabbitMQ creates `/opt/devopstools/services/<name>/docker-compose.yml` on the VM, pulls the image, starts the container with live terminal logs, and shows the running container in the dashboard.
3. Clicking "Connection" displays the decrypted connection string with a working copy-to-clipboard button.