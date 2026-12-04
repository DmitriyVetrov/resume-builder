# IMP-02 — External review

Reviewer: Codex (codex-cli 0.166.0), `codex exec --sandbox read-only` with `.claude/review-prompt.md` (AGENT-WORKFLOW
step 6). Input: the diff range only, which holds no reference-CV content (handoff §2; the pre-review privacy check in
`test-results.md`).

## R1 — full review, `git diff e860a0e..b297601`

Reviewer output, verbatim:

**Major — AC-IMP2-06 remains unresolved.** [IMP-01 `qa-report.md:15`](/home/dmytro/git/work/resumiser/docs/blueprint/changes/IMP-01-cv-import/qa-report.md:15) still records the reference-CV run as **FAIL**: 21 strings were dropped. IMP-02’s test results record synthetic-fixture and whole-job checks, but no rerun against the reference CV with the owner’s key. That run is a Must criterion, so the required fix is to rerun it, record the string tally and update the QA verdict; fix any remaining dropped strings.

I found no weakened IMP-01 tests in this diff. The entity check decodes the four entities once, and the added negative cases cover tag injection and near-matches. Characterization goldens cover the existing layouts. The eight known `P06FixtureTests` failures are documented as present on `main` and `feat/cv-import`; I did not count them as findings.

Verdict: FAIL

Operator note: the finding is the acceptance run (AC-IMP2-06), which the plan puts after the review. It is run next
with the owner's key (handoff §5); its result goes to IMP-01's `qa-report.md`, and the delta review covers it.

## D1 — delta, `git diff a11f8bc..01e2efe`

Reviewer output, verbatim:

**Major — AC-IMP2-06 is recorded as passing despite documented regressions.** [qa-report.md](/home/dmytro/git/work/resumiser/docs/blueprint/changes/IMP-01-cv-import/qa-report.md:92) says rerun 1 omitted a title that had passed before, and rerun 2 shortened an organisation. AC-IMP2-06 requires previously passing fields not to regress and requires the affected entry’s title and organisation; zero `not_in_source` warnings alone does not establish that. The report also still marks AC-IMP-08 **FAIL** and says it is open at lines 15 and 20, despite the new PASS at line 106. Record the criterion as unresolved until a run satisfies its full pass rule, then update the acceptance summary consistently while keeping the first run as history.

Verdict: FAIL

Operator note: accepted. The pass rule is read in full: zero `not_in_source` **and** no regressed field, **and** entry
6's whole title and organisation. Rerun 1 regressed entry 1, a model choice on a byte-identical request. Rerun 2
kept only the first line of entry 6's two-line organisation. That part is the extraction's: the two bold lines came
out as two blocks, because IMP-01's continuation rule wants four words before a wrapped line that starts in capitals.
Fixed under DD-IMP2-16, test first (T-09, red then green). A third live import follows, and the acceptance
summary (AC-IMP-08 row, verdict line) is updated only once a run meets the whole rule.

## D2 — delta, `git diff 01e2efe..2b3811d`

Reviewer output, verbatim:

No findings. The change adds T-09 for the short wrapped cell text and limits the continuation rule to lines in the same cell. The updated acceptance records distinguish reruns 1 and 2, which failed the full pass rule, from rerun 3, which they record as passing. I did not run tests.

Verdict: PASS

Operator note: the external review closes at D2 (ADR-051 Amendment 2), two deltas of three.
