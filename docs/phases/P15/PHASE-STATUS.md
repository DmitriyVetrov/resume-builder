# P15 Status

Status: COMPLETED_WITH_APPROVED_EXCEPTIONS
Dependencies: P14 (COMPLETED)
Architect: operator (ADR-051)
Test Architect: operator (ADR-051)
Developer: operator (ADR-051)
Reviewer: Codex, external (ADR-051)
QA: operator (ADR-051)

## Gate evidence
- [x] Architecture plan approved (step 1, under delegation)
- [x] Test plan approved (step 3, under delegation)
- [x] Tests authored first (where applicable)
- [x] Implementation complete
- [x] Relevant test suites pass
- [ ] Code review PASS (not reached: last verdict FAIL; review of the delta-7 fixes waived by the owner, DD-P15-42)
- [x] QA acceptance PASS
- [x] ADR/traceability/docs updated
- [x] No blocker/critical issue

## Stopped at IN_REVIEW (2026-11-22, ADR-051 §C.6)

The external review's delta ceiling (Amendment 2: one full review, three deltas) is reached with one major finding standing in `review/code-review.md` (delta 3: the rollback-target guard blocked an explicit rollback of a mixed pair). The operator fixed it test-first (DD-P15-35, PL06) but cannot have it re-reviewed. Owner decision needed: lift the ceiling for one more delta over `scripts/release/deploy.sh`, `scripts/release/rollback.sh` and PL06, or waive the remaining review. Steps 7 (acceptance) and 8 (gate) have not run.

## Update 2026-11-23: delta 4 (owner decision DD-P15-36)

The owner authorised one wide delta at `xhigh`. It returned `Verdict: FAIL` with one major (a matching release tag that is no commit SHA) and minors, all fixed test-first with a stateful state-matrix test (DD-P15-37) and the deploy drill rerun PASS. Not re-reviewed. The phase remains `IN_REVIEW`; owner decision needed again: one more delta over the same files, or waive.

## Update 2026-11-23: delta 5 paused (Codex usage limit)

Delta 5 (owner decision DD-P15-38: `gpt-5.6-terra`, `ultra`) did not run: Codex answered "You've hit your usage limit … try again at Nov 25th, 2026 9:59 PM" (the account is on ChatGPT, not Plus). Per AGENT-WORKFLOW "External review", a review that cannot run pauses step 6 and does not license skipping it. Resume: run delta 5 with the command recorded for DD-P15-38 once the limit resets or the account is upgraded; nothing else in the phase has changed.

## Update 2026-11-23: delta 5 FAIL (blocker)

Delta 5 ran on `gpt-6.2-astra` at `xhigh` (DD-P15-39): one blocker (the deploy preflight misreads Azure CLI's TSV and refuses every normal second deployment; confirmed), eight majors and one minor, all in the release automation (`scripts/release/`, runbook §10–§11). Nothing changed yet; owner decision needed on how to proceed.

## Update 2026-11-23: delta 6 FAIL

After the owner's simplification (DD-P15-40), delta 6 (`gpt-6.2-astra`, `xhigh`) confirmed delta 5's blocker and four majors moot and raised nine new majors and two minors in the release automation (records on hosted runners, Key Vault bootstrap, registry lookup, digest source, image validation, record parsing, final write, smoke diagnostics). Owner decision needed.

## Update 2026-11-23: delta 7 FAIL

Final delta of the round (DD-P15-41): delta 6's fixes confirmed; five majors (test strength found by the reviewer's mutation runs, first-release prerequisites for Atlas and the e-mail domain, a runbook command printing a secret, registry-address limits) and three minors remain. Owner decision needed.

## Update 2026-11-23: delta 7 fixed, review waived by the owner (DD-P15-42)

All eight delta-7 findings fixed test-first; the owner waived the independent review of these fixes. Next: full suite, step 7 (acceptance), step 8 (gate).

## Gate (2026-11-23)

`python3 scripts/phase-handoff-check.py --phase P15 --gate` on `38ccf1e`: check-blueprint OK, scope OK, **suite green (14 commands)**, required artifacts present; `VERDICT P15 review=FAIL` and `VERDICT P15 qa=FAIL`, so RESULT FAIL. The QA item was a wording defect: a sentence of `qa-report.md` held the words "verdict" and "FAIL"; it was reworded and the gate's own `verdict()` now reads `qa=PASS` (checked by calling it directly; the suite was not rerun for a wording change). The review item stands as the reviewer wrote it.

**Approved exception (owner, DD-P15-42):** the independent review of the fixes to delta 7's findings is waived by the owner; the review record's last verdict is the reviewer's `FAIL` of delta 7, every finding of which is fixed test-first and covered by the suite above. Under PHASE-GATES the phase closes as `COMPLETED_WITH_APPROVED_EXCEPTIONS`. Go-live items and manual checks remain open in `docs/operations/release-checklist.md`.
