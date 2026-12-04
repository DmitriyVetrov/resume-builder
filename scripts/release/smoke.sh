#!/usr/bin/env bash
# P15 (AC-P15-07, ADR-057 §5): the smoke test after every deploy and rollback, against the public origin.
# It creates one synthetic account (@example.invalid), one blank resume, and deletes the account at the end.
# usage: smoke.sh <https-origin> [<http-origin>]     SMOKE_INSECURE=1 accepts a self-signed certificate (rehearsal)
set -euo pipefail
ORIGIN=${1:?usage: smoke.sh <https-origin> [<http-origin>]}
ORIGIN=${ORIGIN%/}
HTTP_ORIGIN=${2:-http://${ORIGIN#https://}}
INSECURE=${SMOKE_INSECURE:-0}
TMPD=$(mktemp -d); trap 'rm -rf "$TMPD"' EXIT
# shellcheck source=scripts/release/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
k=(); [[ $INSECURE == 1 ]] && k=(-k)
step() { echo "smoke: $*"; }

step "HTTP is redirected to HTTPS"
read -r code location < <(curl -sS "${k[@]}" -o /dev/null -w '%{http_code} %{redirect_url}\n' "$HTTP_ORIGIN/resumes") || fail "no answer on $HTTP_ORIGIN"
[[ $code =~ ^30[178]$ && $location == https://* ]] || fail "HTTP answered $code $location"

step "the SPA shell with its security headers"
JAR=$TMPD/anonymous
expect_status 200 "$(api GET /)" "GET /"
grep -q 'id="root"' "$TMPD/body" || fail "the SPA shell has no root element"
[[ $(header_value Content-Security-Policy) == *"connect-src 'self'"* ]] || fail "CSP: $(header_value Content-Security-Policy)"
[[ $(header_value Strict-Transport-Security) == *max-age=31536000* ]] || fail "HSTS: $(header_value Strict-Transport-Security)"
[[ $(header_value X-Frame-Options) == DENY ]] || fail "X-Frame-Options: $(header_value X-Frame-Options)"

step "health and routing to the API"
expect_status 200 "$(api GET /api/v1/health/live)" "liveness"
expect_status 200 "$(api GET /api/v1/health/ready)" "readiness"
expect_status 200 "$(api GET /.well-known/oauth-authorization-server)" "OAuth metadata"
[[ $(header_value Content-Type) == application/json* ]] || fail "the OAuth metadata route reached the web app"
# The issuer is the public origin (contracts/mcp/oauth.json), exactly; the message never repeats what came back.
jq -e --arg o "$ORIGIN" '.issuer == $o or .issuer == ($o + "/")' "$TMPD/body" >/dev/null || fail "OAuth issuer is not $ORIGIN"
# ASP.NET Core leaves HSTS off for loopback hosts (HstsOptions.ExcludedHosts), so the rehearsal's localhost skips this.
host=${ORIGIN#https://}; host=${host%%[:/]*}
if [[ $host != localhost && $host != 127.0.0.1 ]]; then
  [[ $(header_value Strict-Transport-Security) == *max-age=31536000* ]] || fail "API HSTS"
fi

step "sign up, log in, create, read, list, trash, delete the account"
email="smoke-$(date -u +%Y%m%dT%H%M%S)-$RANDOM@example.invalid"
password="smoke-$(uuid)"
new_jar
sign_up "$email" "$password"
log_in "$email" "$password"
create_resume "Smoke $(date -u +%FT%T)"
expect_status 200 "$(api GET "/api/v1/resumes/$RESUME_ID")" "read the resume"
[[ $(json .id) == "$RESUME_ID" ]] || fail "read another resume"
expect_status 200 "$(api GET /api/v1/resumes)" "list resumes"
jq -e --arg id "$RESUME_ID" '.items | any(.id == $id)' "$TMPD/body" >/dev/null || fail "the library lacks the new resume"
expect_status 200 "$(api DELETE "/api/v1/resumes/$RESUME_ID" "" "If-Match: $ETAG" "Idempotency-Key: $(uuid)")" "trash the resume"
delete_account "$password"
expect_status 200 "$(api GET /api/v1/session)" "session after deletion"
[[ $(json .authenticated) == false ]] || fail "still signed in after the deletion request"
expect_status 401 "$(api POST /api/v1/auth/login "$(jq -cn --arg e "$email" --arg p "$password" '{email: $e, password: $p}')")" "login after deletion"

echo "SMOKE PASS $ORIGIN"
