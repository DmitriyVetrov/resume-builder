# INF-04 Test results

Environment as INF-03: Debian 13, Terraform 1.15.8, Python 3.13, Docker 29.6.1; mocked providers and stub binaries only.

## Red — 2026-12-04

The amended and new rules (`plan.md`) against `main` at `6a458d5`.

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td00 -k td07 -k td10 -k td15 -k td17 -k td22 -k td23 -k td24 -k td25 test_terraform_demo` (in `tests/infrastructure`) | 1 | 9 tests, **15 failures, all assertions**, no error. TD-00: no active `backend "azurerm"` block. TD-07: `backend.hcl` and `terraform.tfvars.json` not ignored. TD-15: no "## GitHub Actions" section. TD-22: `ARTIFACT_MISSING .github/workflows/demo.yml`. TD-23 (8 cases) and TD-25: `scripts/demo/ci.sh` and `bootstrap.sh` do not exist. TD-24: without `backend.hcl`, `up.sh` does not stop at the preflight. TD-10 and TD-17 (amended harness: a `backend.hcl` by default, no backend block in the real-Terraform world) pass. |

Harness changes, test-side only: `StubWorld` writes a `backend.hcl` unless `backend=False`; the real-Terraform world strips the backend block from its copy of `versions.tf` (the backend would reach Azure); the stubs answer the new `az`, `gh` and OIDC calls and log `ARM_USE_OIDC` at `init`. TD-00's old rule (a commented backend block) is replaced by the INF-04 rule.

## Green — 2026-12-04

| Command | Exit | Result |
|---|---|---|
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` (the INF-01 suite) | 0 | **26 tests, OK** (164 s); `Blueprint structure OK`. TD-09: shellcheck clean for `bootstrap.sh` and `ci.sh`; TD-22: actionlint clean for `demo.yml`. |
| `terraform -chdir=infrastructure/terraform test -no-color` | 0 | `Success! 29 passed, 0 failed.` |
| `terraform -chdir=infrastructure/terraform validate` (after `init -backend=false`) | 0 | `Success! The configuration is valid.` |
| `python3 -B -m unittest test_release_policy test_static_policy test_scanners` (in `tests/infrastructure`) | 0 | 40 tests OK: `ci.yml` and `deploy.yml` policies unchanged. |

One harness fix at green, inside this change: two new `az` stub answers (`ad app list`, `ad sp list`) returned exit 1 when the
object did not exist (`[[ … ]] && echo`), which a real `az` does not; they now use `if`.

## R1 fixes, red — 2026-12-04 (review R1, DD-INF4-09 to DD-INF4-13)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td01 -k td02 -k td03 -k td09 -k td22 -k td23 -k td25 -k td26 test_terraform_demo` | 1 | 8 tests, **12 failures, all assertions** after one harness error was turned into an assertion (TD-25 read `owners.auto.tfvars.json` before asserting it exists). TD-01: `inputs__entra_owner_invalid` (no such variable). TD-02 `check_email_acs`: the SMTP application is owned by the caller only. TD-09: `bootstrap.sh` and `ci.sh` are `100644`. TD-22: `DEMO_TFVARS_JSON` is a plain variable. TD-23 (6 cases): no `::add-mask::` before the first output. TD-25: `gh variable set DEMO_TFVARS_JSON`. TD-26: `read_inputs` fails with the backend block present and no backend initialised (finding 1 reproduced with real Terraform). |

Harness fix in the same step: the new `storage account show` stub answer sat below the generic `account show` one and never
matched, so the state account's ID came back as the subscription ID; it now comes first, and TD-25 asserts the blob
role's scope. TD-25 now also feeds an alert e-mail into the inputs, so "not on a command line" is meaningful.

## R1 fixes, green — 2026-12-04

| Command | Exit | Result |
|---|---|---|
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` | 0 | **27 tests, OK** (138 s); `Blueprint structure OK`; release and static workflow policies 16 + 16 tests OK. |
| `terraform -chdir=infrastructure/terraform test -no-color` | 0 | `Success! 30 passed, 0 failed.` (+ `entra_owner_invalid`) |
| `python3 -B -m unittest test_scanners` (in `tests/infrastructure`) | 0 | OK |

Two expectations of this change's own R1-red tests changed at green: TD-25 expected `init -backend=false` from
`bootstrap.sh`, which DD-INF4-09 removes (it now asserts no `-backend=false` and no `console` in the module folder);
and its blob-role count also counted the `role assignment list` lines (it now counts only `create` lines).

## D1 fix, red — 2026-12-04 (review D1, DD-INF4-14)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td25 test_terraform_demo` | 1 | **1 failure, assertion:** no Graph owner grant for the existing SMTP service principal. The stub now answers `-o tsv` with one ID per line, as the real CLI does (it printed both on one line, which hid the defect), and `-o json` with an object; a new case makes the service principal lookup fail. |

## D1 fix, green — 2026-12-04

| Command | Exit | Result |
|---|---|---|
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` | 0 | **27 tests, OK** (137 s); `Blueprint structure OK`; 16 + 16 workflow policy tests OK. |

## Post-merge fix — 2026-12-04 (DD-INF4-16)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td25 test_terraform_demo` (red) | 1 | `az provider register --namespace Microsoft.Storage … --wait` not found before `az storage account create`. |
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` (green) | 0 | 27 tests OK; `Blueprint structure OK`; 16 + 16 workflow policy tests OK. |

## Post-merge fix 2 — 2026-12-04 (DD-INF4-17)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td24 -k td25 test_terraform_demo` (red) | 1 | 2 failures, assertions: Entra's `AADSTS700213` not in the output; no federated credential created when the list answers JSON (the stub now answers `-o json`, and TD-25 expects the subject from GitHub's customisation). |
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` (green) | 0 | 27 tests OK; `Blueprint structure OK`; 16 + 16 workflow policy tests OK. TD-26's check changed as in DD-INF4-17. |
| `python3 -B -m unittest -k td24 test_terraform_demo` (red, review info) | 1 | `--federated-token ***` not in the output when az repeats its arguments. |
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` (green) | 0 | 27 tests OK; `Blueprint structure OK`; 16 + 16 workflow policy tests OK. |

## Post-merge fix 3 — 2026-12-05 (DD-INF4-18)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest discover -s tests/infrastructure -p test_terraform_demo.py -k td01 -k td02 -k td03` (red) | 1 | 7 failures, assertions: `0 Container Apps environments` in `check_environment_mode` (new), `check_compute`, `check_network`, `check_routes` and `check_logs`, which now read the azapi environment; TD-01 passes. A first attempt that also dropped the mock of `azurerm_container_app_environment` failed on a harness error (the container apps' mocked environment ID), so that mock goes with the resource in green. |
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` (green) | 0 | 27 tests OK; `Blueprint structure OK`; 16 + 16 workflow policy tests OK. `terraform validate` OK with the azapi environment. |
| `python3 -B -m unittest discover -s tests/infrastructure -p test_terraform_demo.py -k td00` (red, review R1 of DD-INF4-18) | 1 | 1 failure, assertion: `required_version = ">= 1.11.0"` not found (it is `>= 1.9.0`). The new assertions on the workspace key (in `sensitive_body`, not in `body`) already hold on the green code (checked separately: not in body, present in sensitive_body). |
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` (green, review R1) | 0 | 27 tests OK; `Blueprint structure OK`; 16 + 16 workflow policy tests OK. |

## Post-merge fix 4 — 2026-12-05 (DD-INF4-19)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest discover -s tests/infrastructure -p test_terraform_demo.py -k td14` (red) | 1 | 1 failure, assertion: `destroy without api_image: terraform … destroy -input=false -auto-approve`. |
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` (green) | 0 | 27 tests OK (TD-09 shellcheck clean); `Blueprint structure OK`; 16 + 16 workflow policy tests OK. |
| `python3 -B -m unittest discover -s tests/infrastructure -p test_terraform_demo.py -k td09` (red, review R1 of DD-INF4-19) | 1 | 1 failure, assertion: `down.sh` uses `${OWNER,,}` (Bash 4; macOS has 3.2). The check covers every demo script and the Bash 4 forms `${x,,}`, `${x^^}`, `mapfile`, `readarray`, associative arrays, `&>>` and `${x@Q}`; no other script uses one. |
| `bash docs/blueprint/changes/INF-04-demo-github-actions/suite.cmd` (green, review R1) | 0 | 27 tests OK; `Blueprint structure OK`; 16 + 16 workflow policy tests OK. Also `docker run bash:3.2`: `bash -n scripts/demo/down.sh` parses, and the placeholder line yields `ghcr.io/<owner>/resumiser-api@sha256:` with 64 zeros. |

## Post-merge fix 5 — 2026-12-09 (DD-INF4-20)

| Command | Exit | Result |
|---|---|---|
| `dotnet build ResumeBuilder.slnx -c Release -warnaserror` then `dotnet test tests/ResumeBuilder.Api.Tests -c Release --no-build` (red; the class filter did not apply, the whole project ran) | 1 | 449 tests, 5 failed: the 4 cases of `MD01AFailedSendLogsTheKindOfFailureAndNoContent` on the assertion `Assert.Contains() Failure: Sub-string not found` (the warning has no error kind), plus one other test, identified in the green run. |
| `bash scripts/ci/backend.sh` (green: restore, build `-warnaserror`, `dotnet format --verify-no-changes`, all tests) | 0 | Architecture 14, MCP 132, Toolchain 3, Api 449 tests: 0 failed. The first attempt stopped at `dotnet format` on the new test's line break (whitespace only, fixed with `dotnet format whitespace`, no assertion changed). The fifth failure of the red run is named in the row below. |
| `python3 -B -m unittest discover -s tests/infrastructure -p test_azure_iac.py` | 0 | The `mail-deferred` alert's query is unchanged; the suffix follows the parsed `deferred, N left`. |
| `dotnet test tests/ResumeBuilder.Api.Tests -c Release --no-build` on the red commit `100571c` in a temporary worktree, log kept (review R1) | 1 | 449 tests, 5 failed: the 4 MD01 cases on `Assert.Contains() Failure: Sub-string not found`, and `HostTests.ReadinessSucceedsWhenPinnedMongoResponds` on `ENV_MISSING RESUMISER_MONGO_IMAGE`. That variable is exported by `scripts/ci/backend.sh` and was absent from the bare `dotnet test`; the test passes in the green job above. Environment, not this change. |
