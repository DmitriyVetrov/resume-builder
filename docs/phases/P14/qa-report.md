# P14 QA / Acceptance Report — Cross-stack Integration & E2E

Verdict: PASS

- Run by the operator session on 2026-11-22. Under ADR-051 planning, tests, implementation and acceptance are one actor; the independent check is the external review in `review/code-review.md` (full review with two majors, both fixed; deltas 1 and 2 passed).
- P14 is a verification phase: its acceptance is the cross-stack run itself, so this pass is the full `suite.cmd` (run 3, after `c1be387`), read result by result below, plus the targeted runs of the review fixes and DD-P14-22. The gate re-runs `suite.cmd` on the final commit (DD-P14-10). Exact commands and exit codes: `tests/test-results.md`.

## Environment

| Part | What ran |
|---|---|
| Services | Throwaway Compose project `resumiser-p14qa` per engine: digest-pinned Mongo 8.0.15 replica set, Azurite, Mailpit; removed with its volumes after each engine (`tests/real-stack.sh`) |
| API | Release build, `ASPNETCORE_ENVIRONMENT=Production`, real Kestrel, SMTP to Mailpit, `ReverseProxy__TrustedProxies__0=127.0.0.1`, restarted before every spec file (the in-process sign-up limit, DD-P14-04) |
| Ingress | `tests/e2e/real-stack/proxy.mjs` on **`https://localhost:4180`** with a throwaway certificate (DD-P14-17), serving `frontend/dist` with the security headers of `frontend/nginx.conf` (production CSP) and forwarding `/api/v1` |
| Browsers | Chromium, Firefox and WebKit of the pinned Playwright 1.56.1 image, for the fixture suite and the real stack; Chromium stands for Chrome and Edge, WebKit for Safari (DD-P14-03) |
| Contract guard | Every `/api/v1` exchange of every fixture and real-stack test checked against `contracts/openapi/openapi.yaml` 1.3.0 (DD-P14-05) |
| Data | Synthetic only: `example.invalid` addresses, fixture resumes, `tests/fixtures/resumes/photo.jpg` |

## Acceptance matrix

| ID | Result | Evidence |
|---|---|---|
| AC-P14-01 | PASS | Run 3: backend job exit 0 (Api.Tests 433/433 — the 8 `P06FixtureTests` pass with the clock at the real date —, Mcp 132, Architecture 14, Toolchain 3); frontend vitest 671/671; E2E job exit 0 (578 passed, 46 skipped by named reasons, 0 failed) with the rendering gate; contract 67/67 and ContractReader; security: gitleaks tree and history clean, OSV clean on every lock file, actionlint, shellcheck (DD-P14-02, DD-P14-21); infrastructure policy OK. Library E04 passes on the 33/44 px button; editor E10 with every assertion; the fixture suite never reaches 5080 (`preview.proxy: {}`, RB01). No test weakened or retried; the one green-check failure is DD-P14-22. |
| AC-P14-02 | PASS | CD01 (35 operations = the routes under `/api/v1`, both ways) and CD02 (a planted extra route and a removed operation are both reported), in the backend job. |
| AC-P14-03 | PASS | The guard ran on every exchange of run 3's 578 fixture tests and 97 real-stack tests in three engines with no violation; CG01–CG09 (missing field, wrong type, unknown operation, undeclared status, invalid request, unreadable body) pass. It found fixture drift (412 body, `connectedApps`, token shape, rendition type, 503 bodies, unmocked calls), fixed in the mocks; R06's deliberate over-limit body is the one declared exception (DD-P14-19). |
| AC-P14-04 | PASS | `real-stack.sh` run 3: design 5, editor 10, export 7, journey 1, preview 6, reliability 4 in Chromium; the same in Firefox and WebKit with preview A06 skipped by name (CDP throttling, DD-P14-03); `RESULT PASS`. Engine-neutral forms of three checks and D01's fresh WebKit page are DD-P14-18 and DD-P14-20. |
| AC-P14-05 | PASS | J01 in Chromium (66 s), Firefox (72 s) and WebKit (78 s): sign-up and the mailed link, a refused wrong password, Ukrainian, Spanish and Slovak names in the header, one section of each type, a real photo with crop, template, colour and layout changes, the page count, a PDF on the same number of pages holding every name (per-font text reader, checked against `pdftotext`), a UTF-8 TXT without BOM, rename, duplicate, trash and restore, the data archive, log-out with local data removed, log-in, two-step account deletion, and the refused login afterwards (401). |
| AC-P14-06 | PASS | RV01 (every screen at 390, 768, 1024, 1280 px: no horizontal scroll, navigation reachable, ≥ 44 px below 1024) and RV02 (390 and 768 px: the four editor tabs, title, save status, Undo, Redo, **Export PDF** and Export TXT downloaded — after the review) in three engines; RV03 (three panels at 1280); RV04 (planted overflow is caught). |
| AC-P14-07 | PASS | AX01 (13 screens × light/dark × 1280/390, Chromium); AX02 (create, delete, theme menu, password and data-export re-authentication, account deletion, version history, photo crop and photo removal dialogs × light/dark × 1280/390, Escape returns focus — widened after the review); AX03 (library, editor, account in Firefox and WebKit); KB01–KB03 (keyboard sweep of every screen with a visible ring and no trap, keyboard reorder and sliders, planted trap caught); AX04 (planted unnamed button caught). |
| AC-P14-08 | PASS (Should) | AT01 aria snapshots of the top bar, section panel, entry form, rich text toolbar and preview controls in three engines; AT02 polite status announcer announcing offline; AT03 conflict notice as `role="alert"`. The human screen-reader pass is P15's (DD-P14-06). E19 also fixed a stale accessible name of a moved list item. |
| AC-P14-09 | PASS (Should) | VI01: 32 baselines (8 screens × light/dark × 1280/390) generated and compared in the pinned image, Chromium (DD-P14-07); `no-raw-colors.test.ts` in vitest. |
| AC-P14-10 | PASS | `reference.mjs`: `PASS NFR-04 cases per template: T1=12 T2=12 T3=12 T4=14` and its negative (a thinned list is caught); the reference and export parity checks pass for all of them. |
| AC-P14-11 | PASS | `trace-check.py --self-test` PASS; `trace-check.py`: `Musts 92, traced 92, missing 0`, `RESULT PASS`; `traceability-evidence.md` committed. |
| AC-P14-12 | PASS | The product changes in the phase diff are defect fixes only: the 44/33 px targets, the non-modal theme menu, `RichTextField`'s toolbar and labels, `preview.proxy`; everything else is tests, harness, fixtures and records. Nothing from TECHNICAL-SPEC §3.2 is added. |

## Defects found and fixed in P14

| Found by | Defect | Fix |
|---|---|---|
| E04, RV01 | Library rename button 26 px high; password "Show" toggle 36 px below 1024 px (DD-UI-16) | 33 px desktop, 44 px below (DD-P14-14) |
| AX02 | The open theme menu hid `#root`, which holds focusable controls, from assistive technology | `DropdownMenu modal={false}` (DD-P14-15) |
| real-stack R08 → E19 | A row action or "Add item" pressed right after typing in a list item lost its click: the item's toolbar closed on the press and moved the controls under the pointer | the compact toolbar stays open until the press that moved focus has released (`RichTextField`) |
| E19 | A list item's editor kept its first accessible name after a move ("Item 4" named the third row) | the editor's attributes follow the label |
| contract guard | Hand-written fixture mocks off the contract (412 body, `connectedApps`, token shape, rendition type, 503 bodies, unmocked calls through the preview proxy) | mocks on the contract; `preview.proxy: {}` (DD-P14-02, DD-P14-13) |
| security job | gitleaks hit on a P06 fixture; expired OSV waivers; an empty lock file failing OSV | allow-list (DD-P14-02); overrides and one renewed waiver, on `main` (DD-P14-21) |
| harness | `P06FixtureTests` fixed clock; real stack on a blocked port and over HTTP for WebKit's `Secure` cookies; PDF text reader across subset fonts; stale real-stack expectations after UI-01, TPL-01 and `1d405e3` | DD-P14-02, DD-P14-17, DD-P14-18, DD-P14-19 |

## Limits, carried to P15

| Item | Why not here | Where |
|---|---|---|
| Branded Chrome and Edge, and the "latest 2 versions" of each browser (NFR-05) | The pinned image carries one build per engine; N-1 needs a browser grid account | P15 release verification (DD-P14-03) |
| A human screen-reader pass (NVDA, VoiceOver) of the editor and the rich text field | No assistive technology or audio in the image; AT01–AT03 pin what a screen reader reads | P15 (DD-P14-06) |
| WebKit build assertion on a second load of an editor opened from the library | Engine-internal (`std::optional` assertion of the pinned WebKit build); D01 loads a fresh page in WebKit | P15: the same steps on real Safari (DD-P14-20) |
| NFR-02 at 10 Mbit/s in Firefox and WebKit | CDP network emulation is Chromium-only; NFR-02 is measured in Chromium | DD-P14-03, DD-P14-18 |
| `tests/infrastructure/test_scripts.py` e2e propagate-failure test times out at 60 s | Not in any CI job, fails on `main` as well, outside P14's scope | recorded in `tests/test-results.md` |
| AC-MCP-12 (a real Claude client reaching the MCP server) | Outside the phase sequence (MCP-01) | MCP-01 |
