#!/usr/bin/env bash
# INF-01 (ADR-058): create or update the demo stand, then check that it works.
#   preflight -> build both images -> push to GHCR -> read the digests from the registry -> check anonymous pull
#   -> terraform apply with the digests -> wait for both revisions -> scripts/demo/test.sh
# usage: scripts/demo/up.sh
# Inputs: infrastructure/terraform/terraform.tfvars and the environment (infrastructure/terraform/README.md).
# It creates billable resources in the owner's subscription; it prints no secret.
set -euo pipefail
# shellcheck source=scripts/demo/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

stage "preflight"
need terraform az docker jq curl git
ci_login
tf_init
read_inputs
check_subscription
check_atlas_credentials
token=$(ghcr_token)
docker info >/dev/null 2>&1 || fail "preflight: the Docker daemon is not running"
docker buildx version >/dev/null 2>&1 || fail "preflight: docker buildx is missing (it reads the pushed digests)"

stage "build"
sha=$(git -C "$ROOT" rev-parse HEAD)
[[ -z $(git -C "$ROOT" status --porcelain 2>/dev/null) ]] || echo "up: note: the working tree has uncommitted changes; they are built too"
# Container Apps runs linux/amd64; a workstation on another architecture would build its own (DD-INF-08).
export DOCKER_DEFAULT_PLATFORM=linux/amd64
bash "$ROOT/scripts/release/build-images.sh" "$sha" >/dev/null || fail "the image build failed (output above)"

stage "push to ghcr.io/$OWNER"
printf '%s' "$token" | docker login ghcr.io -u "$OWNER" --password-stdin >/dev/null 2>&1 ||
  fail "GHCR login failed: the token needs the write:packages scope"
unset token
digest_api='' digest_web=''
for app in api web; do
  repo=ghcr.io/$OWNER/resumiser-$app
  docker tag "resumiser-$app:$sha" "$repo:demo"
  docker push -q "$repo:demo" >/dev/null || fail "pushing $repo:demo failed"
  # The digest of what was pushed, from the registry itself (a local image can carry several references).
  digest=$(docker buildx imagetools inspect "$repo:demo" --format '{{json .Manifest}}' | jq -r '.digest // empty') ||
    fail "cannot read the digest of $repo:demo from the registry"
  image_ref_ok "$repo@$digest" || fail "the registry returned no usable digest for $repo:demo"
  printf -v "digest_$app" '%s' "$digest" # bash 3.2 (macOS) has no associative arrays
done
api_image=ghcr.io/$OWNER/resumiser-api@$digest_api
web_image=ghcr.io/$OWNER/resumiser-web@$digest_web

stage "anonymous pull (Container Apps pulls without credentials)"
private=()
for app in api web; do
  digest_of=digest_$app
  status=0
  anonymous_pull "$OWNER" "resumiser-$app" "${!digest_of}" || status=$?
  case $status in
    0) ;;
    1) private+=("resumiser-$app") ;;
    *) fail "could not ask ghcr.io whether resumiser-$app is public (no connection, a timeout or a registry error); nothing in Azure was changed: try again" ;;
  esac
done
if ((${#private[@]})); then
  {
    echo "up: these GHCR packages are private, so Container Apps cannot pull them: ${private[*]}"
    echo "GitHub has no API to change a package's visibility. For each package, once:"
    for package in "${private[@]}"; do
      echo "  https://github.com/users/$OWNER/packages/container/package/$package"
    done
    echo "  -> Package settings -> Danger Zone -> Change visibility -> Public -> type the package name -> confirm."
    echo "Then run scripts/demo/up.sh again. Nothing in Azure was changed."
  } >&2
  exit 3
fi

stage "terraform apply"
jq -n --arg api "$api_image" --arg web "$web_image" '{api_image: $api, web_image: $web}' >"$TF_DIR/images.auto.tfvars.json"
if ! tf apply -input=false -auto-approve; then
  delay=${DEMO_RETRY_DELAY:-60}
  echo "up: the apply failed. A new Key Vault or Entra role can take minutes to apply; retrying once in ${delay} s." >&2
  sleep "$delay"
  tf apply -input=false -auto-approve || fail "terraform apply failed twice; see the errors above and README, Troubleshooting"
fi

stage "wait for both revisions"
rg=$(tf output -raw resource_group_name)
origin=$(tf output -raw public_origin)
for app in api web; do
  deadline=$((SECONDS + ${DEMO_REVISION_TIMEOUT:-600}))
  while :; do
    revision=$(az resource show --subscription "$SUBSCRIPTION_ID" -g "$rg" -n "$app" --resource-type Microsoft.App/containerApps \
      --query '{latest: properties.latestRevisionName, ready: properties.latestReadyRevisionName, provisioning: properties.provisioningState}' -o json) ||
      fail "cannot read the container app $app"
    latest=$(jq -r '.latest // empty' <<<"$revision")
    ready=$(jq -r '.ready // empty' <<<"$revision")
    [[ $(jq -r '.provisioning // empty' <<<"$revision") != Failed ]] || fail "container app $app: provisioning failed (README, Troubleshooting)"
    if [[ -n $latest && $latest == "$ready" ]]; then
      echo "up: $app revision $latest is ready"
      break
    fi
    ((SECONDS < deadline)) || fail "container app $app: revision ${latest:-?} is not ready after ${DEMO_REVISION_TIMEOUT:-600} s (README, Troubleshooting)"
    sleep 10
  done
done

stage "test"
bash "$HERE/test.sh" "$origin"
echo "UP PASS $origin"
