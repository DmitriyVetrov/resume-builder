# INF-01 Acceptance

Walked on 2026-12-02. **No live stand was created.** `up` creates billable resources in the owner's subscription, and
the owner did not ask for it in this session (task). So the acceptance has three parts:

- **Configuration evidence:** the Terraform toolchain, `terraform test` over mocked providers, the policy checks over
  the mocked apply, and the stub-binary runs of the scripts (`test-results.md`).
- **Real binaries, no cloud:** `up.sh`, `down.sh` and `test.sh` with the real `terraform`, `jq` and `curl`, fake
  inputs, and an empty Azure CLI profile (`AZURE_CONFIG_DIR`), so nothing could reach Azure. This walk found the
  faults recorded in DD-INF-22, and they were fixed.
- **Facts checked against their sources, not from memory:** Atlas M0 regions, the Atlas unsupported-commands list,
  provider schemas (`terraform providers schema -json`), azapi API versions (`terraform validate`), GHCR visibility,
  ACS SMTP authentication, Container Apps custom-VNet billing, and Azure retail prices (`decisions.md`).

External review: R1 FAIL (2 major, 1 minor), all fixed; delta D1 in `code-review.md`.

| ID | Pri | Result | Evidence |
|---|---|---|---|
| AC-INF-01 toolchain | Must | PASS | TD-00: `fmt -check`, `init -backend=false -lockfile=readonly`, `validate` (no warning); six providers pinned with `=`, lock file equal to the pins; azurerm 4.81.0 (DD-INF-02). |
| AC-INF-02 demo profile | Must | PASS | TD-02 and TD-03, with 15 checks each proven able to fail: region, Consumption only, 0–2 replicas, CPU and memory, no ACR, GHCR digests with no registry block, LRS private storage with three containers and soft delete, RBAC vault with an RSA 2048 key, roles, Atlas M0 TENANT/AZURE in `EUROPE_WEST`, VNet and subnet, logs with a cap and no App Insights or alerts, budget. |
| AC-INF-03 settings and routes equal production | Must | PASS | `check_api_settings` compares the API's variable names and secret references with `main.bicep` itself. `check_routes` compares the rules and their order with `main.bicep`'s route configuration. The public URL is `https://public.<default domain>`, and the trusted network is the subnet. |
| AC-INF-04 e-mail toggle and input validation | Must | PASS | TT-08 and TD-04 (`smtp` mode creates no ACS or Entra resource and uses the inputs); 22 rejection runs in `inputs.tftest.hcl`. Real binaries: an invalid prefix reaches the owner as Terraform's own message. |
| AC-INF-05 no secrets | Must | PASS | TD-05 (pattern shown to catch literals in both directions), TD-06 (sensitive variables; no output reads a secret), TD-07 (state, `.terraform/`, `*.tfvars`, digests file, plugin cache and split tests ignored), gitleaks over the new files and the caches: no leaks. The scripts print no token (TD-10, TD-11, TD-12). |
| AC-INF-06 scripts | Must | PASS | TD-09 shellcheck clean; TD-10 preflight (5 causes); TD-11 private package stops before any Azure change, with the exact clicks; TD-12 build, push, registry digests, digests file, apply, revision wait, `test.sh`; TD-13 bounded readiness wait; TD-14 confirmation, destroy, purge, group check, packages only with the flag; TD-16 registry failure is not called "private"; TD-17 real Terraform input errors; TD-18 `test.sh` without a stand fails at once. |
| AC-INF-07 route FQDN check | Must | PASS | TT-09: a route configuration with another FQDN fails the apply on the `public_origin` precondition (DD-INF-05). |
| AC-INF-08 Atlas M0 | Must | PASS | DD-INF-04: transactions, TTL indexes, `ping` and CRUD are not on Atlas's unsupported or limited list for Free clusters. Connections, operations per second and storage are far within the limits. One consequence: a cluster with no connection for 30 days pauses (README). |
| AC-INF-09 README | Must | PASS | TD-15: every variable, the three commands, prerequisites, cost with its drivers (load balancer, public IPs, about 26 USD a month), teardown, troubleshooting, state holds secrets, Change visibility, Atlas key variables. |
| AC-INF-10 live `up` → `test` → `down` | Should | **BLOCKED** | Not run: it creates billable resources, and the owner did not ask for it (task). It is the owner's first step (report). |

## Not verifiable offline (for the owner's first `up`)

Each item has a guard or a stated fallback.

- **ACS on the owner's subscription** (a free trial may refuse e-mail resources or sending). Fallback: `email_mode = "smtp"`.
- **Atlas M0 in `EUROPE_WEST` on Azure at creation time.** The docs list Free support there today. Fallback:
  `atlas_region = "EUROPE_NORTH"`.
- **The route configuration's FQDN format.** The `public_origin` precondition stops the apply if it differs (DD-INF-05).
- **Whether the route FQDN redirects plain HTTP to HTTPS.** `smoke.sh`'s first step checks it; README, Troubleshooting.
- **Scale from zero through the route configuration**, and `latestReadyRevisionName` at zero replicas. The waits in
  `up` and `test` are bounded and say what to look at.
- **Budget support for the subscription's offer type**, and the budget's resource-group filter matching the platform group's name.
- **The real bill.** Retail list prices in USD from `prices.azure.com`; the owner's currency and any discounts differ.
  Check Cost analysis a day after the first `up`.
