# IMP-02 — Test plan

Tests come before production code (rule 01). Red fails on assertions, recorded in `test-results.md` with exact
commands and exit codes. All data is synthetic. The reference CV is used only in the manual AC-IMP2-06 run.
IMP-01's test files are not edited (plan "Test discipline"). The executing session may refine IDs and add
cases; it records any removal or weakening as a test change in `decisions.md`.

## Acceptance mapping

| AC | Checks |
|---|---|
| AC-IMP2-01 | E-01…E-07 (`backend/tests/ResumeBuilder.Api.Tests/Imp02VerbatimTests.cs`); V-01…V-10 unchanged |
| AC-IMP2-02 | T-01…T-06 (`frontend/src/features/import/layout-table.test.ts`) |
| AC-IMP2-03 | G-01…G-04 (same file) |
| AC-IMP2-04 | K-01, K-02 (frontend golden); K-03…K-05 (`Imp02BridgeTests.cs`) |
| AC-IMP2-05 | C-01, C-02 (`frontend/src/features/import/characterization.test.ts`); the IMP-01 suites unchanged |
| AC-IMP2-06 | Manual, IMP-01 `qa-report.md` |
| AC-IMP2-07 | L-01…L-04 (`frontend/src/features/import/build-contacts.test.ts`) |
| AC-IMP2-08 | F2-01…F2-03 (`frontend/src/features/import/fallback-table.test.ts`) |
| AC-IMP2-09 | Whole jobs and suites (below) |
| AC-IMP2-10 | Manual, IMP-01 `qa-report.md` |

## Fixtures

**`tests/fixtures/imports/table-cv.pdf`**: built by `make-fixture.mjs` (extended, deterministic: fixed info
dictionary; two runs give the same SHA-256, as DD-IMP-20). The CV is synthetic, uses Roboto regular and bold,
is untagged and is US Letter. Its geometry mirrors the reference CV (handoff §3), with all text invented:
- **Header:**
  - left: name and headline;
  - right: 4 contact lines, one of them a link annotation whose visible text differs from its target (for L-01).
- **Summary:** a full-width paragraph of 3 lines. It breaks any page-level gutter, as in the reference.
- **Skills:** a 3-column grid of **8** items with the last cell empty.
  - Glyph `•` with a hanging indent.
  - Each item starts with a bold label; one label is split across two font runs in the middle of a word
    (the reference has `Othe` + `r`).
  - Items wrap to 1, 2 and 3 lines.
  - Cells start at different x than the reference (e.g. 36 / 214 / 398), so nothing is tuned to absolute
    numbers.
- **Experience:** a two-cell table of **5** rows over two pages. The left cell is ~100 pt wide, the gutter
  ~20 pt.
  - Left-cell locations: a one-line location; a two-line location ("Springfield, Freedonia" + "(Remote)").
  - Organisations: one that wraps to 2 lines and contains ` & ` ("Acme & Sons, North Branch").
  - Dates: "Mon YYYY - Present" and "Mon YYYY - Mon YYYY".
  - Right-cell titles: one containing ` & `.
  - Right-cell bullets: 2–4 per row, the first one always wrapping beside the left cell's lines.
  - Right-cell footer: a "Stack" paragraph that wraps without indent.
  - **Row 4 is split by the page break:** its right cell continues at the top of page 2.
- **Education:** the same table geometry, one row, with a URL line in the right cell.
- **Languages:** one full-width paragraph with bold names, ` | ` separators and one ` & `.

**`tests/fixtures/imports/table-cv.source.txt`**: the golden extracted source text (exactly what the browser
would send as `sourceText`), written by K-01 when it is absent and compared byte for byte afterwards. A
regenerated golden is reviewed by eye for interleaving before it is committed. Record that in
`test-results.md`.

**`tests/fixtures/imports/table-cv.expected.json`**, written by hand from the fixture's own text:
- `strings`: every field a correct draft holds — name, headline, contact texts, section titles, 8 skill items,
  each entry's title, organisation, location, every bullet, Stack paragraph, the education fields and the
  Languages paragraph;
- `nearMisses`: 5 strings that must **not** match:
  - a first bullet with a date line spliced into it;
  - two grid items concatenated across cells;
  - a location with the bullet text between its lines;
  - a bullet with one invented word;
  - a skill with its label from another cell.

Strings use plain `&`; the bold tags are left out, as the model sends plain fields.

**`tests/fixtures/imports/characterization/`**: S0 goldens, one `.source.txt` per existing input:
- the synthetic PDFs of `extract.test.ts` and `layout.test.ts` (built by `test/pdfs.ts`);
- `synthetic-cv.pdf`;
- the T1–T4 round-trip exports of `round-trip.test.ts`.

All of them are produced from the **unchanged** code and committed in the S0 commit, before any production
change.

## Backend (`backend/tests/ResumeBuilder.Api.Tests/`)

| ID | Check |
|---|---|
| E-01 | Source `Acme &amp; Sons`, draft `Acme & Sons` → `HasText` true. |
| E-02 | Source `Acme &amp; Sons`, draft `Acme &amp; Sons` → true (the model echoed the entity). |
| E-03 | Source with `&quot;quoted&quot;`, `&lt;tag&gt;` → drafts `"quoted"` and `<tag>` match. |
| E-04 | Single pass: source `&amp;lt;` → the draft `&lt;` matches; the draft `<` does **not**. |
| E-05 | No tag injection. The source `&lt;b&gt;bold&lt;/b&gt; text` is a CV that literally shows `<b>`. Tags are removed first (there are none), then the entities are decoded, which gives the literal `<b>bold</b> text`. Outcomes: the draft `&lt;b&gt;bold&lt;/b&gt; text` matches; the draft `bold text` does **not**; the draft `<b>bold</b> text`, whose real tags are removed, does **not**. |
| E-06 | Entities inside an `href` (`<a href="https://x.example/?a=1&amp;b=2">`): `HasHref("https://x.example/?a=1&b=2")` is true. |
| E-07 | Everything else is as strict as before: a draft with one changed character still fails, and a draft spanning two non-adjacent source lines still fails. |
| K-03 | `Imp02BridgeTests`: load `table-cv.source.txt` and `table-cv.expected.json`; every `strings` entry → `HasText` true (section titles with `ignoreCase`). One assertion per string, with the string's index in the message, never its text in logs. |
| K-04 | Every `nearMisses` entry → `HasText` false. |
| K-05 | The golden file is the frontend's: the test fails with a clear message if it is missing (no silent skip). |

## Frontend (`frontend/src/features/import/`)

| ID | Check |
|---|---|
| C-01 | `characterization.test.ts`: each S0 input's extracted source text equals its golden byte for byte. |
| C-02 | Running the extraction twice gives identical text (determinism; extends R-02's property to the new path). |
| T-01 | Table CV, per entry row: the left cell's lines (organisation, location lines, dates) appear contiguously and **before** the row's title. |
| T-02 | Every bullet's wrapped lines are contiguous: no left-cell line between a glyph line and its continuation. |
| T-03 | The two-line location is two consecutive lines; joined by the verbatim normalisation it equals the expected location. |
| T-04 | Rows keep their order; row 4's right-cell continuation on page 2 comes after row 4's earlier lines and before row 5. |
| T-05 | The header still reads as today: name, headline and 4 contacts as separate lines, the link with its `href`. |
| T-06 | Section headings stay before their bands; the full-width summary and Languages paragraphs are single contiguous blocks. |
| G-01 | The skills grid yields exactly 8 items (`li` lines), each with its continuation lines directly after it. |
| G-02 | Row-major order: items 1–3 (row 1, left to right), 4–6, 7–8. |
| G-03 | The empty last cell creates no empty item and does not swallow lines from the next section. |
| G-04 | A label split across two bold runs mid-word stays one item. The text with tags removed equals the expected item. |
| K-01 | The extracted table-CV source text equals `table-cv.source.txt`. |
| K-02 | Every `expected.json` string occurs in the source text after a test-side normalisation that mirrors DD-IMP-07 plus DD-IMP2-02. This is a fast local check. The authoritative one is K-03 on the server. |
| L-01 | Contact `<a href="https://example.com/in/alex">LinkedIn</a>` → `text: "LinkedIn"`, `url: "https://example.com/in/alex"`. |
| L-02 | Contact `<a href="https://example.com/alex">example.com/alex</a>` → `url: null` (same as derived). |
| L-03 | Unsafe href (`javascript:`) → `url: null`; the text kept. |
| L-04 | D-01's draft builds exactly as before (run D-01's expectation again on its own fixture, without editing D-01). |
| F2-01 | Fallback on the table CV: Experience becomes `entries` with 5 entries. |
| F2-02 | Each entry: organisation and location from the left cell, dates parsed or kept as `dateText`, title from the right cell's first line, description blocks = the bullets and Stack. |
| F2-03 | Every fallback string occurs verbatim in the source (the fallback only picks and splits). |

## Whole-suite evidence (step 5), one at a time

- `npm run typecheck`, `npm run lint` and `npx vitest run` in `frontend/` (or `bash scripts/ci/local.sh frontend`).
- `bash scripts/ci/local.sh backend`: the whole backend job, not a filter.
- `bash docs/phases/P02/tests/suite.cmd`: contract, unchanged.
- The import E2E: `tests/e2e/import.spec.ts` in three browsers through `scripts/ci/e2e.sh` or the project's
  E2E runner. Known failures that are not caused by the diff (E04, E10, webkit E01, P06 gitleaks, OSV
  waivers): name them, compare with `feat/cv-import`.
- `bash docs/blueprint/changes/IMP-01-cv-import/web-image-check.sh` (W-IMP-01, the `.mjs` MIME type).
