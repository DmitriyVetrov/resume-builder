#!/usr/bin/env bash
# P15 (AC-P15-05, DD-P15-08): create the Atlas cluster and apply its backup schedule (runbook §1), with the Atlas CLI
# signed in as the owner (go-live). Idempotent: an existing cluster is left as it is and only the schedule is applied.
# usage: atlas-apply.sh <project-id>
set -euo pipefail
ROOT=$(git -C "$(dirname "${BASH_SOURCE[0]}")" rev-parse --show-toplevel)
project=${1:?usage: atlas-apply.sh <project-id>}
cluster=$(jq -r .name "$ROOT/infrastructure/atlas/cluster.json")
if ! atlas clusters describe "$cluster" --projectId "$project" >/dev/null 2>&1; then
  atlas clusters create --projectId "$project" --file "$ROOT/infrastructure/atlas/cluster.json"
  atlas clusters watch "$cluster" --projectId "$project"
fi
# Atlas names the copy target by the cluster's replication spec, which exists only after creation.
spec=$(atlas clusters describe "$cluster" --projectId "$project" -o json | jq -r '.replicationSpecs[0].id')
schedule=$(jq --arg spec "$spec" '.copySettings |= map(. + {replicationSpecId: $spec})' "$ROOT/infrastructure/atlas/backup-schedule.json")
atlas api cloudBackups updateBackupSchedule --groupId "$project" --clusterName "$cluster" --file <(echo "$schedule")
# The effective policy, for the go-live evidence (runbook §1).
atlas backups schedule describe "$cluster" --projectId "$project" -o json
