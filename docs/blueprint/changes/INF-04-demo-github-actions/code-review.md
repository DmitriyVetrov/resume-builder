# INF-04 External review

Reviewer: Codex (`codex exec --sandbox read-only`, `.claude/review-prompt.md`), as in `docs/blueprint/AGENT-WORKFLOW.md`.

## R1 — 2026-12-04, range `main...HEAD` (at `5145dfc`)

| # | Severity | Finding | Resolution |
|---|---|---|---|
| 1 | major | `bootstrap.sh` cannot read the inputs on a fresh checkout: `terraform console` loads the (uninitialised) backend. | DD-INF4-09; TD-26 (real Terraform, backend block kept). |
| 2 | major | The inputs JSON with the alert e-mail is a plain variable, shown in the public run log. | DD-INF4-10; TD-22, TD-23, TD-25. |
| 3 | major | The SMTP application is owned only by whoever applied; switching identities loses access to it. | DD-INF4-11; `check_email_acs`, `entra_owner_invalid`, TD-25. |
| 4 | major | Bootstrap keeps extra deployment policies; a tag named `main` satisfies the check. | DD-INF4-12; TD-25 (wildcard, extra branch, tag `main`). |
| 5 | minor | `bootstrap.sh` (and `ci.sh`) not executable. | DD-INF4-13; TD-09. |

Verdict: FAIL

## D1 — 2026-12-04, range `5145dfc..1c7c329`

| # | Severity | Finding | Resolution |
|---|---|---|---|
| 1 | major | R1 #3 incomplete: the existing SMTP application's IDs are read from multi-line TSV with one `read`; the service principal's ownership is skipped. The stub hid it by printing both IDs on one line. | DD-INF4-14; TD-25 with realistic output and a failing lookup. |

The other four R1 fixes: no findings. Verdict: FAIL

## D2 — 2026-12-04, range `1c7c329..bd09d80`

Findings: **none.** The JSON lookup fixes the multi-field parsing defect, and a failed service-principal lookup now
stops the bootstrap.

Verdict: PASS

## Post-merge fix — 2026-12-04, range `main...fix/bootstrap-provider-registration` (DD-INF4-16)

Findings: **none.** No other direct `az` call of `bootstrap.sh` needs a provider that a new subscription leaves
unregistered (resource groups and RBAC are `Microsoft.Resources` and `Microsoft.Authorization`; Entra calls go to
Microsoft Graph).

Verdict: PASS

## Post-merge fix 2 — 2026-12-04, range `main...fix/oidc-immutable-subject` (DD-INF4-17)

No blocker, critical or major finding. One info: print az's failure output with the token redacted, in case a CLI
failure ever repeats it. Done test-first (TD-24 case "the login error repeats the token").

Verdict: PASS
