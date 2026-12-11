#!/usr/bin/env bash
set -euo pipefail

cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."

if (( $# > 1 )) || [[ -n ${1:-} && $1 != --dev ]]; then
    printf 'Usage: %s [--dev]\n' "$0" >&2
    exit 1
fi

if ! command -v dotnet >/dev/null || ! sdk_version=$(dotnet --version) \
    || ! [[ $sdk_version =~ ^[0-9]+\. ]] || (( ${sdk_version%%.*} < 10 )); then
    printf '%s\n' 'Install the .NET 10 SDK or newer. https://dotnet.microsoft.com/download' >&2
    exit 1
fi

if ! command -v node >/dev/null || ! command -v npm >/dev/null; then
    printf '%s\n' 'Install Node.js and npm. https://nodejs.org/download' >&2
    exit 1
fi

mkdir -p data
if [[ ! -e .env ]]; then
    (umask 077; set -o noclobber; printf 'SINDRI_PORT=8080\n' > .env)
fi

# --- PostgreSQL for local development --------------------------------------
# The API connects using ConnectionStrings__DefaultConnection. If the caller
# supplied one, honour it. Otherwise provide a local postgres:17-alpine named
# container (database/user/password = sindri) on 127.0.0.1:5432, or verify an
# existing local PostgreSQL instance when Docker is unavailable.
ensure_postgres() {
    if [[ -n ${ConnectionStrings__DefaultConnection:-} ]]; then
        return 0
    fi

    local name="sindrilab-local-postgres"
    if command -v docker >/dev/null 2>&1; then
        if ! docker ps -q -f "name=^${name}$" | grep -q .; then
            docker rm -f "$name" >/dev/null 2>&1 || true
            docker run -d --name "$name" \
                -e POSTGRES_DB=sindri \
                -e POSTGRES_USER=sindri \
                -e POSTGRES_PASSWORD=sindri \
                -p 127.0.0.1:5432:5432 \
                -v sindrilab_local_pgdata:/var/lib/postgresql/data \
                postgres:17-alpine >/dev/null
        else
            docker start "$name" >/dev/null 2>&1 || true
        fi
        printf 'Waiting for local PostgreSQL (Docker)...\n'
        for _ in $(seq 1 30); do
            if docker exec "$name" pg_isready -U sindri -d sindri >/dev/null 2>&1; then
                return 0
            fi
            sleep 1
        done
        printf '%s\n' 'PostgreSQL did not become ready in time.' >&2
        exit 1
    fi

    # No Docker: expect a reachable local PostgreSQL on the default port.
    if command -v pg_isready >/dev/null 2>&1; then
        if pg_isready -h 127.0.0.1 -p 5432 -U sindri -d sindri >/dev/null 2>&1; then
            return 0
        fi
    fi

    printf '%s\n' \
        'A local PostgreSQL database is required (database/user/password = sindri on 127.0.0.1:5432).' \
        'Install PostgreSQL, or install Docker so this script can start postgres:17-alpine for you.' \
        'Or set ConnectionStrings__DefaultConnection to point at an existing instance.' >&2
    exit 1
}

ensure_postgres

(cd web && npm ci)

if [[ ${1:-} != --dev ]]; then
    (cd web && npm run build)
    mkdir -p api/Sindri.Api/wwwroot
    cp -R web/dist/. api/Sindri.Api/wwwroot/
    export App__PublicBaseUrl="${App__PublicBaseUrl:-http://localhost:5080}"
    printf '\nOpen http://localhost:5080 and complete the Initial Setup Wizard.\n'
    exec dotnet run --project api/Sindri.Api --urls http://localhost:5080
fi

# Give each watcher a process group so its child processes stop with it.
set -m
api_pid=
web_pid=
cleanup() {
    trap '' INT TERM
    if [[ -n $api_pid ]]; then
        # dotnet watch handles SIGINT as a request to stop watching and shut down the API.
        kill -INT -- "-$api_pid" 2>/dev/null || true
    fi
    if [[ -n $web_pid ]]; then
        kill -TERM -- "-$web_pid" 2>/dev/null || true
    fi
    wait
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

dotnet watch --non-interactive --project api/Sindri.Api run --urls http://localhost:5000 </dev/null &
api_pid=$!
(cd web && exec npm run dev -- --strictPort) </dev/null &
web_pid=$!

printf '\nOpen http://localhost:5173 and complete the Initial Setup Wizard.\n'
wait -n "$api_pid" "$web_pid"
