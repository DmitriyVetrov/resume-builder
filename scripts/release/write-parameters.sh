#!/usr/bin/env bash
# P15 (DD-P15-10): write the deployment parameters from the `production` environment's variable DEPLOY_PARAMETERS_JSON
# to $DEPLOY_PARAMETERS. They are names and IDs (domain, alert address, Atlas endpoint service), never a secret, but
# environment-specific and partly personal (the alert address), so they are not committed.
set -euo pipefail
: "${DEPLOY_PARAMETERS:?}" "${DEPLOY_PARAMETERS_JSON:?set the production environment variable DEPLOY_PARAMETERS_JSON}"
mkdir -p "$(dirname "$DEPLOY_PARAMETERS")"
jq -e '.parameters | type == "object"' <<<"$DEPLOY_PARAMETERS_JSON" >/dev/null || { echo "DEPLOY_PARAMETERS_JSON is not a parameters file" >&2; exit 2; }
printf '%s\n' "$DEPLOY_PARAMETERS_JSON" > "$DEPLOY_PARAMETERS"
