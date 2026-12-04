# Release checklist — v1.0

Release candidate: the commit that merges `phase/P15` into `main` (recorded in `docs/phases/P15/PHASE-STATUS.md`). ADR-057 describes the release mechanics, `docs/operations/runbook.md` the procedures.

**Approval.** The rehearsed items below were approved by the operator at the P15 gate under the owner's delegation (ADR-051 S-5), against the evidence named in each row. Go-live items need the owner's cloud accounts and credentials; no session could perform them (DD-P15-02), and they are open until the owner records their result in this file. Manual items need people, devices or assistive technology the operator does not have (DD-P15-17, DD-P15-18).

Kinds: **rehearsed** — done and evidenced in P15; **go-live** — the owner runs the named command or procedure; **manual** — a person checks by hand.

## Go / no-go

| ID | Item | Kind | Evidence or owner step | Result |
|---|---|---|---|---|
| R-01 | API image: digest-pinned bases, non-root, no shell, health, readiness 503 without Mongo, `reconcile-restore` runs from it | rehearsed | `docs/phases/P15/qa-evidence/image-check.txt`; `tests/infrastructure/test_release_policy.py` | PASS |
| R-02 | Deploy of the release images to the production-shaped stack, smoke after the deploy | rehearsed | `docs/phases/P15/qa-evidence/deploy-drill.log` | PASS |
| R-03 | Rollback to the previous release and forward again by release record; data written by the new release survives both | rehearsed | `docs/phases/P15/qa-evidence/deploy-drill.log` | PASS |
| R-04 | The smoke test fails when the API is down | rehearsed | `docs/phases/P15/qa-evidence/deploy-drill.log` | PASS |
| R-05 | Restore procedure (runbook §2) with the release images: erased account, purged resume and removed photo stay gone; second reconciliation zero | rehearsed | `docs/phases/P15/qa-evidence/restore-drill.log` | PASS |
| R-06 | Load: 100 concurrent editors for 10 minutes, error rate < 1 % | rehearsed | `docs/phases/P15/qa-evidence/load.log`; `docs/phases/P15/qa-evidence/k6-summary.json` | see `docs/phases/P15/qa-report.md` |
| R-07 | NFR-02 under that load: library and editor p95 ≤ 2 s at 10 Mbit/s | rehearsed | `docs/phases/P15/qa-evidence/nfr02-under-load.json` | see qa-report |
| R-08 | NFR-01 and NFR-03 bench | rehearsed | `docs/phases/P15/qa-evidence/bench.log` | see qa-report |
| R-09 | Security job: gitleaks, OSV on every lock file, actionlint on both workflows, shellcheck on CI and release scripts | rehearsed | `docs/phases/P15/qa-evidence/security.log` | see qa-report |
| R-10 | OSV scan of both release images, built fresh | rehearsed | `docs/phases/P15/qa-evidence/scan-images.log` | see qa-report |
| R-11 | Security audit events (T-RE-01) | rehearsed | `backend/tests/ResumeBuilder.Api.Tests/P15AuditTests.cs` | PASS |
| R-12 | Key ring shared by replicas, Key Vault wrap, Production refuses an unpersisted ring; unreadable mail deferred | rehearsed | `backend/tests/ResumeBuilder.Api.Tests/P15KeyRingTests.cs` | PASS |
| R-13 | The Bicep carries the runbook's production settings and alerts | rehearsed | `tests/infrastructure/test_azure_iac.py` | PASS |
| R-14 | The Atlas cluster and backup policy | rehearsed | `tests/infrastructure/test_atlas_policy.py` | PASS |
| R-15 | Deploy workflow: manual, OIDC, protected environment, scripts only | rehearsed | `tests/infrastructure/test_release_policy.py` | PASS |
| R-16 | Every CI job green on the candidate | rehearsed | `docs/phases/P15/tests/test-results.md` | see test-results |
| R-17 | J01 in Google Chrome stable | rehearsed | `docs/phases/P15/qa-evidence/branded-chrome.log` | see qa-report |
| R-18 | Release security review: every threat has a status, none open at blocker or critical | rehearsed | `docs/phases/P15/architecture/security-review.md` | PASS |
| R-19 | Runbook: deployment, rollback, incident response, alerts, N = 4 | rehearsed | `docs/operations/runbook.md` | PASS |
| R-20 | NFR targets measured or scheduled | rehearsed | `docs/phases/P15/qa-report.md` | see qa-report |
| R-30 | Create the resource group in Germany West Central, check the plan, deploy the infrastructure without the apps | go-live | `az group create -n <rg> -l germanywestcentral`, `az deployment group what-if -g <rg> -f infrastructure/azure/main.bicep -p @<params>.json -p deployApps=false`, `bash scripts/release/deploy.sh --infrastructure`; then R-33, R-34, the secrets (runbook §10 step 4), then R-39 | open |
| R-31 | Residency and backup evidence: every resource in an EU region; effective Blob and Atlas backup settings | go-live | runbook §6 commands; `az storage account blob-service-properties show -n <account> -g <rg>`; the schedule `scripts/release/atlas-apply.sh` prints | open |
| R-32 | GitHub: repository, environment `production` with required reviewers, the variables `deploy.yml` reads; Entra app with a federated credential for `repo:<owner>/<repo>:environment:production`, Contributor and Role Based Access Control Administrator on the resource group, AcrPush on the registry | go-live | `.github/workflows/deploy.yml` header; `az ad app federated-credential create` | open |
| R-33 | Atlas after R-30: project, `scripts/release/atlas-apply.sh <project-id>`, the private endpoint service, its ID as `atlasPrivateLinkServiceId`, `deploy.sh --infrastructure` again; a database user and the connection string into Key Vault `mongo-connection` (runbook §10 step 4, `--output none`); then the restore procedure once against a staging copy | go-live | `bash scripts/release/atlas-apply.sh <project-id>`; runbook §10, §2 | open |
| R-34 | DNS and mail after R-30: the domain's records for the managed certificate; ACS domain verification with SPF, DKIM and DMARC (the first release links the domain); the SMTP Entra app and `smtp-password`; `anthropic-api-key` (runbook §10 step 4, `--output none`) | go-live | `az communication email domain show`; runbook §10 | open |
| R-35 | Privacy notice: fill every `[CONTROLLER` field, legal review, publish and link from sign-up and account | go-live | `docs/operations/privacy-notice.md` | deferred (owner, 2026-12-02: demo/beta only, no real users; revisit before any public launch) |
| R-36 | Sign the DPAs of every sub-processor; sign off the DPIA note | go-live | `docs/operations/sub-processors.md`; `docs/operations/dpia-note.md` | deferred (owner, 2026-12-02: demo/beta only, no real users; revisit before any public launch) |
| R-37 | First run of `ci.yml` on GitHub; read the rendering job's bench numbers on the reference runner (DD-P11-15, DD-P12-16) | go-live | `bash scripts/ci/rendering.sh bench` in the rendering job | open |
| R-38 | Lock the ledger's immutability policy after the first deployment | go-live | `az storage container immutability-policy lock --account-name <account> -c deletion-ledger --if-match <etag>` | open |
| R-39 | First release, supervised: run **deploy** on the release commit; before accepting the smoke, check that both apps pulled from ACR, that the serving revision of each is the new one, that the certificate is issued and the public route reaches the new revisions (delta 7 info); keep the release record | go-live | `.github/workflows/deploy.yml`; runbook §10; `az containerapp revision list -n <api|web> -g <rg> -o table` | open |
| R-40 | One month after go-live: NFR-11 availability for the month (target 99.5 %), and the alert thresholds against real counts | go-live | the `availability` web test in Application Insights; runbook §13 | open |
| R-41 | Decide on the residual DD-P15-25 (ledger the deletion request itself, a change to ADR-039 §2) | go-live | `docs/phases/P15/architecture/security-review.md` | open |
| R-50 | Safari, latest two versions (macOS): J01 by hand, including an editor opened from the library and reloaded twice (DD-P14-20) | manual | the steps of `tests/e2e/real-stack/journey.spec.ts` | open |
| R-51 | Microsoft Edge, latest two versions: J01 by hand | manual | `tests/e2e/real-stack/journey.spec.ts` | open |
| R-52 | Firefox stable and N-1: J01 by hand (Playwright drives only its own Firefox build) | manual | `tests/e2e/real-stack/journey.spec.ts` | open |
| R-53 | Chrome N-1: J01 by hand | manual | `tests/e2e/real-stack/journey.spec.ts` | open |
| R-54 | Screen reader: NVDA with Firefox on Windows and VoiceOver with Safari on macOS — sign in, open a resume, move through the section panel, edit an entry, format text in the rich text field, hear "Saving"/"Saved" and the offline notice, export (DD-P14-06) | manual | `tests/e2e/a11y-audit.spec.ts` AT01–AT03 list what each control should announce | open |

## Owner decisions on record (carried from P11 and P12, DD-P15-20)

Under the delegation these defaults are in force; they are listed so the owner sees them before release.

| Decision | Default in force | Consequence |
|---|---|---|
| FR-LAY-09 hyphenation (a Should) | Not delivered (DD-P11-13) | An inserted hyphen would break copying and searching PDF text (FR-PDF-02) |
| Characters no bundled font has (emoji, CJK, most of Latin Extended-B) | Exported as boxes, text kept on copy, named to the user (DD-P12-07) | The preview may show a system glyph there |
| Photo crops under 195 px | Under 200 dpi in the PDF; nothing upscales (DD-P12-12) | FR-PDF-07 not reached for such photos |
| PDF accessibility | Tagged PDF, no PDF/UA validator, no conformance claim (DD-P12-09) | — |
| PDF metadata | Title separator ` — `, Creator "Resumiser" (DD-P12-04) | — |
| Uppercase on copy in T1 and T3 | Kept (DD-P12-20) | Copied section titles are uppercase |
| PT Serif missing glyphs | Fall back to Roboto (DD-P12-22) | — |
| Load figures | Measured on the development laptop (DD-P15-13) | A floor, not a production capacity plan |
