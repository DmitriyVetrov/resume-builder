#!/usr/bin/env bash
# P15 (AC-P15-06, ADR-057 §5, DD-P15-09, DD-P15-40, DD-P15-41): deploy the images of an earlier release record; never a
# rebuild. A record is one JSON object with string fields "gitSha" (a commit), "apiImage" and "webImage" (registry
# digests, <host>/<path>@sha256:…); other fields such as "status" are optional. It is deployed whatever is running now:
# repairing a release that stopped half way is what a rollback is for.
# usage: rollback.sh <release-record.json>
#   The rehearsal sets RELEASE_DEPLOY (its own deploy) and REHEARSAL=1, and only then may a record name local image IDs.
set -euo pipefail
record=${1:?usage: rollback.sh <release-record.json>}
[[ -f $record ]] || { echo "rollback: no record $record" >&2; exit 2; }
TMPD=$(mktemp -d); trap 'rm -rf "$TMPD"' EXIT
# shellcheck source=scripts/release/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
# Exactly one object, read once, its three fields together: never a pair assembled from several records.
fields=$(jq -sr 'if length == 1 and (.[0] | type) == "object"
                    and ([.[0].gitSha, .[0].apiImage, .[0].webImage] | all(type == "string"))
                 then [.[0].gitSha, .[0].apiImage, .[0].webImage] | @tsv else empty end' "$record" 2>/dev/null || true)
[[ -n $fields ]] || { echo "rollback: $record is not one release record with gitSha, apiImage and webImage" >&2; exit 2; }
IFS=$'\t' read -r release api web <<<"$fields"
[[ $release =~ ^[0-9a-f]{40}$ ]] || { echo "rollback: gitSha is not a commit: '$release'" >&2; exit 2; }
rehearsal=0
if [[ ${REHEARSAL:-} == 1 && -n ${RELEASE_DEPLOY:-} ]]; then rehearsal=1; fi
for image in "$api" "$web"; do
  if image_ref_ok "$image"; then continue; fi
  if [[ $rehearsal == 1 ]] && local_image_id "$image"; then continue; fi
  echo "rollback: not a deployable digest: '$image'" >&2; exit 2
done
echo "rollback: release $release"
RELEASE_GIT_SHA=$release exec "${RELEASE_DEPLOY:-$(dirname "${BASH_SOURCE[0]}")/deploy.sh}" --images "$api" "$web"
