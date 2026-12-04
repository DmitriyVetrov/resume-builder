#!/usr/bin/env bash
# P15 (ADR-057 §1): build both release images from this checkout. --release pulls the bases again and uses no cache,
# so no stale layer reaches a scan or a registry (memory "CI false failures": a cached `apk upgrade` layer).
# usage: build-images.sh <tag> [--release]   -> resumiser-api:<tag>, resumiser-web:<tag>
set -euo pipefail
ROOT=$(git -C "$(dirname "${BASH_SOURCE[0]}")" rev-parse --show-toplevel)
tag=${1:?usage: build-images.sh <tag> [--release]}
fresh=(); [[ ${2:-} == --release ]] && fresh=(--pull --no-cache)
docker build "${fresh[@]}" -q --build-context contracts="$ROOT/contracts" -t "resumiser-api:$tag" -f "$ROOT/backend/Dockerfile" "$ROOT/backend"
docker build "${fresh[@]}" -q -t "resumiser-web:$tag" -f "$ROOT/frontend/Dockerfile" "$ROOT/frontend"
