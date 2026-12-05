#!/usr/bin/env bash
# INF-03 suite: the INF-01 suite (the same tests, amended for the student subscription's region). Run from the
# repository root; needs Terraform >= 1.11 and Docker; mocked providers only.
set -euo pipefail
bash docs/blueprint/changes/INF-01-terraform-demo-stand/suite.cmd
