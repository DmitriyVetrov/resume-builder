# IMP-02 — Test results

Environment: Debian 13 (Linux 6.12), Node and .NET from the P03 toolchain, Docker for the CI jobs; branch
`feat/cv-import-quality` (stacked on `feat/cv-import`, `c178d78`). All data synthetic; the reference CV appears
only in the manual AC-IMP2-06 run (`../IMP-01-cv-import/qa-report.md`).

## S0 — characterization goldens, 2026-11-21

Captured from the **unchanged** IMP-01 code (production code at `e860a0e`), before any IMP-02 production change
(DD-IMP2-04). `test/golden.ts` writes a missing golden and fails the test, so a golden is reviewed by eye before it
is committed; an existing golden is only compared.

| Command (in `frontend/`) | Exit | Result |
|---|---|---|
| `npx vitest run src/features/import` (baseline) | 0 | 7 files, 63 passed. |
| `npx vitest run src/features/import/characterization.test.ts` (first run) | 1 | 12 failed with `golden written: …` (one per input), C-02 passed. |
| Review of the 12 goldens by eye | — | Reading order as IMP-01's tests pin it (main before sidebar; T1/T2 one column; T3 right, T4 left sidebar). |
| `npx vitest run src/features/import/characterization.test.ts` (second run) | 0 | 13 passed: C-01 × 12 (one-column, two-column left/right/with images, drawn markers, tagged list, link, `synthetic-cv.pdf`, T1–T4 exports), C-02. |
| `npx eslint src/features/import/characterization.test.ts src/features/import/test/golden.ts`; `npx tsc -b` | 0 | Clean. |

## Red — 2026-11-21

New tests only; IMP-01's test files are not edited. Production code unchanged since S0.

| Command | Exit | Result |
|---|---|---|
| `node tests/fixtures/imports/make-fixture.mjs` (twice), `sha256sum tests/fixtures/imports/*.pdf` | 0 | `table-cv.pdf` `fcddc781…c0ac8` on both runs; `synthetic-cv.pdf` and `no-text.pdf` unchanged (`e1d39517…`, `2add684d…`). US Letter, 2 pages, untagged, embedded Roboto. |
| `npx tsc -b`; `npx eslint src/features/import` (in `frontend/`) | 0 | Clean. |
| `npx vitest run src/features/import` (in `frontend/`) | 1 | 11 files, 95 tests: **12 failed**, 83 passed. Failing on assertions: T-01…T-04 (`expected '…' to contain 'Northwind Labs Springfield, Freedonia (Remote) Mar 2023 - Present Staff…'`; the left cell interleaves with the first bullet), G-01…G-03 (items split: `Cloud (public): Northwind Cloud,` without its continuation), K-01 (`golden written`, the golden was absent), K-02 (16 strings missing, 2 near-misses present), F2-01, F2-02 (Experience is `text`), L-01 (`url` null). Passing: T-05, T-06, G-04 and F2-03 (guards of what IMP-01 already reads), L-02…L-04 (D-01's behaviour), C-01 × 12, C-02 and every IMP-01 test. |
| `dotnet build ResumeBuilder.slnx` (in `backend/`) | 0 | 0 warnings. |
| `dotnet test tests/ResumeBuilder.Api.Tests --no-build --filter "FullyQualifiedName~Imp02"` (in `backend/`), with K-01's provisional golden from the unchanged code in place | 1 | 10 tests: **6 failed**, 4 passed. Failing on assertions: E-01, E-03, E-06, E-07 (entities not decoded), K-03 (`strings not verbatim, by index: 8, 9, 10, 12, 13, 16, 19, 23, 26, 27, 31, 34, 43, 48, 51, 61`), K-04 (`near-misses that matched, by index: 1, 2`). Passing: E-02, E-04, E-05 (strictness the change must keep), K-05. The provisional golden was then deleted, not committed: the committed golden is written at green and reviewed. |

## Green — 2026-11-21

S1 `aa07b64`, S3/S4 `eaebe47`, S5 `ab893e5`, S6 `c64e8e7`. Test additions and fixture changes at green: DD-IMP2-14 (no assertion
removed or weakened). Each new golden was read by eye before its commit (DD-IMP2-15).

| Command | Exit | Result |
|---|---|---|
| `dotnet test tests/ResumeBuilder.Api.Tests --no-build --filter "FullyQualifiedName~Imp02Verbatim\|FullyQualifiedName~Imp01"` (in `backend/`, at S1) | 0 | 47 passed: E-01…E-07 and every IMP-01 backend test (V-01…V-10 unchanged). |
| `npx vitest run src/features/import` (in `frontend/`, at S3) | 0 | T-01…T-06, G-01…G-04, K-01 (golden written, reviewed, then compared), K-02; C-01 × 12 byte-identical with the S0 goldens; every IMP-01 test. |
| Same, T-07 and T-08 added (DD-IMP2-14) | 0 | 14 passed in `layout-table.test.ts`. |
| Mutation: the one-line title guard disabled; then the "two lines on each side" guard disabled (each restored after) | 1, 1 | T-07 fails alone; T-08 fails alone. |
| `dotnet test tests/ResumeBuilder.Api.Tests --no-build --filter "FullyQualifiedName~Imp02"` (in `backend/`, with the committed golden) | 0 | 10 passed: E-01…E-07, K-03 (every expected string and title verbatim), K-04 (no near-miss), K-05. |
| `npx tsc -b`; `npx eslint src/features/import`; `npx vitest run src/features/import` (in `frontend/`, at S6) | 0 | 97 passed: L-01…L-04, F2-01…F2-03 and everything above; the table-CV golden regenerated once for DD-IMP2-12 (the `Containers` item now one line) and reviewed. |

## Whole jobs — 2026-11-21 (step 5, one at a time, at `6de60d9`)

| Command | Exit | Result |
|---|---|---|
| `bash scripts/ci/local.sh frontend` | 0 | Lint, typecheck, 63 files / 649 tests, build, web image, OSV "No issues found". |
| `bash scripts/ci/local.sh backend` | 1 | Architecture 12, Toolchain 3 passed; Api 357 passed, **8 failed**, all `P06FixtureTests` (login, logout, deletion, export: `Forbidden` where `NoContent`/`Accepted` is expected). **Not caused by this diff:** the same 8 fail with `dotnet test … -c Release --filter "FullyQualifiedName~P06FixtureTests"` on `feat/cv-import` (`c178d78`, 8 failed / 21 passed) and on `main` (`a570443`, 8 failed / 21 passed), each from a temporary detached worktree. IMP-02 touches no authentication code. Named, not fixed (plan AC-IMP2-09). Every `Imp01*` and `Imp02*` test passed in the job. |
| `bash docs/phases/P02/tests/suite.cmd` | 0 | 67 tests, 67 pass; reader `errors=0`. Contract unchanged. |
| Playwright `import.spec.ts`, chromium, firefox and webkit (pinned image, `--network host`, no API on 5080) | 0 | 12 passed: I-01…I-04 × 3. |
| `bash docs/blueprint/changes/IMP-01-cv-import/web-image-check.sh` (W-IMP-01) | 0 | `PASS worker module pdf.worker.min-B5Yc7dP4.mjs`. |
| `git diff --name-only feat/cv-import...HEAD` | 0 | Only allowed paths (plan "Allowed paths"): `frontend/src/features/import/**`, `VerbatimSource.cs`, `Imp02*.cs`, `tests/fixtures/imports/**`, ADR-055 (Amendment 2 appended), this folder. |

## Pre-review privacy check — 2026-11-21

| Command | Exit | Result |
|---|---|---|
| `git diff feat/cv-import...HEAD` scanned for the reference CV's names, places and employers | — | One echo of the owner's data found in the **invented** fixture text: a real city in the Languages line. Replaced by the fictional "Ogdenville" in `make-fixture.mjs` and `table-cv.expected.json`; `table-cv.pdf` regenerated twice (`40fc4b4d…`, same SHA-256 both runs); the golden rewritten (one line differs, by the city) and reviewed. |
| `npx vitest run src/features/import` (in `frontend/`, twice) | 1, 0 | First run: K-01 `golden written`; second: 97 passed. |
| `dotnet test tests/ResumeBuilder.Api.Tests --filter "FullyQualifiedName~Imp02"` (in `backend/`) | 0 | 10 passed. |

## After review D1 — 2026-11-21

| Command | Exit | Result |
|---|---|---|
| `npx vitest run src/features/import/layout-table.test.ts` (in `frontend/`), T-09 added | 1 | T-09 failed on its assertion: `Kramerica Industries,` and `North Ltd` as two blocks; 14 others passed. |
| `npx tsc -b`; `npx eslint src/features/import`; `npx vitest run src/features/import` (in `frontend/`), DD-IMP2-16 applied | 0 | 98 passed; C-01 × 12 and K-01 unchanged. |

## Merge — 2026-11-21

`feat/cv-import` fast-forwarded to `feat/cv-import-quality` (`ad3d7ae`), then merged into `main` with `--no-ff`
(`8583a87`). Not pushed. `feat/mcp-server` untouched.

| Command (on `main` at `8583a87`) | Exit | Result |
|---|---|---|
| `bash docs/phases/P02/tests/suite.cmd` | 0 | 67 tests, 67 pass; reader `errors=0`. |
| `bash scripts/ci/local.sh frontend` | 0 | Lint, typecheck, 63 files / 650 tests (T-09 included), build, web image, OSV "No issues found". |
