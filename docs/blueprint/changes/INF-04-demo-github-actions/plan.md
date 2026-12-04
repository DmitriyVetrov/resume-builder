# INF-04 — Demo stand from GitHub Actions

- Status: **merged** into `main` (2026-12-04). Review R1 and D1 FAIL, fixed; D2 PASS. Acceptance PASS for every Must (`qa-report.md`); AC-INF4-07 is the owner's bootstrap and first run.
- Branch: `feat/demo-github-actions` from `main` (`6a458d5`). Review range: `main...HEAD`.
- Decision: owner decision O-1 of 2026-12-04 ([decisions.md](decisions.md)), recorded as
  [ADR-058](../../decisions/ADR-058-terraform-demo-stand.md) Amendment 3.
- Follows INF-01 to INF-03 (merged). Not a phase; same step order and records, in proportion. Production
  (`infrastructure/azure/`, `scripts/release/`, `deploy.yml`) and the application code are unchanged.

## Goal

The owner runs the demo stand's `up`, `test` and `down` from the GitHub web UI of `DmitriyVetrov/resume-builder` and
reads the logs there, **or** from the workstation as before, and both act on the same stand.

## Design

| Part | What |
|---|---|
| Remote state | `backend "azurerm"` (partial, `use_azuread_auth`) in `versions.tf`. The values live in `infrastructure/terraform/backend.hcl` (git-ignored). Workstation and workflow share one state blob, so either can update or remove what the other created. Blob versioning keeps earlier states. |
| `scripts/demo/bootstrap.sh <owner/repo>` | Once, by the owner, signed in as subscription Owner. Idempotent. Creates the state resource group, storage account (no public blob access, no shared keys) and container; the Entra application `<prefix>-github-demo` with a federated credential for `repo:<owner/repo>:environment:demo`; its roles (Owner on the subscription, Storage Blob Data Contributor on the state account) and Microsoft Graph `Application.ReadWrite.OwnedBy` with admin consent (for the ACS SMTP application); the GitHub environment `demo` limited to `main`, its variables (IDs, `DEMO_TFVARS_JSON`, `DEMO_BACKEND_HCL`) and secrets (Atlas key, optional Anthropic key and SMTP password, read from the environment and passed on stdin). Writes `backend.hcl` and migrates a local state if one exists. |
| `lib.sh` | `tf_init` uses `backend.hcl` and fails with the bootstrap hint without it. `ci_login`: inside GitHub Actions, `az login` with the job's OIDC token and `ARM_USE_OIDC` for Terraform; a no-op elsewhere. |
| `test.sh` | Signs in (CI), initialises Terraform when it reads the origin itself, and signs in again before the audit-log query (a federated `az` login cannot refresh after the OIDC token expires). |
| `scripts/demo/ci.sh` | Inside GitHub Actions only: writes `terraform.tfvars.json` and `backend.hcl` from `DEMO_TFVARS_JSON` and `DEMO_BACKEND_HCL`, then runs `up.sh`, `test.sh` or `down.sh --yes`; `down` only when `confirm` equals the prefix. Inputs arrive as environment variables, never expanded into a command line. |
| `.github/workflows/demo.yml` | `workflow_dispatch` only, input `command` (`up`, `test`, `down`) and `confirm` (the prefix, required for `down`). Environment `demo`; permissions `id-token: write`, `contents: read`, `packages: write`; concurrency group `demo`; actions pinned by SHA. Its one run step is `bash scripts/demo/ci.sh`. `GHCR_TOKEN` is the job's `GITHUB_TOKEN`. |

## Acceptance criteria

| ID | Pri | Criterion |
|---|---|---|
| AC-INF4-01 | Must | `versions.tf` has an active partial `backend "azurerm"` with `use_azuread_auth`; `backend.hcl` and `terraform.tfvars.json` are git-ignored; `tf_init` passes `-backend-config=backend.hcl` and stops with the bootstrap hint when it is missing. |
| AC-INF4-02 | Must | The workflow is dispatch-only, uses environment `demo`, exactly the three permissions, a concurrency group, SHA-pinned actions, runs only `scripts/demo/ci.sh`, which refuses `down` unless `confirm` equals the prefix, and puts no secret on a command line. |
| AC-INF4-03 | Must | In GitHub Actions the scripts sign in with the OIDC token (`az login --federated-token`, `ARM_USE_OIDC=true`); outside it they do not; a missing variable or token fails the preflight. |
| AC-INF4-04 | Must | `bootstrap.sh` (stubbed `az`, `gh`, `terraform`) creates the state storage without public or shared-key access, the federated credential for `environment:demo` of the given repository, the Owner and blob-data roles, the environment limited to `main`, the variables, and the secrets through stdin only; it writes `backend.hcl`; a second run creates nothing new; it prints no secret. |
| AC-INF4-05 | Must | The README has a "GitHub Actions" section (bootstrap, the three commands, what runs where, the Owner role and its limits) and the state section names the remote state. ADR-058 Amendment 3, the register row and `CLAUDE.md` follow. |
| AC-INF4-06 | Must | Every INF-01 to INF-03 test still passes, as amended. |
| AC-INF4-07 | Should | The owner runs `bootstrap.sh`, then `up` from GitHub. **Owner's run.** |

## Allowed paths

`infrastructure/terraform/**`, `scripts/demo/**`, `.github/workflows/demo.yml`, `.gitignore` (two lines),
`tests/infrastructure/test_terraform_demo.py`, `docs/blueprint/changes/INF-04-demo-github-actions/**`, ADR-058 (an
amendment), one row of `docs/blueprint/DECISION-REGISTER.md`, the "Current repository state" paragraph of `CLAUDE.md`.
