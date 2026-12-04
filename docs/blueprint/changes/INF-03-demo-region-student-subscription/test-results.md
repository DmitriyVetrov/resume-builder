# INF-03 Test results

Environment as INF-02: Debian 13, Terraform 1.15.8, Python 3.13, Docker 29.6.1; mocked providers only.

## Red — 2026-12-04

The amended rules (`plan.md`, "Tests") against the module at `b055513`, which accepts only `germanywestcentral`.

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td01 -k td02 -k td03 -k td08 -k td21 test_terraform_demo` (in `tests/infrastructure`) | 1 | 5 tests, **4 failures, all assertions**, no error. TD-01: `inputs__location_default` fails (the resource group is in `germanywestcentral`). TD-02 `check_location`: six resources `at germanywestcentral`; `check_vault`: `vault location=germanywestcentral`. TD-21: `default = "swedencentral"` not found in `location`. `location_germany` and `location_switzerland` already pass, as expected (the old rule accepts Germany and rejects everything else). TD-03 (mutations) passes. |

## Green — 2026-12-04

| Command | Exit | Result |
|---|---|---|
| `bash docs/blueprint/changes/INF-03-demo-region-student-subscription/suite.cmd` (the INF-01 suite) | 0 | **22 tests, OK** (97 s); `Blueprint structure OK`. |
| `terraform -chdir=infrastructure/terraform test -no-color` | 0 | `Success! 29 passed, 0 failed.` (26 + `location_default`, `location_germany`, `location_switzerland`) |
| `terraform -chdir=infrastructure/terraform fmt -check -recursive` | 0 | clean |
