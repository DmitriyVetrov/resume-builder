# P14 Test Results

Environment: Debian 13 (Linux 6.12), .NET SDK 10, Node 24, Docker with the digest-pinned images of `infrastructure/images.lock` (Playwright 1.56.1 image: Chromium, Firefox, WebKit; Mongo 8.0.15 replica set; Azurite; Mailpit; gitleaks 8.28.0). Operator session, 2026-11-22. Suites run one at a time.

E2E command, as in `scripts/ci/e2e.sh` (`$IMG` is the Playwright image):

```bash
npm run build --prefix frontend && node tests/rendering/bundle.mjs
docker run --rm --ipc=host --network host --user "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD:/work" -w /work/tests/e2e "$IMG" npx playwright test [spec …] [--project=…]
```

## Step 4 — red

### What step 4 added

- `tests/e2e/contract-guard.ts` and `tests/e2e/test.ts` (the guarded `test`), `contract-guard.spec.ts` (CG01–CG08). Every spec, fixture and real-stack, now imports `test` from `./test` / `../test` (import line only). Dev dependencies `ajv` 8.20.0, `ajv-formats` 2.1.1, `js-yaml` 4.3.2 (DD-P14-05).
- `screens.ts` (every screen with one contract-shaped fixture API), `responsive.spec.ts` (RV01–RV04), `a11y-audit.spec.ts` (AX01–AX04, KB01–KB03, AT01–AT03), `visual.spec.ts` (VI01). KB03 is a harness negative added at this step beside AX04 and RV04 (a planted trap and a control without a ring).
- `real-stack/journey.spec.ts` (J01); `playwright.real.config.ts` with three engines; `real-stack/proxy.mjs` sends `frontend/nginx.conf`'s security headers.
- `backend/tests/ResumeBuilder.Api.Tests/P14ContractDriftTests.cs` (CD01, CD02).
- `frontend/src/app/api-routes.test.ts` RB01.
- `tests/rendering/shared.mjs` `casesPerTemplate`, and the `NFR-04` check with its negative in `reference.mjs` (RG01).
- `docs/phases/P14/tests/{suite.cmd,real-stack.sh,trace-check.py}`.
- **One existing test edited:** editor E10 (`tests/e2e/editor.spec.ts:181`) looks for the entry field `Role` instead of `Title`: the owner's committed UX (`1d405e3`, `EntriesForm.tsx`) renamed the default label. The focus, fill, move and stored-document assertions are unchanged (DD-P14-02 (2)).

### Contract guard self-test (CG01–CG08), against a stub

The guard's `match` returned `null` and both checks returned `[]` (temporary edit, reverted):

```
npx playwright test contract-guard.spec.ts --project=chromium      # exit 1
  ✓ CG01 (positive)   ✘ CG02 … CG08  — 7 failed, 1 passed
  CG02 expect(received).toBe(expected): match(...)?.id undefined
  CG03 toContain("'version'")   CG04 toMatch(/\/version must be integer/)   CG05 toEqual(['GET /api/v1/nowhere: unknown operation'])
  CG06 toEqual(['getSession: status 418 is not declared'])   CG07 toContain("'title'")   CG08 toMatch(/getSession 200: \/authenticated must be boolean/)
```

With the real guard: `npx playwright test contract-guard.spec.ts` (three engines) — **24 passed**, exit 0. Two harness corrections came first: Ajv cannot compile `discriminator` with `mapping` (left to the `oneOf` beside it), and the guard fixture now depends on `page` so it is torn down before the page closes and every answer body can still be read.

### Fixture suite under the guard (all specs that existed, three engines)

`npx playwright test` — **435 tests: 127 failed, 306 passed, 2 skipped** (15.0 min), exit 1. Failures:

| Class | Count (failing exchanges, deduplicated per test) | Cause |
|---|---|---|
| Guard: `getSession`, `listConnectedApps`, `listResumes`, `getPhotoRendition` answer **500 `text/plain`** | 59 + 27 + 2 + 3 | Calls a spec did not mock went through `vite preview`'s inherited `server.proxy` to `127.0.0.1:5080` (nothing listening): the leak of DD-P14-02 (5). The account specs predate `GET /account/connected-apps` (MCP-01). |
| Guard: `replaceResumeDocument 412` without `currentVersion` and `updatedAt` | 9 | `EditorApi` answers 412 with a bare problem; the contract's `VersionMismatch` carries both. |
| Guard: `exportAccountData 200` without `connectedApps` | 9 | Account-data fixtures predate MCP-01's required field. |
| Guard: `verifyEmail` request token fails `^[A-Za-z0-9_-]{43}$` | 6 | The fixture link carries `synthetic-marker`, not a token of the contract's shape. |
| Guard: `getPhotoRendition 200 image/png`, contract `image/jpeg` | 3 | `EditorApi` serves a PNG rendition by default. |
| Guard: 202/204 with "a body where the contract declares none" | 13 | **Guard defect:** `route.fulfill({ status: 204 })` sets a content type on an empty body, which the guard counted as a body. Fixed in `test.ts` (a body is non-empty bytes). |
| Library **E04** × 3 widths × 3 engines | 9 | `Rename Synthetic resume` is 26 px high (floor 32 at ≥ 1024, 44 below): product, DD-P14-02 (1). |
| Editor **E10** × 3 | 3 | Ran before the locator edit above. |
| Timeouts at 30 s: export E10 (Firefox, WebKit), preview Q11 (Firefox) | 3 | Several full axe analyses per test; the known 26-of-30 s margin (P12) is gone once the guard reads every answer body. |

### New fixture specs (three engines)

`npx playwright test responsive.spec.ts a11y-audit.spec.ts visual.spec.ts contract-guard.spec.ts editor.spec.ts:177` — first run 60 failed, 103 passed, 44 skipped. The skips are by design: AX01, AX02 and VI01 run in Chromium only (DD-P14-07). Harness defects in the new specs, fixed at this step before the evidence below: the trash screen's `h1` is "Resumes"; KB02 must select the row before its move buttons exist; the keyboard sweep compared `outerHTML` prefixes (identical for sibling buttons), took controls inside a closed `<details>` as visible (`content-visibility: hidden` keeps a box, so it now uses `checkVisibility`), and in Firefox focus stays on the last control at the end of the page — the sweep now starts at a sentinel before every control and ends when focus stops moving, so a trap shows as unreached controls (KB03 proves both). A visually hidden native input shows its ring on its label.

Final red for the new specs (`-g "RV01|KB0|AX01 trash|AX02|AT02|AT03"` and KB rerun), the remaining failures — each a product defect or fixture drift:

| Test | Engines | Red reason (assertion) |
|---|---|---|
| RV01 sign-up, login, reset-confirm | 3 | `targets under 44 px`: `Show characters` (the password toggle) is 36 px at 390 and 768 px (DD-UI-16) |
| RV01 library | 3 | `targets under 44 px`: `Rename Synthetic resume` 26 px |
| AX02 | Chromium | `theme menu light: aria-hidden-focus (1) #root`: the open theme menu hides `#root`, which holds focusable controls |
| AT03 | 3 | guard: `replaceResumeDocument 412` without `currentVersion`, `updatedAt` (fixture) |
| AT01, VI01 | per DD | no committed snapshot yet ("A snapshot doesn't exist … writing actual"); baselines are generated after the product fixes and reviewed |
| KB01 (13 screens), KB02, KB03, AX01 (13), AX03, AX04, AT02, RV02–RV04 | 3 | pass: regression pins with no defect to expose |

### Backend

```bash
dotnet build backend/ResumeBuilder.slnx -c Release -warnaserror      # exit 0
dotnet test backend/tests/ResumeBuilder.Api.Tests -c Release --no-build --filter "FullyQualifiedName~P14ContractDriftTests|FullyQualifiedName~P06FixtureTests"   # exit 1
```

**31 tests: 8 failed, 23 passed.** CD01 and CD02 pass: the 35 operations and the routes under `/api/v1` are the same set both ways (CD02 shows the comparison reports both directions). The 8 failures are the known `P06FixtureTests` (403/401 where 204/202 is expected). Cause, read from the code: the harness `Clock` starts at 2026-11-03T12:00Z; login issues a **persistent** cookie (`IsPersistent = true`, `ExpiresUtc = session.ExpiresAt` = clock + 14 days = 2026-11-17, `AccountEndpoints.cs:188`), which `HttpClient`'s cookie container drops as expired on the real date (2026-11-22), so the next request has no session (401) or no matching antiforgery identity (403). This explains why they pass in P06 and fail from 2026-11-17. `P07Clock` already starts at the wall clock.

### Frontend

`npx vitest run src/app/api-routes.test.ts` — **RB01 fails** (`expected vite.config.ts to match /preview: \{[^}]*proxy: \{\}/`), WI-01 and WI-02 pass. Exit 1.

### Security (gitleaks)

`docker run … $GITLEAKS dir /work --config /work/.gitleaks.toml` — exit 1, **1 leak**: rule `generic-api-key`, `backend/tests/ResumeBuilder.Api.Tests/P06FixtureTests.cs:622`, the synthetic sign-up password `synthetic-secret-123` of a test.

### Rendering (RG01)

`node tests/rendering/reference.mjs` — exit 0: `PASS NFR-04 cases per template: T1=12 T2=12 T3=12 T4=14`, `PASS NFR-04-negative a thinned list is caught: T4=1`. A regression pin: the coverage was delivered by P11 and TPL-01.

### Traceability (TR01, TR02)

`python3 -B docs/phases/P14/tests/trace-check.py --self-test` — `SELF-TEST PASS`. `python3 -B docs/phases/P14/tests/trace-check.py` — `Musts 92, traced 92, missing 0`, `RESULT PASS`, exit 0; `traceability-evidence.md` written.

### Real stack: J01 (Chromium)

`P14QA_TMP=… bash docs/phases/P14/tests/real-stack.sh chromium -- journey.spec.ts` — exit 1. Sign-up, the mailed link, the refused wrong password, login, the empty library, creation, header, the four section types, the photo upload and crop, and the four template switches all pass against the real API. It stopped at a spec defect (the accent colours are a `radiogroup`, not a `group`), and the guard reported `uploadPhoto: required request body missing`: **guard defect** — Playwright has no text form of a multipart body, so `postData()` is `null`; the guard now falls back to `postDataBuffer()` and checks the content type only. Both corrected; the rerun is recorded below.

### Red summary

Product defects found: E04/RV01 rename button (26 px), RV01 password toggle (36 px), AX02 theme menu `aria-hidden-focus`. Fixture drift found by the guard: unmocked calls through the preview proxy, the 412 problem, `connectedApps`, the verification token shape, the PNG rendition. Harness defects: `P06FixtureTests` clock, gitleaks allow-list, preview proxy (RB01). Known timeouts: three axe-heavy tests at 30 s.

## Step 5 (green) — progress, 2026-11-22

Commits `ed913b3`, `3e4f5e5`, `f9dcb58`, `256fc8b`. Decisions DD-P14-12 to DD-P14-16.

### Green so far (commands run, exit codes)

| Job | Command | Result |
|---|---|---|
| Backend | `bash scripts/ci/backend.sh` (in `suite.cmd`) | exit 0: Api.Tests 433/433 (the 8 `P06FixtureTests` pass after the clock fix), Mcp 132, Architecture 14, Toolchain 3 |
| E2E fixture suite + rendering | `bash scripts/ci/e2e.sh` (in `suite.cmd`, pinned image) | exit 0: 575 passed, 46 skipped (DD-scoped engine skips), 0 failed; `RESULT PASS reference`, `RESULT PASS export checks`, `RESULT PASS G2` |
| Web image checks P11, P13; contract suite; security | `suite.cmd` lines 4–10 | exit 0 (gitleaks clean with the DD-P14-02 allow-list) **Correction (2026-11-22, later):** the security job did not exit 0 here; the first full `suite.cmd` run stopped in it (gitleaks: the allow-list was not applied with `targetRules`, then OSV, DD-P14-21). See "Full suite" below. |
| Infrastructure policy | `python3 -B -m unittest discover -s tests/infrastructure -p 'test_static_policy.py'` | first run exit 1 (`ajv`, `ajv-formats`, `js-yaml` not in the pinned set) → DD-P14-16 → exit 0 |
| Traceability | `trace-check.py --self-test`; `trace-check.py` | exit 0: `SELF-TEST PASS`; `Musts 92, traced 92, missing 0`, `RESULT PASS` |
| Visual baselines (VI01) | `docker run … $PLAYWRIGHT npx playwright test visual.spec.ts --project=chromium --update-snapshots`, then without | 32 baselines written in the pinned image (host-rendered ones from `3e4f5e5` replaced), rerun 8/8 pass; two inspected by eye |

Product fixes: AX02 (`ThemeSwitch` non-modal), RV01/E04 targets (password toggle 44 px; rename title 33/44 px), RB01 (`preview.proxy: {}`).
Harness fixes: `P06FixtureTests` clock; gitleaks allow-list; guard `checkStatus` for unreadable bodies (CG09) — Chromium had silently skipped aborted unmocked calls; suite-level anonymous session default (off for real stack); fixture mocks brought onto the contract (412 body, `connectedApps`, 43-char token, JPEG rendition, problem bodies on 500, connected apps / library / verify-email in account.spec); RV01 leaves the page before unrouting (race).

### Real stack (`bash docs/phases/P14/tests/real-stack.sh`) — RED, not yet fixed

Run 1: every restart after the first failed ("port 5090 still busy"). **Harness defect fixed** (`256fc8b`): `( cd … && env … nohup dotnet & echo $! )` recorded the subshell PID, so `stop_pid` left dotnet and the proxy running; the "did not bind" check read the whole appended log. Stale QA processes from an earlier run (PIDs 1616214/1616347) were stopped by PID.

Run 2 (all files ran in all engines), exit 1. Open items, in the order to take them:

1. **Firefox, every test, ~1.2 s:** `page.goto: Navigation to "/sign-up" is interrupted by another navigation to "/sign-up"` — the shared real-stack `signIn`/`signUp` helper; probably a redirect race (the alias replace, DD of P06) — inspect the helper, wait for the URL instead of the bare `goto`.
2. **WebKit, every test, 30 s timeout** (export/reliability 4 min, J01 10 min): not yet diagnosed; start with one test and its trace.
3. **Guard on the real API (Chromium):** `getPhotoRendition 200: content type ''` — the API sets `image/jpeg` on 200 and answers 304 to `If-None-Match` (`ResumeEndpoints.cs:114-126`); most likely the browser's revalidated cache entry reported as 200 without the header. Probe before changing the guard. `uploadPhoto: required request body missing` — the step-4 `postDataBuffer()` fallback still misses `setInputFiles` multipart in Chromium; probe. R06 sends off-contract bodies on purpose (the server's refusal is the test) → declare them with `contractGuard.ignore`. A04 mocks `{ status: 503 }` without a problem body → contract body, as for E07.
4. **Stale real-stack expectations since UI-01/TPL-01** (pre-date P14): R01 `status-dot` colour `rgb(15, 106, 91)` vs the tweakcn token (oklch); preview A02 expects 3 template thumbnails, T4 makes 4; R08 one-line deep-equal diff (read it); D01 new tab: `ene 2020 - Actualidad` not found in the second tab's preview (the panel is `useState`, not persisted — check the date text and the tab's load).
5. **J01:** the PDF text check for `Олександра` got scrambled text — check how the spec extracts PDF text (glyph order / ToUnicode) before suspecting the export; the fixture-suite export checks (Node parity) pass.

### Real stack, run 3 (2026-11-22): diagnosis of the open items

`bash docs/phases/P14/tests/real-stack.sh` (all engines, all files) after `256fc8b`, plus single-test reruns with the new `P14QA_GREP` (title filter passed as `-g`).

| Item | Finding | Fix |
|---|---|---|
| 1, 2: Firefox "navigation interrupted", WebKit 30 s timeouts on every test | A probe (`page.goto` with console and navigation logging) showed Firefox's "This address is restricted" page and WebKit's `Not allowed to use restricted network port 4190`: 4190 is a blocked port (ManageSieve) in both; Chromium's pinned build allows it. On another port WebKit then failed sign-up with "Your security check expired": WebKit on Linux keeps no `Secure` cookie from `http://localhost`, so the `__Host-` cookies were dropped. **Harness defect.** | DD-P14-17: `https://localhost:4180`, a throwaway certificate per run, `proxy.mjs` TLS when given a key and certificate |
| 3: `uploadPhoto: required request body missing` (R04, J01) | Chromium hands over no bytes for a `setInputFiles` multipart body either. **Guard defect.** | DD-P14-19: a `multipart/` content type (which carries the boundary the browser wrote) counts as a body |
| 3: R06 | The guard rightly reports the over-limit run R06 sends on purpose | `contractGuard.ignore` for that one path, with the reason (DD-P14-19) |
| 3: export A04 | The 503 mock had no body; the contract declares a problem | the contract's `service_unavailable` problem |
| 3: `getPhotoRendition 200: content type ''` | not reproduced in run 3 (three engines); watched in the later runs | — |
| 4: R01 status dot | `rgb(15, 106, 91)` predates UI-01 | compared with the page's resolved `--color-ok` (DD-P14-18) |
| 4: preview A02 | 3 thumbnails predates TPL-01 | 4, as the fixture Y01 (DD-P14-18) |
| 4: **R08** `['Chess', 'Go']` | **Product defect.** The compact toolbar of a focused list item is shown by `:focus-within` and sits above the row actions; pressing "Move up" moves focus, the toolbar closes, the button moves up before the release, and the click is lost. Any control under a focused item (Delete, Add item) loses a click the same way. Fixture red: new **E19** failed in all three engines (`expect.poll(shown)`: order unchanged). With the toolbar fix E19 then found a **second product defect**: an item editor kept the `aria-label` it was created with, so after a move "Item 4" named the third row. | `RichTextField`: the compact toolbar stays open until the press that took focus away has released and clicked (`useFocusWithin`), and the engine's attributes follow the label (`setProps`). E19 and editor.spec 19/19 pass in Chromium, Firefox and WebKit; vitest 671/671 |
| 4: design D01 `ene 2020 - Actualidad` in a new tab | The page snapshot shows no entries section in the preview: D01 seeds the entries section whose `labels` is null, meaning Experience, but since `1d405e3` the blank Experience has default labels (`Role`, …), so nothing was seeded and empty sections are not painted. **Spec drift after an owner change.** | seeded by the section title (DD-P14-18); D01 passes in Chromium and Firefox |
| 5: J01 PDF text | **Harness defect:** one ToUnicode map for all subset fonts (glyph codes repeat per subset), and ligature destinations (`<0066 0069>`) were skipped, shifting every later code. After the per-font rewrite the text reads `ОЛЕКСАНДРА ҐУДЗЬ-ЇЖАКЕВИЧ`: the template sets the header in capitals | per-font reader, checked against `pdftotext` on the 58 rendering-gate PDFs (equal word sets but for `pdftotext`'s own de-hyphenation); names compared without case |
| R07 (Firefox, WebKit) | CDP is Chromium-only | 640 × 450 viewport outside Chromium (DD-P14-18) |
| preview A06 (Firefox, WebKit) | CDP network emulation is Chromium-only | named skip outside Chromium (DD-P14-03, DD-P14-18) |
| export A01 (Firefox) | `grantPermissions: Unknown permission: clipboard-read` | Chromium reads the clipboard back; elsewhere the text passed to the real `writeText` is recorded (DD-P14-18) |
| preview A01 (Firefox) | the name in the preview of a four-page resume had not changed 5 s after `fill` (run 3, while the host also ran fixture probes) | not reproduced in runs 4 and 5 (15.4 s for the three templates); watched in the full run |

| J01 (all engines) after the PDF fix | Two spec defects past the PDF step, which no engine had reached: log-out shows the "Local data on this device" dialog (the library painted thumbnails, T-ID-06), and account deletion has two steps (password, then the request) | J01 takes "Remove and log out" and checks the last-section keys are gone; it confirms the password, then deletes. J01 passes in Chromium, Firefox and WebKit (run 5) |
| D01 (WebKit) `page.reload: Page crashed` | An internal assertion of the pinned WebKit build (`std::optional … Assertion 'this->_M_is_engaged()' failed`, from `P14QA_DEBUG=pw:browser`). Bisected with throwaway real-stack specs: editor opened by a library click + two reloads crashes; a direct load (3 reloads), editor → library → Back (2), a full navigation from the library (2) do not; `scrollRestoration = 'manual'` and clearing the entry's state do not help; plain pages with inputs, `contenteditable`, `beforeunload` and `pushState` do not reproduce it | DD-P14-20: in WebKit D01 navigates to its own URL for its second load; P15 checks real Safari |

Runs 4 and 5 (targeted, `P14QA_GREP`, three engines, after `c377569`): R08, preview A01 and A04, export A01 and A04 pass in all three; D01 and J01 pass in Chromium, Firefox and (J01) WebKit.

### Full suite, run 1 (`suite.cmd`, after `3fcbf13`) — exit 1 in the security job

Backend exit 0 (Api.Tests 433/433, Mcp 132, Architecture 14, Toolchain 3); frontend vitest 671/671; fixture E2E 578 passed, 46 skipped (DD-scoped engine skips), 0 failed; `RESULT PASS reference`, `RESULT PASS export checks`, rendering gate 24 passed, `RESULT PASS G2`; web image checks and contract suite exit 0. **Security: exit 1**, `leaks found: 1` (the P06 fixture password): gitleaks 8.28.0 did not apply the allow-list entry while it named `targetRules`; without it (path AND value) both the tree and the history scans are clean. Behind it, OSV failed on the expired DD-P03-22 waivers and on the empty Domain lock file: fixed on `main` (DD-P14-21), merged. `bash scripts/ci/security.sh` on the branch afterwards: **exit 0**.

Outside every CI job and outside P14's scope, recorded as found: `tests/infrastructure/test_scripts.py` `test_job_scripts_propagate_failure (job='e2e')` times out at 60 s on `main` as well (no CI job runs `test_scripts.py`; CI runs `test_static_policy.py` and `smoke_*`).

### Full suite, run 2 (`suite.cmd`, after `e6f7d1c`) — every job green but WebKit D01

`P14QA_TMP=… bash docs/phases/P14/tests/suite.cmd` — exit 1, one test:

| Job | Result |
|---|---|
| Backend (`scripts/ci/backend.sh`) | exit 0: Api.Tests 433/433, Mcp 132/132, Architecture 14/14, Toolchain 3/3 |
| Frontend (in `e2e.sh`) | vitest 69 files, 671/671 |
| Fixture E2E, three engines (`e2e.sh`) | **578 passed, 46 skipped, 0 failed** (skips: AX01, AX02, VI01 Chromium-only by DD-P14-07, and the pre-existing per-engine skips) |
| Rendering gate | `RESULT PASS reference` (incl. NFR-04 counts and its negative), `RESULT PASS export checks`, gate 24 passed, `RESULT PASS G2` |
| Web image checks P11, P13 | exit 0 |
| Contract suite | `ℹ pass 67`, `ℹ fail 0`; ContractReader OK |
| Security | gitleaks tree and history: `no leaks found`; OSV: `No issues found` on every lock file; actionlint, shellcheck clean |
| Infrastructure policy | OK |
| Traceability | `SELF-TEST PASS`; `Musts 92, traced 92, missing 0`, `RESULT PASS` |
| Real stack, Chromium | design 5, editor 10, export 7, journey 1, preview 6, reliability 4 — all passed |
| Real stack, Firefox | the same files, all passed; preview A06 skipped (DD-P14-03) |
| Real stack, WebKit | all passed but **D01**: `page.goto: Page crashed` — the DD-P14-20 assertion also fires on a navigation of the same page |

D01 then does its WebKit second load in a fresh page of the same context (DD-P14-20). `P14QA_GREP=D01 real-stack.sh -- design-acceptance.spec.ts`: D01 passed in Chromium, Firefox and WebKit; `real-stack.sh -- design-acceptance.spec.ts`: 5/5 in each engine, `RESULT PASS`. The gate re-runs `suite.cmd` end to end (DD-P14-10).

## Step 6 — external review and after

Full review FAIL (two majors: RV02 did not click Export PDF on a phone; AX02 lacked 390 px and the photo and data-export dialogs) → fixed (`c6a80ce`): RV02 passes in Chromium, Firefox and WebKit, AX02 in Chromium (31.2 s). Delta 1: PASS. See `review/code-review.md`.

`python3 scripts/phase-handoff-check.py --phase P14 --step green` (at `c1be387`) — **exit 1**: `PHASE_SCOPE tests/infrastructure/test_static_policy.py` (DD-P14-16 had extended the scope in `decisions.md` but not in the plan's Allowed paths: fixed in the plan), and `SUITE_RED 2 of 13`: `bash scripts/ci/e2e.sh` and `bash docs/phases/P14/tests/real-stack.sh` exit 1, last line "npm notice" only. Every other command exit 0. Not reproduced: `bash scripts/ci/e2e.sh` right after, exit 0 (578 passed, 46 skipped); full `suite.cmd` (run 3), **exit 0**: backend 433/132/14/3, vitest 671, fixture E2E 578 passed 0 failed, rendering PASS, web image checks, contract 67/67, security clean, policy OK, traceability 92/92, real stack Chromium 33, Firefox 32 + 1 skip, WebKit 32 + 1 skip, `RESULT PASS`. Likely cause and handling: DD-P14-22 (60 s for export E10, preview Q11, T4 E-03, 9/9 passed in three engines; full logs of both long jobs kept by `suite.cmd`).

## Step 8 — gate

`P14QA_TMP=… python3 scripts/phase-handoff-check.py --phase P14 --gate` at `b0cdade` — **exit 0, `RESULT PASS`**: phase scope (97 files since `main`), `check-blueprint` exit 0, suite green (13 of 13 commands), 8 artifacts present, review verdict PASS, QA verdict PASS. From the kept logs: vitest 671/671; fixture E2E **578 passed, 46 skipped, 0 failed** in Chromium, Firefox and WebKit; `RESULT PASS reference`, `RESULT PASS export checks`, rendering gate 24 passed, `RESULT PASS G2`; real stack Chromium 33 passed, Firefox 32 passed + 1 skipped, WebKit 32 passed + 1 skipped, `RESULT PASS`; backend 433/132/14/3; security clean; traceability 92/92. The DD-P14-22 failure did not recur.
