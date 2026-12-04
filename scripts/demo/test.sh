#!/usr/bin/env bash
# INF-01 (ADR-058, DD-INF-19): is the demo stand up? Liveness and readiness on the public origin, retried while the
# apps start from zero replicas (bounded), then the release smoke test scripts/release/smoke.sh, unchanged.
# The smoke test signs up a synthetic @example.invalid account, creates and trashes a resume, and deletes the account;
# it needs no delivered e-mail. Last (INF-02), a probe shows that a forged X-Forwarded-For does not reach the API, and the
# API's audit log in Log Analytics shows that it records the caller's public address, not the ingress's.
# usage: scripts/demo/test.sh [<origin>]       default: the public_origin output of infrastructure/terraform
#        DEMO_READY_TIMEOUT=<seconds>          how long to wait for a cold start (default 300)
set -euo pipefail
# shellcheck source=scripts/demo/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

need curl jq
ci_login
if (($#)); then
  origin=$1
else
  need terraform
  tf_init
  origin=$(tf output -raw public_origin 2>/dev/null) || fail "no public_origin output: run scripts/demo/up.sh first, or pass the origin"
fi
origin=${origin%/}
# No state gives an empty output, not an error: never wait for a stand that does not exist.
[[ $origin =~ ^https?://[^/[:space:]]+$ ]] || fail "no demo stand to test (origin '${origin}'): run scripts/demo/up.sh first, or pass https://<host>"
timeout=${DEMO_READY_TIMEOUT:-300}
[[ $timeout =~ ^[0-9]+$ ]] || fail "DEMO_READY_TIMEOUT must be a number of seconds"

wait_for() { # path what
  local deadline=$((SECONDS + timeout)) code
  while :; do
    code=$(curl -sS -o /dev/null -w '%{http_code}' --max-time 30 "$origin$1" 2>/dev/null) || code=000
    if [[ $code == 200 ]]; then
      echo "test: $2 200"
      return 0
    fi
    ((SECONDS < deadline)) || fail "$2 on $origin$1 did not answer 200 within $timeout s (last: $code). The apps start from zero replicas; see README, Troubleshooting"
    sleep 3
  done
}

stage "health on $origin (a cold start can take a minute)"
wait_for /api/v1/health/live "liveness"
wait_for /api/v1/health/ready "readiness"

stage "release smoke test"
bash "$ROOT/scripts/release/smoke.sh" "$origin"

stage "forged X-Forwarded-For (ADR-058 Amendment 1)"
since=$(date -u +%Y-%m-%dT%H:%M:%SZ)
forwarded_header_probe "$origin"

stage "the address the API records (its audit log; logs arrive within minutes)"
need az terraform python3
workspace=$(tf output -raw log_analytics_workspace_id 2>/dev/null) || workspace=''
[[ $workspace =~ ^[0-9a-f-]{36}$ ]] || fail "no Log Analytics workspace in the Terraform state: run scripts/demo/up.sh first (README, Troubleshooting)"
ci_login # a fresh token: Log Analytics needs one after the probe and the waits above (DD-INF4-06)
# bash 3.2 (macOS) treats an empty array as unset under set -u, hence the ${…+…} form.
observed_address_check "$workspace" "$since" ${PROBE_TRACES[@]+"${PROBE_TRACES[@]}"}
echo "TEST PASS $origin"
