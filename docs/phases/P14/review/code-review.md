# Code Review

External reviewer: Codex CLI 0.166.0, `codex exec --sandbox read-only` with `.claude/review-prompt.md` (AGENT-WORKFLOW "External review"), 2026-11-22.

## Full review — `git diff main...HEAD` at `328c7a6`, plus the `main` commits `9301d99` and `f519e54` (DD-P14-21)

Reviewer output, verbatim:

- **Major — AC-P14-06 phone PDF export is not exercised:** At 390 px and 768 px, the test checks that Export PDF is visible but only clicks Export TXT. A PDF button that is visible but disabled or fails to download would still pass. Click Export PDF at both widths and assert the download. [responsive.spec.ts](/home/dmytro/git/work/resumiser/tests/e2e/responsive.spec.ts:51)

- **Major — AC-P14-07 does not cover all dialogs or widths:** The dialog audit runs only at 1280 px and omits the photo crop and account data-export re-authentication dialogs. An axe violation in either dialog—or in the audited dialogs at 390 px—would not fail this coverage. Add axe checks for the required dialogs in both themes and at both widths. [a11y-audit.spec.ts](/home/dmytro/git/work/resumiser/tests/e2e/a11y-audit.spec.ts:41), [acceptance-criteria.md](/home/dmytro/git/work/resumiser/docs/phases/P14/acceptance-criteria.md:13)

Verdict: FAIL

### Operator notes (after the reviewer's verdict)

Both findings are coverage gaps in P14's own tests; the product passed the added checks at once.

1. AC-P14-06: RV02 now clicks Export PDF at 390 and 768 px and asserts the download (`.pdf` name, `%PDF-` header), before Export TXT (`tests/e2e/responsive.spec.ts`). Passes in Chromium, Firefox and WebKit.
2. AC-P14-07: AX02 now runs at 1280 **and** 390 px in light and dark, and adds the data-export re-authentication dialog, the photo crop dialog (opened by an upload) and the photo removal dialog to the create, delete, theme menu, password, account deletion and version history dialogs (`tests/e2e/a11y-audit.spec.ts`). Passes in Chromium (31.2 s); the matrix is Chromium-only by DD-P14-07, as before.

## Delta 1 — `git diff 328c7a6..c6a80ce -- tests/e2e/responsive.spec.ts tests/e2e/a11y-audit.spec.ts`

Reviewer output, verbatim:

No findings. The delta adds PDF download and `%PDF-` signature assertions at both phone widths, and extends AX02 to audit the missing dialogs in both themes at 1280 and 390 px. It does not weaken or skip existing checks.

Verdict: PASS

### Operator notes

No follow-ups. One delta of the three allowed (ADR-051 Amendment 2).

## Delta 2 — `git diff c1be387..61832c1 -- tests/e2e docs/phases/P14/tests/suite.cmd docs/phases/P14/architecture/phase-plan.md docs/phases/P14/decisions.md`

After the green handoff check (DD-P14-22). Reviewer output, verbatim:

No findings in the requested delta. The three timeout increases retain the existing assertions, and `suite.cmd` preserves each long job’s output while propagating failures through `pipefail`. Scope documentation matches the recorded DD-P14-16 exception.

`git diff --check` passed. I did not run the test suites.

Verdict: PASS

### Operator notes

No follow-ups. Two deltas of the three allowed.
