# P15 Technical Report — Production Readiness & Release

Status: **`COMPLETED_WITH_APPROVED_EXCEPTIONS`** (2026-11-23): the owner waived the independent review of the last fixes (DD-P15-42); merged into `main`. (First written while the phase was `IN_REVIEW`.) Date: 2026-11-22. Operator: one Claude session (ADR-051), external reviewer Codex CLI 0.166.0.

This report summarises the phase for later analysis. The primary records stay authoritative: [PHASE-STATUS](PHASE-STATUS.md), [decisions](decisions.md) (DD-P15-01…35), [acceptance criteria](acceptance-criteria.md), [test plan](tests/test-plan.md), [test results](tests/test-results.md), [code review](review/code-review.md), [security review](architecture/security-review.md), [ADR-057](../../blueprint/decisions/ADR-057-production-deployment-and-release.md), the [runbook](../../operations/runbook.md) and the [release checklist](../../operations/release-checklist.md).

## 1. Scope and constraint

PHASE.md asks for deployment, monitoring and alerts, backups, runbooks, security review, performance and a release checklist, plus items carried from P07, P11, P12, P13 and P14.

**Constraint (DD-P15-02):** no cloud deployment was possible or authorised. The Azure CLI token on the machine had expired; there is no Atlas account, domain or GitHub remote; creating billable resources and secrets is outside the owner's delegation. Everything was therefore built as code and **rehearsed on a production-shaped local stack** (`infrastructure/rehearsal/`: release images in `Production`, TLS ingress with the ADR-033 routing, two API replicas, Mongo replica set, Azurite, Mailpit). Go-live steps that need credentials are listed for the owner in the release checklist (R-30…R-41) and manual checks in R-50…R-54.

## 2. What was delivered

| Area | Deliverable | Key files |
|---|---|---|
| API image | Multi-stage build: SDK 10.0.302 → `aspnet:10.0.15-noble-chiseled-extra` (no shell, UID 1654, ICU for the import's NFKC check), `linux-x64` publish; 926 MB → 297 MB | `backend/Dockerfile`, `infrastructure/images.lock` |
| Security audit (T-RE-01) | `security_audit {Action} {Outcome} {AccountId} {TraceId} {ClientIp} {At}` for login, re-authentication, password change and reset, deletion request, data export; never e-mail, password or token | `AccountEndpoints.cs`, `Program.cs` (`SafeLogs.Audit`) |
| Key ring | Blob-persisted, Key Vault-wrapped via managed identity; Production refuses to start without a persisted ring | `Program.cs`; packages `Azure.Extensions.AspNetCore.DataProtection.*`, `Azure.Identity` |
| Defect fix | Outbox mail whose key is gone (emergency rotation) blocked the whole queue; now deferred like a failed send, never deleted (DD-P15-27) | `MongoAccountStore.cs`, `AccountEmailDispatcher.cs` |
| Infrastructure as code | Bicep for the whole Azure side: Log Analytics 30 d, Container Apps with rule-based routing on one domain, 2–4 replicas, Key Vault, ACR, GRS storage with versioning / soft delete 30 d / PITR 29 d, immutable deletion ledger 35 d, ACS Email (Europe), Atlas private endpoint, 8 log alerts + EU availability test; Atlas cluster and backup policy as Admin API bodies | `infrastructure/azure/main.bicep`, `infrastructure/atlas/*.json` |
| Release pipeline | Manual GitHub workflow with OIDC (no secret), deploy / rollback / smoke / scan / build scripts; single-revision deploy, rollback by image digest from a release record, apps tagged with the release SHA | `.github/workflows/deploy.yml`, `scripts/release/*.sh` |
| Operations docs | Runbook §1–§13 (deployment, rollback, incident response with 72-hour GDPR notification, alert table, N = 4 replicas); release checklist; privacy notice draft; sub-processor record; DPIA note | `docs/operations/*` |
| Follow-ups | Data archive keeps the API's exact bytes; L02/RS04 reach the archive button by Tab | `archive.ts`, `client.ts`, E2E specs |

## 3. Measurements (rehearsal stack, development laptop — a floor, not a capacity plan)

| Measure | Result | Target |
|---|---|---|
| Load: 100 users, 10 min | 25,746 requests, 0 % failed; API p95 list 21 ms, open 36 ms, autosave 67 ms | error rate < 1 % |
| NFR-02 under that load (10 Mbit/s, 20 cold samples) | library p95 ≈ 1.64–1.68 s, editor p95 ≈ 1.33–1.34 s | ≤ 2 s |
| NFR-01 slider p95 (Chromium / Firefox / WebKit) | 134.6 / 216 / 242 ms (quiet host); WebKit 368 ms right after the load test | ≤ 300 ms |
| NFR-03 PDF / TXT p95 (four pages, photo) | 252–408 ms / 105–212 ms | ≤ 5 s / ≤ 1 s |
| Restore drill (runbook §2) | `ledger_loaded=3 accounts_erased=1 resumes_purged=1 photos_deleted=1`; second run all zero | deleted data stays deleted |
| Deploy drill | previous → candidate → rollback → forward, smoke PASS each, data intact; smoke fails with no API | — |
| Branded Chrome 157 | J01 journey PASS | — |
| Scans | gitleaks (tree + history), OSV (all lock files), Trivy (both images) clean; 7 base-image CVEs waived to 2026-12-31 | no unwaived finding |
| CI jobs | backend (Api 444, Mcp 132, Arch 14, Toolchain 3), frontend, integration, E2E with rendering gate, security: all exit 0 | — |
| Step check | `phase-handoff-check.py --phase P15 --step green`: RESULT PASS (14 commands) | — |

NFR-10 backup retention and NFR-11 availability are **configured and tested as code** but can only be measured in production (R-31, R-40).

## 4. Findings and problems during the phase

| # | Finding | Handling |
|---|---|---|
| 1 | No API container image existed | Built (DD-P15-03, -28) |
| 2 | Outbox blocked by one undecryptable message | Fixed test-first (DD-P15-27) |
| 3 | Production silently used an ephemeral key ring | Fail closed (DD-P15-06); test harnesses adapted (DD-P15-23, -33) |
| 4 | Restore drill falsely passed with `ledger_loaded=0` (collection newer than T0 survived `mongorestore --drop`) | Drill drops the database first; now requires ledger loaded from blob |
| 5 | OSV cannot read chiseled images | Trivy for images, OSV kept for lock files (DD-P15-32) |
| 6 | gitleaks false positives on image IDs and on the Trivy DB | Narrow allow-list; Trivy cache moved out of the repo |
| 7 | k6 dropped sessions between iterations (first load run invalid) | `noCookiesReset`; rerun valid |
| 8 | Residual: a restore to before a deletion request, taken before the purge ran (≤ 15 min), loses the request | Documented (DD-P15-25, runbook §2, checklist R-41), not fixed |

## 5. External review

| Round | Range | Verdict | Finding |
|---|---|---|---|
| Full | `main...ac5a24f` | FAIL | major: failed deployment skipped rollback |
| Delta 1 | fix | FAIL | major: half-existing prior state accepted |
| Delta 2 | fix | FAIL | major: two digests of different releases accepted |
| Delta 3 | fix | FAIL | major: the new guard blocked an explicit rollback of a mixed pair |
| Delta 4 (owner, `xhigh`, whole invariant) | rollback logic | FAIL | major: a matching tag that is no commit accepted; minors; full state audit — all fixed with a stateful state-matrix test (PL07), not re-reviewed |

All four concern one invariant: *the rollback target must be one complete release*. Each fix was narrower than the invariant. The delta-3 finding is **fixed test-first (PL06) and the deploy drill reran PASS, but it has not been re-reviewed** because the ceiling of ADR-051 Amendment 2 is reached.

## 6. Decision needed from the owner

1. **Review ceiling (blocking):** lift it for one more delta over `scripts/release/deploy.sh`, `scripts/release/rollback.sh` and PL06, or waive the remaining review. Afterwards the operator runs step 7 (acceptance) and step 8 (gate, merge).
2. **Go-live (after the gate):** release checklist R-30…R-41 with credentials; manual browser and screen-reader checks R-50…R-54; privacy notice controller details; DPAs.
3. **For the record:** the P11/P12 defaults listed in the checklist, and residual DD-P15-25.

## 7. Lessons

- Fix a review finding at the level of the invariant, and test every state the changed code can meet, or each delta finds the next case.
- A drill that passes must be checked for passing for the right reason (finding 4).
- Performance benches on a shared host need a quiet run; record the host load beside the numbers.

## 8. Outcome after the owner's decisions (2026-11-23)

- Reviewer moved to the owner's Plus account and `gpt-6.2-astra` (DD-P15-38/39); the earlier rounds had run on a free account with `gpt-6-luna`.
- Delta 5 (blocker: the deploy preflight misread Azure CLI TSV) → the release automation was **simplified** (DD-P15-40): no live-state reads, no automatic rollback, record published before deployment, manual `rollback.sh`.
- Delta 6 (nine majors) and delta 7 (five majors) → all fixed test-first (DD-P15-41/42): infrastructure-first release in steps (`deploy.sh --infrastructure`, Atlas endpoint, e-mail verification, secrets with `--output none`, first release), strict image references and records, digests from the registry, a strict fake cloud and mutation-proof tests.
- The review of delta 7's fixes was waived by the owner; acceptance PASS; gate: suite green, review item the approved exception.
- The release scripts have never run against Azure: the first deployment is supervised (checklist R-39).
