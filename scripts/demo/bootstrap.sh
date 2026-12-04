#!/usr/bin/env bash
# INF-04 (ADR-058 Amendment 3): one-time setup so that the demo stand runs from GitHub Actions as well as from this
# workstation, on one shared state. Run once by the owner, signed in with az as Owner of the subscription and with gh
# as an admin of the repository. Safe to run again: it creates only what is missing and refreshes the variables and
# secrets.
#   1. state: resource group <prefix>-tfstate, storage account <prefix>tfstate (no public blob access, no shared keys,
#      blob versioning), container tfstate; you get Storage Blob Data Contributor on it;
#   2. identity: Entra application <prefix>-github-demo with a federated credential for repo:<owner/repo>:environment:demo,
#      Owner on the subscription, Storage Blob Data Contributor on the state, Microsoft Graph Application.ReadWrite.OwnedBy
#      (it creates and deletes only its own applications: the ACS SMTP one) with admin consent;
#   0. first, GitHub's environment demo is reconciled to deployments from the branch main only;
#   3. GitHub: the environment's variables (IDs only) and secrets (the inputs, which hold your e-mail, and the keys
#      from this shell's environment), passed to gh on stdin; the workstation and the workflow both own the ACS SMTP
#      application (entra_owner_ids, also written to owners.auto.tfvars.json);
#   4. infrastructure/terraform/backend.hcl, and Terraform initialised on the remote state (a local state is migrated).
# usage: scripts/demo/bootstrap.sh <owner/repo>      e.g. scripts/demo/bootstrap.sh DmitriyVetrov/resume-builder
# Inputs: terraform.tfvars as for up.sh, and the secrets exported as for up.sh. It prints no secret.
set -euo pipefail
# shellcheck source=scripts/demo/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

repo=${1:-}
[[ $repo =~ ^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$ ]] || fail "usage: scripts/demo/bootstrap.sh <owner/repo>   (e.g. DmitriyVetrov/resume-builder)"

stage "preflight"
need terraform az gh jq
read_inputs # needs no state: none may exist yet
check_subscription
check_atlas_credentials
gh auth status >/dev/null 2>&1 || fail "preflight: gh is not signed in: gh auth login"
repo_owner=$(tr '[:upper:]' '[:lower:]' <<<"${repo%%/*}")
[[ $repo_owner == "$OWNER" ]] ||
  fail "preflight: github_owner ($OWNER) is not the repository's owner ($repo_owner): the workflow pushes images with the repository's token"
tenant=$(az account show --query tenantId -o tsv)
# The subject GitHub puts into this repository's OIDC tokens: repo:<owner>/<repo>, or, with immutable IDs (the default
# for newer repositories), repo:<owner>@<id>/<repo>@<id>; then :environment:demo (the owner's first run, 2026-12-04).
oidc=$(gh api "repos/$repo/actions/oidc/customization/sub") || fail "preflight: cannot read the OIDC subject format of $repo"
[[ $(jq -r '.use_default' <<<"$oidc") == true ]] ||
  fail "preflight: $repo customises its OIDC subject (include_claim_keys); bootstrap.sh supports GitHub's default subject only"
subject_prefix=$(jq -r 'if .use_immutable_subject == true and ((.sub_claim_prefix // "") != "") then .sub_claim_prefix else empty end' <<<"$oidc")
subject="${subject_prefix:-repo:$repo}:environment:demo"

# The trust boundary first: the identity created below trusts runs in the environment demo, so before it exists the
# environment must deploy from the branch main only. Every other policy goes, also a tag named main (review R1).
stage "GitHub: environment demo of $repo, deployments from main only"
gh api --method PUT "repos/$repo/environments/demo" --input - >/dev/null \
  <<<'{"deployment_branch_policy": {"protected_branches": false, "custom_branch_policies": true}}' ||
  fail "cannot create the environment demo (gh needs admin rights on $repo)"
policies=$(gh api --paginate "repos/$repo/environments/demo/deployment-branch-policies" \
  --jq '.branch_policies[] | "\(.id) \(.type // "branch") \(.name)"') || fail "cannot list the deployment policies of the environment demo"
kept=''
while read -r id type name; do
  [[ -n ${id:-} ]] || continue
  if [[ $type == branch && $name == main && -z $kept ]]; then
    kept=$id
    continue
  fi
  gh api --method DELETE "repos/$repo/environments/demo/deployment-branch-policies/$id" >/dev/null ||
    fail "cannot remove the deployment policy $type $name from the environment demo"
  echo "bootstrap: removed the deployment policy $type '$name' from the environment demo"
done <<<"$policies"
if [[ -z $kept ]]; then
  gh api --method POST "repos/$repo/environments/demo/deployment-branch-policies" -f name=main -f type=branch >/dev/null ||
    fail "cannot limit the environment demo to main"
fi

# principal principal-type role scope: assign once; returns 1 on failure, so retry can call it.
grant() {
  local count
  count=$(az role assignment list --assignee "$1" --role "$3" --scope "$4" --query 'length(@)' -o tsv) || return 1
  if [[ $count == 0 ]]; then
    az role assignment create --assignee-object-id "$1" --assignee-principal-type "$2" --role "$3" --scope "$4" --output none || return 1
  fi
}

# Entra and RBAC changes take a while to reach other services: retry a command a few times.
retry() {
  local attempt
  for attempt in 1 2 3 4 5 6 7 8 9 10 11 12; do
    "$@" && return 0
    ((attempt < 12)) && sleep "${DEMO_RETRY_DELAY:-10}"
  done
  return 1
}

state_rg=$PREFIX-tfstate
account=${PREFIX}tfstate
stage "state: storage account $account in $state_rg ($LOCATION)"
az group create -n "$state_rg" -l "$LOCATION" --subscription "$SUBSCRIPTION_ID" --output none || fail "cannot create the resource group $state_rg"
# A new subscription has its resource providers unregistered, and the Storage API then answers SubscriptionNotFound.
# Terraform registers what the stand needs itself; this script calls Storage directly, so it registers it first.
az provider register --namespace Microsoft.Storage --subscription "$SUBSCRIPTION_ID" --wait --output none ||
  fail "cannot register the resource provider Microsoft.Storage in subscription $SUBSCRIPTION_ID"
az storage account create -n "$account" -g "$state_rg" -l "$LOCATION" --subscription "$SUBSCRIPTION_ID" --sku Standard_LRS --kind StorageV2 \
  --min-tls-version TLS1_2 --https-only true --allow-blob-public-access false --allow-shared-key-access false --output none ||
  fail "cannot create the storage account $account (its message is above; if the name is taken, it is global: choose another prefix)"
az storage account blob-service-properties update --account-name "$account" -g "$state_rg" --subscription "$SUBSCRIPTION_ID" \
  --enable-versioning true --output none || fail "cannot turn on blob versioning for $account"
account_id=$(az storage account show -n "$account" -g "$state_rg" --subscription "$SUBSCRIPTION_ID" --query id -o tsv)
me=$(az ad signed-in-user show --query id -o tsv) || fail "cannot read your Entra object ID (az login as a user)"
retry grant "$me" User "Storage Blob Data Contributor" "$account_id" || fail "cannot give you Storage Blob Data Contributor on $account"
retry az storage container create -n tfstate --account-name "$account" --subscription "$SUBSCRIPTION_ID" --auth-mode login --output none ||
  fail "cannot create the container tfstate (a new role can take a few minutes: run bootstrap.sh again)"

app_name=$PREFIX-github-demo
stage "identity: Entra application $app_name for $subject"
app=$(az ad app list --display-name "$app_name" --query '[0].appId' -o tsv) || fail "cannot list Entra applications"
[[ -n $app ]] || app=$(az ad app create --display-name "$app_name" --sign-in-audience AzureADMyOrg --query appId -o tsv) ||
  fail "cannot create the Entra application $app_name"
sp=$(az ad sp list --filter "appId eq '$app'" --query '[0].id' -o tsv) || fail "cannot list service principals"
[[ -n $sp ]] || sp=$(retry az ad sp create --id "$app" --query id -o tsv) || fail "cannot create the service principal of $app_name"
credentials=$(az ad app federated-credential list --id "$app" -o json) || fail "cannot list the federated credentials of $app_name"
if [[ $(jq --arg subject "$subject" '[.[] | select(.subject == $subject)] | length' <<<"$credentials") == 0 ]]; then
  parameters=$(jq -cn --arg subject "$subject" \
    '{name: "github-demo", issuer: "https://token.actions.githubusercontent.com", subject: $subject, audiences: ["api://AzureADTokenExchange"]}')
  if [[ $(jq '[.[] | select(.name == "github-demo")] | length' <<<"$credentials") != 0 ]]; then
    az ad app federated-credential update --id "$app" --federated-credential-id github-demo --parameters "$parameters" --output none ||
      fail "cannot update the federated credential to $subject"
  else
    az ad app federated-credential create --id "$app" --parameters "$parameters" --output none ||
      fail "cannot add the federated credential for $subject"
  fi
fi
retry grant "$sp" ServicePrincipal Owner "/subscriptions/$SUBSCRIPTION_ID" || fail "cannot give $app_name Owner on the subscription"
retry grant "$sp" ServicePrincipal "Storage Blob Data Contributor" "$account_id" || fail "cannot give $app_name Storage Blob Data Contributor on $account"
graph=00000003-0000-0000-c000-000000000000
owned_by=18a4783c-866b-4cc7-a460-3d5e5662c884 # Application.ReadWrite.OwnedBy (application permission)
if [[ $(az ad app permission list --id "$app" --query "length([?resourceAppId=='$graph'])" -o tsv) == 0 ]]; then
  az ad app permission add --id "$app" --api "$graph" --api-permissions "$owned_by=Role" --output none >/dev/null 2>&1 ||
    fail "cannot request Microsoft Graph Application.ReadWrite.OwnedBy for $app_name"
fi
retry az ad app permission admin-consent --id "$app" --output none ||
  fail "cannot grant admin consent for $app_name (needs a Global Administrator of the tenant)"

# Both identities own the ACS SMTP application, whoever created it (review R1): Terraform keeps that from now on
# (entra_owner_ids); an application created before this bootstrap gets the workflow as an owner here.
owners=$(jq -cn --arg me "$me" --arg sp "$sp" '[$me, $sp] | unique')
jq -n --argjson owners "$owners" '{entra_owner_ids: $owners}' >"$TF_DIR/owners.auto.tfvars.json"
tfvars=$(jq -c --argjson owners "$owners" '. + {entra_owner_ids: $owners}' <<<"$TFVARS_JSON")
# JSON, not TSV: the CLI prints the fields of a TSV list on separate lines (review D1).
smtp=$(az ad app list --display-name "$PREFIX-smtp" --query '[0].{id: id, appId: appId}' -o json) || fail "cannot look up the application $PREFIX-smtp"
smtp_id=$(jq -r '.id // empty' <<<"${smtp:-null}" 2>/dev/null) || fail "cannot read the answer for the application $PREFIX-smtp"
if [[ -n $smtp_id ]]; then
  smtp_app=$(jq -r '.appId // empty' <<<"$smtp")
  [[ -n $smtp_app ]] || fail "the application $PREFIX-smtp has no application ID"
  if [[ $(az ad app owner list --id "$smtp_id" --query "length([?id=='$sp'])" -o tsv) == 0 ]]; then
    az ad app owner add --id "$smtp_id" --owner-object-id "$sp" --output none || fail "cannot make $app_name an owner of $PREFIX-smtp"
  fi
  smtp_sp=$(az ad sp list --filter "appId eq '$smtp_app'" --query '[0].id' -o tsv) ||
    fail "cannot look up the service principal of $PREFIX-smtp"
  if [[ -n $smtp_sp && $(az ad sp owner list --id "$smtp_sp" --query "length([?id=='$sp'])" -o tsv) == 0 ]]; then
    az rest --method post --url "https://graph.microsoft.com/v1.0/servicePrincipals/$smtp_sp/owners/\$ref" --output none \
      --body "$(jq -cn --arg id "$sp" '{"@odata.id": ("https://graph.microsoft.com/v1.0/directoryObjects/" + $id)}')" ||
      fail "cannot make $app_name an owner of the service principal of $PREFIX-smtp"
  fi
fi

stage "GitHub: variables and secrets of the environment demo"

backend=$(printf 'resource_group_name  = "%s"\nstorage_account_name = "%s"\ncontainer_name       = "tfstate"\nkey                  = "demo.tfstate"\n' \
  "$state_rg" "$account")
variable() { gh variable set "$1" --env demo --repo "$repo" --body "$2" >/dev/null || fail "cannot set the variable $1"; }
variable AZURE_CLIENT_ID "$app"
variable AZURE_TENANT_ID "$tenant"
variable AZURE_SUBSCRIPTION_ID "$SUBSCRIPTION_ID"
variable DEMO_BACKEND_HCL "$backend"
secret() { printf '%s' "$2" | gh secret set "$1" --env demo --repo "$repo" >/dev/null || fail "cannot set the secret $1"; }
# The inputs hold your e-mail, and the repository's logs are public: a secret, which the logs mask (review R1).
secret DEMO_TFVARS_JSON "$tfvars"
gh variable delete DEMO_TFVARS_JSON --env demo --repo "$repo" >/dev/null 2>&1 || true # a plain copy from an earlier version
for pair in MONGODB_ATLAS_PUBLIC_API_KEY:MONGODB_ATLAS_PUBLIC_API_KEY MONGODB_ATLAS_PRIVATE_API_KEY:MONGODB_ATLAS_PRIVATE_API_KEY \
  MONGODB_ATLAS_CLIENT_ID:MONGODB_ATLAS_CLIENT_ID MONGODB_ATLAS_CLIENT_SECRET:MONGODB_ATLAS_CLIENT_SECRET \
  TF_VAR_anthropic_api_key:TF_VAR_ANTHROPIC_API_KEY TF_VAR_smtp_password:TF_VAR_SMTP_PASSWORD; do
  source_name=${pair%%:*}
  if [[ -n ${!source_name:-} ]]; then
    secret "${pair#*:}" "${!source_name}"
  fi
done

stage "Terraform on the remote state"
printf '%s' "$backend" >"$TF_DIR/backend.hcl"
if [[ -s $TF_DIR/terraform.tfstate ]]; then
  tf init -input=false -lockfile=readonly -migrate-state -force-copy -backend-config=backend.hcl -no-color >/dev/null ||
    fail "migrating the local state to $account failed; the local terraform.tfstate is unchanged"
  echo "bootstrap: the local state is now in $account; keep terraform.tfstate as a backup or delete it"
else
  tf_init
fi
echo "BOOTSTRAP PASS: run the workflow at https://github.com/$repo/actions/workflows/demo.yml (Run workflow -> up)"
