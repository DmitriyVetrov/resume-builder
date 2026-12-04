# P15 Architecture Plan — Production Readiness & Release

- Operator session, ADR-051, branch `phase/P15`, started 2026-11-22. Claude Opus, effort `high` (DD-P15-01).
- Dependencies: P14 is `COMPLETED` and merged (`b59ffc9`). Every earlier phase and the changes TPL-01, IMP-01, IMP-02 and MCP-01 are merged into `main`.
- Contract: `contracts/openapi/openapi.yaml` 1.3.0 and `contracts/mcp/`. **No contract change**; step 2 is skipped. Audit events and the key ring change no HTTP surface.
- ADRs: [ADR-057](../../../blueprint/decisions/ADR-057-production-deployment-and-release.md) (deployment topology, images, routing, release and rollback, key ring). No `OPEN` or `SOURCE-OPEN` register row touches this phase.
- Decisions: [decisions.md](../decisions.md). Acceptance: [acceptance-criteria.md](../acceptance-criteria.md).

## Goal

Make the product releasable and prove it as far as is possible without production credentials: an image for each app, infrastructure as code that carries every setting the runbook marked **P15**, a deployment pipeline with rollback, the security audit trail, monitoring and alerts, and the rehearsal of deploy, rollback, restore and load on a production-shaped local stack. Hand the owner a release checklist that separates what was rehearsed here from what only the owner can do at go-live (DD-P15-02).

## Scope

| Source | P15 responsibility | Acceptance |
|---|---|---|
| ADR-033 (compute), DD-P15-03 | API container image (there is none yet) | AC-P15-01 |
| P13 carry-in T-RE-01 (DD-P13-30) | Security audit events | AC-P15-02 |
| Runbook §5, ADR-036 | Key ring in Blob, wrapped by Key Vault; fail closed in Production without a persisted ring | AC-P15-03 |
| ADR-033 IaC, runbook §1/§4/§5/§6/§7/§8, NFR-08/09/10/11, T-SP-02 | Bicep for the whole Azure side, alert rules, availability test | AC-P15-04 |
| ADR-004, runbook §1, NFR-10 | Atlas cluster and backup policy as Admin API bodies | AC-P15-05 |
| ADR-033/ADR-042 deployment, PHASE.md "CI/CD deployment rehearsal" | Deploy workflow with OIDC, deploy, rollback and smoke scripts | AC-P15-06 |
| PHASE.md "deployment rehearsal", "smoke tests", "restore/rollback drill" | Rehearsal stack, deploy → rollback → forward, restore drill | AC-P15-07, AC-P15-08 |
| NFR-02 (P07 carry-in), PHASE.md "load tests" | k6 load with the browser NFR-02 measurement under load | AC-P15-09 |
| NFR-01, NFR-03 (P11/P12 carry-in) | The rendering bench | AC-P15-10 |
| PHASE.md "vulnerability scan" | Security job plus release-image scan | AC-P15-11 |
| PHASE.md DoD "rollback and incident procedures documented", "release checklist approved" | Runbook procedures and the release checklist | AC-P15-12 |
| PHASE.md "security review", P01 threat model | Release threat-model review | AC-P15-13 |
| ADR-039, ADR-012, ADR-055, DD-P13-09 | Privacy notice text, sub-processor record, DPIA note | AC-P15-14 |
| NFR-05, DD-P14-03 | J01 on branded Chrome | AC-P15-15 |
| P13 review minors | A01 bytes, L02/RS04 Tab | AC-P15-16 |
| PHASE-GATES DoD | Every CI job green | AC-P15-17 |

**Out of scope.** Applying anything to Azure, Atlas, DNS or GitHub (go-live, owner, DD-P15-02). New product features, a privacy page in the product (DD-P15-19), contract changes. Sharing the per-IP rate counters across replicas (DD-P15-12). Manual checks the operator cannot perform (Safari, Edge, stock Firefox, N-1 versions, screen readers; DD-P15-17, DD-P15-18): they are written as steps in the checklist.

## Component boundaries

- **Backend** (`backend/src/ResumeBuilder.Api`): the audit event is one more `SafeLogs` `LoggerMessage` called from `AccountEndpoints.cs` after the action has happened (or failed on credentials); no new layer, no Application change. The key-ring wiring stays in `Program.cs` next to the existing `PersistKeysToFileSystem`; the Azure packages go to the Api project only (the composition root), not Infrastructure.
- **API image** (`backend/Dockerfile`, `backend/.dockerignore`): restore and publish in the SDK stage with the committed lock files (`--locked-mode`), copy the publish output into the chiseled runtime.
- **Infrastructure** (`infrastructure/azure/`, `infrastructure/atlas/`, `infrastructure/rehearsal/`): declarative files only. Parameters carry names and IDs, never secret values; secrets are created in Key Vault at go-live and referenced by URI.
- **Release scripts** (`scripts/release/`): `bicep.sh` (pinned compiler), `build-images.sh`, `deploy.sh`, `rollback.sh`, `smoke.sh`, `scan-images.sh`, `atlas-apply.sh`, `rehearse.sh`. The GitHub workflow calls `deploy.sh` and nothing else (ADR-033: jobs call repository scripts).
- **Load test** (`tests/load/`): one k6 script, a seeding step through the public API, and the browser measurement as a Playwright spec under `tests/e2e/real-stack/` reused from A06's method.
- **Docs** (`docs/operations/`): runbook extended in place; `release-checklist.md`, `privacy-notice.md`, `sub-processors.md`, `dpia-note.md` are new.

## Key semantics

- **Audit events are facts, not attempts.** An event is written only when the action's outcome is known: a login that passed or failed on credentials, a password that changed, a deletion request accepted, an export streamed. A request refused before the action (validation, CSRF, rate limit, back-off, unverified address) writes none; the ingress log and the rate-limit counters cover those.
- **The ring is shared or the API does not start** in Production. Two replicas behind one ingress must read each other's cookies and CSRF tokens; the rehearsal proves it with round-robin.
- **Rollback is a deploy of older digests**, never a rebuild. A release record is the only input.
- **The rehearsal is honest about scale**: laptop numbers are recorded as measurements on that hardware, never as a production capacity claim.

## Risks

| Risk | Mitigation |
|---|---|
| The chiseled image lacks something SkiaSharp needs (`NativeAssets.Linux.NoDependencies` still needs glibc and libstdc++) | AC-P15-01 uploads a photo through the image in the rehearsal smoke, not only health; fall back to `noble` (non-chiseled, non-root) with a recorded decision if it fails |
| Bicep schema of a resource is wrong but compiles | The test asserts the properties that the runbook names; `what-if` against Azure is a go-live step in the checklist |
| The load test saturates the laptop, not the system | Record CPU of the host; the pass criteria are NFR-02 in the browser and the error rate, both meaningful under saturation; the numbers are labelled as laptop numbers |
| Two API replicas run every job twice | They are leased (DD-P13-03); the rehearsal logs show one run per period |
| A blob-persisted ring read before the first key exists, on two replicas at once | Both may create a key; the data-protection key manager reads all keys in the ring, so either key decrypts; tested by the two-host test |
| Long suite runtime | `suite.cmd` runs the P15-specific checks; the full CI jobs are run once at step 5 and recorded (AC-P15-17) |

## Slices and test budget

| Slice | Tests (planned) | Level |
|---|---|---|
| S1 API image | 1 Dockerfile policy test (digest, non-root, no secret); 1 image smoke (health, non-root, no shell, `reconcile-restore`) | static, container |
| S2 Audit events | 7 tests: each action's success event, login and re-auth failure events, refused requests write none, forwarded IP, no content (canary), production filter | API integration |
| S3 Key ring | 3 tests: blob ring shared by two hosts (session and CSRF), Key Vault encryptor configured, Production without a ring refuses to start | API integration |
| S4 Bicep and Atlas | ~16 assertions in `test_azure_iac.py`, 1 lint check, 4 in `test_atlas_policy.py`, each with a mutation self-check (a removed setting fails) | static |
| S5 Pipeline | workflow and script policy tests (`test_release_policy.py`), actionlint, shellcheck, argument refusals of `deploy.sh` and `rollback.sh` | static, script |
| S6 Rehearsal | `rehearse.sh deploy-drill` (previous → candidate → rollback → forward, smoke each, data survives), `smoke.sh` against a stopped API fails | system |
| S7 Restore drill | `rehearse.sh restore-drill` (runbook §2 with the images) | system |
| S8 Load | `rehearse.sh load` (k6 100 VUs 10 min + browser NFR-02 under load) | system |
| S9 Bench and scan | `rendering.sh bench`; `security.sh`; `scan-images.sh` | system |
| S10 Follow-ups and branded Chrome | A01, L02, RS04 edits; J01 on `chrome` channel | E2E |
| S11 Docs | runbook, checklist, security review, privacy documents | review |

## Task list

1. Step 1 (this commit): plan, decisions, acceptance criteria, ADR-057 and its register row.
2. Step 3: test plan with the commands.
3. Step 4 (red): S2/S3 backend tests; S1/S4/S5 static tests over files that do not exist yet or lack the settings; `smoke.sh` and drills written before the image and stack exist, run red; `suite.cmd`.
4. Step 5 (green): Dockerfile; audit events; key ring; Bicep and Atlas bodies; workflow and release scripts; rehearsal stack; run deploy, restore and load drills; bench; scans; branded Chrome; follow-ups; docs; full CI jobs.
5. Steps 6–8: external review and deltas, acceptance against the rehearsal stack, gate and merge.

## Candidate Codex worker tasks (ADR-051 Amendment 3)

None. Amendment 3 excludes P15 (DD-P15-01).

## Allowed paths

- `docs/phases/P15/**`
- `docs/operations/**`
- `docs/blueprint/decisions/ADR-057-production-deployment-and-release.md`
- `docs/blueprint/DECISION-REGISTER.md`
- `backend/Dockerfile`
- `backend/.dockerignore`
- `backend/Directory.Packages.props`
- `backend/src/**`
- `backend/tests/**`
- `infrastructure/**`
- `scripts/release/**`
- `scripts/ci/security.sh`
- `.github/workflows/deploy.yml`
- `.gitignore`
- `osv-scanner.toml`
- `.gitleaks.toml` (added at step 5 by DD-P15-32: one allow-list entry for image IDs in the rehearsal logs)
- `tests/infrastructure/**`
- `tests/load/**`
- `tests/e2e/**`
- `frontend/src/features/account/**`
- `frontend/src/shared/api/client.ts` (added at step 5 by DD-P15-29: `apiText`, the archive's raw bytes)

The register gains the ADR-057 row only. `scripts/ci/security.sh` gains the deploy workflow, the release scripts and the Bicep check. `.gitignore` gains the Bicep cache. `frontend/src/features/account/**` is for the P13 archive follow-up only (raw response bytes in the archive, AC-P15-16). `osv-scanner.toml` changes only if the image scan needs a waiver with reason, owner and expiry.
