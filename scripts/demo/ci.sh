#!/usr/bin/env bash
# INF-04 (ADR-058 Amendment 3): the one run step of .github/workflows/demo.yml. Writes the two input files from the
# environment demo's variables, then runs the same script a workstation would: up.sh, test.sh or down.sh --yes.
# The workflow passes its inputs as environment variables (DEMO_COMMAND, DEMO_CONFIRM), never into a command line.
# usage (GitHub Actions only): DEMO_COMMAND=up|test|down [DEMO_CONFIRM=<prefix>] scripts/demo/ci.sh
set -euo pipefail
# shellcheck source=scripts/demo/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

[[ -n ${GITHUB_ACTIONS:-} ]] || fail "ci.sh runs inside GitHub Actions only; on a workstation run scripts/demo/up.sh, test.sh or down.sh"
need jq
# The repository is public, and so are its run logs. DEMO_TFVARS_JSON is a secret, but GitHub masks only its whole
# value: mask each contact detail in it before Terraform can print one in a plan (INF-04 review R1).
if [[ -n ${DEMO_TFVARS_JSON:-} ]]; then
  while IFS= read -r value; do
    [[ -z $value ]] || echo "::add-mask::$value"
  done < <(jq -r '[.alert_email, .smtp_username, .smtp_sender] | map(select(type == "string")) | .[]' <<<"$DEMO_TFVARS_JSON" 2>/dev/null || true)
fi
for name in DEMO_TFVARS_JSON DEMO_BACKEND_HCL; do
  [[ -n ${!name:-} ]] || fail "preflight: $name of the environment demo is not set: run scripts/demo/bootstrap.sh <owner/repo> once"
done
jq -e 'type == "object"' <<<"$DEMO_TFVARS_JSON" >/dev/null 2>&1 || fail "preflight: DEMO_TFVARS_JSON is not a JSON object: run scripts/demo/bootstrap.sh again"
printf '%s\n' "$DEMO_TFVARS_JSON" >"$TF_DIR/terraform.tfvars.json"
printf '%s' "$DEMO_BACKEND_HCL" >"$TF_DIR/backend.hcl"

case ${DEMO_COMMAND:-} in
  up) exec bash "$HERE/up.sh" ;;
  test) exec bash "$HERE/test.sh" ;;
  down)
    prefix=$(jq -r '.prefix // empty' <<<"$DEMO_TFVARS_JSON")
    [[ -n $prefix && ${DEMO_CONFIRM:-} == "$prefix" ]] ||
      fail "down deletes the whole stand: enter its prefix ($prefix) in the field confirm; nothing was deleted"
    exec bash "$HERE/down.sh" --yes
    ;;
  *) fail "unknown command '${DEMO_COMMAND:-}': up, test or down" ;;
esac
