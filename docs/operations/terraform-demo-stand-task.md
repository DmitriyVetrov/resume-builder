# Task: Terraform demo stand on Azure (change INF-01)

You are working in the `resumiser` monorepo in a fresh session. Read `CLAUDE.md`, `docs/blueprint/PROJECT-CHARTER.md` and `docs/blueprint/AGENT-WORKFLOW.md` first. All phases P00–P15 are closed; this is a change **outside the phase sequence**, like UI-01, TPL-01, IMP-01 and MCP-01. Look at `docs/blueprint/changes/MCP-01-mcp-server/` and `ADR-056` for how such a change is recorded, and follow the same shape in proportion to the size of this change.

## Goal

The owner wants a **disposable, near-zero-cost demo stand** of the application on Azure, for 2–3 months of beta testing by a few people (no real users; legal items R-35/R-36 of `docs/operations/release-checklist.md` are deferred). One command creates everything, checks that it works, and another removes everything.

The owner has no budget. **Every choice must use free tiers or the cheapest option that works.** Do not introduce a paid service for convenience. If something unavoidably costs money, say what and how much in the README and in your final report.

Deliverables:
1. A Terraform project in `infrastructure/terraform/` (new folder in the monorepo).
2. Wrapper scripts `up`, `test`, `down` (bash, under `infrastructure/terraform/` or `scripts/demo/`, your call — record it).
3. Static tests for the Terraform project (TDD, see below).
4. `infrastructure/terraform/README.md`: what the owner must prepare, every input, the exact commands, expected cost, how to tear down, troubleshooting.
5. Change records under `docs/blueprint/changes/INF-01-terraform-demo-stand/` and an ADR (`ADR-058`, next free number — check) describing the demo profile and why it differs from the production Bicep.

## Context you must read

- `infrastructure/azure/main.bicep` — the **production** template (ADR-057). It is the reference for resource names, app settings, probes, Key Vault references, roles and the HTTP route configuration. Do **not** modify it or `scripts/release/*`; the production path stays as it is.
- `docs/operations/azure-manual-demo-deploy.md` — the manual demo guide written in the previous session. It defines the **demo profile** you must automate. Differences from it decided since: images go to **GHCR as public packages** instead of ACR (see below).
- `docs/operations/runbook.md` §10 — how the production release works.
- `scripts/release/build-images.sh` (builds `resumiser-api:<tag>` and `resumiser-web:<tag>`) and `scripts/release/smoke.sh` (the post-deploy smoke test; read what it needs, e.g. whether sign-up depends on e-mail).
- `backend/src/ResumeBuilder.Api/Program.cs` — the configuration the API requires in Production (it refuses to start without Mongo, Blob, a persisted data-protection key ring wrapped by Key Vault, `Accounts:PublicBaseUrl`, SMTP).
- `frontend/nginx.conf` — the web image does not proxy the API, so `/api/…` and `/` must share one origin via the environment's HTTP route configuration (cookies are `SameSite=Strict`).
- `tests/infrastructure/test_azure_iac.py` and `infra_helpers.py` — the style of the existing static IaC tests.

## The demo profile (decided by the owner — do not reopen)

| Area | Decision |
|---|---|
| Region | Germany West Central for all Azure resources (ACS: data location Europe, `global`) |
| Compute | Azure Container Apps, **Consumption** workload profile only, no dedicated profiles, no AKS. `api` 0.5 vCPU / 1 Gi, `web` 0.25 / 0.5 Gi, **min replicas 0**, max 2 |
| Images | **GitHub Container Registry, public packages** (`ghcr.io/<github-owner>/resumiser-api`, `…/resumiser-web`). No ACR. Container Apps pull anonymously, no registry credentials. Overwrite one moving tag (e.g. `demo`) on every `up`, but **deploy by digest** (`…@sha256:…`) so every change creates a new revision |
| Database | MongoDB Atlas **M0 (free)** created by Terraform with the `mongodbatlas` provider; database user with a generated password; network access `0.0.0.0/0` (Consumption apps have no fixed egress IP). No private endpoint |
| Storage | StorageV2, **LRS**, private, containers `photos`, `deletion-ledger`, `dataprotection`; soft delete; no GRS, no point-in-time restore, no immutability policy |
| Secrets | Key Vault (standard, RBAC mode) with key `data-protection` (RSA 2048) and secrets `mongo-connection`, `blob-connection`, `smtp-password`, `anthropic-api-key`; user-assigned identity `<prefix>-apps` with Key Vault Crypto User + Secrets User. All generated values (Mongo password etc.) come from Terraform, never typed by hand |
| Network | VNet `10.40.0.0/16`, subnet `infrastructure` `10.40.0.0/23` delegated to `Microsoft.App/environments`, environment external. (Free; the API trusts proxy headers from that range: `ReverseProxy__TrustedNetworks__0`) |
| Public address | The environment's HTTP route config FQDN (`*.azurecontainerapps.io`), no custom domain, no certificate. Same route rules as `main.bicep` (`/api/`, `/mcp`, `/oauth/*`, `/.well-known/` → `api`; `/` → `web`) |
| E-mail | Toggle `email_mode = "acs" \| "smtp"`. `acs`: Email Communication Service + **Azure-managed domain** + Communication Service + Entra app with SMTP permission + SMTP username; sender `DoNotReply@<managed domain>`. `smtp`: any external SMTP (host, port, user, password, sender as inputs) — the fallback because ACS e-mail may not work on an Azure free-trial subscription and the managed domain allows only 5 mails/min, 10/hour |
| CV import | Off by default: `anthropic_api_key` optional; when empty, store a placeholder so the API starts (import then fails, which is accepted) |
| Monitoring | Log Analytics workspace (PerGB2018, 30 days retention, a small daily cap). No App Insights, no alert rules, no web test |
| Cost guard | An Azure consumption budget on the resource group (input: amount, default 10 USD; e-mail notifications at 50 % and 100 %) |

Resource names follow `main.bicep` (`<prefix>-logs`, `<prefix>-apps`, `<prefix>-vault`, `<prefix>store`, `<prefix>-network`, `<prefix>-email`, `<prefix>-communication`, apps `api` and `web`, route config `public`).

## Inputs (variables)

Required: `subscription_id`, `prefix` (3–11 lowercase letters; validate), `github_owner` (GHCR namespace), `alert_email`, Atlas `atlas_org_id` (the provider reads `MONGODB_ATLAS_PUBLIC_KEY` / `MONGODB_ATLAS_PRIVATE_KEY` from the environment). Optional: `location`, `budget_amount`, `email_mode` + SMTP fields, `anthropic_api_key` (sensitive), the image digests (set by `up`). Secrets only via environment variables or a git-ignored `*.tfvars`; commit a `terraform.tfvars.example` with placeholders only. Mark sensitive variables and outputs `sensitive = true`.

## Technical requirements

- Terraform ≥ 1.9; providers `azurerm` (4.x), `azapi` (for anything `azurerm` lacks, e.g. `Microsoft.App/managedEnvironments/httpRouteConfigs`, ACS SMTP usernames), `azuread` (Entra app for SMTP), `mongodbatlas`, `random`. Pin exact versions in `required_providers` and commit `.terraform.lock.hcl`. Verify every resource type and argument against the current provider documentation (Terraform Registry, Microsoft Learn, MongoDB Atlas docs) — **do not rely on memory**; in particular check: which Azure regions Atlas M0 supports on Azure (pick the closest EU one and make it a variable), the current way to create an M0 cluster with the Atlas provider, the httpRouteConfigs API version, and ACS SMTP username support.
- Check the application against **Atlas M0 limits** (shared tier: no server-side JS, limited connections and operations, feature restrictions). Grep the backend's Mongo usage (transactions, change streams, indexes, TTL, leases) and record in the decisions whether anything breaks on M0. If something does, stop and report rather than switching to a paid tier.
- `Accounts__PublicBaseUrl` depends on the route config FQDN, which is known only after the environment exists. Solve the ordering without manual steps (e.g. compute the FQDN, or create the route config before the apps, or a second apply in `up`) and document the choice.
- Local state by default (`.gitignore` the state files and `.terraform/`). The state contains secrets: say so in the README. Leave a commented `backend "azurerm"` block for the later GitHub self-service step, but do not build that workflow now.
- No secret may appear in Terraform output, script output, logs or the repository. `up` must not echo secret values.

## Scripts

- **`up`**: preflight (tools present: `terraform`, `az`, `docker`, `gh` or a `GHCR_TOKEN`; `az account show` matches `subscription_id`; Atlas keys set) → build both images with `scripts/release/build-images.sh` → push to GHCR (login with the owner's token, needs `write:packages`) → read the pushed digests → `terraform apply` with those digests → wait for both apps' latest revision to be ready → run `test`. Fails loudly with a clear message at each stage.
  - GHCR packages are **private on first push**. Find out whether visibility can be changed by API for a user-owned package; if it cannot, `up` must detect a private package (anonymous pull fails) and stop with exact instructions (Package settings → Change visibility → Public), then continue on re-run. Do not fall back to credentials.
- **`test`**: `GET /api/v1/health/live` and `/api/v1/health/ready` on the public origin, then `scripts/release/smoke.sh <origin>`. Allow for cold start (min replicas 0): retry readiness with a bounded timeout, not forever. If `smoke.sh` needs something the demo stand cannot provide (e.g. a delivered e-mail), document it and run the parts that apply — do not edit `smoke.sh`.
- **`down`**: `terraform destroy`, then purge the soft-deleted Key Vault (so the name is free again) and confirm the resource group is gone. Ask for confirmation unless `--yes` is passed. Optionally delete the GHCR packages (flag, off by default).
- All scripts pass `shellcheck` (the security job runs it on scripts) and use `set -euo pipefail`.

## Tests (TDD — `.claude/rules/01-tdd-and-quality.md`)

Write the tests first, prove red, then implement. Nothing here may call Azure, Atlas or GitHub.
- Static policy tests in `tests/infrastructure/test_terraform_demo.py` (same style as `test_azure_iac.py`): region, Consumption-only profile, min replicas 0, CPU/memory caps, no ACR, images from `ghcr.io` by digest, storage LRS and private, Key Vault RBAC, roles for the identity, M0 instance size, route rules identical to `main.bicep`, budget present, every app setting the API needs in Production present, no secret literal in any `.tf` file, sensitive flags on secret variables.
- `terraform fmt -check`, `terraform init -backend=false`, `terraform validate`.
- `terraform test` with `mock_provider` blocks for plan-level assertions where practical (e.g. `email_mode` toggle, prefix validation).
- `shellcheck` on the new scripts.
- Record exact commands and exit codes in the change's `test-results.md`; add a `suite.cmd` like other changes.

Do **not** run `terraform apply`, `up` or `down` against the owner's subscription unless the owner explicitly asks in this session: it creates billable resources. `terraform plan` against the real subscription is acceptable only if credentials are already present and the owner agrees.

## Process

- Branch `feat/terraform-demo-stand` from `main`. Commit after each step (plan, red, green, review fixes). Do not push.
- Allowed paths: `infrastructure/terraform/**`, the scripts folder you choose, `tests/infrastructure/test_terraform_demo.py` (and helpers if needed), `docs/blueprint/changes/INF-01-terraform-demo-stand/**`, the new ADR, `docs/blueprint/DECISION-REGISTER.md` (one row), `docs/operations/azure-manual-demo-deploy.md` (only a pointer to the Terraform path and the GHCR change), `.gitignore`, and the "Current repository state" paragraph of `CLAUDE.md` at the end. Nothing in `backend/`, `frontend/`, `contracts/`, `infrastructure/azure/` or `scripts/release/`.
- If `python3 scripts/check-blueprint.py` has rules for change folders, keep it green.
- External review: run the Codex reviewer over the change diff as described in `docs/blueprint/AGENT-WORKFLOW.md`, record it in `code-review.md`, fix findings test-first (fix the whole class, not case by case), up to the usual delta ceiling.
- Decisions you make under delegation go to the change's `decisions.md` as `DELEGATED-DEFAULT`.
- When done, merge into `main` locally only if the review passed and every test ran green; otherwise leave the branch and report.

## Final report to the owner (in Russian)

What was built, the exact commands to run (`up` / `test` / `down`), what the owner must prepare beforehand (Azure login, Atlas org + API key, GitHub token with `write:packages`, making the GHCR packages public), the expected monthly cost with its basis, anything that could not be verified offline (ACS on a free trial, Atlas M0 region), and the test evidence that actually ran.
