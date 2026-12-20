#!/usr/bin/env bash
# Runs the black-box eval against the compose stack. Args pass through, e.g.:
#   scripts/eval.sh --runs 3 --note "baseline"
#   scripts/eval.sh --cases C1,C2 --runs 1
set -euo pipefail
cd "$(dirname "$0")/.."
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet run --project evals/Payments.Evals -c Release -- "$@"
