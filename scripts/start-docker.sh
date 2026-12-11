#!/usr/bin/env bash
set -euo pipefail

cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."

if ! command -v docker >/dev/null || ! docker compose version >/dev/null 2>&1; then
    printf '%s\n' 'Install Docker Engine and the Docker Compose plugin for your distribution.' \
        'https://docs.docker.com/engine/install/' >&2
    exit 1
fi

rand_base64() {
    openssl rand -base64 "$1" | tr '/+' '_-' | tr -d '=\n'
}

ensure_secret() {
    # Populate a KEY=VALUE line in .env with a freshly generated value when the
    # key is missing or empty. Tagged as "managed" is not done here; we only add.
    local key="$1" generator="$2"
    if [[ -e .env ]] && grep -qE "^${key}=.+$" .env; then
        return 0
    fi
    local value
    value=$("$generator")
    if [[ -e .env ]]; then
        tmp=$(mktemp)
        grep -vE "^${key}=" .env > "$tmp" || true
        mv "$tmp" .env
    fi
    (umask 077; printf '%s=%s\n' "$key" "$value" >> .env)
}

needs_generation=true
if [[ -e .env ]]; then
    if grep -qE '^JWT_SECRET=.+$' .env && grep -qE '^POSTGRES_PASSWORD=.+$' .env; then
        needs_generation=false
    fi
fi

if [[ "$needs_generation" = true ]]; then
    if ! command -v openssl >/dev/null; then
        printf '%s\n' 'Install OpenSSL to generate secrets for .env (for example, sudo apt install openssl).' >&2
        exit 1
    fi

    umask 077
    touch .env
    if ! grep -qE '^JWT_SECRET=.+$' .env; then
        tmp=$(mktemp)
        grep -vE '^JWT_SECRET=' .env > "$tmp" || true
        mv "$tmp" .env
        printf 'JWT_SECRET=%s\n' "$(openssl rand -base64 48)" >> .env
    fi
    if ! grep -qE '^SINDRI_PORT=.*$' .env; then
        printf 'SINDRI_PORT=8080\n' >> .env
    fi
    if ! grep -qE '^POSTGRES_DB=.*$' .env; then
        printf 'POSTGRES_DB=sindri\n' >> .env
    fi
    if ! grep -qE '^POSTGRES_USER=.*$' .env; then
        printf 'POSTGRES_USER=sindri\n' >> .env
    fi
    if ! grep -qE '^POSTGRES_PASSWORD=.+$' .env; then
        tmp=$(mktemp)
        grep -vE '^POSTGRES_PASSWORD=' .env > "$tmp" || true
        mv "$tmp" .env
        printf 'POSTGRES_PASSWORD=%s\n' "$(openssl rand -base64 32 | tr '/+' '_-' | tr -d '=\n')" >> .env
    fi
    chmod 600 .env
fi

docker compose up -d --build --wait
address=$(docker compose port sindrilab 8080)
printf '\nOpen http://localhost:%s and complete the Initial Setup Wizard.\n' "${address##*:}"
