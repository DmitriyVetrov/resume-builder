# CI-01 — E2E on demand

- Status: **merged** into `main` (2026-12-04).
- Decision: owner, 2026-12-04. On GitHub (`DmitriyVetrov/resume-builder`), `rich-text.spec.ts` T03 ("adds, edits and
  removes a link…") failed in each of the last three CI runs on Chromium (the URL field of the link dialog stays empty
  after Ctrl+K on an existing link), while the other 577 E2E tests pass; it passes on the operator's workstation
  (P14). Offered a quarantine of T03, a fix first, or E2E on demand, the owner chose **E2E on demand**.
- Change: the `e2e` job of `.github/workflows/ci.yml` runs only on `workflow_dispatch` (Actions → CI → Run workflow).
  `backend`, `frontend`, `integration` and `security` still run on every push to `main` and every pull request. No
  test is changed or skipped; `scripts/ci/local.sh e2e` and the phase suites run E2E as before.
- Open: T03 on the GitHub runner is not investigated. Until it is, a UI regression is caught only by a manual run.
- Test: `tests/infrastructure/test_static_policy.py` asserts the `e2e` job's only condition and that no other job has one.

| Step | Command | Exit | Result |
|---|---|---|---|
| Red | `python3 -B -m unittest test_static_policy` (in `tests/infrastructure`) | 1 | 2 failures, assertions: the `e2e` job has no `workflow_dispatch` condition (`test_workflow_policy`, and the base of `test_workflow_negative`). |
| Green | `python3 -B -m unittest test_static_policy test_scanners`; actionlint on `ci.yml` | 0 | 24 tests OK; actionlint clean. |
