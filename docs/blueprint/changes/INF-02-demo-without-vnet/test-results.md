# INF-02 Test results

Environment as INF-01: Debian 13, Terraform 1.15.8, Python 3.13, Docker 29.6.1; mocked providers only.

## Red — 2026-12-02

The amended rules (`plan.md`, "Tests") run against the INF-01 module at `9aa5a29`, which still has the VNet.

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest test_terraform_demo` (in `tests/infrastructure`) | 1 | 19 tests, **7 failures, all assertions**, no error. `check_network` (acs and smtp state): `azurerm_virtual_network present (billed network, INF-02)`, the subnet, and the environment's subnet and platform group. `check_api_settings` (both): `missing ['ReverseProxy__TrustedNetworks__1']` and `__0` is the subnet. `check_budget` (both): `budget scope ['demo-demo', 'demo-demo-platform']`. TD-15: `'0 to 1 USD' not found` (the README says about 26 USD). The three changed mutations still report a problem. |

## Green — 2026-12-02

| Command | Exit | Result |
|---|---|---|
| `bash docs/blueprint/changes/INF-02-demo-without-vnet/suite.cmd` (the INF-01 suite) | 0 | **19 tests, OK** (78 s); `Blueprint structure OK`. |
| `terraform -chdir=infrastructure/terraform test -no-color` | 0 | `Success! 26 passed, 0 failed.` |
| `terraform -chdir=infrastructure/terraform validate` (in TD-00) | 0 | Valid, no warning, after the VNet and subnet were removed. |

The changed mutations each report a problem: `check_network` an added `azurerm_public_ip`, `check_api_settings` the
missing `ReverseProxy__TrustedNetworks__1`, `check_budget` a budget with no filter.

## R1 fixes — 2026-12-02 (review R1, DD-INF2-06)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td15 -k td19 test_terraform_demo` (red, before the fix) | 1 | **2 failures, assertions:** TD-15 `'anyone on the internet' not found`; TD-19 `'forwarded_header_probe' not found` in `test.sh`. |
| `bash docs/blueprint/changes/INF-02-demo-without-vnet/suite.cmd` (green) | 0 | **20 tests, OK** (79.8 s); `Blueprint structure OK`. TD-19 passes for an ingress that appends (429 reached within 25 logins) and fails as intended for one that passes a forged address (25 logins, no 429, the error names the risk). |

## D1 fixes — 2026-12-02 (review D1, DD-INF2-07)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td20 test_terraform_demo` (red) | 1 | `'observed_address_check' not found` in `test.sh`. |
| `python3 -B -m unittest -k td15 test_terraform_demo` (red, after the script fix) | 1 | `'audit log in Log Analytics' not found` in the README's cost section. |
| `bash docs/blueprint/changes/INF-02-demo-without-vnet/suite.cmd` (green) | 0 | **21 tests, OK** (82.3 s); `Blueprint structure OK`. TD-20: 6 cases as planned. |
| `terraform -chdir=infrastructure/terraform test -no-color` | 0 | `Success! 26 passed, 0 failed.` (with the new output) |

## D2 fixes — 2026-12-02 (review D2, DD-INF2-08)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td19 -k td20 test_terraform_demo` (red) | 1 | 3 failures, assertions: TD-19 `failures=10` not printed and no failure on an unexpected 500; TD-20 `"$PROBE_FAILURES"` not passed by `test.sh`. |
| `python3 -B -m unittest -k td20 test_terraform_demo` (red, the inconclusive case) | 1 | `0 == 0 … (2 failed logins)`: the check passed with 2 lines, the gap itself. |
| `bash docs/blueprint/changes/INF-02-demo-without-vnet/suite.cmd` (green) | 0 | **21 tests, OK** (136 s); `Blueprint structure OK`. TD-20 has 16 cases. |
| `terraform -chdir=infrastructure/terraform test -no-color` | 0 | `Success! 26 passed, 0 failed.` |

One test expectation changed at green, inside this fix: TD-20 asserted a Log Analytics call for every case. The new
inconclusive case stops before any query, so for that case the test asserts that no query is made; every other case
still asserts the call.

## D3 fix — 2026-12-02 (owner decision O-2, review D3, DD-INF2-09)

| Command | Exit | Result |
|---|---|---|
| `python3 -B -m unittest -k td19 -k td20 test_terraform_demo` (red) | 1 | 4 failures, assertions: TD-19 `traces=10 10` not printed, and no stop on a malformed or missing trace ID; TD-20 `"${PROBE_TRACES[@]}"` not passed by `test.sh`. |
| `bash docs/blueprint/changes/INF-02-demo-without-vnet/suite.cmd` (green) | 0 | **21 tests, OK** (144 s); `Blueprint structure OK`. TD-19: 5 modes; TD-20: 18 cases. |
| `terraform -chdir=infrastructure/terraform test -no-color` | 0 | `Success! 26 passed, 0 failed.` |

One test expectation changed at green, inside this fix: TD-19 expected 25 logins in every failing mode. The new
trace-ID modes stop at the first answer, so the test now expects 25 only when a forged address is honoured, and
exactly 1 when the trace ID is unusable.

## Final — 2026-12-02 (before the merge, at 0789f64)

| Command | Exit | Result |
|---|---|---|
| `bash docs/blueprint/changes/INF-02-demo-without-vnet/suite.cmd` | 0 | 21 tests OK (98.7 s); `Blueprint structure OK`. |
| `terraform -chdir=infrastructure/terraform test -no-color` | 0 | `Success! 26 passed, 0 failed.` |
