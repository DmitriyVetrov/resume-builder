#!/usr/bin/env bash
# INF-04 suite: the INF-01 suite (amended and extended for GitHub Actions), then the other workflow policies.
# Run from the repository root; needs Terraform >= 1.11 and Docker; mocked providers and stub binaries only.
set -euo pipefail
bash docs/blueprint/changes/INF-01-terraform-demo-stand/suite.cmd
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'
python3 -B -m unittest discover -s tests/infrastructure -p 'test_static_policy.py'
