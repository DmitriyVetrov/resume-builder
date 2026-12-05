#!/usr/bin/env bash
# INF-01 (ADR-058, DD-INF-09, DD-INF-16): remove the demo stand: terraform destroy (Azure resource group, Atlas project
# and cluster, Entra SMTP application), purge the soft-deleted Key Vault so its name is free again, and confirm that the
# resource group is gone.
# usage: scripts/demo/down.sh [--yes] [--delete-packages]
#   --yes              do not ask (otherwise type the prefix to confirm)
#   --delete-packages  also delete the GHCR packages resumiser-api and resumiser-web (gh with delete:packages)
set -euo pipefail
# shellcheck source=scripts/demo/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

yes=0 packages=0
for arg in "$@"; do
  case $arg in
    --yes) yes=1 ;;
    --delete-packages) packages=1 ;;
    *) fail "usage: scripts/demo/down.sh [--yes] [--delete-packages]" ;;
  esac
done

stage "preflight"
need terraform az jq
((packages == 0)) || need gh
ci_login
tf_init
read_inputs
check_subscription
check_atlas_credentials
rg=$(tf output -raw resource_group_name 2>/dev/null) || rg=$PREFIX-demo
vault=$(tf output -raw key_vault_name 2>/dev/null) || vault=$PREFIX-vault

if ((yes == 0)); then
  echo "This deletes everything of the demo stand: resource group $rg (subscription $SUBSCRIPTION_ID), the Atlas project"
  echo "$PREFIX-demo with its cluster and data, and the Entra application $PREFIX-smtp. It cannot be undone."
  printf 'Type the prefix (%s) to continue: ' "$PREFIX"
  read -r answer || answer=''
  [[ $answer == "$PREFIX" ]] || {
    echo "down: cancelled; nothing was deleted"
    exit 1
  }
fi

stage "terraform destroy"
# Destroy still evaluates the apps, whose image is required, and a fresh runner has no images.auto.tfvars.json from up:
# placeholder digests in the form the variables accept (github_owner is lowercase already); nothing is deployed from
# them (DD-INF4-19).
zero=$(printf '0%.0s' {1..64})
tf destroy -input=false -auto-approve \
  -var "api_image=ghcr.io/$OWNER/resumiser-api@sha256:$zero" -var "web_image=ghcr.io/$OWNER/resumiser-web@sha256:$zero" || fail "terraform destroy failed; run scripts/demo/down.sh again (README, Troubleshooting)"

stage "purge the Key Vault"
deleted=$(az keyvault list-deleted --subscription "$SUBSCRIPTION_ID" --resource-type vault --query "length([?name=='$vault'])" -o tsv) ||
  fail "cannot list deleted Key Vaults"
if [[ $deleted != 0 ]]; then
  az keyvault purge --name "$vault" --location "$LOCATION" --subscription "$SUBSCRIPTION_ID" --output none ||
    fail "purging $vault failed; the name stays taken until it is purged (README, Troubleshooting)"
  echo "down: purged $vault"
else
  echo "down: $vault is not soft-deleted (already purged)"
fi

stage "check"
[[ $(az group exists --name "$rg" --subscription "$SUBSCRIPTION_ID") == false ]] || fail "resource group $rg still exists"
echo "down: resource group $rg is gone"

if ((packages)); then
  stage "delete the GHCR packages"
  for package in resumiser-api resumiser-web; do
    gh api --method DELETE "/user/packages/container/$package" --silent ||
      echo "down: could not delete $package (already gone, or the token lacks delete:packages: gh auth refresh --scopes delete:packages)" >&2
  done
fi
echo "DOWN PASS"
