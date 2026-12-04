#!/usr/bin/env bash
# INF-01 (ADR-058): shared by up.sh, test.sh and down.sh. Source it; it never prints a secret.
# The checkout root is derived from this file's location, so the scripts work from any directory.

HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
ROOT=$(cd "$HERE/../.." && pwd)
TF_DIR=$ROOT/infrastructure/terraform
export ROOT
# shellcheck source=scripts/release/lib.sh
source "$ROOT/scripts/release/lib.sh" # fail, image_ref_ok

stage() { echo "== $*"; }

need() { # tool...
  local tool
  for tool in "$@"; do
    command -v "$tool" >/dev/null 2>&1 || fail "preflight: $tool is not installed (infrastructure/terraform/README.md, Prerequisites)"
  done
}

tf() { terraform -chdir="$TF_DIR" "$@"; }

# INF-04: the state is remote (backend.hcl, written by bootstrap.sh or by ci.sh in the workflow).
tf_init() {
  local log
  [[ -s $TF_DIR/backend.hcl ]] ||
    fail "preflight: no remote state configured (infrastructure/terraform/backend.hcl): run scripts/demo/bootstrap.sh <owner/repo> once (README, GitHub Actions)"
  log=$(mktemp)
  if ! tf init -input=false -lockfile=readonly -reconfigure -backend-config=backend.hcl -no-color >"$log" 2>&1; then
    cat "$log" >&2
    rm -f "$log"
    fail "preflight: terraform init failed"
  fi
  rm -f "$log"
}

# The non-secret inputs, read by Terraform itself from terraform.tfvars, terraform.tfvars.json, *.auto.tfvars(.json)
# and TF_VAR_*. Sets SUBSCRIPTION_ID, PREFIX, OWNER, LOCATION, and TFVARS_JSON (every non-secret input that is set,
# for bootstrap.sh). It evaluates a copy of variables.tf and the input files in a scratch folder, so it needs neither
# `terraform init` nor the remote state, which may not exist yet (INF-04 review R1). TF_INPUT=0: a missing input must
# not turn into a prompt that reads the query below as its answer; it comes back unknown, so only a string literal is
# an answer.
# shellcheck disable=SC2034 # read by the scripts that source this file
read_inputs() {
  local answer errors scratch file
  scratch=$(mktemp -d)
  errors=$(mktemp)
  for file in "$TF_DIR"/variables.tf "$TF_DIR"/terraform.tfvars "$TF_DIR"/terraform.tfvars.json "$TF_DIR"/*.auto.tfvars "$TF_DIR"/*.auto.tfvars.json; do
    if [[ -f $file ]]; then
      cp "$file" "$scratch/"
    fi
  done
  answer=$(TF_INPUT=0 terraform -chdir="$scratch" console -no-color <<<'jsonencode({for k, v in {subscription_id = var.subscription_id, prefix = var.prefix, github_owner = var.github_owner, alert_email = var.alert_email, atlas_org_id = var.atlas_org_id, location = var.location, atlas_region = var.atlas_region, budget_amount = var.budget_amount, email_mode = var.email_mode, smtp_host = var.smtp_host, smtp_port = var.smtp_port, smtp_username = var.smtp_username, smtp_sender = var.smtp_sender, entra_owner_ids = var.entra_owner_ids} : k => v if v != null && v != ""})' 2>"$errors") || true
  rm -rf "$scratch"
  if [[ $answer != \"* ]] || ! answer=$(jq -ec 'fromjson | select(type == "object")' <<<"$answer" 2>/dev/null); then
    cat "$errors" >&2
    rm -f "$errors"
    fail "preflight: Terraform cannot read the inputs (its message, if any, is above): copy infrastructure/terraform/terraform.tfvars.example to terraform.tfvars and set every required value (README, Inputs)"
  fi
  rm -f "$errors"
  TFVARS_JSON=$answer
  SUBSCRIPTION_ID=$(jq -r '.subscription_id // empty' <<<"$answer")
  PREFIX=$(jq -r '.prefix // empty' <<<"$answer")
  OWNER=$(jq -r '.github_owner // empty' <<<"$answer")
  LOCATION=$(jq -r '.location // empty' <<<"$answer")
}

# INF-04 (DD-INF4-02): inside GitHub Actions, sign in with the job's OIDC token: no cloud secret exists. Terraform's
# providers and its backend fetch their own fresh tokens (ARM_USE_OIDC). A federated az login cannot refresh once the
# OIDC token has expired, so a long script calls this again before az needs a new token (DD-INF4-06). Elsewhere a no-op.
ci_login() {
  [[ -n ${ACTIONS_ID_TOKEN_REQUEST_URL:-} ]] || return 0
  local name token answer
  for name in AZURE_CLIENT_ID AZURE_TENANT_ID AZURE_SUBSCRIPTION_ID ACTIONS_ID_TOKEN_REQUEST_TOKEN; do
    [[ -n ${!name:-} ]] || fail "preflight: $name is not set (the environment demo's variables: run scripts/demo/bootstrap.sh)"
  done
  token=$(curl -fsS -H "Authorization: bearer $ACTIONS_ID_TOKEN_REQUEST_TOKEN" "$ACTIONS_ID_TOKEN_REQUEST_URL&audience=api://AzureADTokenExchange" 2>/dev/null |
    jq -r '.value // empty') || token=''
  [[ -n $token ]] || fail "preflight: the GitHub OIDC token could not be read (the workflow needs permissions: id-token: write)"
  # Entra's answer names the subject it got and the reason; the token is redacted in case az ever repeats it.
  if ! answer=$(az login --service-principal -u "$AZURE_CLIENT_ID" -t "$AZURE_TENANT_ID" --federated-token "$token" --output none 2>&1); then
    printf '%s\n' "${answer//"$token"/***}" >&2
    fail "preflight: the Azure login with the OIDC token failed (the federated credential of $AZURE_CLIENT_ID: run scripts/demo/bootstrap.sh)"
  fi
  az account set --subscription "$AZURE_SUBSCRIPTION_ID" >/dev/null 2>&1 || fail "preflight: cannot select subscription $AZURE_SUBSCRIPTION_ID"
  export ARM_USE_OIDC=true ARM_CLIENT_ID=$AZURE_CLIENT_ID ARM_TENANT_ID=$AZURE_TENANT_ID ARM_SUBSCRIPTION_ID=$AZURE_SUBSCRIPTION_ID
}

check_subscription() {
  local current
  current=$(az account show --query id -o tsv 2>/dev/null) || fail "preflight: not signed in to Azure: run az login"
  [[ -n $current ]] || fail "preflight: not signed in to Azure: run az login"
  [[ $current == "$SUBSCRIPTION_ID" ]] ||
    fail "preflight: az is on subscription $current, the inputs say $SUBSCRIPTION_ID: run az account set --subscription $SUBSCRIPTION_ID"
}

check_atlas_credentials() {
  local public=${MONGODB_ATLAS_PUBLIC_API_KEY:-${MONGODB_ATLAS_PUBLIC_KEY:-}}
  local private=${MONGODB_ATLAS_PRIVATE_API_KEY:-${MONGODB_ATLAS_PRIVATE_KEY:-}}
  [[ -n $public && -n $private ]] && return 0
  [[ -n ${MONGODB_ATLAS_CLIENT_ID:-} && -n ${MONGODB_ATLAS_CLIENT_SECRET:-} ]] && return 0
  fail "preflight: Atlas API credentials missing: export MONGODB_ATLAS_PUBLIC_API_KEY and MONGODB_ATLAS_PRIVATE_API_KEY (or MONGODB_ATLAS_CLIENT_ID and MONGODB_ATLAS_CLIENT_SECRET)"
}

# The GitHub token that pushes to GHCR: GHCR_TOKEN, else the gh CLI's. Printed nowhere.
ghcr_token() {
  if [[ -n ${GHCR_TOKEN:-} ]]; then
    printf '%s' "$GHCR_TOKEN"
  elif command -v gh >/dev/null 2>&1 && gh auth token 2>/dev/null; then
    :
  else
    fail "preflight: no GitHub token: export GHCR_TOKEN (a classic token with write:packages) or run gh auth login --scopes write:packages"
  fi
}

# Can an anonymous client pull this digest? Only a public package allows that (DD-INF-07). Returns 0 when it can,
# 1 when the registry refuses an anonymous client (401, 403, 404: private, or not there), and 2 when the question
# got no answer (no connection, a timeout, a 5xx): that says nothing about the package (review R1).
anonymous_pull() { # owner package digest
  local answer code token
  answer=$(curl -sS --max-time 30 -w '\n%{http_code}' "https://ghcr.io/token?scope=repository:$1/$2:pull" 2>/dev/null) || return 2
  code=${answer##*$'\n'}
  case $code in
    200) ;;
    401 | 403 | 404) return 1 ;;
    *) return 2 ;;
  esac
  token=$(jq -r '.token // empty' <<<"${answer%$'\n'*}" 2>/dev/null) || return 2
  [[ -n $token ]] || return 2
  code=$(curl -sS --max-time 30 -o /dev/null -w '%{http_code}' -I -H "Authorization: Bearer $token" \
    -H 'Accept: application/vnd.oci.image.index.v1+json, application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json, application/vnd.docker.distribution.manifest.list.v2+json' \
    "https://ghcr.io/v2/$1/$2/manifests/$3" 2>/dev/null) || return 2
  case $code in
    200) return 0 ;;
    401 | 403 | 404) return 1 ;;
    *) return 2 ;;
  esac
}

# ADR-058 Amendment 1 (INF-02 review R1): the demo API trusts forwarded headers from every address. That is safe only
# if the ingress appends the caller's real address, which the API then reads (ForwardLimit 1). 25 failed logins for
# fresh @example.invalid addresses, each with another forged address: if the ingress appends, they all count against
# the caller's one address, and the per-address login limit (10 a minute) answers 429. Without a 429, a forged
# address reached the API. Sets PROBE_TRACES to the traceId of each 401: the API writes the same ID into the audit
# line of that login (review D3). It leaves the caller's own address limited for a minute.
forwarded_header_probe() { # origin
  local i code trace seen limited=0
  PROBE_TRACES=()
  ORIGIN=$1
  TMPD=$(mktemp -d)
  new_jar
  for i in $(seq 1 25); do
    code=$(api POST /api/v1/auth/login "$(jq -cn --arg e "xff-probe-$(uuid)@example.invalid" '{email: $e, password: "not-the-password"}')" "X-Forwarded-For: 203.0.113.$i")
    case $code in
      401)
        trace=$(json '.traceId // empty' 2>/dev/null) || trace=''
        # It goes into a Log Analytics query, so only the characters of a W3C or ASP.NET trace ID pass.
        [[ $trace =~ ^[A-Za-z0-9:._-]{1,128}$ ]] || {
          rm -rf "$TMPD"
          fail "the forged X-Forwarded-For probe got a 401 without a usable trace ID"
        }
        for seen in ${PROBE_TRACES[@]+"${PROBE_TRACES[@]}"}; do
          [[ $seen != "$trace" ]] || {
            rm -rf "$TMPD"
            fail "the forged X-Forwarded-For probe got the same trace ID twice"
          }
        done
        PROBE_TRACES+=("$trace")
        ;;
      429)
        limited=1
        break
        ;;
      *)
        rm -rf "$TMPD"
        fail "the forged X-Forwarded-For probe got an unexpected answer $code from POST /api/v1/auth/login (expected 401, then 429)"
        ;;
    esac
  done
  rm -rf "$TMPD"
  ((limited)) || fail "the ingress honours a forged X-Forwarded-For: 25 logins with forged addresses were never limited, so anyone can choose the address the API sees. Do not give this stand to testers; see ADR-058 Amendment 1"
  echo "test: forged X-Forwarded-For addresses are ignored (the login limit applied to the real caller after ${#PROBE_TRACES[@]} logins)"
}

# public, forged (the probe's 203.0.113.0/24) or internal: anything that is not a globally reachable unicast address in
# IANA's special-purpose registries (private, carrier-grade NAT, loopback, link-local, documentation, benchmarking,
# multicast, reserved, unspecified), or not an address at all. IPv4-mapped IPv6 is judged as its IPv4 address.
classify_address() { # address
  python3 -I -c '
import ipaddress, sys
try:
    a = ipaddress.ip_address(sys.argv[1].strip())
except ValueError:
    print("internal"); sys.exit()
if a.version == 6 and a.ipv4_mapped:
    a = a.ipv4_mapped
if a in ipaddress.ip_network("203.0.113.0/24"):
    print("forged")
elif a.is_global and not (a.is_private or a.is_multicast or a.is_reserved or a.is_loopback or a.is_link_local or a.is_unspecified):
    print("public")
else:
    print("internal")' "$1"
}

# INF-02 reviews D1 to D3: a 429 in forwarded_header_probe shows that forged addresses are ignored, not whose address
# the API sees. If the ingress replaced X-Forwarded-For with its own address, every tester would share one address's
# limits. Each failed login writes `security_audit login failure - <TraceId> <ClientIp> <at>`, with the traceId its 401
# carried. This waits, for at most DEMO_LOG_TIMEOUT seconds (default 600; logs reach Log Analytics within minutes),
# until the line of every probe trace is there, then requires each of their addresses to be public. Lines of other
# requests (the smoke test, other people) are neither counted nor judged.
observed_address_check() { # workspace-id since(UTC, ISO 8601) trace-id...
  local workspace=$1 since=$2 ids query answer rows found address kind deadline=$((SECONDS + ${DEMO_LOG_TIMEOUT:-600}))
  shift 2
  (($#)) || fail "the address check is inconclusive: the probe got no failed login to look for, because your address was already at its login limit. Wait a minute and run scripts/demo/test.sh again"
  ids=$(printf '%s\n' "$@" | jq -R . | jq -cs .)
  query="ContainerAppConsoleLogs_CL
| where TimeGenerated > datetime($since) - 1m and ContainerAppName_s == 'api' and Log_s has 'security_audit login failure'
| parse Log_s with * 'security_audit login failure ' AccountId:string ' ' TraceId:string ' ' ClientIp:string ' ' *
| where TraceId in (dynamic($ids))
| distinct TraceId, ClientIp"
  while :; do
    answer=$(az rest --method post --url "https://api.loganalytics.io/v1/workspaces/$workspace/query" --resource https://api.loganalytics.io \
      --body "$(jq -cn --arg q "$query" '{query: $q}')" -o json 2>/dev/null) || answer=''
    # The query already filters by trace; the answer is filtered again, so nothing else can count.
    rows=$(jq -r --argjson ids "$ids" '.tables[0].rows[] | select(.[0] as $t | any($ids[]; . == $t)) | "\(.[0]) \(.[1])"' <<<"$answer" 2>/dev/null) || rows=''
    found=$(jq -r --argjson ids "$ids" '[.tables[0].rows[] | .[0] | select(. as $t | any($ids[]; . == $t))] | unique | length' <<<"$answer" 2>/dev/null) || found=0
    [[ $found =~ ^[0-9]+$ ]] || found=0
    ((found >= $#)) && break
    ((SECONDS < deadline)) || fail "the probe's failed logins did not reach Log Analytics within ${DEMO_LOG_TIMEOUT:-600} s ($found of $#): run scripts/demo/test.sh again in a few minutes (README, Troubleshooting)"
    sleep "${DEMO_LOG_POLL:-20}"
  done
  while read -r _ address; do
    kind=$(classify_address "$address")
    [[ $kind != forged ]] || fail "the API recorded the forged address $address: a forged X-Forwarded-For reaches it. Do not give this stand to testers; see ADR-058 Amendment 1"
    [[ $kind == public ]] || fail "the API recorded '$address', which is not your public address: the ingress replaced X-Forwarded-For with its own, so all testers share one address's limits and the audit log cannot tell them apart. See ADR-058 Amendment 1"
  done <<<"$rows"
  echo "test: the API records your public address, not the ingress's or a forged one (all $# probe logins)"
}
