# P14 Architecture Plan — Cross-stack Integration & E2E

- Operator session, ADR-051, branch `phase/P14`, 2026-11-22. AGENT-WORKFLOW sets Claude Opus, effort `high`, for this phase.
- Dependencies: P06, P07, P08, P09, P10, P11, P12 and P13 are `COMPLETED`. TPL-01, IMP-01, IMP-02 and MCP-01 are merged into `main`.
- Contract: `contracts/openapi/openapi.yaml` 1.3.0 and `contracts/mcp/`. **No contract change** (step 2 skipped, DD-P14-01). P14 checks the contract against both sides; it does not move it.
- ADRs: none new. No `OPEN` or `SOURCE-OPEN` register row touches this phase.
- Decisions: [decisions.md](../decisions.md). Acceptance: [acceptance-criteria.md](../acceptance-criteria.md).

## Goal

P14 is a verification phase. It proves that the finished screens P06–P13 and the merged changes work as one product across the stack and the browser matrix, finds the regressions and drift that per-phase tests could not see, and fixes them at the cause. It builds no new feature.

## Scope

| Source | P14 responsibility | Acceptance |
|---|---|---|
| PHASE.md "regression", PHASE-GATES DoD | The CI jobs that are red on `main` today go green at their cause: library E04 (title button under the target size), editor E10 (field renamed by the owner's UX commit `1d405e3`), 8 `P06FixtureTests` (fixed fixture clock), the gitleaks hit on a P06 test fixture, and the `vite preview` proxy that sends unrouted fixture calls to a live API | AC-P14-01 |
| ADR-006, rule 02, PHASE.md "contract drift" | The API's routes under `/api/v1` equal the contract's operations, both ways | AC-P14-02 |
| ADR-006, rule 02 | Every `/api/v1` request the SPA sends and every JSON answer it receives, in the fixture suite and on the real stack, conforms to the contract | AC-P14-03 |
| NFR-05, P08/P09 carry-in | The real-stack acceptance suite runs in Chromium, Firefox and WebKit; the fixture suite stays green in all three | AC-P14-04 |
| FR-ACC, FR-LIB, FR-EDT, FR-HDR, FR-SEC, FR-TYP, FR-PHO, FR-TPL, FR-PRV, FR-PDF, FR-TXT, NFR-07 | One end-to-end user journey from sign-up to account deletion on the real stack, in three browsers | AC-P14-05 |
| FR-EDT-07, NFR-05 ("phone usable") | Every screen at 390, 768, 1024 and 1280 px: no horizontal scroll, targets, editor tabs, every top-bar function reachable on a phone | AC-P14-06 |
| NFR-06, WCAG 2.1 AA | Axe over every screen and dialog in light and dark at two widths; a keyboard sweep of every screen | AC-P14-07 |
| NFR-06, P08/P09 carry-in (screen reader) | Accessibility-tree pins of the editor's named controls and live regions; the human screen-reader pass is assigned to P15 | AC-P14-08 |
| UI-UX-DESIGN P14 row, ADR-053 | Visual baselines of the main screens in light and dark, and the existing raw-colour guard | AC-P14-09 |
| NFR-04, FR-PRV-02 | The rendering gate covers ≥ 10 fixture resumes on each of T1–T4 and says so | AC-P14-10 |
| PHASE.md DoD ("all Must requirements trace to passing test evidence") | A generated requirement-to-evidence matrix over every Must in TECHNICAL-SPEC | AC-P14-11 |
| §3.2 | Nothing excluded is built | AC-P14-12 |

**Out of scope.** New features; contract changes (a defect that needs one stops at a decision record, DD-P14-11); production deployment, monitoring, backups and load at production scale (P15); branded Chrome and Edge builds and the "N-1" browser versions (P15, DD-P14-03); a human screen-reader pass (P15, DD-P14-06); AC-MCP-12 (a real Claude client, outside the phase sequence).

## Component boundaries

**Tests, E2E (`tests/e2e/`).**
- `test.ts` (new): the project's Playwright `test`, extended with an automatic `contractGuard` fixture. Every spec imports `test` and `expect` from it instead of `@playwright/test` (a mechanical import change). The guard listens to every request and response whose path starts with `/api/v1/`, matches it to a contract operation (method and path template), validates a JSON request body against the operation's request schema and a JSON response body against the response schema for that status (or `default`), and fails the test at teardown with the list of violations. Binary bodies are checked for a declared content type only.
- `contract-guard.ts` (new): loads `contracts/openapi/openapi.yaml` with `js-yaml`, compiles schemas with Ajv 2020 and `ajv-formats` (OpenAPI 3.1 is JSON Schema 2020-12), resolves `$ref` inside the one document. Pure functions with a self-test (`contract-guard.spec.ts`: a conforming answer passes, a missing required field, a wrong type, an unknown operation and an undeclared status are caught).
- `journey.spec.ts` (new, real-stack): J01, the whole product in one user's life (AC-P14-05).
- `responsive.spec.ts`, `a11y-audit.spec.ts`, `visual.spec.ts` (new, fixture): AC-P14-06, 07, 08, 09 over a route table of every screen. They reuse `EditorApi` and the library and account fixtures already in the suite.
- `playwright.real.config.ts`: three projects (chromium, firefox, webkit).
- `real-stack/proxy.mjs`: sends the security headers of `frontend/nginx.conf` (read from the file, so they cannot drift), so the real stack runs under the production CSP.
- Fixture fixes for any drift the guard finds in hand-written mocks.

**Tests, backend (`backend/tests/ResumeBuilder.Api.Tests/`).**
- `P14ContractDriftTests.cs` (new): the route table of the real host (`EndpointDataSource`) under `/api/v1` against the contract's operations, method and path template, both directions, with a negative case.
- `P06FixtureTests.cs`: the fixture clock starts at the real date (DD-P14-02).

**Tests, rendering (`tests/rendering/`).** An assertion that each template has ≥ 10 cases, printed with the counts (AC-P14-10).

**Phase scripts (`docs/phases/P14/tests/`).** `suite.cmd`; `real-stack.sh` (stack up, one Playwright run per spec file and browser with an API restart between them, stack down; DD-P14-04); `trace-check.py` (AC-P14-11), which writes `docs/phases/P14/traceability-evidence.md`.

**Product code.** Only defects the tests above expose, at their cause: `frontend/src/**`, `frontend/vite.config.ts` (`preview.proxy` emptied, DD-P14-02), and `backend/src/**` if the drift test finds a server defect. `.gitleaks.toml` gets one path allow-list entry for the P06 test fixture (DD-P14-02).

## Key semantics

- **Contract match.** A request matches an operation when the method is equal and the path, after `/api/v1`, matches the template segment by segment (`{id}` matches one non-empty segment). No match is a violation ("unknown operation"). A response status that is neither declared nor covered by `default` is a violation.
- **Validation.** Ajv strict mode off (the contract uses OpenAPI keywords such as `example`), `allErrors`, formats on. `nullable` is OpenAPI 3.0 and absent in 3.1; types with `null` are honoured as written.
- **Where the guard runs.** Every fixture spec and every real-stack spec, every browser. A test that deliberately sends a malformed body (none is known) would opt out by name in the spec, not in the guard.
- **Real stack.** Built frontend, the API in `Production`, Mongo, Azurite and Mailpit from Compose, behind `proxy.mjs` as the ingress, fresh database per browser, API restarted between spec files.

## Risks

| Risk | Mitigation |
|---|---|
| The guard finds many fixture mismatches and the phase turns into fixture rewriting | Fix fixtures to the contract (the contract wins, rule 02); each class of mismatch is one change; the red step records the count |
| A real-stack spec relies on a Chromium-only API (CDP throttling) | Skip only that test on the other engines, with the reason in the spec and in `test-results.md` (DD-P14-03); never a silent retry |
| Firefox and WebKit are slower; 240 s per test | Measure in red; raise a per-test timeout only with a recorded reason |
| Visual baselines flake | Generated and compared only in the pinned Playwright image, animations off, fixed fixture data, fonts bundled; Chromium only (DD-P14-07) |
| The sign-up rate limit (5 per 10 min per address) across many specs | An API restart between spec files resets the in-process counters (DD-P14-04) |
| The fixed-clock diagnosis of `P06FixtureTests` is wrong | Red first: show that the cookies the harness receives expire before the real now; if not, investigate further before any change |
| A new test exposes a defect that needs a contract change | Decision record and stop at that defect (DD-P14-11) |

## Slices and test budget

| Slice | Contents | Tests (approx.) |
|---|---|---|
| S1 Regression baseline | E04, E10, P06 clock, gitleaks, preview proxy | existing tests turn green; 1 vitest for the proxy |
| S2 Contract drift | route table test; contract guard + self-test; all specs on the guarded `test` | backend 2, E2E 5 + every existing spec |
| S3 Browser matrix | real config × 3 engines, `real-stack.sh`, CSP in proxy | existing ~40 real-stack tests × 3 |
| S4 Journey | J01 | real-stack 1 × 3 |
| S5 Responsive | route table × 4 widths; editor phone functions | E2E ~6 × 3 browsers |
| S6 Accessibility | axe matrix; keyboard sweep; ARIA pins | E2E ~6 (Chromium full matrix, main screens × 3) |
| S7 Visual | baselines | E2E 1 parametrised (32 shots, Chromium) |
| S8 NFR-04 and traceability | case-count assertion; `trace-check.py` | rendering 1, script 1 |

## Task list

1. Step 1 artifacts (this file, decisions, acceptance criteria). Step 2 skipped.
2. Step 3: test plan.
3. Step 4: `test.ts`, `contract-guard.ts`, `contract-guard.spec.ts`, the import change, `responsive.spec.ts`, `a11y-audit.spec.ts`, `visual.spec.ts`, `real-stack/journey.spec.ts`, the three-project real config, `P14ContractDriftTests.cs`, the rendering count, `real-stack.sh`, `trace-check.py`, `suite.cmd`. Red evidence, including the baseline failures on `main`.
4. Step 5: S1 → S2 → S5 → S6 → S7 → S8 → S3 → S4; narrow runs after each, the full suite at the end.
5. Steps 6–8 per AGENT-WORKFLOW.

## Candidate Codex worker tasks (ADR-051 Amendment 3)

**None** (DD-P14-09). Every P14 test runs in the Playwright container, in Testcontainers or against the Compose stack, and the worker sandbox has no Docker and no network, so a worker could not run the tests of its own task. The tasks are also coupled to the guard's design.

## Allowed paths

- `docs/phases/P14/**`
- `tests/e2e/**`
- `tests/rendering/**`
- `frontend/src/**`
- `frontend/vite.config.ts`
- `backend/src/**`
- `backend/tests/**`
- `.gitleaks.toml`
- `tests/infrastructure/test_static_policy.py` (added at step 5 by DD-P14-16: the E2E dev-dependency allow-list)

`tests/rendering/**` is extended by the count assertion only. `backend/src/**` is listed for defects the drift test may expose; none is planned. `.gitleaks.toml` gets one allow-list entry (DD-P14-02).
