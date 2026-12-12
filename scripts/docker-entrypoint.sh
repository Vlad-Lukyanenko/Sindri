#!/bin/sh
set -eu

DATA_DIR="${Storage__DataDirectory:-/app/data}"
KEYS_DIR="${DATA_DIR}/keys"

if [ "$(id -u)" = "0" ]; then
    mkdir -p "$DATA_DIR" "$KEYS_DIR"
    chown -R 10001:10001 "$DATA_DIR"
    chmod 700 "$KEYS_DIR"
    if [ -f "${DATA_DIR}/.jwt_secret" ]; then
        chmod 600 "${DATA_DIR}/.jwt_secret"
    fi
    for key_file in "${KEYS_DIR}"/*.xml; do
        if [ -f "$key_file" ]; then
            chmod 600 "$key_file"
        fi
    done

    export HOME=/app
    exec setpriv --reuid=10001 --regid=10001 --clear-groups --no-new-privs -- "$@"
fi

exec "$@"
