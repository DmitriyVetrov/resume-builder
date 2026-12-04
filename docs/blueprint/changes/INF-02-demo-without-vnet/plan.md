# INF-02 — Demo stand without its own VNet

- Status: **merged** into `main` (2026-12-02). Review: R1, D1, D2 and D3 FAIL, all fixed; D4 PASS in the extra round the
  owner allowed (O-2). Acceptance PASS for every Must (`qa-report.md`); AC-INF2-06, the live run, is the owner's first `up`.
- Branch: `feat/demo-without-vnet` from `main` (`9aa5a29`). Review range: `main...HEAD`.
- Decision: owner decision O-1 of 2026-12-02 ([decisions.md](decisions.md)), recorded as
  [ADR-058](../../decisions/ADR-058-terraform-demo-stand.md) Amendment 1.
- Follows INF-01 (`docs/blueprint/changes/INF-01-terraform-demo-stand/`, merged). Not a phase; same step order and
  records as INF-01, in proportion. Production (`infrastructure/azure/`, `scripts/release/`) and the application code
  are unchanged.

## Goal

The demo stand without the fixed cost of its own VNet: about 25.5 USD a month for a standard load balancer and two
standard static public IPs, billed at any number of replicas (INF-01 DD-INF-21). Everything else keeps working,
including the MCP connector and its OAuth endpoints, which in Production accept HTTPS only.

## Why one setting carries it

TLS ends at the Container Apps ingress, which forwards the request with `X-Forwarded-Proto` and `X-Forwarded-For`.
The API honours these headers only from proxies in `ReverseProxy:TrustedNetworks` (Program.cs, DD-P13-20). With its
own VNet, that is the apps' subnet. Without one, the ingress's addresses are unknown. An untrusted proxy makes the
API see plain HTTP from one address, and that breaks four things:
- OpenIddict rejects `/oauth/*` and `/.well-known/` in Production, so MCP and the smoke test's OAuth step fail.
- The API sends no HSTS (the smoke test checks it).
- Every tester shares the per-address limits: login 10 a minute, sign-up and reset mails 5 in 10 minutes, 600
  requests a minute.
- The audit log records the proxy, not the person.

Trusting every address (`0.0.0.0/0`, `::/0`) restores all four with configuration only. ASP.NET Core keeps
`ForwardLimit = 1`, so it reads only the last `X-Forwarded-For` entry, which should be the one the ingress adds.
Nothing reaches the container except through the ingress. Residual risk: the stand is public, so **anyone** can send
a forged header. If the ingress passed it through, the caller could choose the address the API sees, evade
per-address limits and blur the audit log. Whether it does cannot be checked offline, so `test.sh` probes it on every
run (review R1, DD-INF2-06). The owner accepted the remaining risk for a closed beta. Production keeps the subnet.

## Acceptance criteria

| ID | Pri | Criterion |
|---|---|---|
| AC-INF2-01 | Must | No `azurerm_virtual_network`, `azurerm_subnet`, public IP, load balancer or NAT gateway. The environment has no `infrastructure_subnet_id`, no internal load balancer and no platform group name. |
| AC-INF2-02 | Must | The API trusts forwarded headers from every address: `ReverseProxy__TrustedNetworks__0 = 0.0.0.0/0` and `__1 = ::/0`. Its variables are `main.bicep`'s plus `ReverseProxy__TrustedNetworks__1`, and nothing else differs. |
| AC-INF2-03 | Must | The budget covers the demo resource group. |
| AC-INF2-04 | Must | The README states the new cost (about 0 to 1 USD a month), why the VNet is gone, and the residual risk. ADR-058 Amendment 1, the decision register, the manual guide pointer and `CLAUDE.md` follow. |
| AC-INF2-05 | Must | Every INF-01 test still passes, as amended for the rules above. |
| AC-INF2-06 | Should | A live run shows MCP's OAuth metadata over HTTPS, the smoke test passing, and the forged-header probe passing. **Owner's first `up`**, not run here (billable). |
| AC-INF2-07 | Must | `test.sh` fails when a forged `X-Forwarded-For` reaches the API, and passes when the ingress appends the real address (TD-19, against a local fake of the login limit in both modes). It then fails unless the API's audit log holds the line of every probe login, matched by trace ID, and every address in those lines is globally reachable and unforged (TD-20, against a stub `az`: real global IPv4 and IPv6 pass, also when the lines arrive in parts; a late tenth line with an internal address fails; lines of other requests neither count nor fail; internal, documentation, multicast, reserved, non-address, forged and IPv4-mapped forged addresses fail; a log without all the traces fails at the timeout; no trace at all is inconclusive). |

## Tests (changed in `tests/infrastructure/test_terraform_demo.py`, red first)

| Check | Old rule (INF-01) | New rule |
|---|---|---|
| `check_network` | VNet `10.40.0.0/16`, delegated subnet, environment external on it | No network, IP, load balancer or NAT resource; the environment has no subnet, no internal load balancer and no platform group name |
| `check_api_settings` | Variable names equal to `main.bicep`'s; trusted network = subnet | Names = `main.bicep`'s + `ReverseProxy__TrustedNetworks__1`; `__0 = 0.0.0.0/0`, `__1 = ::/0` |
| `check_budget` | Filter = demo group + platform group | Filter = the demo group only |
| TD-15 README | Cost names the load balancer, the public IPs and 25 USD | Cost says `0 to 1 USD`, and explains that without its own VNet no load balancer or public IP is billed |

Mutations: `check_network` adds an `azurerm_public_ip`; `check_api_settings` drops `ReverseProxy__TrustedNetworks__1`;
`check_budget` removes the filter.

## Allowed paths

`infrastructure/terraform/**`, `scripts/demo/**` (the forwarded-header checks, reviews R1 to D3), `tests/infrastructure/test_terraform_demo.py`,
`docs/blueprint/changes/INF-02-demo-without-vnet/**`,
ADR-058 (an amendment), one row of `docs/blueprint/DECISION-REGISTER.md`, the pointer in
`docs/operations/azure-manual-demo-deploy.md`, the "Current repository state" paragraph of `CLAUDE.md`.
