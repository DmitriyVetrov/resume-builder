#!/usr/bin/env bash
# MCP-01 suite: run from the repository root, one job at a time (concurrent Compose/Docker runs are flaky).
set -euo pipefail
bash scripts/ci/backend.sh
bash scripts/ci/e2e.sh
npm ci --prefix tests/contract --no-audit --no-fund --prefer-offline
npm test --prefix tests/contract
DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 dotnet run tests/contract/dotnet/ContractReader.cs -- contracts/openapi/openapi.yaml
