# P15 Test Plan

Maps every criterion of [acceptance-criteria.md](../acceptance-criteria.md) to executable checks. Levels: **static** (Python `unittest` over files and the compiled Bicep), **API** (xUnit with `WebApplicationFactory` on Testcontainers Mongo and Azurite, the P13 harness), **container** (the built image), **system** (the rehearsal stack, DD-P15-14), **E2E** (Playwright). Red means an assertion about missing behaviour, never a harness error.

## Matrix

| ID | Level | Check | Positive / negative | AC |
|---|---|---|---|---|
| IMG01 | static | `backend/Dockerfile` exists; every `FROM` is `image@sha256:` and equals `images.lock` (`DOTNET_SDK`, `ASPNET_RUNTIME`); the final stage sets a non-root `USER`; `--locked-mode` restore; no `ENV`/`ARG` with a secret-looking name or value; `.dockerignore` excludes `bin/`, `obj/`, `tests/` | mutation self-check: a tagless `FROM`, `USER root` or `ENV ...PASSWORD=` makes the policy function report it | 01 |
| IMG02 | container | `rehearse.sh image`: build with `--pull --no-cache`; `docker run` the image: `id -u` is not 0 (from `docker inspect` `.Config.User` = 1654), `docker run --entrypoint sh` fails (no shell), `/api/v1/health/live` 200 and `/ready` 200 against the stack's Mongo, `docker run <image> reconcile-restore` exit 0 with a `restore_reconciled` line | the readiness probe answers 503 with Mongo stopped | 01 |
| AU01 | API | Login success writes `security_audit login success <accountId> <traceId> <ip> <at>` | — | 02 |
| AU02 | API | Login with a wrong password writes `login failure -`; a login refused by validation or by the back-off (429) writes none | negative | 02 |
| AU03 | API | Re-authentication success and failure (403) each write one event with the account ID | — | 02 |
| AU04 | API | Password change (204) writes `password_change success`; password-reset confirmation (204) writes `password_reset success <accountId>`; an invalid reset token (400) writes none | negative | 02 |
| AU05 | API | Deletion request (202) writes `account_deletion_request success`; data export (200) writes `data_export success`; an export refused for missing re-authentication (401) writes none | negative | 02 |
| AU06 | API | Through a trusted proxy (`ReverseProxy:TrustedNetworks:0`), `ClientIp` is the forwarded address; from an untrusted peer, a forged `X-Forwarded-For` is ignored | negative | 02 |
| AU07 | API | Production log filters (`productionLogging: true`): every AU event reaches the capture; a canary e-mail, password, new password and reset token appear in no field, message or exception of any entry | negative (canaries) | 02 |
| KR01 | API | Two hosts with `Accounts:DataProtection:BlobContainer` on the same Azurite account: `keys.xml` is in that container; a login on host A gives a cookie and CSRF token that host B accepts for `GET /session` (authenticated) and a CSRF-checked `POST /auth/logout` (204) | a host with its own empty container rejects the cookie (anonymous session) | 03 |
| KR02 | API | With `KeyVaultKeyId` and `BlobContainer` set, `KeyManagementOptions.XmlEncryptor` is the Azure Key Vault encryptor (no call to Key Vault is made at startup) | without the setting it is not | 03 |
| KR03 | API | `Production` with neither `KeyDirectory` nor `BlobContainer`: building the host throws with a message naming both settings | `Testing` without either still starts | 03 |
| IAC00 | static | `scripts/release/bicep.sh build` compiles `main.bicep` with no warning; `bicep.sh lint` prints nothing | — | 04 |
| IAC01–IAC16 | static | On the compiled ARM JSON (`test_azure_iac.py`): location parameter allows only `germanywestcentral` and every resource uses it (except `global` resources: action group, App Insights web test is regional); storage GRS, versioning, soft delete 30, container soft delete 30, PITR 29, containers and the ledger's immutability (35 days, protected append) and lifecycle (35 days); Log Analytics 30 days; ACR region; Key Vault RBAC, purge protection, the ring key; managed identity with Key Vault crypto and secrets roles; both apps `allowInsecure: false`, replicas 2–4, probes on `/api/v1/health/live` and `/ready`; route config prefixes; API env (`ASPNETCORE_ENVIRONMENT`, `ReverseProxy__TrustedNetworks__0`, `Accounts__PublicBaseUrl`, the three ring settings) and secrets by `keyVaultUrl` only; ACS Email `dataLocation` Europe; alert rules (names, queries containing the event names, thresholds, windows); availability test on `/api/v1/health/ready` from EU locations only; Atlas private endpoint; no secret value in the template or `main.parameters.example.json` | each test also runs on a mutated copy of the compiled template (setting removed or changed) and must fail there | 04 |
| ATL01–ATL04 | static | `test_atlas_policy.py`: provider `AZURE`, region `GERMANY_WEST_CENTRAL`, `backupEnabled` true and `pitEnabled` true; restore window 7 days; daily policy item retained 30 days, no weekly/monthly/yearly item; copy settings only `GERMANY_NORTH` | mutated copies fail | 05 |
| PL01 | static | `deploy.yml`: `on` is only `workflow_dispatch`; `permissions` `id-token: write` and `contents: read`; `environment: production`; every `run` step calls a `scripts/release/` script; every `uses` is pinned by a 40-hex SHA; no `secrets.` except `GITHUB_TOKEN` | mutated workflow fails | 06 |
| PL02 | script | `deploy.sh` without `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `RESOURCE_GROUP`, `ACR_NAME` or `PUBLIC_ORIGIN` exits 2 naming the variable, before any `az` or `docker` call (PATH stubs record calls) | — | 06 |
| PL03 | script | `rollback.sh` with a record missing `apiImage` or `webImage`, or a tag instead of a digest, exits 2; a valid record calls the deploy step with exactly those digests (stubbed) | — | 06 |
| PL04 | static | actionlint on `ci.yml` and `deploy.yml`, shellcheck on `scripts/ci/*.sh` and `scripts/release/*.sh` (inside `security.sh`) | — | 06, 11 |
| RH01 | system | `rehearse.sh deploy-drill`: previous release (built from the merge base) up → `smoke.sh` PASS; candidate over it → PASS; data step (sign-up, verify by Mailpit, resume with photo, PDF-free API checks); rollback → PASS, data readable, fresh login works; forward → PASS | — | 07 |
| RH02 | system | `smoke.sh` against the stack with both API replicas stopped exits non-zero | negative | 07 |
| RH03 | system | `rehearse.sh restore-drill`: runbook §2 steps with the images; erased account, trash-purged resume and removed photo stay gone after restore + reconcile; counts > 0; second run all zero | — | 08 |
| LD01 | system | `rehearse.sh load`: seed, k6 100 VUs × 10 min (thresholds: `http_req_failed` < 1 %), with `nfr02-under-load.spec.ts` (Chromium, 10 Mbit/s, ≥ 20 samples each) running during the plateau; k6 summary JSON and the NFR-02 JSON kept as evidence | k6 thresholds fail the run | 09 |
| BN01 | system | `bash scripts/ci/rendering.sh bench` | its own thresholds | 10 |
| SC01 | static | `bash scripts/ci/security.sh` | — | 11 |
| SC02 | container | `scripts/release/scan-images.sh <api> <web>`: `docker save` each, `osv-scanner scan image --archive` | a finding without waiver fails | 11 |
| DOC01 | static | `test_release_docs.py`: runbook has sections Deployment, Rollback, Incident response (with "72 hours"), Alerts (every DD-P15-11 rule name), replica count; the checklist's every rehearsed row names an evidence path that exists in the repository; every go-live row names an owner command; privacy notice names 30 days (trash, backups, logs), 24 hours, Anthropic, United States, every sub-processor in `sub-processors.md`, and a `[CONTROLLER` placeholder | a missing evidence file fails | 12, 14 |
| SEC01 | review | `architecture/security-review.md`: every threat ID of the P01 register appears with a status; no `Open` blocker/critical (checked by DOC01 against the P01 register's IDs) | — | 13 |
| BR01 | E2E | J01 (`real-stack/journey.spec.ts`) with project `chrome` (`channel: 'chrome'`) on the host against the rehearsal stack | — | 15 |
| FU01 | unit | `archive.test.ts` A01: the archive's `account-data.json` bytes equal the response body bytes, including an integer above 2^53 | red today (re-serialised) | 16 |
| FU02 | E2E | L02 reaches the archive button by Tab from the "Your data" heading and asserts focus | — | 16 |
| FU03 | E2E | RS04 likewise on the real stack | — | 16 |
| REG01 | all | `bash scripts/ci/local.sh backend`, `frontend`, `e2e`, `integration`, `security`, each exit 0 | — | 17 |

## Commands

```bash
python3 -B -m unittest discover -s tests/infrastructure -p 'test_azure_iac.py' -v
python3 -B -m unittest discover -s tests/infrastructure -p 'test_atlas_policy.py' -v
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py' -v
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_docs.py' -v
dotnet test backend/tests/ResumeBuilder.Api.Tests --filter "FullyQualifiedName~P15"
npm test --prefix frontend -- src/features/account/archive.test.ts
bash scripts/release/rehearse.sh image|deploy-drill|restore-drill|load
bash scripts/release/scan-images.sh
bash scripts/ci/rendering.sh bench
bash scripts/ci/security.sh
bash scripts/ci/local.sh backend|frontend|e2e|integration
```

`docs/phases/P15/tests/suite.cmd` runs the static tests, the P15 API tests, the archive unit test, the security job, the image scan and the rehearsal drills (image, deploy, restore, load). REG01 and BN01 run once at step 5 and are recorded with their exit codes; the gate's suite does not repeat the 1.5-hour full job set.

## Fixtures and data

- API tests reuse `P07Containers` (Mongo replica set and Azurite) and `P13Host`; KR01 adds a second host on the same containers.
- The rehearsal seeds through the public API only (sign-up, login, create), never by writing to Mongo, so the drill exercises the same paths as users.
- The load test's resume body is `tests/fixtures/` four-page fixture already used by A06.
- No real personal data anywhere; addresses are `@example.invalid`.

## Risks to the plan

- The image scan can find a base-image CVE with no fix; the response is a waiver with expiry, recorded as a decision, not a skip.
- k6 and Chromium share the laptop: CPU is recorded with the numbers.
