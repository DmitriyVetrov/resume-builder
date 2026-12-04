#!/usr/bin/env bash
# P15 (AC-P15-06, ADR-057 §5–§6, DD-P15-40, DD-P15-41): deploy one release and smoke it. It never reads what is
# running and never rolls back by itself; on any failure it stops and says what to do (runbook §10–§11).
#   deploy.sh --infrastructure      first release, step 1: the template without the apps (registry, Key Vault, storage,
#                                   network, logs); then the owner writes the Key Vault secrets
#   deploy.sh                       build both images from this checkout (HEAD), scan, push, deploy, smoke
#   deploy.sh --images <api> <web>  deploy two registry digests (what rollback.sh calls); RELEASE_GIT_SHA names the release
# Required: AZURE_CLIENT_ID AZURE_TENANT_ID AZURE_SUBSCRIPTION_ID RESOURCE_GROUP ACR_NAME PUBLIC_ORIGIN DEPLOY_PARAMETERS
# (names and IDs, never a secret: infrastructure/azure/main.parameters.example.json). ACR_NAME is the template's
# registry, `<prefix>registry`. GitHub Actions logs in with the job's OIDC token; elsewhere an `az login` is used.
# One release at a time per environment: the workflow serialises runs (concurrency group `production`).
set -euo pipefail
missing=()
for name in AZURE_CLIENT_ID AZURE_TENANT_ID AZURE_SUBSCRIPTION_ID RESOURCE_GROUP ACR_NAME PUBLIC_ORIGIN DEPLOY_PARAMETERS; do
  [[ -n ${!name:-} ]] || missing+=("$name")
done
if ((${#missing[@]})); then echo "deploy: missing ${missing[*]}" >&2; exit 2; fi
ROOT=$(git -C "$(dirname "${BASH_SOURCE[0]}")" rev-parse --show-toplevel)
cd "$ROOT"
TMPD=$(mktemp -d); trap 'rm -rf "$TMPD"' EXIT
# shellcheck source=scripts/release/lib.sh
source scripts/release/lib.sh
records=${RELEASE_RECORDS:-$ROOT/release-records}; mkdir -p "$records"
log() { echo "[$(date -u +%T)] deploy: $*"; }
untouched() { log "$1; stopped before the deployment, the apps were not touched"; exit 1; }
mode=${1:-build}

case $mode in
  --images)
    api=${2:?api image}; web=${3:?web image}
    # The release is the record's (rollback.sh) or given explicitly, never guessed from this checkout (delta 7).
    sha=${RELEASE_GIT_SHA:-}
    [[ -n $sha ]] || { echo "deploy: --images needs RELEASE_GIT_SHA, the commit of those images" >&2; exit 2; }
    # Azure pulls these: never a local image ID on this path.
    if ! { image_ref_ok "$api" && image_ref_ok "$web"; }; then echo "deploy: not deployable digests: '$api' '$web'" >&2; exit 2; fi ;;
  --infrastructure|build) sha=$(git rev-parse HEAD) ;;
  *) echo "usage: deploy.sh [--infrastructure | --images <api> <web>]" >&2; exit 2 ;;
esac
[[ $sha =~ ^[0-9a-f]{40}$ ]] || { echo "deploy: release is not a commit: '$sha'" >&2; exit 2; }

if [[ -n ${ACTIONS_ID_TOKEN_REQUEST_URL:-} ]]; then
  token=$(curl -fsS -H "Authorization: bearer $ACTIONS_ID_TOKEN_REQUEST_TOKEN" "$ACTIONS_ID_TOKEN_REQUEST_URL&audience=api://AzureADTokenExchange" | jq -r .value) \
    || untouched "the GitHub OIDC token could not be read"
  az login --service-principal -u "$AZURE_CLIENT_ID" -t "$AZURE_TENANT_ID" --federated-token "$token" --output none \
    || untouched "the Azure login failed"
fi
az account set --subscription "$AZURE_SUBSCRIPTION_ID" || untouched "the subscription could not be selected"
template() { # deployApps api web
  az deployment group create -g "$RESOURCE_GROUP" -n "release-${sha:0:12}-$(date -u +%Y%m%d%H%M%S)" \
    -f infrastructure/azure/main.bicep -p "@$DEPLOY_PARAMETERS" -p deployApps="$1" apiImage="$2" webImage="$3" release="$sha" --output none
}

if [[ $mode == --infrastructure ]]; then
  log "deploying the infrastructure without the apps"
  # The apps are skipped, so their image parameters are placeholders that nothing pulls.
  template false none none || { log "the infrastructure deployment failed; no app was deployed"; exit 1; }
  log "done: write the Key Vault secrets (runbook §10), then run deploy.sh"
  exit 0
fi

if [[ $mode == build ]]; then
  # The registry comes from the template (--infrastructure). Absent: say so. A failed lookup: stop, never write.
  if ! registry=$(az acr show -n "$ACR_NAME" -g "$RESOURCE_GROUP" --query loginServer -o tsv 2>"$TMPD/acr.err"); then
    if grep -q 'ResourceNotFound' "$TMPD/acr.err"; then untouched "no registry $ACR_NAME: run deploy.sh --infrastructure first (runbook §10)"; fi
    untouched "cannot read the registry $ACR_NAME"
  fi
  log "building $sha"
  bash scripts/release/build-images.sh "$sha" --release || untouched "the build failed"
  bash "${RELEASE_SCAN:-scripts/release/scan-images.sh}" "resumiser-api:$sha" "resumiser-web:$sha" || untouched "the image scan failed"
  az acr login -n "$ACR_NAME" --output none || untouched "the registry login failed"
  for app in api web; do
    docker tag "resumiser-$app:$sha" "$registry/resumiser-$app:$sha" || untouched "tagging failed"
    docker push -q "$registry/resumiser-$app:$sha" >/dev/null || untouched "the push failed"
  done
  # The digest of exactly what was pushed, from the registry itself (a local image can have several references).
  api_digest=$(az acr repository show -n "$ACR_NAME" --image "resumiser-api:$sha" --query digest -o tsv) || untouched "cannot read the pushed digests"
  web_digest=$(az acr repository show -n "$ACR_NAME" --image "resumiser-web:$sha" --query digest -o tsv) || untouched "cannot read the pushed digests"
  api="$registry/resumiser-api@$api_digest"; web="$registry/resumiser-web@$web_digest"
  if ! { image_ref_ok "$api" && image_ref_ok "$web"; }; then untouched "the registry returned no digests"; fi
fi

# The record is written and published before anything changes, so a half-finished attempt can always be repaired
# (runbook §11), also after the hosted runner is gone: it is in the job log and the job summary.
record=$records/release-${sha:0:12}-$(date -u +%Y%m%dT%H%M%SZ)-$$.json
publish() {
  jq -n --arg sha "$sha" --arg api "$api" --arg web "$web" --arg at "$(date -u +%FT%TZ)" \
    '{gitSha: $sha, apiImage: $api, webImage: $web, startedAt: $at, status: "pending"}' > "$record" || return 1
  echo "RELEASE RECORD BEGIN"; cat "$record"; echo "RELEASE RECORD END"
  if [[ -n ${GITHUB_STEP_SUMMARY:-} ]]; then
    { echo '### Release record (pending)'; echo '```json'; cat "$record"; echo '```'; } >> "$GITHUB_STEP_SUMMARY" || return 1
  fi
}
publish 2>/dev/null || untouched "the release record could not be published"
stop() {
  log "$1. Nothing was rolled back."
  log "to return to an earlier release: save its record (job summary, status deployed) as previous.json, then run"
  log "  bash scripts/release/rollback.sh previous.json"
  log "to retry this release: save the record printed above as this.json and run bash scripts/release/rollback.sh this.json"
  exit 1
}

# One template; `web` depends on `api` in it, so the API is switched first.
log "deploying api $api, web $web, release $sha"
template true "$api" "$web" || stop "the deployment failed; the apps may be on two releases"
bash "${RELEASE_SMOKE:-scripts/release/smoke.sh}" "$PUBLIC_ORIGIN" || stop "the smoke test failed"

# Success only once the record says so.
if ! { jq '.status = "deployed" | .deployedAt = (now | todate)' "$record" > "$record.tmp" && mv "$record.tmp" "$record"; }; then
  log "the release is live and smoked, but its record could not be marked deployed: keep the record printed above"
  exit 1
fi
if [[ -n ${GITHUB_STEP_SUMMARY:-} ]]; then { echo '### Release record (deployed)'; echo '```json'; cat "$record"; echo '```'; } >> "$GITHUB_STEP_SUMMARY"; fi
log "released $sha"
