# P15 QA / Acceptance Report — Production Readiness & Release

Verdict: PASS

- Run by the operator session on 2026-11-23 against the rehearsal stack (release images in `Production`, TLS ingress with ADR-033's routing, two API replicas; DD-P15-14) and the P14 real stack, on the final release scripts (`283c29e`). Under ADR-051, planning, tests, implementation and acceptance are one actor; the independent check is the external review in `review/code-review.md`.
- **Review status, stated plainly:** the external review ran a full review and seven deltas (the last three on `gpt-6.2-astra`, `xhigh`, on the owner's Plus account). Delta 7, the last one, did not pass; every finding of it was fixed test-first, and the **owner waived the independent review of those fixes** (DD-P15-42). The acceptance result above covers the acceptance criteria, not the review.
- Exact commands and exit codes: `tests/test-results.md`. Evidence files: `qa-evidence/`.

## Environment

| Part | What ran |
|---|---|
| Rehearsal stack | `infrastructure/rehearsal/compose.yml`: Mongo 8.0.15 replica set, Azurite (random key), Mailpit, `api-1` and `api-2` from the release API image (`aspnet:10.0.15-noble-chiseled-extra`), the release web image, nginx ingress on `https://localhost:4443` with a throwaway certificate |
| Real stack (P14) | `docs/phases/P14/tests/real-stack.sh`: Release API, `proxy.mjs` on `https://localhost:4180`, Playwright 1.56.1 image (Chromium, Firefox, WebKit) |
| Host | 8 CPUs, 23 GiB, shared with containers of other projects; load figures are a floor, not a capacity plan (DD-P15-13) |
| Data | Synthetic only: `@example.invalid` addresses, `tests/fixtures/resumes/` |

## Acceptance matrix

| AC | Verdict | Evidence |
|---|---|---|
| AC-P15-01 API image | PASS | `rehearse.sh image`: UID 1654, no shell, readiness 503 without Mongo, `reconcile-restore` from the image (`qa-evidence/image-check.txt`); IMG01 digest/non-root/secret policy with mutations |
| AC-P15-02 audit events | PASS | AU01–AU07 (six actions, failures, refusals write none, forwarded IP, production filters, canaries); architecture guard 14/14 |
| AC-P15-03 key ring | PASS | KR01 (two hosts share session and CSRF; another ring refuses), KR02 (Key Vault encryptor), KR03 (Production refuses an unpersisted ring); OB01 (unreadable mail deferred, DD-P15-27); two API replicas behind round-robin in every drill |
| AC-P15-04 Bicep | PASS | `test_azure_iac.py` 5 tests, 11 checks each with a mutation; lint clean; stage-aware (`deployApps`, Atlas endpoint, e-mail link) |
| AC-P15-05 Atlas | PASS | `test_atlas_policy.py` 4 tests with mutations |
| AC-P15-06 pipeline | PASS | PL01 workflow policy; PL02 refusals; PL03 records; `ReleaseFlowTests` PL04–PL11 (record published before deployment, no automatic rollback, repair from the published record, strict references, infrastructure-first, digests from the registry, final write, no response data in logs); actionlint and shellcheck in the security job. The behaviour is as amended by DD-P15-40/41/42 (no automatic rollback) |
| AC-P15-07 deploy rehearsal | PASS | `rehearse.sh deploy-drill`: previous → candidate → rollback → forward, smoke after each, data intact, smoke fails with no API (`qa-evidence/deploy-drill.log`) |
| AC-P15-08 restore drill | PASS | `ledger_loaded=3 accounts_erased=1 resumes_purged=1 photos_deleted=1 photo_references_cleared=1`; second run zero (`qa-evidence/restore-drill.log`) |
| AC-P15-09 load | PASS | 100 users, 10 min: 0 % failed; NFR-02 under load library p95 1,639 ms, editor p95 1,276 ms (final suite run; `qa-evidence/load.log`, `nfr02-under-load.json`) |
| AC-P15-10 bench | PASS | `rendering.sh bench` on a quiet host: NFR-01 ≤ 242 ms, NFR-03 PDF ≤ 408 ms, TXT ≤ 212 ms (`qa-evidence/bench.log`); the first run failed WebKit slider at 368 ms under host load (recorded) |
| AC-P15-11 scans | PASS | security job clean; Trivy on both images: 0 unwaived (7 base-image CVEs waived to 2026-12-31, `infrastructure/trivyignore.yaml`) |
| AC-P15-12 runbook and checklist | PASS | runbook §1–§13, release checklist R-01…R-54 (`test_release_docs.py`) |
| AC-P15-13 security review | PASS | `architecture/security-review.md`: every P01 threat with a status; no open blocker or critical; residual DD-P15-25 |
| AC-P15-14 privacy | PASS | `privacy-notice.md` (controller placeholders), `sub-processors.md`, `dpia-note.md` |
| AC-P15-15 branded Chrome (S) | PASS | J01 in Google Chrome 157 (`qa-evidence/branded-chrome.log`) |
| AC-P15-16 follow-ups (S) | PASS | A01 archive bytes (unit); L02 by Tab (E2E job); RS04 by Tab on the real stack in Chromium, Firefox, WebKit (2026-11-23, exit 0) |
| AC-P15-17 every CI job | PASS | backend (Api 444, Mcp 132, Arch 14, Toolchain 3), frontend, integration, E2E with rendering gate, security, all exit 0; final `phase-handoff-check.py --phase P15 --step green` RESULT PASS on `283c29e` |

## NFR measurement table

| NFR | Status | Value / evidence |
|---|---|---|
| NFR-01 preview latency | Measured | p95 ≤ 242 ms all engines (≤ 300 ms) |
| NFR-02 load time | Measured under load | library 1.64 s, editor 1.28 s p95 at 10 Mbit/s with 100 users (≤ 2 s) |
| NFR-03 PDF / TXT | Measured | PDF ≤ 408 ms, TXT ≤ 212 ms p95 (≤ 5 s / 1 s) |
| NFR-04 WYSIWYG | Measured | rendering gate ≥ 10 fixtures per template, G2 worst page 0.56 % |
| NFR-05 browsers | Partly | three engines + Chrome 157; Safari, Edge, Firefox stable, N-1: manual R-50…R-53 |
| NFR-06 accessibility | Partly | P14 axe and keyboard suites, RS04/L02 by Tab; screen reader manual R-54 |
| NFR-07 Unicode | Measured | J01 Spanish, Ukrainian, Slovak names (P14, Chrome 157) |
| NFR-08 security | Measured / configured | HTTPS redirect, HSTS, CSP in smoke; audit events; scans |
| NFR-09 privacy | Configured | EU-only regions in Bicep and Atlas; go-live evidence R-31 |
| NFR-10 reliability | Configured + drilled | majority writes (P13), restore drill, backup policy as code; effective values R-31 |
| NFR-11 availability | Configured | availability test and alert; first monthly reading R-40 |
| NFR-12 limits | Measured | P07 tests |
| NFR-13 observability | Configured | `client_event` + `pdf-failures` alert |
| NFR-14 determinism | Measured | P12 goldens, rendering gate |

## Limits

Go-live items (R-30…R-41) need the owner's cloud accounts; manual checks (R-50…R-54) need people and devices the operator does not have. The release scripts have never run against Azure: R-39 makes the first deployment a supervised one with explicit checks.
