#!/usr/bin/env bash
# P14 (DD-P14-10): every CI job, both web image checks, the traceability matrix and the real stack in three engines.
set -euo pipefail
bash scripts/ci/backend.sh
# The two long jobs keep a full log (the handoff check keeps only the last line of each command, DD-P14-22).
bash -o pipefail -c 'L="${P14QA_TMP:-${TMPDIR:-/tmp}/p14qa}"; mkdir -p "$L" && bash scripts/ci/e2e.sh 2>&1 | tee "$L/suite-e2e.log"'
bash docs/phases/P11/tests/web-image-check.sh
bash docs/phases/P13/tests/web-image-check.sh
npm ci --prefix tests/contract --no-audit --no-fund --prefer-offline
npm test --prefix tests/contract
DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 dotnet run tests/contract/dotnet/ContractReader.cs -- contracts/openapi/openapi.yaml
bash scripts/ci/security.sh
python3 -B -m unittest discover -s tests/infrastructure -p 'test_static_policy.py'
python3 -B docs/phases/P14/tests/trace-check.py --self-test
python3 -B docs/phases/P14/tests/trace-check.py
bash -o pipefail -c 'L="${P14QA_TMP:-${TMPDIR:-/tmp}/p14qa}"; mkdir -p "$L" && bash docs/phases/P14/tests/real-stack.sh 2>&1 | tee "$L/suite-real-stack.log"'
