# INF-02 Acceptance

Walked on 2026-12-02, as for INF-01: configuration evidence (the Terraform toolchain, mocked `terraform test`, the
policy checks over the mocked apply), the scripts with stub binaries and against local fakes, and facts checked
against their sources (the azurerm 4.81.0 source for the platform group, `Program.cs` and `AccountEndpoints.cs` for
the forwarded headers and the login limit). **No live stand was created**; that is billable and the owner's first
step.

External review: R1, D1, D2 and D3 FAIL (each fixed test-first); D4 PASS, in the extra round of owner decision O-2
(`code-review.md`).

| ID | Pri | Result | Evidence |
|---|---|---|---|
| AC-INF2-01 no network of ours | Must | PASS | `check_network` (TD-02, TD-04): no VNet, subnet, public IP, load balancer, NAT gateway or NSG; the environment has no subnet, no internal load balancer and no platform group name. Its mutation (an added public IP) is caught (TD-03). `terraform validate` is clean. |
| AC-INF2-02 trust every address | Must | PASS | `check_api_settings`: `__0 = 0.0.0.0/0`, `__1 = ::/0`; the names equal `main.bicep`'s plus `ReverseProxy__TrustedNetworks__1`, and nothing else differs. |
| AC-INF2-03 budget | Must | PASS | `check_budget`: the filter holds the demo group only; a budget without a filter is caught. |
| AC-INF2-04 records | Must | PASS | The README states the cost (0 to 1 USD), why the VNet is gone, and the risk as anyone's (TD-15). ADR-058 Amendment 1, the decision-register row, the manual guide pointer and `CLAUDE.md` are updated. |
| AC-INF2-05 INF-01 tests | Must | PASS | The INF-01 suite, amended and extended: 21 tests OK; `terraform test` 26/26. |
| AC-INF2-07 forged-header probe and observed address | Must | PASS | TD-19: the probe passes for an ingress that appends the real address and fails, with the risk named, for one that passes a forged address; it runs after the smoke test. TD-19 also checks that the probe collects one distinct trace ID per 401 and stops on a missing or malformed one. TD-20: the audit-log check waits for the line of every probe trace and judges only those. It passes for globally reachable IPv4 and IPv6 addresses, also when lines arrive in parts. It fails on a late line with the ingress's address (review D3), on internal, documentation, multicast, reserved, non-address, forged and IPv4-mapped forged addresses, and on logs without all the traces. |
| AC-INF2-06 live: MCP over HTTPS, smoke, probe | Should | **BLOCKED** | The owner's first `scripts/demo/up.sh`. Its last stage, `test.sh`, covers all three: the smoke test's OAuth-metadata step needs the API to see HTTPS, and the probe checks the ingress. |

Not verifiable offline:
- That Azure bills no load balancer or public IP for an environment in the managed network. Microsoft's billing page
  ties them to your own VNet; check Cost analysis a day after the first `up`.
- How Azure's ingress treats `X-Forwarded-For`. `test.sh` now checks it on every run, both ways: a forged address
  is ignored, and the API records the caller's public address (review R1 and D1).
- That the audit line's format in Log Analytics matches the query's `parse`, and that the logged TraceId equals the
  401's `traceId`. Both follow the code: `SafeLogs.Audit` for the format, and `Activity.Current?.Id ?? ctx.TraceIdentifier`
  in both `Audit` and `ProblemWriter`. If no line matches, the check fails as "did not reach Log Analytics" rather
  than passing.
