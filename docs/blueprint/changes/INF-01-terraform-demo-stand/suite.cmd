#!/usr/bin/env bash
# INF-01 suite: run from the repository root. Needs Terraform >= 1.11, Docker (the pinned shellcheck image) and, on the
# first run, the public Terraform registry (providers are cached in .cache/terraform/plugins). Nothing reaches Azure,
# Atlas or GitHub.
set -euo pipefail
python3 -B -m unittest discover -s tests/infrastructure -p 'test_terraform_demo.py' -v
python3 scripts/check-blueprint.py
