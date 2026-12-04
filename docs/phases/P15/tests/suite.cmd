#!/usr/bin/env bash
# P15: the release checks (static policy over the Bicep, Atlas, workflow, scripts and documents), the P15 API tests,
# the archive follow-up, the backend and frontend jobs, the security job, the release-image scan and the rehearsal
# drills on the release images. Run alone: the drills own the Docker host (memory: concurrent Compose runs flake).
set -euo pipefail
python3 -B -m unittest discover -s tests/infrastructure -p 'test_static_policy.py'
python3 -B -m unittest discover -s tests/infrastructure -p 'test_azure_iac.py'
python3 -B -m unittest discover -s tests/infrastructure -p 'test_atlas_policy.py'
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_docs.py'
bash scripts/ci/backend.sh
bash scripts/ci/frontend.sh
bash scripts/ci/security.sh
bash scripts/release/scan-images.sh
bash scripts/release/rehearse.sh image
bash scripts/release/rehearse.sh deploy-drill
bash scripts/release/rehearse.sh restore-drill
bash scripts/release/rehearse.sh load
