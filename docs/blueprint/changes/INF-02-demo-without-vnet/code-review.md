# INF-02 External review

Reviewer: Codex CLI 0.166.0, `codex exec --sandbox read-only` with `.claude/review-prompt.md` (ADR-051).

## R1 — full review, `git diff main...HEAD` at 757ad48 (2026-12-02)

Findings and verdict verbatim:

**Major — residual risk understates who can exploit it.** [infrastructure/terraform/README.md](/home/dmytro/git/work/resumiser/infrastructure/terraform/README.md:137) says a *tester* could forge forwarded headers and frames acceptance around known testers. The API has public external ingress with no IP restriction ([main.tf](/home/dmytro/git/work/resumiser/infrastructure/terraform/main.tf:204)), while the new settings trust forwarded headers from every address. An unknown internet client can reach that ingress too. If ingress passes a forged address as the last `X-Forwarded-For` value, that client can evade per-address limits and alter the audit address. State the risk as applying to any public caller, and verify ingress header handling during the first live run before claiming that `ForwardLimit = 1` makes the last address authentic.

The static diff shows no application or production deployment changes. The red and green records are in separate commits; I did not rerun their tests or reach Azure, so OAuth seeing HTTPS remains unverified until the planned live check.

Verdict: FAIL
### Operator: what was fixed after R1

Fixed test-first, as a class (DD-INF2-06):
1. **Who can exploit it.** Every record that said "a tester" now says the stand is public and anyone on the internet
   can send a forged header: the README, ADR-058 Amendment 1, `plan.md`, DD-INF2-02 and the comment in `main.tf`.
   TD-15 requires "anyone on the internet" and forbids "A tester who forges".
2. **The unverified assumption is now checked on every run.** `scripts/demo/test.sh` ends with
   `forwarded_header_probe`: 25 failed logins for fresh `@example.invalid` addresses, each with another forged
   `X-Forwarded-For`, must reach the API's per-address login limit (10 a minute, checked before the per-account limit).
   No 429 means a forged address reached the API, and the test fails with "the ingress honours a forged
   X-Forwarded-For … Do not give this stand to testers". TD-19 runs the probe against a local fake of the limit in both
   modes and checks that it runs after the smoke test.

## D1 — delta, `git diff 757ad48..HEAD` at f8ac1a9 (2026-12-02)

Findings and verdict verbatim:

**Major — the probe cannot verify that Azure appends the caller’s real address.** [scripts/demo/lib.sh](/home/dmytro/git/work/resumiser/scripts/demo/lib.sh:115) treats any 429 within 25 logins as proof. If the ingress strips `X-Forwarded-For` and the API sees the ingress’s fixed address, the 11th login also returns 429 and the probe passes. Testers would then share an address limit, and the audit log would record the ingress address. [TD-19](/home/dmytro/git/work/resumiser/tests/infrastructure/test_terraform_demo.py:1065) does not exercise that state. Add a live check that compares the API’s observed address with the caller’s address, or test from two known distinct public addresses and verify their limits remain independent. The live Azure check remains outstanding.

Verdict: FAIL
### Operator: what was fixed after D1

Fixed test-first (DD-INF2-07). After the probe, `test.sh` reads the address the API itself records. Each failed login
writes `security_audit login failure - <trace> <ClientIp> <at>`; `observed_address_check` queries those lines in Log
Analytics through `az rest`, using the new output `log_analytics_workspace_id`, and polls for at most
`DEMO_LOG_TIMEOUT`. Every address since the probe must be public and none of the forged `203.0.113.x`. An internal
address, private, carrier-grade NAT or link-local, IPv4-mapped forms included, means the ingress replaced the header,
and the test fails saying so. TD-20 covers a public IPv4 and IPv6 address (pass), an internal address, an IPv4-mapped
internal address and a forged address (fail), and no record before the timeout (fail). TD-15 requires the README to
explain the check. The README's troubleshooting table names each failure and what to do.

## D2 — delta, `git diff f8ac1a9..HEAD` at a567edf (2026-12-02)

Findings and verdict verbatim:

**Major — the audit query can pass before it sees a probe login.** [lib.sh](/home/dmytro/git/work/resumiser/scripts/demo/lib.sh:153) includes the minute before the probe and accepts the first nonempty result. The smoke test immediately before the probe makes a failed login. If that audit line arrives first, a public address from the smoke test can make the check pass while the probe’s lines are still missing. Restrict results to the probe’s login events and wait for evidence that at least one of them arrived; add that ordering case to TD-20.

**Major — the address check accepts addresses that are not public callers.** [lib.sh](/home/dmytro/git/work/resumiser/scripts/demo/lib.sh:128) accepts reserved and multicast ranges, and line 165 misses a forged address in IPv4-mapped form. [TD-20](/home/dmytro/git/work/resumiser/tests/infrastructure/test_terraform_demo.py:1096) even treats documentation-only IPv4 and IPv6 addresses as public. An audit result in one of those ranges can therefore produce `TEST PASS`. Parse and normalize the address, reject non-public ranges and every normalized forged probe address, then test those cases.

The KQL field order matches `SafeLogs.Audit` and its login call. I could not verify Log Analytics behavior or the live ingress from this environment.

Verdict: FAIL
### Operator: what was fixed after D2

Both majors were fixed test-first, as a class (DD-INF2-08):
1. **Ordering.** The probe counts its 401s (`PROBE_FAILURES`, one audit line each) and stops on any other status. The
   check waits until Log Analytics holds at least that many failure lines since the probe began. With fewer than 5
   401s the smoke test's one line could stand in for the probe's, so the check reports "inconclusive" and asks for a
   re-run. TD-20 adds a smoke-only first answer (it waits, then passes), a smoke-only log (fails at the timeout) and
   an inconclusive probe (fails before any query). TD-19 checks the count (10) and that an unexpected status fails.
2. **Classification.** The hand-written ranges gave way to Python's `ipaddress` (IANA special-purpose registries),
   with IPv4-mapped forms normalised and the probe's `203.0.113.0/24` reported as forged in any form. TD-20 now passes
   only real global addresses and fails documentation, carrier-grade NAT, unique-local, multicast, reserved,
   non-address, forged and IPv4-mapped forged addresses.

## D3 — delta, `git diff a567edf..HEAD` at 757145a (2026-12-02)

Findings and verdict verbatim:

**Major — the audit check can still pass before all probe lines arrive.** [scripts/demo/lib.sh](/home/dmytro/git/work/resumiser/scripts/demo/lib.sh:166) counts every failed login in a window that also includes the smoke test, then accepts a total equal to the probe’s 401 count. With 10 probe 401s, the smoke line plus nine public-address probe lines satisfies the threshold. If the remaining probe line records an internal or forged address and arrives later, `test.sh` reports `TEST PASS`. [TD-20](/home/dmytro/git/work/resumiser/tests/infrastructure/test_terraform_demo.py:1106) does not test that partial-arrival case. Collect each 401 response’s `traceId`, which the login handler includes in its audit line, and wait for and classify every matching probe line.

**Info — the allowed-path record omits the scripts changed by this fix.** [plan.md](/home/dmytro/git/work/resumiser/docs/blueprint/changes/INF-02-demo-without-vnet/plan.md:60) does not list `scripts/demo/**`, although this delta changes `lib.sh` and `test.sh`. Update the plan’s allowed paths to record that scope.

I reviewed the delta read-only. I did not run the suite or verify Azure behavior.

Verdict: FAIL
### Operator: stopped at the delta ceiling (ADR-051 Amendment 2)

D3 is the third delta, and its major finding stands, so the change stops here: the branch is **not merged**, and the
finding goes to the owner, who alone lifts the ceiling or waives the review. Nothing was changed after D3.

Standing finding: `observed_address_check` counts every failed-login line in a window that also holds the smoke
test's line. So it can pass while one probe line, possibly with an internal or forged address, is still on its way
to Log Analytics. The fix the reviewer names is exact and small. Each 401 body carries `traceId` (`ProblemWriter`),
and the audit line carries the same value (`Activity.Current?.Id ?? ctx.TraceIdentifier` in both). The probe would
collect the 401s' trace IDs, and the check would wait for exactly those lines and classify exactly those addresses.
Follow-up with it: list `scripts/demo/**` among the allowed paths in `plan.md` (D3, info).

### Operator: the D3 finding fixed in the round the owner added (O-2, 2026-12-02)

The owner lifted the ceiling by one round. Fixed test-first (DD-INF2-09). The probe collects the `traceId` of each
401 (`PROBE_TRACES`; a missing, repeated or malformed ID stops it). The check asks for exactly those traces, filters
the answer again, waits until every trace is present, and only then judges their addresses. Lines of other requests
neither count nor fail. TD-20 holds D3's case: nine public lines and the smoke line first, then a late tenth line with
the ingress's address, which fails. The D3 info item is done too: `plan.md` lists `scripts/demo/**`.

## D4 — delta, `git diff 757145a..HEAD` at 9917116 (2026-12-02; the extra round of owner decision O-2)

Reviewer for this round: Codex CLI with the owner's configuration, model `gpt-6-astra`, reasoning effort `low`.
Findings and verdict verbatim:

No findings in `757145a..HEAD`. D3’s trace-correlation defect and allowed-path omission are resolved. The backend emits matching response/audit IDs; the check waits for every probe ID and judges only matching lines. TD-20 covers the late tenth-line regression.

Both shell syntax checks, `git diff --check`, and four read-only, in-memory audit-check cases passed. I did not rerun the full suite or verify Azure/Log Analytics behavior.

Verdict: PASS
