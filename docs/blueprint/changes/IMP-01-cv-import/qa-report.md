# IMP-01 Acceptance

Walked on 2026-11-15 from the automated evidence in `test-results.md`. Branch `feat/cv-import`; the external
review closed at D1 with PASS (`code-review.md`). All data synthetic; no API key was used.

| ID | Pri | Result | Evidence |
|---|---|---|---|
| AC-IMP-01 extraction and layout on synthetic PDFs | Must | PASS | X-01…X-09 (tagged and untagged, one column, left and right sidebar, glyph bullets, drawn markers, a link, the photo candidate and a dropped banner), A-01…A-09, S-01, S-02. |
| AC-IMP-02 round trip T1–T4 | Must | PASS | R-01 on T1, T2, T3 and T4: name, headline, section titles in reading order, each paragraph in the extracted text, the fallback draft and the built document (strengthened after R1; a mutation proves the new assertions bite); T3 right sidebar, T4 left; R-02 deterministic. |
| AC-IMP-03 backend against the stub | Must | PASS | B-01…B-18, V-01…V-10, P-01…P-03; P13 matrix row (B-17); B-14 asserts the canary never reaches a log; backend job 370 passed. |
| AC-IMP-04 contract 1.2.0 | Must | PASS | P02 suite 67/67, reader `errors=0`; types regenerated; inventory guards extended (DD-IMP-25). |
| AC-IMP-05 builder over existing operations | Must | PASS | D-01…D-12: limits and clamping, placement, ADR-023 labels, "Jan – May 2026" → 2026-01…2026-05, `present`, `dateText`, T4/T3/T1 by layout with the template's design defaults (DD-IMP-18). |
| AC-IMP-06 E2E journey, axe, keyboard | Must | PASS | I-01 (Library → Import CV → painted preview and report → Create → editor with the name; `createResume` received the T4 document) and I-04 (axe clean on picker and review in light and dark; Create reachable by Tab), chromium, firefox and webkit; U-01…U-08, L-01. |
| AC-IMP-07 dropped images; no text layer | Must | PASS | X-07, D-11, U-02 ("1 image was not imported."); U-04 and I-03 (message, nothing sent). |
| AC-IMP-08 manual QA with the owner's key and the reference CV | Must | **PASS** (after IMP-02) | Rerun after IMP-02 (details below): zero `not_in_source` warnings, every field in the tally kept, Haiku without escalation (rerun 3 meets the whole rule; reruns 1 and 2 recorded as found). First run, kept as history: FAIL — the live path works end to end, but 21 of the draft's strings are dropped by the verbatim check and one contact keeps raw markup. Four defects, IMP-02 below. |
| AC-IMP-09 live eval of ~20 synthetic CVs | Should | **PASS** (reduced scope, IMP-02 AC-IMP2-10) | Three synthetic files through the live provider, zero warnings, no escalation; accuracy and tokens below. The ~20-CV eval was reduced by the owner's 9-import budget (IMP-02 O-2). |
| AC-IMP-10 own TXT end to end | Should | PASS | T-01, T-02, I-02 (three browsers). |
| AC-IMP-11 DOCX | Could | NOT DONE | DD-IMP-14. |

Verdict: PASS. AC-IMP-08 (Must) passes after IMP-02 (rerun 3 of 2026-11-21) and AC-IMP-09 (Should) passes in reduced scope; the first AC-IMP-08 run is kept below as history. (Before IMP-02: PASS for every criterion that could run without the owner's key; AC-IMP-08 and AC-IMP-09 open.)

Known limits:
- The live model is not exercised by any automated test; the stub provider answers `503 import_unavailable` for any source it has no recording for, so local and CI runs take the fallback path (DD-IMP-10).
- Layout analysis is heuristic (DD-IMP-11, DD-IMP-23). It was tuned on synthetic PDFs and our own T1–T4 exports; unusual foreign layouts may read in a different order. The user reviews everything before it is saved.
- Pre-existing, outside IMP-01: library E04 (26 px rename button) and editor E10 ("Title" now "Role"); webkit E01 flaky on `main` (1 in 10); the login specs fail only when a live API listens on `127.0.0.1:5080` (a `dotnet run` from 2026-11-13 was running and was left alone); gitleaks' P06 fixture hit; OSV `deepmerge` (via `shadcn`) and `fast-xml-parser` (contract tests, lock unchanged here).

## AC-IMP-08 run — 2026-11-21

Setup:
- **Stack:** the P13 real stack (port 4192), the API in Production with the owner's key read from a file into the API's environment only. Nothing of the key, the CV or the draft was committed.
- **CV:** the reference CV `CV-Dmytro-Vietrov-EN.pdf` (2 pages, a two-column layout with a skills grid and a date column).
- **Browser:** Chromium in the pinned Playwright image.

The path works:
- extraction in the browser;
- `POST /resume-imports/structure` → 200 in 29–32 s, with Haiku's draft failing the check and escalating to Sonnet (`cv_import draft primary+escalation 11118 7708`: input and output tokens);
- the review with the report, then Create → the editor with the document.

Before that, a production defect stopped every PDF import: the web image served the pdf.js worker (`.mjs`) as `application/octet-stream`, which a browser refuses under `nosniff` ("This file could not be read"). It is fixed here: nginx and the acceptance proxy serve `.mjs` as `text/javascript`, checked by `web-image-check.sh` (W-IMP-01) and `frontend/src/app/module-types.test.ts` (M-01, M-02). The E2E suite never saw it, because it runs on `vite preview`.

Field tally (draft after the verbatim check, compared with the PDF):

| Field | Result |
|---|---|
| Name, headline, language | 3/3 |
| Contacts | 4/4 recognised. The LinkedIn contact's text holds raw `<a href=…>…</a>` markup ✗ |
| Section titles and order | 5/5 |
| Summary | ✓ |
| Technical Skills (8 items in a 3-column grid) | 0/8: all dropped (`not_in_source`) |
| Experience: entries, dates | 6/6 entries, 6/6 date ranges |
| Experience: title and organisation | 5/6 (entry 6 dropped: its title contains `&`) |
| Experience: location | 1/6 (5 dropped) |
| Experience: descriptions | the first bullet of all 6 entries dropped; the other bullets kept |
| Education | 1/1 entry, all fields |
| Languages | paragraph dropped (it contains `&`) |

Causes, from the source text the browser sent (inspected locally):
1. **HTML entities.** The extraction writes `&` as `&amp;` in the source text, and the verbatim check compares it with the draft's plain `&`. Every string with an ampersand fails.
2. **A date and location column inside the main column.** The left cell of the experience table (`Sep 2025 - Present`, `(On-Site)`) is emitted between two lines of the bullet beside it. The bullet's text is then not contiguous in the source, and a two-line location is split.
3. **A grid inside a column.** The three sub-columns of Technical Skills interleave line by line, so no skill occurs contiguously.
4. **Contacts.** The builder keeps the draft's inline tags in a contact's text instead of turning `<a href>` into text plus URL.

Proposed change IMP-02 (specified 2026-11-21 in `../IMP-02-import-layout-quality/`, not started; defect 4 is corrected there, DD-IMP2-07): decode entities on both sides of the verbatim check (1); strip tags from contact text and take the link as the URL (4); detect sub-columns inside a column, the date column and grids, from x-positions and the row structure (2, 3). Then rerun AC-IMP-08.


## AC-IMP-08 rerun — 2026-11-21 (after IMP-02)

Setup, as the first run (IMP-02 handoff §5):
- **Stack:** the P13 real stack from a scratchpad copy of `qa-stack.sh` on port 4192: reruns 1 and 2 at `a11f8bc`, rerun 3 at `bc154d1` (Release API and `frontend/dist` rebuilt each time). The API ran in Production with the owner's key loaded into its own environment only (`set -a; . <keyfile>` in the subshell that started it). After `down`, no process environment held the key variable and no log or capture contained it.
- **CV:** the same reference CV. Its source text, the drafts, the stored documents and the screenshots stayed in the session's scratchpad. Nothing of it was committed.
- **Browser:** Chromium in the pinned Playwright image. A scratchpad driver signed up, imported, saved the `POST /resume-imports/structure` request and response, and pressed Create.
- **Runs:** 3 live imports of the reference CV. Reruns 1 and 2 sent a byte-identical `sourceText`, so the extraction is deterministic. Rerun 3 followed IMP-02's review D1 and DD-IMP2-16; its source differs only in entry 6's two-line organisation, now one line.

Model path:

| Run | Status, time | Escalated | Tokens (input / output) | `not_in_source` |
|---|---|---|---|---|
| 2026-11-21 (before IMP-02) | 200, 29–32 s | yes, Haiku → Sonnet | 11,118 / 7,708 | 21 |
| Rerun 1 | 200, 12.6 s | **no**, Haiku only | 5,363 / 3,923 | **0** |
| Rerun 2 | 200, 11.1 s | **no**, Haiku only | 5,363 / 3,948 | **0** |
| Rerun 3 | 200, 12.7 s | **no**, Haiku only | 5,356 / 3,958 | **0** |

Field tally (draft after the verbatim check, compared with the PDF; counts only):

| Field | Before | Rerun 1 | Rerun 2 | Rerun 3 |
|---|---|---|---|---|
| Name, headline, language | 3/3 | 3/3 | 3/3 | 3/3 |
| Contacts | 4/4 | 4/4 | 4/4 | 4/4 |
| Section titles and order | 5/5 | 5/5 | 5/5 | 5/5 (title case, which the check allows; plus one untitled section, model, below) |
| Summary | ✓ | ✓ | ✓ | ✓ |
| Technical Skills (8 items in a 3-column grid) | 0/8 | **8/8** | **8/8** | **8/8** |
| Experience: entries, date ranges | 6/6, 6/6 | 6/6, 6/6 | 6/6, 6/6 | 6/6, 6/6 |
| Experience: title and organisation | 5/6 (entry 6 dropped) | entry 6 ✓ (`&`); entry 1 ✗, model (below) | entry 6's organisation shortened (below) | **6/6**, entry 6 complete with `&` |
| Experience: location | 1/6 | **6/6** | **6/6** | **6/6** |
| Experience: descriptions | first bullet of all 6 dropped | **all kept**: 24 bullets and 5 Stack paragraphs | **all kept** | **all kept** |
| Education | 1/1, all fields | 1/1, all fields | 1/1, all fields | 1/1, all fields |
| Languages (contains `&`) | dropped | **kept**, as 4 language–level entries | **kept**, as 4 entries | **kept**, as a list of 4 |

Model mistakes. The verbatim check flagged nothing, so the model invented no string. It made two structure choices:
- **Rerun 1:** entry 1 took the left cell's organisation as its title and left out the right cell's title. Entry 1's title and organisation had passed before, so they regressed in this run. Rerun 2 had the identical request and read the entry correctly, so the cause is model variance, not the extraction.
- **Rerun 2:** entry 6's organisation (two bold lines) kept only its first line and echoed `&amp;`. The builder decodes the entity: the stored document shows `&`, and no `&amp;` remains in either stored document. Part of this was the extraction's: the two lines came out as two blocks. IMP-02 review D1 found the gap and DD-IMP2-16 fixed it.
- **Rerun 3:** the summary paragraph appears twice, as an untitled section before the "Professional Summary" section and inside it. That repeats a string the CV holds. Nothing is invented and no field is lost, and the user sees both in the review before saving.

Correction to the 2026-11-21 record (IMP-02 DD-IMP2-07): the built contact's *text* was clean. Only the draft held
the `<a href>` markup, and the loss was the link's own target. IMP-02 keeps the target when it differs from the URL derived from the text (D4).
In every rerun the link contact's text equals its target's address, so `url` stays null and the URL is derived (D-01).

Result: reruns 1 and 2 have zero `not_in_source` warnings, but neither meets the whole pass rule (IMP-02 review D1):
rerun 1 regressed entry 1, and rerun 2 shortened entry 6's organisation. **Rerun 3 meets it: PASS** under IMP-02
AC-IMP2-06. It has zero `not_in_source` warnings, keeps every skill, first bullet and location, entry 6's whole title
and organisation, and Languages, and every field that passed before still passes. Live imports used: 6 of the
owner's 9 (3 here, 3 below).

## AC-IMP-09 live eval, reduced — 2026-11-21 (IMP-02 AC-IMP2-10)

The same stack at `a11f8bc`, one live import per file: 3 of the 6 that AC-IMP2-10 allows. All fixtures are synthetic.

| Fixture | Status, time | Escalated | Tokens (input / output) | Warnings | Field accuracy |
|---|---|---|---|---|---|
| `table-cv.pdf` (IMP-02) | 200, 7.2 s | no | 3,968 / 2,351 | 0 | 59 of 62 expected strings are exact fields. The other 3 are kept inside fields: the faculty and URL lines form one source line, and the Languages paragraph became 3 language–level entries. Sections 5/5, skills 8/8, experience 5/5 entries with every field, education 1/1. The "LinkedIn" contact is stored with its own target URL (D4). |
| `synthetic-cv.pdf` (IMP-01) | 200, 2.0 s | no | 2,535 / 395 | 0 | Name, headline, 2/2 contacts, the entry (title, organisation, location, `2024 - Present`), 2/2 bullets, the skill pair. One model mistake: the one-line summary became a section title with an empty body (the text is kept, in the wrong field). |
| `synthetic-cv.txt` (IMP-01) | 200, 3.0 s | no | 2,393 / 203 | 0 | All fields: name, headline, 2 contacts, the Summary paragraph, the Skills list of 2. |

Result: PASS for the reduced scope. Haiku passed all five live imports without escalation.
