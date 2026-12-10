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
