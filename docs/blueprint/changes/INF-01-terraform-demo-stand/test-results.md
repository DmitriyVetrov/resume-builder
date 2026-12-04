# INF-01 Test results

Environment: Debian 13 (Linux 6.12), Terraform 1.15.8 (linux_amd64), Python 3.13, Docker 29.6.1 with the pinned
`SHELLCHECK` image from `infrastructure/images.lock`. Branch `feat/terraform-demo-stand`. Providers are installed from
the public Terraform registry into `.cache/terraform/plugins`. Mocked providers only: no command reaches Azure,
Entra, Atlas or GitHub. Each `run` block runs in a file of its own (`infrastructure/terraform/.tftest-split/`, made by
the Python test), because Terraform skips the rest of a file after a failed run.

## Red — 2026-12-02 (step 4)

The skeleton holds the exact provider pins, the lock file, the provider blocks, every variable without validation,
four outputs set to `null`, and no resource. The scripts are stubs that print `not implemented` and exit 1.

| Command | Exit | Result |
|---|---|---|
| `terraform -chdir=infrastructure/terraform test -no-color -test-directory=.tftest-split` (after the Python test split the files) | 1 | `1 passed, 25 failed`. `inputs__valid` passes. The 22 other input runs and `routes__fqdn_mismatch` fail with **`Missing expected failure`**: no variable has a validation yet, and the output has no FQDN check. `policy__acs` (4) and `policy__smtp` (2) fail with **`Test assertion failed`** on the null outputs. No load or provider error. |
| `python3 -B -m unittest discover -s tests/infrastructure -p 'test_terraform_demo.py'` | 1 | 16 tests: **14 fail, 2 pass**, with 52 failing subtests and no `ERROR`. TD-01: 25 runs not passing. TD-02 (15 checks) and TD-04: `azurerm_… : 0 found`. TD-03: 14 of the 15 mutations have nothing to mutate. `check_logs` passes there, because adding App Insights to an empty state still gives a problem. TD-05 and TD-08: `ARTIFACT_MISSING terraform.tfvars.example`. TD-06: `variable smtp_password is not sensitive`. TD-07: 8 paths not ignored. TD-10…TD-14: the stubs print `not implemented` instead of the expected messages and calls. TD-15: `ARTIFACT_MISSING README.md`. |

Passing as guards: TD-00 (the pinned skeleton formats, initialises and validates; the lock file equals the pins) and
TD-09 (the stubs are shellcheck-clean).

## Green — 2026-12-02 (step 5)

| Command | Exit | Result |
|---|---|---|
| `bash docs/blueprint/changes/INF-01-terraform-demo-stand/suite.cmd` | 0 | `test_terraform_demo.py`: **16 tests, OK** (71.7 s). `scripts/check-blueprint.py`: `Blueprint structure OK`. |
| `terraform -chdir=infrastructure/terraform test -no-color -test-directory=.tftest-split` | 0 | `Success! 26 passed, 0 failed.` (each run in its own file) |
| `terraform -chdir=infrastructure/terraform test -no-color` | 0 | `Success! 26 passed, 0 failed.` (the committed files as they are) |
| `docker run … $GITLEAKS dir /work --no-banner` over a copy of every new file, and with `--config /work/.gitleaks.toml` over `.cache/terraform` and `infrastructure/terraform` | 0 | `no leaks found` (×3). The security job scans the whole checkout. |

Coverage: TD-02 runs all 15 policy checks on the mocked `acs` apply, and TD-04 runs 14 of them on the `smtp` apply. TD-03
mutates the state once per check, and every check reports it. TD-10…TD-14 run the real scripts with stub `terraform`,
`az`, `docker`, `curl` and `gh` on a `PATH` that holds only those and coreutils. TD-13 runs `test.sh` against a local
server that always answers 503.

Test changes found at green, all in tests written in this change, none weakening a rule:
- **Mock IDs.** Mocked providers still parse ARM IDs, so `tests/*.tftest.hcl` give every referenced resource a
  well-formed mock `id` (workspace, network, subnet, storage account, e-mail service and domain, Entra application).
- **Computed location.** `check_location` skips `azurerm_container_app`, whose `location` is computed from its
  environment (the mock fills it with noise). The environment's own location is still checked.
- **Bicep parser.** `bicep_api_env` read values containing `${…}` wrongly, and names with digits
  (`ReverseProxy__TrustedNetworks__0`) not at all. It now reads line by line; the comparison with `main.bicep` is as
  strict as planned.
- **Secret pattern.** The pattern for a Mongo URI with a password matched the module's
  `format("mongodb+srv://%s:%s@%s/…")` template. A credential is now a literal without `%` or `$` placeholders. TD-05
  asserts both directions: a literal password is caught, a template is not.
- The `gh` stub's token no longer has the shape of a GitHub token, so gitleaks has nothing to report.

## R1 fixes — 2026-12-02 (review R1 and the acceptance walk, DD-INF-21, DD-INF-22)

Red first, against the green code at ee50e4c with the new and changed tests:

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td02 -k td03 -k td11 -k td12 -k td15 -k td16 -k td17 -k td18 test_terraform_demo` (in `tests/infrastructure`) | 1 | **13 failures, all assertions.** `check_budget` (TD-02, TD-03): `azurerm_consumption_budget_subscription : 0 found`. TD-15: `'0 to 1 USD' unexpectedly found` in the cost section. TD-16 (3 cases): the private-package instructions instead of `could not ask ghcr.io`. TD-17 (4 cases, real Terraform): `jq: parse error … unexpected answer from terraform console` instead of the inputs message or Terraform's `prefix must be 3-11 lowercase letters`. TD-18 (2 cases): `60.3 not less than 20`, so `test.sh` waited out its timeout for a stand that does not exist. TD-12: `exit 3` with the stub's new HTTP-code answers, the same fault as TD-16. |

Green:

| Command | Exit | Result |
|---|---|---|
| `bash docs/blueprint/changes/INF-01-terraform-demo-stand/suite.cmd` | 0 | **19 tests, OK**; `Blueprint structure OK`. |
| The real-binary walk again (`up.sh` with no inputs; `up.sh` with `TF_VAR_*` and an empty `AZURE_CONFIG_DIR`; `down.sh --yes` with `TF_VAR_prefix=QA-1`; `test.sh` with no state) | 1 each, as intended | The inputs message naming `terraform.tfvars`; `not signed in to Azure: run az login`; Terraform's `Error: Invalid value for variable … prefix must be 3-11 lowercase letters`; `no demo stand to test (origin '') … run scripts/demo/up.sh first` after 3.6 s. No prompt, no Azure call. |

## Final — 2026-12-02 (before the merge, at 7e6abe2)

| Command | Exit | Result |
|---|---|---|
| `bash docs/blueprint/changes/INF-01-terraform-demo-stand/suite.cmd` | 0 | 19 tests OK (132 s); `Blueprint structure OK`. |
| `python3 -B -m unittest discover -s tests/infrastructure -p 'test_*.py'` (every infrastructure test; regression check for `.gitignore`) | 1 | 90 tests, **89 pass, 1 error**: `test_scripts.test_job_scripts_propagate_failure (job='e2e')`, `TimeoutExpired` after 60 s. **Pre-existing:** the same test on `main` (eba4587) fails identically (60.1 s). `scripts/ci/e2e.sh` runs two `npm ci` installs before the stubbed `docker run`, and they take longer than the test's 60 s on this machine. Not caused by INF-01, and outside its allowed paths. **Follow-up:** raise that test's timeout, or stub `npm` as well. |
