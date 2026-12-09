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

## Post-merge fix 3 — 2026-12-05, range `main...fix/aca-environment-mode` (DD-INF4-18)

| # | Severity | Finding | Resolution |
|---|---|---|---|
| 1 | major | `sensitive_body` is write-only in azapi 2.14 and needs Terraform 1.11+, while the module still declares `>= 1.9.0` and the README 1.9. | `required_version = ">= 1.11.0"`, README and suite comments; TD-00 asserts both (test-first). |
| 2 | info | No regression check that the workspace key goes in `sensitive_body`; the mocked state cannot show write-only values. | TD-00 asserts it on the configuration: not in `body`, wired in `sensitive_body`. |

Otherwise the body, domain export, migrated references and the documented down-then-up path are consistent with
DD-INF4-18. Verdict: FAIL

### D1 — 2026-12-05, range `c464769..1f795a7`

Findings: **none.** Terraform now requires 1.11.0 or newer, and TD-00 asserts the workspace key's placement in
`sensitive_body`.

Verdict: PASS

## Post-merge fix 4 — 2026-12-05, range `main...fix/down-without-images` (DD-INF4-19)

| # | Severity | Finding | Resolution |
|---|---|---|---|
| 1 | major | `${OWNER,,}` needs Bash 4; on macOS's Bash 3.2 `down` stops with `bad substitution` before Terraform runs. `github_owner` is lowercase by validation already. | `$OWNER`; TD-09 now rejects Bash 4 syntax in every demo script (test-first). |

Otherwise the placeholders match both image validations and reach only `destroy`; `test.sh` and bootstrap's state
migration need no image values. Verdict: FAIL

### D1 — 2026-12-05, range `f73eeb8..HEAD`

Findings: **none.** The Bash 3.2 incompatibility is resolved and the placeholder digests stay valid; the new check
rejects the earlier script and passes the current ones.

Verdict: PASS

## Post-merge fix 5 — 2026-12-09, range `main...fix/mail-delivery-diagnostics` (DD-INF4-20)

| # | Severity | Finding | Resolution |
|---|---|---|---|
| 1 | minor | `test-results.md`: the red run reports five failures and promises to name the fifth, but the green record says its log was lost; reproduce the red run with retained output. | Reproduced on `100571c` with the log kept: the fifth is `HostTests.ReadinessSucceedsWhenPinnedMongoResponds`, `ENV_MISSING RESUMISER_MONGO_IMAGE` (set only by `scripts/ci/backend.sh`); record corrected. |

No blocking implementation findings: the change stays in DD-INF4-20's allowed scope, preserves the alert parser, and
logs only exception types and status codes; existing tests unchanged. The reviewer's sandbox could not run .NET.

Verdict: PASS
