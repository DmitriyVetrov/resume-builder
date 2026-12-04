# ADR-057 — Production deployment, release and rollback

- Status: **Accepted** (`DELEGATED-DEFAULT`, ADR-051 S-5)
- Decider: Operator (P15, delegated).
- Date: 2026-11-22 (P15 step 1; details in `docs/phases/P15/decisions.md` DD-P15-02 to DD-P15-16).
- Source IDs: ADR-033 (platform, CI, Bicep), ADR-012 (EU residency), ADR-036 (sessions, key ring), ADR-038 (limits), ADR-039 §4 (restore), ADR-042 (supply chain), NFR-08, NFR-09, NFR-10, NFR-11; `docs/operations/runbook.md` items marked P15.

## Context

ADR-033 fixed the platform on paper: Azure Container Apps in Germany West Central with two apps, one custom domain where `/api/*` reaches `api` and the rest reaches `web`, Key Vault and managed identities, ACR, Log Analytics, MongoDB Atlas, Bicep under `infrastructure/`, and OIDC from GitHub. It left the mechanics to P15. P15 found that the API has no container image, that the key ring is only persisted to a local directory, and that nothing describes how a release is rolled out or back. No production credential is usable by the operator (DD-P15-02), so every mechanism must be rehearsable locally.

## Decision

1. **Images.** The API image is built by `backend/Dockerfile`: SDK `10.0.302-noble` for restore and publish, runtime `aspnet:10.0.15-noble-chiseled` (no shell, non-root UID 1654), both pinned by digest in `infrastructure/images.lock`. The web image stays `frontend/Dockerfile`. Images are built with `--pull --no-cache` for a release and scanned by OSV before they are pushed (DD-P15-16).
2. **Routing.** The environment's rule-based routing (`Microsoft.App/managedEnvironments/httpRouteConfigs`, `2025-07-01`) carries the custom domain and its managed certificate and sends `/api/`, `/mcp`, `/oauth/authorize`, `/oauth/token`, `/oauth/register`, `/oauth/revoke` and `/.well-known/` to `api`, everything else to `web`. Both apps are HTTPS-only. The API trusts forwarded headers from the environment's infrastructure subnet only (`ReverseProxy__TrustedNetworks__0`).
3. **Scale.** API and web run 2–4 replicas each. The per-IP in-process limits are therefore at most 4× ADR-038's table; account and address counters are in MongoDB (DD-P15-12).
4. **Key ring.** Production persists the data-protection ring to the `dataprotection` blob container and wraps it with a Key Vault key through the API's user-assigned managed identity. The API refuses to start in Production with no persisted ring.
5. **Release and rollback** (amended by the owner's DD-P15-40, after the external review). Single-revision mode. The first release starts with `deploy.sh --infrastructure` (the template without the apps), then the owner writes the Key Vault secrets (DD-P15-41). `scripts/release/deploy.sh` then builds and scans both images, pushes them to ACR and reads each pushed digest from the registry, writes and publishes (job log and summary) a release record (git SHA, both digests, `pending`) **before** it deploys the Bicep template with those digests and `release=<git sha>` (API first, then web), runs `scripts/release/smoke.sh` against the public origin, and marks the record `deployed`. It never reads the live state and **never rolls back by itself**: on a failure it stops and prints the rollback command. `scripts/release/rollback.sh <record>` deploys the digests of a validated record whatever is running. Every image reference that can reach production is checked by one rule (`<registry>/<path>@sha256:<digest>`).
6. **Pipeline.** `.github/workflows/deploy.yml`, `workflow_dispatch` only, environment `production`, `id-token: write`; it calls `deploy.sh`, which logs in to Azure with the GitHub OIDC token. No long-lived cloud secret exists anywhere.
7. **Atlas.** Atlas cluster and backup policy are Atlas Admin API bodies under `infrastructure/atlas/`, applied by `scripts/release/atlas-apply.sh`; the Azure private endpoint to Atlas is in the Bicep.
8. **Rehearsal.** `infrastructure/rehearsal/compose.yml` runs the release images in Production behind a TLS ingress that implements decision 2 with two API replicas; `scripts/release/rehearse.sh` drives deploy, rollback, restore and load drills on it.

## Alternatives considered

- **nginx in the web image proxying to the API:** no platform feature needed, but every API response would pass through the web image's header block, and the image W01 pins would change. Rejected.
- **Azure Front Door for path routing:** a second paid edge, with its own residency questions, for a feature the environment has. Rejected.
- **Multiple-revision mode with traffic splitting:** a candidate revision is only reachable on a label FQDN, another origin, so it cannot be smoke-tested with the `__Host-` session on the real domain. Rejected for v1; revisit if blue/green is needed.
- **Terraform for Azure and Atlas together:** ADR-033 rejected it for v1; Atlas alone does not justify a state backend.
- **Non-chiseled runtime image:** carries a shell and apt, which nothing at run time needs. Kept as the fallback if SkiaSharp fails on chiseled.

## Rationale

Every choice keeps to ADR-033 and adds only what the release needs: one domain, one image per app, one way to roll forward and back, and no secret outside Key Vault. Each is tested on the rehearsal stack or by a static test over the compiled template.

## Consequences

- The release checklist (`docs/operations/release-checklist.md`) lists the go-live steps the owner runs: create the resource group and federated credential, apply the Bicep and the Atlas bodies, create the Key Vault secrets, bind the domain, run `ci.yml` and `deploy.yml` on GitHub, export the effective backup settings.
- The runbook gains deployment, rollback and incident-response sections.
- A future contract change that is not additive needs a rollback plan in its own ADR, because rollback assumes the older SPA and API can read data the newer ones wrote.

## Security/privacy impact

No secret in the repository, images or pipeline; OIDC only. The ring is wrapped by Key Vault and shared by replicas. Every resource is in Germany West Central (ADR-012), except the Atlas snapshot copies and storage replication in Germany North. The platform FQDNs of the apps remain reachable; `__Host-` cookies bind sessions to the custom domain, and the API answers there only what it answers on the domain.

## Owner and date

Operator under delegation, 2026-11-22. Go-live execution: owner.
