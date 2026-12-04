# INF-01 Test plan

Nothing here calls Azure, Atlas or GitHub (DD-INF-17). Two levels:

- **Terraform tests** in `infrastructure/terraform/tests/*.tftest.hcl`, with `mock_provider` for every provider. They
  assert on variables and outputs only, so a skeleton without resources fails them on assertions, not on load errors.
- **Python tests** in `tests/infrastructure/test_terraform_demo.py` (unittest, dependency-free, as `test_azure_iac.py`).
  They run the Terraform toolchain, read the state of the mocked applies in `tests/policy.tftest.hcl` from
  `terraform test -json -verbose`, and check it with one function per rule. Each function is also run on a
  mutated state and must report a problem. The scripts are checked with the pinned `SHELLCHECK` image and run with
  stub binaries on `PATH`.

## Terraform tests

| ID | File, run | Asserts | AC |
|---|---|---|---|
| TT-01 | `inputs`, `valid` | A plan with valid inputs succeeds. | 04 |
| TT-02 | `inputs`, `prefix_*` | `prefix` rejects too short, too long, uppercase, digits and hyphens. | 04 |
| TT-03 | `inputs`, `location_other` | `location` other than `germanywestcentral` is rejected. | 02, 04 |
| TT-04 | `inputs`, `atlas_region_*` | `atlas_region` accepts only `EUROPE_WEST` and `EUROPE_NORTH` (DD-INF-03). | 02, 04 |
| TT-05 | `inputs`, `email_mode_unknown`, `smtp_missing_*` | `email_mode` is `acs` or `smtp`; `smtp` without host, user, password or sender is rejected. | 04 |
| TT-06 | `inputs`, `image_*` | An image that is a tag, from another registry, of another owner or of the wrong app is rejected. | 02, 04 |
| TT-07 | `inputs`, `budget_zero`, `owner_upper`, `alert_email_bad` | Budget > 0; `github_owner` lowercase; `alert_email` looks like an address. | 04 |
| TT-08 | `policy`, `acs` / `smtp` | `public_origin` = `https://public.<default domain>`. The e-mail output names `smtp.azurecomm.net` and the managed-domain sender in `acs` mode, and the inputs in `smtp` mode. These runs also produce the states for the Python checks. | 03, 04 |
| TT-09 | `routes`, `fqdn_mismatch` | A route configuration whose FQDN differs from the computed one fails the apply (DD-INF-05). | 07 |

## Python tests

| ID | Test | What | AC |
|---|---|---|---|
| TD-00 | `test_td00_toolchain` | `terraform fmt -check -recursive`, `init -backend=false`, `validate` exit 0 with no warning. The lock file holds exactly the providers and versions of `required_providers`, each an exact `=` pin. | 01 |
| TD-01 | `test_td01_terraform_tests_pass` | `terraform test` over every file passes (TT-01…TT-09). | 04, 07 |
| TD-02 | `test_td02_policy_holds` | Every check returns no problem on the `acs` state: `check_location`, `check_compute`, `check_apps`, `check_images`, `check_storage`, `check_vault`, `check_roles`, `check_atlas`, `check_network`, `check_routes` (equal to `main.bicep`'s prefixes and order), `check_api_settings` (the same variable names as `main.bicep`'s `api` container, Key Vault references, the public URL on the route FQDN, the trusted network equal to the subnet), `check_email_acs`, `check_logs`, `check_budget`, `check_secrets` (the four Key Vault secrets; the CV-import placeholder). | 02, 03, 04 |
| TD-03 | `test_td03_each_check_fails_on_a_mutated_state` | Each check reports a problem on a state mutated for its rule. | 02, 03 |
| TD-04 | `test_td04_smtp_mode` | In the `smtp` state, no ACS, Entra or SMTP-username resource exists, and the API's SMTP host, port, user, sender and Key Vault password come from the inputs. | 04 |
| TD-05 | `test_td05_no_secret_literals` | No secret pattern in `*.tf`, `*.tftest.hcl`, `terraform.tfvars.example`, the README or `scripts/demo/*`. The pattern is shown to catch a planted string. | 05 |
| TD-06 | `test_td06_sensitive_variables_and_outputs` | `smtp_password` and `anthropic_api_key` are `sensitive = true`. Every output that reads a password, key, secret or connection string is `sensitive`. | 05 |
| TD-07 | `test_td07_git_ignores_state_and_inputs` | `git check-ignore` ignores state files, `.terraform/`, `terraform.tfvars`, `*.auto.tfvars.json` and the plugin cache; it does not ignore the example and the lock file. | 05 |
| TD-08 | `test_td08_example_variables` | `terraform.tfvars.example` sets every required variable, with placeholders only and no secret variable. | 05, 09 |
| TD-09 | `test_td09_scripts_shellcheck_clean` | `shellcheck` (pinned image) over `scripts/demo/*.sh` exits 0; each script has `set -euo pipefail` and no `set -x`. | 06 |
| TD-10 | `test_td10_up_preflight_fails_loudly` | With stub binaries: a missing tool, a different `az` subscription, or missing Atlas keys each stops `up` before any build, with a message naming the cause. | 06 |
| TD-11 | `test_td11_up_stops_on_a_private_package` | With stub binaries: when the anonymous manifest request fails, `up` stops before `terraform apply` and prints the package settings URL and "Change visibility". It prints no token. | 06 |
| TD-12 | `test_td12_up_applies_by_digest_then_waits_and_tests` | With stub binaries and a public package: `up` writes `images.auto.tfvars.json` with both registry digests and runs `terraform apply`. It waits for the revisions and calls `test.sh` (a stub) with the origin. | 06 |
| TD-13 | `test_td13_test_waits_for_readiness_within_a_bound` | Against a local server that answers 503, `test.sh` gives up after `DEMO_READY_TIMEOUT` with a clear message and never starts the smoke test. | 06 |
| TD-14 | `test_td14_down_asks_and_cleans_up` | With stub binaries: without `--yes`, an answer other than the prefix destroys nothing. With `--yes`, it destroys, purges a soft-deleted vault and checks the group. A group that still exists fails. GHCR packages are deleted only with `--delete-packages`. | 06 |
| TD-15 | `test_td15_readme_covers_the_owner_steps` | The README names every variable of `variables.tf` and the three commands. It has sections for prerequisites, cost, teardown and troubleshooting, says the state holds secrets, and says that GHCR packages must be made public. | 09 |

The live acceptance (AC-INF-10) is outside the test suite: it creates billable resources (task).

`suite.cmd` runs `python3 -B -m unittest tests.infrastructure.test_terraform_demo` style discovery for this file only,
because the other infrastructure tests need Docker Compose and Bicep and are unchanged by this change.
