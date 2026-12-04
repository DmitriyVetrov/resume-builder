# P14 Test Plan

Each acceptance criterion maps to executable checks before any implementation. Levels: backend integration (xUnit v3, `WebApplicationFactory`, Testcontainers, ADR-041), frontend unit (Vitest), fixture E2E (Playwright in the pinned image, three browsers, mocked API on `vite preview` under the CSP), real-stack E2E (three browsers, `docs/phases/P14/tests/real-stack.sh`), rendering gate (`scripts/ci/rendering.sh`), and phase scripts (Python, stdlib).

## Acceptance map

| AC | Positive | Negative | Level |
|---|---|---|---|
| AC-P14-01 | every CI job; library E04, editor E10, the 8 `P06FixtureTests`; RB01 | RB01 (an unrouted preview call is not proxied); E04's 32/44 px floors unchanged | all jobs |
| AC-P14-02 | CD01 | CD02 (an extra route and a missing operation are both reported) | backend |
| AC-P14-03 | CG01–CG02, every spec under the guard | CG03–CG08 | E2E self-test, all E2E |
| AC-P14-04 | the real-stack suite × 3 engines; the fixture suite × 3 | named engine skips only | real-stack, E2E |
| AC-P14-05 | J01 × 3 engines | J01 (wrong password refused; deleted account refused) | real-stack |
| AC-P14-06 | RV01–RV03 | RV01 (overflow and target-size checks fail on a planted wide element, RV04) | E2E × 3 |
| AC-P14-07 | AX01–AX03, KB01–KB02 | AX04 (planted unnamed button is reported) | E2E |
| AC-P14-08 | AT01–AT03 × 3 | AT02 (status region is polite, not assertive) | E2E |
| AC-P14-09 | VI01, `no-raw-colors.test.ts` | the comparison itself (a changed pixel ratio fails) | E2E (Chromium) |
| AC-P14-10 | RG01 | RG01 (fails under 10 per template) | rendering gate |
| AC-P14-11 | TR01 | TR02 (a Must with no passed criterion fails) | phase script |
| AC-P14-12 | review of `git diff main...HEAD --stat` at step 7 | — | review |

## New and changed tests

### Regression baseline (AC-P14-01)

- **E04** (`library.spec.ts`, unchanged): at 1280 px every button in `main` is ≥ 32 px high, at 390 and 640 px ≥ 44 px. Red today on the rename title button (26 px).
- **E10** (`editor.spec.ts`): the locator for the first entry field follows the label of the owner's committed UX (`1d405e3`); the focus, fill and reorder assertions are unchanged. Red today on the missing "Title" field.
- **`P06FixtureTests`** (unchanged assertions): red today, 8 of 29. Red proof of the cause: a diagnostic run records the `Set-Cookie` expiry the harness receives against the real time.
- **RB01** (`frontend/src/app/api-routes.test.ts`, new case): `vite.config.ts` sets `preview.proxy` to an empty object, so `vite preview` forwards nothing; `server.proxy` still forwards the OAuth, MCP and `/api/v1` routes (WI-01 unchanged).
- **Security job**: gitleaks `dir` and `git` over the tree report nothing; red today on `P06FixtureTests.cs`.

### Backend: `backend/tests/ResumeBuilder.Api.Tests/P14ContractDriftTests.cs` (AC-P14-02)

- **CD01** Build the real API host (the P07 harness host, Testcontainers Mongo and Azurite). Collect every `RouteEndpoint` whose pattern starts with `api/v1/` with its HTTP methods; normalise route parameters (`{resumeId:guid}` → `{}`); read every operation from `contracts/openapi/openapi.yaml` (server `/api/v1`), normalise its template the same way. The two sets of `METHOD /path` are equal; the message lists the difference both ways.
- **CD02** The comparison function, given the real sets plus a planted extra route, and minus one operation, reports both.

### E2E: `tests/e2e/contract-guard.ts`, `tests/e2e/test.ts`, `tests/e2e/contract-guard.spec.ts` (AC-P14-03)

The guard is pure functions over the contract: `matchOperation(method, path)`, `checkRequest(op, contentType, body)`, `checkResponse(op, status, contentType, body)`. `test.ts` adds an automatic fixture that attaches `page.on('request'/'response')` for `/api/v1/` URLs, collects violations and fails at teardown with all of them.

- **CG01** A real contract example answer (`getResume` 200) passes.
- **CG02** `GET /api/v1/resumes/{id}`, `PUT …/document`, `POST /client-events` match their operation IDs; a query string does not affect matching.
- **CG03** A `getResume` 200 answer without `version` is a violation naming the field.
- **CG04** A string where an integer is required is a violation.
- **CG05** `GET /api/v1/nowhere` is "unknown operation".
- **CG06** A status the operation does not declare and that has no `default` is "undeclared status".
- **CG07** A `PUT …/document` request body missing `title` is a request violation.
- **CG08** In a browser: a page whose route answers `/api/v1/session` with `{ "authenticated": "yes" }` makes the guard record a violation (checked through the guard's collector, not by failing this test).

Every existing spec moves to `import { test, expect } from './test'` (and `../test` in `real-stack/`). Mismatches the guard finds in hand-written fixtures are fixed in the fixture to the contract; each class is listed in `test-results.md`.

### E2E: `tests/e2e/screens.ts` (shared), `responsive.spec.ts`, `a11y-audit.spec.ts`, `visual.spec.ts`

`screens.ts` holds the route table: landing `/`, sign-up, login, verify e-mail, reset password and its confirm step, library `/resumes`, trash, import, MCP consent `/oauth/consent` (with a valid synthetic request), editor `/resumes/{id}/edit`, account, not found. One fixture API (built on `EditorApi` plus the account answers already used by `account.spec.ts`) serves them all, signed in or out as each screen needs.

- **RV01** (AC-P14-06) Every screen × 390, 768, 1024, 1280: `scrollWidth ≤ clientWidth` on the document; the primary navigation links are visible or reachable through the header; below 1024 every visible button in `main` is ≥ 44 px high.
- **RV02** Editor at 390 and 768: the tabs Sections / Edit / Preview / Design exist and switch; title, save status, Undo, Redo, Export PDF and Export TXT are reachable (visible or in an overflow menu) and Export TXT produces a download.
- **RV03** Editor at 1280: section panel, editing panel and preview visible side by side (FR-EDT-01).
- **RV04** The overflow helper fails on a page with a planted 2000 px element (harness negative).
- **AX01** (AC-P14-07) Every screen × light and dark × 1280 and 390, Chromium: axe with tags `wcag2a, wcag2aa, wcag21a, wcag21aa` reports no violation.
- **AX02** The dialogs: library create and delete, account re-authentication, editor version history, photo, export menu, theme menu — open, axe clean, Escape returns focus to the opener.
- **AX03** Library, editor and account in Firefox and WebKit, light and dark, 1280: axe clean.
- **AX04** A planted `<button></button>` in the page is reported as `button-name` by the same helper.
- **KB01** Every screen: pressing Tab up to N times (N = number of focusable elements + 5) visits every enabled visible control at least once, each focused element has a visible indicator (non-zero outline or box-shadow width), and focus never stays on one element for two presses (no trap; the rich text field's Tab moves out).
- **KB02** Editor: a section moves with its Move up/down buttons from the keyboard and the order in the panel and the preview follows; a layout slider changes with arrow keys and the preview follows.
- **AT01** (AC-P14-08) Aria snapshots of the editor top bar, section panel, an entry form, the rich text toolbar and the preview controls, three engines, committed as inline `toMatchAriaSnapshot` strings.
- **AT02** The editor's announcer (`data-testid="announcer"`) is `role="status"` with `aria-live="polite"`, and going offline during an edit announces "Offline, changes kept locally". Corrected at step 4: P08's design announces offline and failure states only, never each Saving/Saved, so a screen reader is not interrupted on every keystroke (`session.ts` `announceStatus`); the visible status text is pinned by AT01.
- **AT03** A 412 shows the conflict notice as `role="alert"`.
- **VI01** (AC-P14-09) Chromium: landing, sign-up, login, library, trash, import, editor and account × light and dark × 1280 and 390 with `toHaveScreenshot({ maxDiffPixelRatio: 0.005, animations: 'disabled' })`; baselines committed under `visual.spec.ts-snapshots/`.

### Real stack: `tests/e2e/real-stack/journey.spec.ts` and the three-engine run (AC-P14-04, AC-P14-05)

- **J01** One test, one fresh user, in order: sign-up; the verification link from Mailpit; the library's empty state; create; header with `Iñaki Núñez-Gómez`, `Олександра Ґудзь-Їжакевич`, `Ľubomír Šťastný` across full name and headline, an e-mail and a phone; one section each of the types text, entries, list and inline; a photo upload; template change to each of T1–T4, an accent colour, a font size step; the preview's page count; Export PDF — its text (pdf.js in the page) holds the three names, its page count equals the preview's; Export TXT — UTF-8 without BOM, holds the names; back to the library: rename, duplicate, move to trash, restore; Account → Download your data (re-authenticate) → a ZIP is downloaded; sign out; a wrong password is refused with `invalid_credentials`; sign in; delete the account with re-authentication; login is refused afterwards.
- `playwright.real.config.ts` gets `firefox` and `webkit` projects. Every existing real-stack test runs on each; a test that needs a Chromium-only API is skipped on the others by `test.skip(browserName !== 'chromium', '<reason>')`, and the reason is listed in `test-results.md`.
- `real-stack.sh`: for each engine: stack up (fresh Compose project) → for each spec file: restart the API, run `npx playwright test -c playwright.real.config.ts --project=<engine> <file>` in the pinned image → stack down. Exit non-zero on any failure, after bringing the stack down.

### Rendering (AC-P14-10)

- **RG01** `tests/rendering/shared.mjs` exports the case list; the gate prints `cases per template: T1=n …` and fails when any template has fewer than 10.

### Phase script: `docs/phases/P14/tests/trace-check.py` (AC-P14-11)

- **TR01** Runs over the repository and exits 0; writes `traceability-evidence.md`.
- **TR02** `--self-test`: with an injected Must that no criterion cites, it exits 1 and names it.

## Commands

| Check | Command |
|---|---|
| Backend job | `bash scripts/ci/backend.sh` |
| Frontend job | `bash scripts/ci/frontend.sh` |
| E2E job (fixture suite × 3, rendering gate) | `bash scripts/ci/e2e.sh` |
| Contract job | `npm ci --prefix tests/contract && npm test --prefix tests/contract`; `dotnet run tests/contract/dotnet/ContractReader.cs -- contracts/openapi/openapi.yaml` |
| Security job | `bash scripts/ci/security.sh` |
| Infrastructure policy | `python3 -B -m unittest discover -s tests/infrastructure -p 'test_static_policy.py'` |
| Real stack × 3 | `bash docs/phases/P14/tests/real-stack.sh` |
| Traceability | `python3 -B docs/phases/P14/tests/trace-check.py` |
| Narrow E2E | `docker run … $(image PLAYWRIGHT) npx playwright test <spec> --project=<engine>` (as in `scripts/ci/e2e.sh`) |

## Red expectations

- E04, E10, the 8 `P06FixtureTests` and gitleaks fail as on `main`.
- CD01 passes or fails on a real drift; CD02 passes once the comparison exists (it is the harness negative, written with CD01).
- CG01–CG08 fail on the missing guard module's behaviour (stub functions returning no violations), not on an import error.
- RV, AX, KB, AT fail on assertions where the product has a defect; screens without a defect pass at red, which is recorded (they are regression pins, not new behaviour).
- VI01 has no baselines at red: the first run writes them; red evidence for VI01 is the comparison failing against a deliberately altered baseline.
- RG01 and TR01/TR02 fail on the missing assertion and script stub.
- J01 fails at the first step that the harness cannot complete yet (three-engine config absent → runs in Chromium only).
