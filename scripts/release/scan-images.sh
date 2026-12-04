#!/usr/bin/env bash
# P15 (AC-P15-11, DD-P15-16, DD-P15-32): scan both release images, built fresh unless two image references are given.
# Trivy reads the OS packages (including the chiseled API image's manifests, which OSV-Scanner cannot) and the .NET and
# npm packages inside the images. Any finding fails, unless infrastructure/trivyignore.yaml waives it with a statement,
# an owner and an expiry. The lock files are scanned by OSV in scripts/ci/security.sh.
# usage: scan-images.sh [<api-image> <web-image>]
set -euo pipefail
ROOT=$(git -C "$(dirname "${BASH_SOURCE[0]}")" rev-parse --show-toplevel)
trivy=$(sed -n 's/^TRIVY=//p' "$ROOT/infrastructure/images.lock")
if (($# == 2)); then images=("$1" "$2"); else
  bash "$ROOT/scripts/release/build-images.sh" scan --release >/dev/null
  images=(resumiser-api:scan resumiser-web:scan)
fi
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
chmod 755 "$work"
cp "$ROOT/infrastructure/trivyignore.yaml" "$work/"
# Outside the repository: the vulnerability database holds sample tokens that gitleaks would report.
cache=${XDG_CACHE_HOME:-$HOME/.cache}/resumiser-trivy; mkdir -p "$cache"
status=0
for image in "${images[@]}"; do
  echo "== $image"
  docker save -o "$work/image.tar" "$image"
  chmod 644 "$work/image.tar"
  docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -v "$work:/scan:ro" -v "$cache:/cache" "$trivy" image --quiet \
    --cache-dir /cache --input /scan/image.tar --scanners vuln --ignorefile /scan/trivyignore.yaml --exit-code 1 --format table || status=$?
  rm -f "$work/image.tar"
done
echo "SCAN $([[ $status == 0 ]] && echo PASS || echo FAIL)"
exit "$status"
