# IMP-02 Acceptance

Walked on 2026-11-21 from `test-results.md`, `code-review.md` and IMP-01's `qa-report.md` (the AC-IMP-08 rerun and
the reduced live eval). Branch `feat/cv-import-quality`. The reference CV was used only in the live run. Nothing of
it is in the repository.

| ID | Pri | Result | Evidence |
|---|---|---|---|
| AC-IMP2-01 entity decoding, single pass, no new leniency | Must | PASS | E-01…E-07 (E-04 refined under DD-IMP2-08, stricter than the plan's wording); V-01…V-10 unchanged and passing. |
| AC-IMP2-02 table layout | Must | PASS | T-01…T-06 on `table-cv.pdf`: each row reads organisation, location, dates, then title and bullets; two-line locations consecutive; row 4 continues on page 2 before row 5. T-07 (heading close under a table) and T-09 (short name wrapped in a cell) added. |
| AC-IMP2-03 grid layout | Must | PASS | G-01…G-04: 8 items, row-major, empty last cell harmless, split label one item. |
| AC-IMP2-04 deterministic bridge | Must | PASS | K-01 golden `table-cv.source.txt` (reviewed); K-02; backend K-03 (every expected string and title verbatim), K-04 (5 near-misses rejected), K-05. |
| AC-IMP2-05 no regression | Must | PASS | C-01 × 12 byte-identical with the S0 goldens captured from the unchanged code (no intended difference); C-02; every IMP-01 frontend, backend and import E2E test passes unedited. |
| AC-IMP2-06 AC-IMP-08 rerun | Must | PASS | IMP-01 `qa-report.md`, "AC-IMP-08 rerun": zero `not_in_source` warnings on all three reruns (21 before). Rerun 3 meets the whole rule, with every skill, first bullet and location, entry 6's title and organisation, and Languages. Reruns 1 and 2 are recorded as found: a model regression on entry 1, and a split organisation that DD-IMP2-16 fixed. Haiku passed without escalation each time. |
| AC-IMP2-07 contact link target | Should | PASS | L-01…L-04; live: the table CV's "LinkedIn" contact stored with its own target. |
| AC-IMP2-08 fallback entries from table rows | Should | PASS | F2-01…F2-03; F-01…F-10 unchanged. |
| AC-IMP2-09 scope | Must | PASS | No contract, prompt, model request or dependency change; P02 suite 67/67; frontend job 649 tests; import E2E 12/12 in three browsers; W-IMP-01 passes. Backend job: 8 `P06FixtureTests` fail identically on `main` and `feat/cv-import`, named and not fixed (`test-results.md`). Diff inside the allowed paths. |
| AC-IMP2-10 live eval | Should | PASS | 3 synthetic files live, zero warnings, no escalation; accuracy and tokens in IMP-01 `qa-report.md`. 6 of the owner's 9 live imports used in total. |

External review: R1 FAIL (the live run was still to come), D1 FAIL (the whole pass rule; DD-IMP2-16), **D2 PASS** (`code-review.md`).

Known limits:
- Layout analysis stays heuristic. A band needs a gutter of 1.5 em and ends at a gap of more than 1 em. A table
  whose rows are more than 1 em apart is read row by row as separate bands, which gives the same order. A heading set
  less than 1 em under a table is caught only when it is bold after non-bold text or set larger (T-07).
- The model still varies between runs on the same source: rerun 1 took an organisation for a title, and rerun 3
  repeated the summary. Nothing was invented, and the user reviews everything before saving.
