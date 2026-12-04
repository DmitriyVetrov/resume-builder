#!/usr/bin/env bash
# P14 AC-P14-04/05 (DD-P14-04): the real-stack acceptance suite in Chromium, Firefox and WebKit.
# Per engine: a fresh Compose project (Mongo, Azurite, Mailpit), the Release API in Production on 5090 and
# tests/e2e/real-stack/proxy.mjs on https://localhost:4180 as the ingress (DD-P14-17); the API restarts before each spec file, which resets the
# in-process sign-up limit (5 per 10 minutes per address, DD-P13-10). The stack always comes down.
# usage: [P14QA_GREP=title-regex] [P14QA_DEBUG=pw:browser] real-stack.sh [engine ...] [-- spec-file ...]   (defaults: every engine, every spec file)
set -uo pipefail
ROOT=$(git rev-parse --show-toplevel)
S=${P14QA_TMP:-${TMPDIR:-/tmp}/p14qa}; mkdir -p "$S"
P=resumiser-p14qa
API_DIR=$ROOT/backend/src/ResumeBuilder.Api/bin/Release/net10.0
IMG=$(sed -n 's/^PLAYWRIGHT=//p' "$ROOT/infrastructure/images.lock")

engines=(); specs=()
while (($#)); do if [[ $1 == -- ]]; then shift; specs=("$@"); break; fi; engines+=("$1"); shift; done
((${#engines[@]})) || engines=(chromium firefox webkit)
((${#specs[@]})) || mapfile -t specs < <(cd "$ROOT/tests/e2e/real-stack" && ls -1 *.spec.ts)

stop_pid() { local f=$1; if [[ -f $f ]]; then local pid; pid=$(cat "$f"); kill "$pid" 2>/dev/null || true; for _ in $(seq 50); do kill -0 "$pid" 2>/dev/null || break; sleep 0.2; done; kill -9 "$pid" 2>/dev/null || true; rm -f "$f"; fi; }
wait_free() { for _ in $(seq 100); do ss -ltn | grep -qE ":$1 " || return 0; sleep 0.2; done; echo "port $1 still busy" >&2; return 1; }

api_start() {
  wait_free 5090 || return 1
  # Only the API is backgrounded (`cd` first), so the recorded PID is dotnet's own and stop_pid stops it.
  local from; from=$(wc -l < "$S/qa-api.log")
  (cd "$API_DIR" || exit 1; env ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS=http://127.0.0.1:5090 \
    "Mongo__ConnectionString=mongodb://127.0.0.1:27017/?replicaSet=rs0&directConnection=true" \
    Blob__ConnectionString=UseDevelopmentStorage=true \
    Email__Smtp__Host=127.0.0.1 Email__Smtp__Port=1025 Email__Smtp__Sender=noreply@resumiser.invalid Email__Smtp__EnableSsl=false \
    Accounts__PublicBaseUrl=https://localhost:4180 "Accounts__DataProtection__KeyDirectory=$S/qa-keys" \
    ReverseProxy__TrustedProxies__0=127.0.0.1 \
    nohup dotnet ResumeBuilder.Api.dll >> "$S/qa-api.log" 2>&1 < /dev/null & echo $! > "$S/qa-api.pid")
  for _ in $(seq 150); do curl -fsS http://127.0.0.1:5090/api/v1/health/ready >/dev/null 2>&1 && break; sleep 0.2; done
  if tail -n +"$((from + 1))" "$S/qa-api.log" | grep -qi "address already in use"; then echo "API did not bind" >&2; return 1; fi
  curl -fsS http://127.0.0.1:5090/api/v1/health/ready >/dev/null || { echo "API not ready" >&2; tail -20 "$S/qa-api.log" >&2; return 1; }
}

down() {
  stop_pid "$S/qa-proxy.pid"; stop_pid "$S/qa-api.pid"
  docker compose -p $P -f "$ROOT/docker-compose.yml" down -v --remove-orphans >/dev/null 2>&1
  wait_free 5090; wait_free 4180
}

up() {
  wait_free 4180 || return 1
  docker compose -p $P -f "$ROOT/docker-compose.yml" up -d --wait mongo azurite mailpit || return 1
  rm -rf "$S/qa-keys"; mkdir -p "$S/qa-keys"; : > "$S/qa-api.log"
  api_start || return 1
  (cd "$ROOT" || exit 1; RESUMISER_PROXY_TLS_KEY=$S/qa-tls.key RESUMISER_PROXY_TLS_CERT=$S/qa-tls.crt nohup node tests/e2e/real-stack/proxy.mjs frontend/dist 4180 5090 > "$S/qa-proxy.log" 2>&1 < /dev/null & echo $! > "$S/qa-proxy.pid")
  for _ in $(seq 50); do curl -kfsS https://127.0.0.1:4180/ >/dev/null 2>&1 && break; sleep 0.2; done
}

trap down EXIT
cd "$ROOT"
# DD-P14-17: a throwaway certificate for the HTTPS ingress (WebKit keeps no `Secure` cookie from http://localhost).
openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj /CN=localhost -addext subjectAltName=DNS:localhost \
  -keyout "$S/qa-tls.key" -out "$S/qa-tls.crt" >/dev/null 2>&1 || { echo "certificate failed" >&2; exit 2; }
dotnet build backend/src/ResumeBuilder.Api -c Release -v quiet -nologo >/dev/null || { echo "API build failed" >&2; exit 2; }
npm run build --prefix frontend >/dev/null 2>&1 || { echo "frontend build failed" >&2; exit 2; }
npm ci --prefix tests/e2e --ignore-scripts --no-audit --no-fund >/dev/null || exit 2
docker run --rm -v "$ROOT:/work" -w /work "$IMG" rm -rf tests/e2e/test-results

failed=0
for engine in "${engines[@]}"; do
  down; up || { echo "stack up failed for $engine" >&2; failed=1; continue; }
  for spec in "${specs[@]}"; do
    stop_pid "$S/qa-api.pid"; api_start || { echo "API restart failed before $spec" >&2; failed=1; continue; }
    echo "== $engine $spec"
    docker run --rm --ipc=host --network host --user "$(id -u):$(id -g)" -e HOME=/tmp \
      -e RESUMISER_QA_EVIDENCE="${RESUMISER_QA_EVIDENCE:-}" -e RESUMISER_REAL_URL=https://localhost:4180 -e DEBUG="${P14QA_DEBUG:-}" -v "$ROOT:/work" -w /work/tests/e2e "$IMG" \
      npx playwright test -c playwright.real.config.ts --project="$engine" "real-stack/$spec" ${P14QA_GREP:+-g "$P14QA_GREP"} --output="test-results/real-$engine-${spec%.spec.ts}"
    rc=$?; echo "== $engine $spec exit $rc"; ((rc)) && failed=1
  done
done
echo "RESULT $([[ $failed == 0 ]] && echo PASS || echo FAIL)"
exit $failed
