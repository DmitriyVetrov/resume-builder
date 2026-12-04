# INF-01 — Terraform demo stand on Azure

- Status: **merged** into `main` (2026-12-02). Steps 1–7 done: external review R1 FAIL (2 major, 1 minor), all fixed,
  delta D1 PASS; acceptance PASS for every Must (`qa-report.md`). AC-INF-10, the live run, is BLOCKED until the owner
  runs `scripts/demo/up.sh`.
- Branch: `feat/terraform-demo-stand` from `main` (`eba4587`). Review range: `main...HEAD`.
- Decision: [ADR-058](../../decisions/ADR-058-terraform-demo-stand.md); operator decisions in [decisions.md](decisions.md).
- Task: `docs/operations/terraform-demo-stand-task.md` (the owner's brief; its demo-profile table is final).
- Not a phase: no phase ID, no `TRACEABILITY.md` change. It follows the ADR-051 step order with its records in this
  folder, as UI-01, TPL-01, IMP-01 and MCP-01 did. Nothing touches the product: no backend, frontend or contract
  change.

## Goal

A disposable, near-zero-cost demo stand of the application on Azure, for a few beta testers over two to three months.
One command creates everything and checks that it works. Another removes everything. Production (ADR-057) is
unchanged.

## Requirements in force

- The owner's demo profile (task, "The demo profile"): region, compute, images, database, storage, secrets, network,
  public address, e-mail, CV import, monitoring, cost guard.
- ADR-012 (EU), ADR-036 (session cookies `__Host-`, `SameSite=Strict`, so `/` and `/api/` share one origin), ADR-057 §2
  (route rules) and §4 (key ring in Blob wrapped by Key Vault; Production refuses to start without it).
- `backend/src/ResumeBuilder.Api/Program.cs`: Production needs `Mongo:ConnectionString`, `Blob:ConnectionString`,
  `Accounts:PublicBaseUrl`, `Accounts:DataProtection:*` and an SMTP sender.
- Rule 03: no secret in the repository, in Terraform output, in script output or in logs.
- Zero cost (memory "zero-cost preference"): free tiers only; anything that can cost money is named with its price.

## Acceptance criteria

| ID | Pri | Criterion |
|---|---|---|
| AC-INF-01 | Must | `infrastructure/terraform/` is a Terraform ≥ 1.9 root module with every provider pinned to an exact version and a committed `.terraform.lock.hcl`. `terraform fmt -check`, `init -backend=false` and `validate` pass. |
| AC-INF-02 | Must | The plan matches the demo profile (static policy over a mocked apply): Germany West Central; Consumption profile only; min 0 / max 2 replicas and the CPU and memory caps; no ACR; images `ghcr.io/<owner>/resumiser-<app>@sha256:…` with no registry credentials; LRS private storage with the three containers and soft delete, and no GRS, restore or immutability; Key Vault in RBAC mode with the RSA 2048 key and the four secrets; the identity's Crypto User and Secrets User roles; Atlas M0 with the region as a variable; the VNet and subnet; Log Analytics with 30 days and a daily cap, and no App Insights or alerts; a budget with 50 % and 100 % notifications. |
| AC-INF-03 | Must | The API gets every environment variable `main.bicep` gives it, the secrets as Key Vault references, `Accounts__PublicBaseUrl` on the route FQDN, and the trusted network equal to the subnet. The route rules equal `main.bicep`'s. |
| AC-INF-04 | Must | `email_mode = "acs"` creates the e-mail service, the Azure-managed domain, the communication service, the Entra app with its role and the SMTP username, and the API uses `smtp.azurecomm.net`. `email_mode = "smtp"` creates none of them and uses the SMTP inputs. Invalid inputs are rejected: prefix, location, Atlas region, e-mail mode, missing SMTP fields, an image that is not a GHCR digest of the owner, a non-positive budget. |
| AC-INF-05 | Must | No secret literal in any `.tf` file, the example variables or the README. Secret variables and outputs are `sensitive`. State, `.terraform/`, `*.tfvars` (except the example) and the image digests file are git-ignored. |
| AC-INF-06 | Must | `scripts/demo/up.sh`, `test.sh` and `down.sh` pass `shellcheck` and use `set -euo pipefail`. `up` runs a preflight with clear failures, builds with `scripts/release/build-images.sh`, pushes to GHCR, reads the digests from the registry, stops with instructions on a private package, applies with the digests, waits for both revisions and runs `test`. `test` retries readiness within a bounded time, then runs `smoke.sh`. `down` asks for confirmation unless `--yes`, destroys, purges the vault, confirms the group is gone, and deletes the GHCR packages only with a flag. Scripts never print a secret. |
| AC-INF-07 | Must | The route FQDN that `Accounts__PublicBaseUrl` assumes is checked against the created route configuration; a mismatch fails the apply (DD-INF-05). |
| AC-INF-08 | Must | The application works on Atlas M0, or the change stops (task). The analysis is recorded (DD-INF-04). |
| AC-INF-09 | Must | `infrastructure/terraform/README.md` covers prerequisites, every input, the exact commands, the expected cost with its basis, teardown and troubleshooting, and warns that the state holds secrets. |
| AC-INF-10 | Should | A live `up` → `test` → `down` on the owner's subscription. **Not run in this change**: it creates billable resources, and the owner did not ask for it in this session (task). It is the owner's first step and is listed in the report. |

## Slices

1. Records: this plan, decisions, ADR-058, test plan.
2. Red: `tests/infrastructure/test_terraform_demo.py`, `infrastructure/terraform/tests/*.tftest.hcl`, a Terraform skeleton
   (providers, variables without validation, no resources) and script stubs, so the tests run and fail on
   assertions.
3. Green: the Terraform module, the three scripts plus `scripts/demo/lib.sh`, the README, the example variables,
   `.gitignore`.
4. External review and fixes.
5. Acceptance (static, plus the live items marked BLOCKED for the owner), the decision-register row, the pointer in the
   manual guide, `CLAUDE.md`, merge.

## Allowed paths (from the task)

- `infrastructure/terraform/**` (new), `scripts/demo/**` (new, DD-INF-06), `tests/infrastructure/test_terraform_demo.py`
  (new; `infra_helpers.py` if needed).
- `docs/blueprint/changes/INF-01-terraform-demo-stand/**`, `docs/blueprint/decisions/ADR-058-terraform-demo-stand.md`,
  one row in `docs/blueprint/DECISION-REGISTER.md`.
- `docs/operations/azure-manual-demo-deploy.md`: only a pointer to the Terraform path and the GHCR change.
- `.gitignore`; the "Current repository state" paragraph of `CLAUDE.md` at the end.
- Read-only: `infrastructure/azure/main.bicep`, `scripts/release/build-images.sh`, `scripts/release/smoke.sh`,
  `scripts/release/lib.sh` (sourced for `image_ref_ok` and `fail`).
- Forbidden: `backend/`, `frontend/`, `contracts/`, `infrastructure/azure/`, `scripts/release/`, `scripts/ci/`.

## Test budget

About 15 Python tests (policy checks with a mutation per check, the Terraform toolchain, scripts and records) and
about 20 `terraform test` runs (input validations, e-mail toggle, route FQDN check, placeholders). Nothing calls
Azure, Atlas or GitHub. `terraform init` downloads the pinned providers from the public Terraform registry once into
`.cache/terraform/plugins` (DD-INF-17).

## Candidate Codex worker tasks

None. The change is small and mostly decisions; a worker task would cost more than it saves.
