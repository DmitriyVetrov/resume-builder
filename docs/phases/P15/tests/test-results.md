# P15 Test Results

Environment: Debian 13 (Linux 6.12), host .NET SDK 10.0.301, Node 24, Docker with the digest-pinned images of `infrastructure/images.lock` (now with `DOTNET_SDK` 10.0.302-noble, `ASPNET_RUNTIME` 10.0.15-noble-chiseled and `LOAD_TEST` k6 2.3.0), Azure CLI with Bicep 0.49.2, host Google Chrome 157. Operator session, 2026-11-22. Suites run one at a time.

## Step 4 — red

### What step 4 added

- `backend/tests/ResumeBuilder.Api.Tests/P15AuditTests.cs` (AU01–AU07) and `P15KeyRingTests.cs` (KR01–KR03).
- **One harness edit:** `P13Harness.cs` `P13Host` gains an optional `persistedRing` parameter (default `true`): a `Production` host with no `Accounts:DataProtection:*` setting gets a throwaway key directory. Production will refuse to start without a persisted ring (DD-P15-06), and S05/S06 run in `Production`; no assertion of any P13 test changes (DD-P15-23). KR03 passes `persistedRing: false`.
- `tests/infrastructure/test_azure_iac.py` (IAC00–IAC14: eleven checks over the compiled template, each also run on a mutated template), `test_atlas_policy.py` (ATL01–ATL04), `test_release_policy.py` (IMG01, PL01–PL03), `test_release_docs.py` (DOC01–DOC03, SEC01).
- `frontend/src/features/account/archive.test.ts` A01: the archive's `account-data.json` must be the API's bytes (the stub now answers compact JSON with a version above 2^53). Only the A01 expectation changes from "parses to the payload" to "is the bytes"; the stub's default answer is unchanged for A02–A07.
- `tests/e2e/data-lifecycle.spec.ts` L02 and `tests/e2e/real-stack/reliability-acceptance.spec.ts` RS04: Tab from the "Your data" heading, assert focus, instead of `focus()` on the button (P13 review minor). A strengthening of the test; no product change is needed, so no red state is expected for these two.
- System checks: `scripts/release/lib.sh`, `smoke.sh`, `rehearse.sh` (`image`, `deploy-drill`, `restore-drill`, `load`, `chrome`), `infrastructure/rehearsal/compose.yml` and `ingress.conf` (the stand-in for the Container Apps environment), `tests/load/editor-load.js` (k6), `tests/e2e/load/nfr02-under-load.spec.ts` with `playwright.load.config.ts`, a `chrome` project in `playwright.real.config.ts`.
- `docs/phases/P15/tests/suite.cmd`.

### API tests (AU01–AU07, KR01–KR03)

```
dotnet build backend/tests/ResumeBuilder.Api.Tests                      # exit 0, 0 warnings
dotnet test backend/tests/ResumeBuilder.Api.Tests --no-build --filter "FullyQualifiedName~P15"   # exit 1
Failed: 10, Passed: 0, Total: 10
  AU01 Assert.Single() Failure: The collection was empty
  AU02 Assert.Single() Failure: The collection was empty
  AU03 Assert.Equal() Failure: Expected: 2 Actual: 0
  AU04 Assert.Single() Failure: The collection did not contain any matching items
  AU05 Assert.Single() Failure: The collection did not contain any matching items
  AU06 Assert.Equal() Failure: Collections differ  Expected ["203.0.113.9", "192.0.2.1"]  Actual []
  AU07 Assert.Equal() Failure: Collections differ  Expected ["login", "login", "reauthenticate", …]  Actual []
  KR01 The ring container dp-kr01-… was not created
  KR02 Assert.NotNull() Failure: Value is null          (no XmlEncryptor)
  KR03 Assert.ThrowsAny() Failure: No exception was thrown
```

Every failure is an assertion about the missing behaviour: no `security_audit` event exists, the blob ring setting is ignored, Production starts without a persisted ring.

### Static tests

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_azure_iac.py'      # exit 1, failures=15, errors=0
  ARTIFACT_MISSING infrastructure/azure/main.bicep (IAC00, IAC01-11, every IAC12 subtest), ARTIFACT_MISSING
  infrastructure/azure/main.parameters.example.json (IAC13), BICEP_VERSION not found (IAC14)
python3 -B -m unittest discover -s tests/infrastructure -p 'test_atlas_policy.py'    # exit 1, failures=4
  ARTIFACT_MISSING infrastructure/atlas/cluster.json, backup-schedule.json
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'  # exit 1, failures=6
  'DOTNET_SDK' not found in images.lock; ARTIFACT_MISSING backend/Dockerfile, .github/workflows/deploy.yml,
  scripts/release/deploy.sh, scripts/release/rollback.sh
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_docs.py'    # exit 1, failures=4, 1 passed
  'deployment' not found in the runbook's headings; ARTIFACT_MISSING release-checklist.md, privacy-notice.md,
  security-review.md. The checker's own negative (DOC02 negative) passes.
```

All are `FAIL`s raised by assertions (`ARTIFACT_MISSING` is an `AssertionError` from the helper), none an `ERROR`.

`test_static_policy.py` after adding the three images to `images.lock`: first run failed 3 tests on `K6=…` (the key format allows letters and `_` only); renamed `LOAD_TEST`, then `OK`.

### Frontend (FU01)

```
cd frontend && npx vitest run src/features/account/archive.test.ts    # exit 1
  × A01 … AssertionError: expected '{\n  "exportedAt": "2026-11-12T10:00:…' to be '{"exportedAt":"2026-11-12T10:00:00.00…'
  Tests 1 failed | 6 passed (7)
```

### System checks

```
bash scripts/release/rehearse.sh image          # exit 1: "failed to read dockerfile: open Dockerfile: no such file or directory"
bash scripts/release/rehearse.sh deploy-drill   # exit 1: "cp: cannot stat 'backend/Dockerfile'"
```

The drills stop at the first missing piece of the release: there is no API image recipe. Their own assertions (smoke, rollback data, reconciliation counts, k6 thresholds, NFR-02) run in step 5.

## Step 5 — green

### Implementation summary

- **Backend.** `security_audit` (`SafeLogs.Audit`, category `ResumeBuilder.Api.SecurityAudit`) at the six actions of DD-P15-05; `IAccountUseCases.ResetPasswordAsync` returns the account whose password was reset (`ConfirmPasswordResetAsync` delegates to it). Key ring: `Accounts:DataProtection:BlobContainer` → `PersistKeysToAzureBlobStorage(keys.xml)`, with `KeyVaultKeyId` → `ProtectKeysWithAzureKeyVault` through a user-assigned managed identity; Production with no ring throws at start. Packages `Azure.Extensions.AspNetCore.DataProtection.Blobs` 1.5.5, `…Keys` 1.6.5, `Azure.Identity` 1.21.0 (lock files refreshed). **Defect fixed, DD-P15-27:** an outbox body this replica cannot decrypt decodes as `null` and is deferred like a failed send instead of throwing out of the dispatcher and blocking the queue (OB01 added red first: the dispatcher threw `CryptographicException: The key {…} was not found in the key ring`).
- **API image** `backend/Dockerfile` (SDK 10.0.302-noble build, `aspnet:10.0.15-noble-chiseled-extra` run, `linux-x64` publish, DD-P15-28): 297 MB, app layer 43 MB (926 MB before the RID).
- **IaC** `infrastructure/azure/main.bicep` (+ example parameters), `infrastructure/atlas/{cluster,backup-schedule}.json`; **release scripts** `scripts/release/{bicep,build-images,scan-images,deploy,rollback,smoke,write-parameters,atlas-apply,rehearse}.sh` and `lib.sh`; **workflow** `.github/workflows/deploy.yml`; `security.sh` lints the new workflow and scripts.
- **Frontend.** `apiText` in `shared/api/client.ts`; the archive writes the export's bytes (DD-P15-29).
- **Docs.** Runbook §1–§9 placeholders replaced, §10–§13 added; `release-checklist.md`, `privacy-notice.md`, `sub-processors.md`, `dpia-note.md`; `architecture/security-review.md`.

### Test corrections made at step 5 (none weakens a check)

- `test_release_policy.py` IMG01: the runtime pin pattern follows DD-P15-28 (`-noble-chiseled-extra@`).
- `test_azure_iac.py`: `Microsoft.Insights/metricAlerts` joins the global, metadata-only types; the availability URL check asserts the path and the domain parameter in the compiled `format(...)` instead of a guessed string ending (DD-P15-30). Every mutation self-check still fails its mutated template.
- KR01–KR03 and OB01 moved to the `P13Faults` containers (DD-P15-27): a host on a foreign ring left verification mail in the shared outbox that AU04's dispatcher then met.
- Harness timing only: the image check polls readiness for up to 30 s (MongoReadiness caches 5 s); Mailpit is polled for up to 90 s (the outbox worker sends once a minute); `smoke.sh` checks the API's HSTS only on a non-loopback origin (ASP.NET Core `HstsOptions.ExcludedHosts`; the web image's HSTS is checked everywhere).

### API tests

```
dotnet test backend/tests/ResumeBuilder.Api.Tests --no-build --filter "FullyQualifiedName~P15"
Passed!  - Failed: 0, Passed: 11, Skipped: 0, Total: 11        # AU01–AU07, KR01–KR03, OB01; exit 0
```

### Static tests

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_azure_iac.py'      # Ran 5, OK (IAC12 runs 11 mutation subtests)
python3 -B -m unittest discover -s tests/infrastructure -p 'test_atlas_policy.py'    # Ran 4, OK
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'  # Ran 6, OK
python3 -B -m unittest discover -s tests/infrastructure -p 'test_static_policy.py'   # OK
bash scripts/release/bicep.sh lint infrastructure/azure/main.bicep                    # no output, exit 0
```

### Frontend (FU01)

```
cd frontend && npx vitest run src/features/account/    # Test Files 5 passed, Tests 61 passed; tsc --noEmit and eslint clean
```

### Rehearsal: image (IMG02) and deploy drill (RH01, RH02)

```
bash scripts/release/rehearse.sh image          # exit 0, "IMAGE PASS"; docs/phases/P15/qa-evidence/image-check.txt:
  user=1654, shell=none, readiness without Mongo=503, restore_reconciled ledger_loaded=0 … (exit 0)
bash scripts/release/rehearse.sh deploy-drill   # exit 0, "DEPLOY DRILL PASS"; docs/phases/P15/qa-evidence/deploy-drill.log:
  1. previous (a6c5186, one replica) SMOKE PASS
  2. candidate (two replicas) SMOKE PASS; resume with a photo written (version 2)
  3. rollback.sh release-previous.json → SMOKE PASS; resume, version and photo intact after a fresh login
  4. rollback.sh release-candidate.json → SMOKE PASS; intact
  5. both API replicas stopped → smoke exits non-zero; replicas restarted
```

Earlier attempts and their causes, in order: the API's HSTS on `localhost` (above); no verification mail within 10 s (outbox period); `rehearse.sh` not executable for `rollback.sh` (mode set on every release script).

### Further step-5 findings (in run order)

- **Architecture guard** `ApiLoggingCallsContainOnlyOperationalScalarFields` failed on the audit fields → allow-list extended (DD-P15-31); `dotnet test backend/tests/ResumeBuilder.Architecture.Tests` 14/14.
- **Restore drill fidelity.** The first passing run reported `ledger_loaded=0`: `deletion_ledger` did not exist at T0, so `mongorestore --drop` never dropped it and post-T0 entries survived. The drill now drops the database first (as a point-in-time restore would) and requires `ledger_loaded ≥ 1`. Rerun: `ledger_loaded=3 accounts_erased=1 resumes_purged=1 photos_deleted=1 photo_references_cleared=1`, second run all zero, A erased by the job at +898 s.
- **Load, first attempt** (`k6 exit 99`): every virtual user passed its first iteration and failed afterwards: k6 empties each user's cookie jar between iterations. `noCookiesReset: true`; harness fault, the product answered every request it was sent. The browser measurement of that attempt (p95 1,790 / ~1,400 ms) is not counted, because the load had collapsed into 401s.
- **Image scan, first attempt** (exit 128): OSV-Scanner cannot read the chiseled image's manifests → Trivy, with expiring waivers for 7 base-image CVEs (DD-P15-32).
- **Security job, first attempt** (exit 1): gitleaks on image IDs in the drill logs (allow-list, DD-P15-32); second attempt (exit 1): 140 hits inside the Trivy vulnerability database under `.cache/trivy` → the Trivy cache moved outside the repository.
- **Bench, first attempt** (exit 1): NFR-01 slider p95 in WebKit 368 ms > 300 ms, run right after the load test (host 15-min load average ≈ 9.7; this host also runs 15 containers of other projects). Rerun on a quieter host (load 2.77): every engine within the limits (below). Recorded, not hidden: the slider p95 is sensitive to host load; Chromium's 134.6 ms is above P12's 73.1 ms on the same laptop at another time.
- **Backend job, first attempt** (exit 1): 7 P04 `HostTests` could not start the API as `Production` without a ring → harness gives a key directory (DD-P15-33). `ReadinessSucceedsWhenPinnedMongoResponds` needs `RESUMISER_MONGO_IMAGE`, which only the job sets.

### Full runs (exit codes)

| Run | Command | Exit | Result |
|---|---|---|---|
| Restore drill | `bash scripts/release/rehearse.sh restore-drill` | 0 | `RESTORE DRILL PASS` (`qa-evidence/restore-drill.log`) |
| Load | `bash scripts/release/rehearse.sh load` | 0 | 100 VUs, 10 min plateau, 25,745 requests, `http_req_failed` 0.00 %, checks 25,645/25,645; p95 `listResumes` 21.3 ms, `getResume` 36.3 ms, `replaceResumeDocument` 66.8 ms. NFR-02 under that load, 20 cold samples each at 10 Mbit/s: library p95 **1,683 ms**, editor p95 **1,325 ms** (`load.log`, `k6-summary.json`, `nfr02-under-load.json`) |
| Branded Chrome | `bash scripts/release/rehearse.sh chrome` | 0 | J01 passed in Google Chrome 157.0.8103.78 (`branded-chrome.log`) |
| Image scan | `bash scripts/release/scan-images.sh` | 0 | API: Ubuntu layer 0, .NET packages 0 (7 waived until 2026-12-31); web: Alpine 0 (`scan-images.log`) |
| Security job | `bash scripts/ci/security.sh` | 0 | static policy OK; gitleaks tree and history no leaks; OSV no issues on every lock file; actionlint (both workflows) and shellcheck (CI and release scripts) clean (`security.log`) |
| Bench | `bash scripts/ci/rendering.sh bench` | 0 | below (`bench.log`) |
| Backend job | `bash scripts/ci/local.sh backend` | 0 | Api 444/444, Mcp 132/132, Architecture 14/14, Toolchain 3/3 |
| Frontend job | `bash scripts/ci/local.sh frontend` | 0 | lint, typecheck, unit, build, web image check |
| Integration job | `bash scripts/ci/local.sh integration` | 0 | |
| E2E job | `bash scripts/ci/local.sh e2e` | 0 | fixture suite in three engines (L02 with Tab), rendering gate `RESULT PASS` (G2 worst page 0.156 / 0.388 / 0.560 %), export checks `RESULT PASS` |

Bench (`rendering.sh bench`, quiet-host run):

| Measure | Chromium | Firefox | WebKit | Limit |
|---|---|---|---|---|
| NFR-01 keystroke p95 | 63.6 ms | 84.0 ms | 93.0 ms | 300 ms |
| NFR-01 slider p95 | 134.6 ms | 216.0 ms | 242.0 ms | 300 ms (WebKit and Chromium gate; Firefox recorded, P11) |
| NFR-03 PDF p95, four pages with photo | 252 ms | 345 ms | 408 ms | 5 s |
| NFR-03 TXT p95 | 105 ms | 144 ms | 212 ms | 1 s |
| G3 p95 / G4 PDF p95 | 50 / 81.5 ms | 68 / 129 ms | 128 / 90 ms | — |

RS04 (the real-stack archive test, now reaching the button by Tab) belongs to P14's real-stack suite, which the E2E job does not run; it runs at step 7 against the rehearsal stack.

### Phase suite before step 6

`bash docs/phases/P15/tests/suite.cmd` on `0553915` (later commits change docs only), 2026-11-22 18:29–19:13 UTC: **exit 0**. Every line passed: the five static test files, backend job (Api 444, Mcp 132, Architecture 14, Toolchain 3), frontend job, security job, `scan-images.sh` (`SCAN PASS`), `rehearse.sh image` (`IMAGE PASS`), `deploy-drill` (`DEPLOY DRILL PASS`), `restore-drill` (`RESTORE DRILL PASS`), `load` (`LOAD PASS`). The evidence files under `qa-evidence/` are this run's; its NFR-02 under load is library p95 1,658 ms and editor p95 1,333 ms over 25,746 requests with none failed (the table above quotes the 18:01 run: 1,683 and 1,325 ms).

## Step 6 — fixes

Full review (major, `deploy.sh` skipped rollback after a failed deployment):

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # before the fix: exit 1, Ran 8, failures=2
  PL04 failed deployment: AssertionError: None != ['--images', 'old.azurecr.io/resumiser-api@sha256:…', 'old.azurecr.io/resumiser-web@sha256:…']
  PL04 unreadable release: AssertionError: 'deployment group create' unexpectedly found in 'account set … containerapp show … deployment group create …'
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # after: exit 0, Ran 8, OK
```

Delta 1 (major, a partly running release):

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # before: exit 1, Ran 9, failures=1
  PL04 partly running: AssertionError: 'deployment group create' unexpectedly found in "account set … containerapp list … [?name=='api'] …"
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # after: exit 0, Ran 9, OK
docker run … koalaman/shellcheck … -e SC1091 scripts/release/*.sh                        # exit 0
```

Delta 2 (major, a mixed pair of digests):

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # before: exit 1, Ran 11, failures=2
  PL04 failed deployment: 'deployment group create' not found (the old capture could not read image and tag)
  PL05 rollback release: AssertionError: '' != 'dddddddddddddddddddddddddddddddddddddddd'
  PL04 mixed pair: passed before the fix, but only because the old capture rejected the tab-separated answer; after the
  fix it passes on the release-tag comparison (and PL04 failed-deployment proves a matching pair is accepted).
python3 -B -m unittest discover -s tests/infrastructure -p 'test_azure_iac.py'        # before: exit 1, check_apps: 'api does not carry the release tag (DD-P15-34)'
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # after: exit 0, Ran 11, OK
python3 -B -m unittest discover -s tests/infrastructure -p 'test_azure_iac.py'        # after: exit 0, Ran 5, OK
bash scripts/release/bicep.sh lint infrastructure/azure/main.bicep                     # exit 0, no output
docker run … koalaman/shellcheck … -e SC1091 scripts/release/*.sh                        # exit 0
```

Delta 3 (major, the guard blocked an explicit rollback of a mixed pair), fixed but not re-reviewed (ceiling reached):

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # before: exit 1, Ran 13, failures=2
  PL06 mixed pair: 'deployment group create' not found in "… containerapp list … [?name=='api'] …"
  PL06 record without release: AssertionError: 1 != 2 (a record named "running" was deployed, then smoke failed)
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # after: exit 0, Ran 13, OK
docker run … koalaman/shellcheck … -e SC1091 scripts/release/*.sh                        # exit 0
```

### Step check

`python3 scripts/phase-handoff-check.py --phase P15 --step green` (started on `ac5a24f`, 2026-11-22 19:00–19:57 UTC): **RESULT PASS**, `suite green (14 command(s))`, every command exit 0. The `qa-evidence/` files are this run's (NFR-02 under load: library p95 1640 ms, editor p95 1344 ms). The step-6 fixes after it (`deploy.sh`, `rollback.sh`, the Bicep release tag) are covered by `test_release_policy.py` and `test_azure_iac.py`. The deploy drill calls `rollback.sh`, so it ran again on `a92da21`: `bash scripts/release/rehearse.sh deploy-drill`, exit 0, `DEPLOY DRILL PASS` (rollback and roll-forward through the new `rollback.sh`, data intact; `qa-evidence/deploy-drill.log`).

Delta 4 (owner-authorised, DD-P15-36; one major, three minor, one info), fixed but not re-reviewed:

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # before: exit 1, Ran 20, failures=8
  PL07 explicit rollback (5 states): 1 != 0 (no RELEASE_SMOKE seam: the real smoke ran against no server)
  PL07 first release: 1 != 0 (same)
  PL07 guard, matching tag that is no commit: the deployment ran
  PL07 invalid record, empty repository: 1 != 2 (accepted, then failed later)
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # after: exit 0, Ran 20, OK
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_docs.py'     # exit 0
docker run … koalaman/shellcheck … -e SC1091 scripts/release/*.sh                        # exit 0
bash scripts/release/rehearse.sh deploy-drill                                           # exit 0, DEPLOY DRILL PASS
```

Delta 5 (blocker and majors), owner decision DD-P15-40 (simplify). PL04–PL07 of the removed automatic rollback replaced by `ReleaseFlowTests`:

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # before: exit 1, Ran 12, failures=9
  PL04 'az record-was-pending' not found (no record before the deployment)
  PL05 'bash scripts/release/rollback.sh' not found in the failure output (deployment and smoke)
  PL07 0 != 2 (empty path component, no registry path, local ID outside the rehearsal, --images with a local ID accepted)
  PL08 1 != 0 (no registry bootstrap); PL09 'canary-person' found in stderr (response body logged)
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # after: exit 0, Ran 12, OK
  (PL08 needed the fake registry to stay created after `az acr create`, as Azure's does)
docker run … koalaman/shellcheck … -e SC1091 scripts/release/*.sh                        # exit 0 (after SC2015 rewritten as if)
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_docs.py'     # exit 0
bash scripts/release/rehearse.sh deploy-drill                                           # exit 0, DEPLOY DRILL PASS
```

Delta 6 (nine majors, two minors), owner decision DD-P15-41:

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # before: exit 1, Ran 16, failures=12, errors=2
  (after correcting the strict fake's three-word patterns and making a missing published record an AssertionError)
  PL04 'az record-was-published' not found; PL05 no published record; PL06 'the apps were not touched' not found;
  PL07 0 != 2 (underscore host, local ID, two objects, --images local ID and underscore host); PL08 'deploy.sh --infrastructure'
  and 'cannot read the registry' not found (it created the registry); PL09 no published record; PL10 0 == 0 (success after a
  failed final write); PL11 'canary-issuer' found in the output
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # after: exit 0, Ran 16, OK
python3 -B -m unittest discover -s tests/infrastructure -p 'test_azure_iac.py'        # exit 0 (deployApps condition asserted)
bash scripts/release/bicep.sh lint infrastructure/azure/main.bicep                     # exit 0
docker run … koalaman/shellcheck … -e SC1091 scripts/release/*.sh                        # exit 0
bash scripts/release/rehearse.sh deploy-drill                                           # exit 0, DEPLOY DRILL PASS
```

Delta 7 (five majors, three minors), owner decision DD-P15-42 (fix all, review waived):

```
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # before: exit 1, Ran 16, failures=6
  PL06 'the apps were not touched' not found (unwritable job summary); PL07 0 != 2 for port 65536, port 0, a 64-character
  label and --images without RELEASE_GIT_SHA; PL11 'OAuth issuer' not found (issuer with a trailing newline accepted)
  (the strengthened assertions for findings 1 and 2 passed at once: the code was right, the tests were loose)
python3 -B -m unittest discover -s tests/infrastructure -p 'test_release_policy.py'   # after: exit 0, Ran 16, OK
  (one intermediate failure: the longest valid label and port refused, a regex group index; fixed)
python3 -B -m unittest discover -s tests/infrastructure -p 'test_azure_iac.py'        # before: exit 1, check_email and check_atlas_endpoint
python3 -B -m unittest discover -s tests/infrastructure -p 'test_azure_iac.py'        # after: exit 0, Ran 5, OK
bash scripts/release/bicep.sh lint infrastructure/azure/main.bicep                     # exit 0
docker run … koalaman/shellcheck … -e SC1091 scripts/release/*.sh                        # exit 0
bash scripts/release/rehearse.sh deploy-drill                                           # exit 0, DEPLOY DRILL PASS
```

## Step 7 — acceptance runs

```
python3 scripts/phase-handoff-check.py --phase P15 --step green      # on 283c29e: RESULT PASS, suite green (14 commands)
  NFR-02 under load: library p95 1,639 ms, editor p95 1,276 ms; restore ledger_loaded=3 …; DEPLOY DRILL PASS; SCAN PASS
P14QA_GREP=RS04 bash docs/phases/P14/tests/real-stack.sh chromium firefox webkit -- reliability-acceptance.spec.ts
  # exit 0, RESULT PASS: RS04 passed in chromium (58.6 s), firefox (1.0 m), webkit (1.0 m)
```
