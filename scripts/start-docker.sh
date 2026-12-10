#!/usr/bin/env bash
set -euo pipefail

cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."

if ! command -v docker >/dev/null || ! docker compose version >/dev/null 2>&1; then
    printf '%s\n' 'Install Docker Engine and the Docker Compose plugin for your distribution.' \
        'https://docs.docker.com/engine/install/' >&2
    exit 1
fi

if [[ ! -e .env ]]; then
    if ! command -v openssl >/dev/null; then
        printf '%s\n' 'Install OpenSSL to generate .env (for example, sudo apt install openssl).' >&2
        exit 1
    fi

    secret=$(openssl rand -base64 48)
    (umask 077; set -o noclobber; printf 'JWT_SECRET=%s\nSINDRI_PORT=8080\n' "$secret" > .env)
fi

docker compose up -d --build --wait
address=$(docker compose port sindrilab 8080)
printf '\nOpen http://localhost:%s and complete the Initial Setup Wizard.\n' "${address##*:}"
