#!/usr/bin/env bash
# P15 (DD-P15-07): the Bicep compiler, pinned by version and checksum, downloaded once into .cache/bicep/.
# usage: bicep.sh <bicep arguments>   e.g. bicep.sh build infrastructure/azure/main.bicep --stdout
set -euo pipefail
ROOT=$(git -C "$(dirname "${BASH_SOURCE[0]}")" rev-parse --show-toplevel)
BICEP_VERSION=0.49.2
BICEP_SHA256=0ab9de90c2493f206f8281bae74f9ee2d5ed3605548dab1adf41fef185e1f7c5
bin=$ROOT/.cache/bicep/bicep
if [[ ! -x $bin ]] || ! echo "$BICEP_SHA256  $bin" | sha256sum -c --status; then
  mkdir -p "$(dirname "$bin")"
  curl -fsSL -o "$bin.download" "https://github.com/Azure/bicep/releases/download/v$BICEP_VERSION/bicep-linux-x64"
  echo "$BICEP_SHA256  $bin.download" | sha256sum -c --status || { echo "bicep: checksum mismatch" >&2; rm -f "$bin.download"; exit 1; }
  chmod 755 "$bin.download"; mv "$bin.download" "$bin"
fi
cd "$ROOT"
exec "$bin" "$@"
