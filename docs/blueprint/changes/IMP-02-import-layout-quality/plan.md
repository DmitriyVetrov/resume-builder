# IMP-02 — CV import: layout and verbatim quality

- Status: **done** (2026-11-21): external review PASS at D2, acceptance PASS (`qa-report.md`), merged with IMP-01. Specified for a fresh session (Opus 5.5, effort xhigh) from
  [handoff.md](handoff.md).
- Branch: `feat/cv-import-quality`, stacked on `feat/cv-import` at `c178d78` (IMP-01, not yet merged).
- Decision: [ADR-055](../../decisions/ADR-055-cv-import.md) and its Amendment 1. IMP-02 adds **Amendment 2**
  (operator, `DELEGATED-DEFAULT`) for the rules it changes: §3 reading order and §5.2 normalisation.
  Pre-decided details are in [decisions.md](decisions.md); the operator adds more there as it goes.
- Not a phase: no phase ID, no `TRACEABILITY.md` change. ADR-051 step order (plan → test plan → red →
  green → external review → acceptance → merge), records in this folder, as IMP-01, TPL-01 and UI-01 did.
  No contract step: the contract does not change (AC-IMP2-09).
- Origin: IMP-01's AC-IMP-08 (Must) **failed** on 2026-11-21 with the owner's key and reference CV
  (`../IMP-01-cv-import/qa-report.md`, "AC-IMP-08 run"). IMP-01 cannot merge until AC-IMP-08 passes. IMP-02
  fixes the causes, then reruns AC-IMP-08. IMP-01 and IMP-02 merge into `main` together.

## Goal

The reference CV imports with no string dropped by the verbatim check that a correct extraction would have kept:
- every skill;
- every first bullet;
- every location;
- the entry whose title contains `&`;
- the Languages paragraph.

The fix is general: it works for any CV laid out as a two-cell table (a narrow date/location cell beside the
entry) or a grid of items inside a column, not only for the reference CV. IMP-02 changes neither the model
call, the contract nor X1. The verbatim check keeps its strength and only stops failing on an encoding
artefact of our own extraction.

## Defects (from the AC-IMP-08 run; geometry in [handoff.md](handoff.md) §3)

| # | Defect | Effect on the reference CV | Where |
|---|---|---|---|
| D1 | The extraction escapes `& < > "` as entities (`layout.ts` `escapeText`, needed so the three-tag markup stays unambiguous). The server's verbatim check removes the tags but never decodes entities. The model's plain `&` therefore never matches `&amp;` in the source. | Entry 6 title and organisation; the Languages paragraph | `backend/src/ResumeBuilder.Application/CvImport/VerbatimSource.cs` `Normalize` |
| D2 | A section laid out as a **table**: a narrow left cell (organisation, a one- or two-line location, the dates) beside a wide right cell (title, bullets, a "Stack" paragraph). The page has no page-level gutter, because the summary and the Languages paragraph run full width, so `analyze()` sees one region. `linesOf` then orders lines by baseline across both cells, and the left cell's lines interleave with the first bullet's wrapped lines. | The first bullet of all 6 entries; 5 of 6 locations | `frontend/src/features/import/layout.ts` (`analyze`, `linesOf`, `blocksOf`) |
| D3 | A **grid** of items inside a column: three sub-columns of bulleted items, each item wrapping to 2–3 lines with a hanging indent. Lines are ordered by baseline across the grid, so the sub-columns interleave line by line. | Technical Skills 0/8 | same |
| D4 | **Correction to the IMP-01 record:** the *built* contact text is clean (`plainOf` strips the tags). Only the model's draft carried `<a href>`, and the link's own target is discarded: `url` stays `null`. For this CV the renderer derives the same URL from the text, so nothing visible is lost. A contact whose text differs from its target ("LinkedIn" → `https://…`) would lose its link. | none visible here; a latent loss | `frontend/src/features/import/build.ts` (contacts) |

## Requirements in force

- ADR-055 (§3 extraction and layout, §5 validation, Amendment 1), X1 (no generated text; the verbatim
  check is its enforcement and must not get weaker), ADR-012 Amendment 1, rule 03 (no CV content in logs,
  fixtures or commits), rule 04 is not touched (no renderer change), DD-IMP-06/07/11/23/27.
- Everything IMP-01 accepted stays accepted: its tests are not edited (see "Test discipline").

## Acceptance criteria

| ID | Pri | Criterion |
|---|---|---|
| AC-IMP2-01 | Must | Verbatim check: after tag removal and **before** the other normalisation, the four entities `&amp; &lt; &gt; &quot;` are decoded **once, in a single pass**, on both the source and the draft side. Tests: `&` ↔ `&amp;` match in both directions; `&amp;lt;` in the source decodes to the literal `&lt;`, not to `<`; a source holding `&lt;b&gt;x` does not create a tag and still does not match a draft `x` alone (no new leniency); every existing V-01…V-10 still passes unchanged. |
| AC-IMP2-02 | Must | Table layout: a synthetic **table CV** (handoff §3, test-plan "Fixtures") is extracted so that, for every entry row, the left cell's lines come out contiguous and before the right cell's lines of the same row. Every bullet (with its wrapped lines) and every multi-line location is contiguous in the source text. Rows keep their top-to-bottom order, including a row that continues on the next page. |
| AC-IMP2-03 | Must | Grid layout: in the same fixture, a 3-column grid of 8 bulleted items with hanging-indent wraps comes out as 8 items, each contiguous (glyph line plus its continuation lines), in row-major order (row by row, left to right). |
| AC-IMP2-04 | Must | Deterministic bridge to the server check: the table CV's extracted source text is a committed golden (`tests/fixtures/imports/table-cv.source.txt`), produced by the frontend test and asserted equal on every run. A backend test (`Imp02*`) loads it with `table-cv.expected.json` (every field string a correct draft holds, including `&` strings) and asserts `VerbatimSource.HasText` is true for **each** expected string, and false for 5 recorded near-misses (interleavings and an invented word). No shared code: the two sides meet only in the fixtures. |
| AC-IMP2-05 | Must | No regression on what IMP-01 reads correctly. The extracted source text of every existing synthetic PDF and of the T1–T4 round-trip exports is captured as a characterization golden **at the start of red, from the unchanged code**, and stays byte-identical after green. Any intended difference is listed in `decisions.md` with the reason and the diff. All IMP-01 frontend, backend and E2E import tests pass unchanged. |
| AC-IMP2-06 | Must | AC-IMP-08 rerun with the owner's key and the reference CV (local only, nothing committed). Pass: **zero `not_in_source` warnings** for strings that occur in the PDF. Tally in IMP-01's `qa-report.md`: every skill, every first bullet, every location, entry 6 title and organisation, Languages. A model mistake (a string the CV does not contain) is not an IMP-02 failure, but each one is listed and explained. Fields that already passed must not regress. Whether Haiku now passes without escalation is recorded, not required. |
| AC-IMP2-07 | Should | Contact links: a draft contact whose text holds `<a href="U">T</a>` builds as `text: T`, `url: U` when `U` is safe (`isSafeUrl`) and differs from `deriveContactUrl(T)`. Otherwise `url` stays `null` (D-01's expectations unchanged). The server already verifies `U` with `HasHref`. |
| AC-IMP2-08 | Should | Fallback parser (no model): on the table CV, each table row becomes an entry (organisation, location, dates from the left cell; title and description from the right cell) through ADR-055 Amendment 1's rules, extended for the table row in Amendment 2. Existing F-01…F-10 unchanged. |
| AC-IMP2-09 | Must | Scope: no contract change, no change to the model request, prompt schema or limits, no new dependency. P02 contract suite, frontend job, backend job and the import E2E specs pass. Failures that also fail on `feat/cv-import` are named, not fixed. |
| AC-IMP2-10 | Should | Live eval with the owner's key (IMP-01's AC-IMP-09, reduced): the table CV and the two IMP-01 synthetic fixtures through the live provider, field accuracy and token counts in `qa-report.md`, at most 6 live imports in total for this AC. |

Must criteria: 01–06, 09. A Should may be closed as NOT DONE with a reason in `decisions.md`.

## Allowed paths

- `frontend/src/features/import/**` (production code, new tests `*.test.ts`, helpers under `test/`).
- `backend/src/ResumeBuilder.Application/CvImport/VerbatimSource.cs`; `ImportDraftValidator.cs` only if
  AC-IMP2-01 needs it; new `backend/tests/ResumeBuilder.Api.Tests/Imp02*.cs`.
- `tests/fixtures/imports/**` (new table-CV fixture, its golden, expected strings, characterization goldens,
  `make-fixture.mjs` extended deterministically).
- `docs/blueprint/decisions/ADR-055-cv-import.md` (Amendment 2 appended; nothing above it edited),
  `docs/blueprint/changes/IMP-02-import-layout-quality/**`, `docs/blueprint/changes/IMP-01-cv-import/qa-report.md`
  (AC-IMP-08/09 rerun sections and the verdict line; the 2026-11-21 run section is kept as history),
  `CLAUDE.md` (repository state line only).
- **Not allowed** without a `DELEGATED-DEFAULT` extension: `contracts/**`, `tests/contract/**`, the Anthropic
  adapter and prompt (`Infrastructure/CvImport/**`), `tests/e2e/**`, `frontend/src/entities/**`, any IMP-01
  test file, `docs/source/**`.

## Test discipline

- IMP-01's tests (`features/import/*.test.ts`, `Imp01*.cs`, `tests/e2e/import.spec.ts`) are **not edited**.
  New cases go into new files (`layout-table.test.ts`, `characterization.test.ts`, `verbatim-bridge`
  tests, `Imp02VerbatimTests.cs`, …) or new `describe` blocks in new files. A test that turns out to be wrong
  is a recorded test change in `decisions.md` for the external review, as DD-IMP-22 did. Never a silent edit.
- Red must fail on assertions (not on a harness or import error), recorded with exact commands and exit codes
  in `test-results.md`.
- No CV content anywhere in the repository, in test names or in logs. Fixtures are synthetic: invented names,
  `example.com` addresses, `Springfield`-style places.

## Slices

| # | Slice | Check |
|---|---|---|
| S0 | Characterization goldens from the unchanged code (existing synthetic PDFs, T1–T4 exports) | committed before any production change; green on the unchanged code |
| S1 | Verbatim entity decoding (D1) | `Imp02VerbatimTests` (backend), V-01…V-10 unchanged |
| S2 | Table-CV fixture: generator, golden source text, expected strings | `make-fixture.mjs` twice → identical SHA-256 |
| S3 | Sub-column bands, table rows and grids in layout analysis (D2, D3) | `layout-table.test.ts`, the golden, S0 goldens |
| S4 | Backend bridge test over the golden (AC-IMP2-04) | `Imp02BridgeTests` |
| S5 | Contact link target (D4, Should) | new `build-contacts.test.ts` |
| S6 | Fallback entries from table rows (Should) | new `fallback-table.test.ts` |
| S7 | Whole jobs, external review, AC-IMP-08 rerun, merge | `test-results.md`, `code-review.md`, `qa-report.md` |

## Test budget

New: ~4 frontend test files (~25 cases), 1–2 backend files (~12 cases), fixtures (one PDF plus its generator
change, a golden, an expected-strings JSON, ~8 characterization goldens). Existing: no assertion changes.

## Risks

- **Over-eager sub-columns**: a right-aligned date column or a two-cell contact row turns into a "table" and
  reorders text that reads fine today. S0's goldens catch it on every input we have. A band needs at least
  two lines with letters in each cell and must end at any line that crosses its gutter (handoff §4).
- **Overfitting to one CV**: the fixture varies geometry (left cell widths, a one-line and a two-line location, a
  row split across a page, a grid with an empty last cell). Measure positions relative to the body size, never
  in absolute points.
- **Weakening X1**: entity decoding is exact and single-pass. AC-IMP2-01's negative cases pin it.
- **Live cost**: AC-IMP2-06 needs 1–3 imports and AC-IMP2-10 at most 6. Each is about 11k input and 8k
  output tokens when escalated. The API's own limit is 10 an hour and 30 a day per user.

## Merge (step 8, after the external review PASS and AC-IMP2-06 PASS)

1. IMP-01 `qa-report.md`: AC-IMP-08 → PASS with the rerun tally; verdict line updated.
2. Fast-forward `feat/cv-import` to `feat/cv-import-quality`, then merge `feat/cv-import` into `main` with
   `--no-ff`. Run the P02 contract suite and the frontend job on `main`. `CLAUDE.md` state line: IMP-01 and
   IMP-02 merged.
3. **Stop there.** Rebasing `feat/mcp-server` (MCP-01) onto `main` is a separate task. Expect a conflict in
   `tests/e2e/real-stack/proxy.mjs`: both branches edit its types map and routes. Do not push.

## Codex worker tasks

Optional (ADR-051 Amendment 3). S2 (fixture generator) is a good bounded task. Do not hand over S3, which is
design work.
