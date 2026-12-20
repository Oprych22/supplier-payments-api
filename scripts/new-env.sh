#!/usr/bin/env bash
# Writes .env with a random SA password and JWT key if it does not exist.
set -euo pipefail
cd "$(dirname "$0")/.."
[ -f .env ] && { echo ".env exists, leaving it"; exit 0; }
umask 077
printf 'MSSQL_SA_PASSWORD=Pw1!%s\nJWT_SIGNING_KEY=%s\n' "$(openssl rand -hex 16)" "$(openssl rand -base64 32)" > .env
echo ".env written"
