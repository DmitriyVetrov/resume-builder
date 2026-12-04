# INF-01 External review

Reviewer: Codex CLI 0.166.0, `codex exec --sandbox read-only` with `.claude/review-prompt.md` (ADR-051), plus a note
that the reviewer cannot reach Azure, Atlas or GitHub.

## R1 — full review, `git diff main...HEAD` at ee50e4c (2026-12-02)

Findings and verdict verbatim:

**Major — the cost estimate omits billable network resources.** [main.tf](/home/dmytro/git/work/resumiser/infrastructure/terraform/main.tf:191) creates an external Container Apps environment in a custom VNet. Azure says this configuration creates billable public IPs and a load balancer in the managed platform resource group, even when both apps scale to zero. The [README](/home/dmytro/git/work/resumiser/infrastructure/terraform/README.md:118) instead estimates **0–1 USD/month** and says those resources have no charge. For a stand left up for 2–3 months, the owner can incur costs outside that estimate. Calculate the Germany West Central prices and correct the estimate before deployment. I could verify the billing model, but not the owner’s regional price. [Azure VNet billing documentation](https://learn.microsoft.com/en-us/azure/container-apps/custom-virtual-networks)

**Major — the budget misses those platform charges.** [main.tf](/home/dmytro/git/work/resumiser/infrastructure/terraform/main.tf:380) scopes the only budget to `<prefix>-demo`, while the environment places its managed resources in `<prefix>-demo-platform` ([main.tf](/home/dmytro/git/work/resumiser/infrastructure/terraform/main.tf:200)). If those resources accrue charges, they do not count toward the promised 50% and 100% alerts. Add a cost guard covering the platform group as well, and test that scope. [Azure managed-resource documentation](https://learn.microsoft.com/en-us/azure/container-apps/custom-virtual-networks)

**Minor — a registry outage is reported as a private package.** [up.sh](/home/dmytro/git/work/resumiser/scripts/demo/up.sh:49) treats every failed anonymous manifest request, including a timeout or GHCR 5xx response, as a visibility failure. Under either failure, the operator is told to change package visibility even if it is already public. Distinguish an authorization response from transport and server failures.

The recorded red run failed on assertions, and the reviewed green-stage test edits did not show a weakened acceptance check. The cited Azure documentation supports the cost findings; no live Azure, Atlas or GitHub deployment was verified.

Verdict: FAIL
### Operator: what was fixed after R1

Both major findings and the minor one were fixed test-first (red, then green, in `test-results.md`).

1. **Cost estimate.** Confirmed against Microsoft's documentation: an external environment in a custom VNet is billed
   for one standard load balancer and two standard static public IPs, in the platform group, at any number of
   replicas. Germany West Central retail prices (prices.azure.com, 2026-12-02): 0.025 USD/h and 2 × 0.005 USD/h,
   about 25.5 USD a month. The README's cost section now states about 26 USD a month while the stand exists, with
   each item's price. It drops the wrong "pause for free" advice and recommends `down` between test rounds. TD-15
   requires the cost section to name the load balancer, the public IPs and the figure. The VNet itself stays, because
   the owner decided it (DD-INF-21); dropping it is put to the owner in the report.
2. **Budget scope.** The resource-group budget became one subscription budget filtered by `ResourceGroupName` to
   `<prefix>-demo` and `<prefix>-demo-platform`, the name the environment is given (DD-INF-14). `check_budget` now
   requires exactly that scope, and its mutation removes the platform group from the filter.
3. **Registry outage read as a private package (minor).** `anonymous_pull` returns 0 (pullable), 1 (401/403/404:
   private) or 2 (no connection, timeout, 5xx). On 2, `up` stops with "could not ask ghcr.io … try again" and leaves
   Azure unchanged. TD-16 covers a 503, a failing token request and a transport error.

Fixed in the same pass, from the acceptance walk with real binaries (DD-INF-22, same class of fault: trusting an
external command's exit status): missing inputs no longer make `terraform console` prompt; Terraform's own validation
message reaches the owner; and `test.sh` with no stand fails at once instead of waiting out its timeout (TD-17,
TD-18).

## D1 — delta, `git diff ee50e4c..HEAD` at 8826833 (2026-12-02)

Findings and verdict verbatim:

No findings in `ee50e4c..HEAD`. The delta addresses the three R1 findings, and the added script tests cover the acceptance-walk faults with a recorded red run before green. I did not run the suite or verify a live deployment; this review was read-only, with no Azure, Atlas, or GitHub access.

Verdict: PASS
