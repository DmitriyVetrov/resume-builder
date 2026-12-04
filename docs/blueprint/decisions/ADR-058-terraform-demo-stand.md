# ADR-058 — Terraform demo stand on Azure

- Status: **Accepted** (`DELEGATED-DEFAULT`, ADR-051 S-5; the demo profile itself was decided by the owner in
  `docs/operations/terraform-demo-stand-task.md`)
- Decider: Operator (change INF-01, delegated); the owner for the demo profile.
- Date: 2026-12-02 (INF-01 step 1; details in `docs/blueprint/changes/INF-01-terraform-demo-stand/decisions.md`).
- Source IDs: ADR-012 (EU residency) and its Amendment 1, ADR-033 (platform, Bicep), ADR-036 (sessions, key ring),
  ADR-055 (CV import), ADR-057 (production deployment), release checklist R-35/R-36 (deferred by the owner).

## Context

The owner wants a few people to beta-test the application for two to three months on Azure before go-live. There are
no real users, and the legal items R-35/R-36 are deferred. There is no budget. The production path (ADR-057:
`infrastructure/azure/main.bicep`, `scripts/release/*`) is built for a custom domain, a dedicated Atlas cluster with a
private endpoint, two replicas per app, eight alerts and a GitHub OIDC workflow. Each of those costs money or needs
setup the demo does not have. `docs/operations/azure-manual-demo-deploy.md` describes a cheaper profile, but the
owner must click it together and take it apart by hand.

ADR-033 and ADR-057 rejected Terraform **for production v1**: one cloud, and Bicep needs no state backend. The demo
is different. It spans three control planes: Azure, Entra ID for the SMTP application, and MongoDB Atlas. It must be
created and removed completely with one command each.

## Decision

1. **A separate demo profile in Terraform** under `infrastructure/terraform/`. The production Bicep and release
   scripts stay unchanged. The profile is the owner's table in the task: Germany West Central, Container Apps on the
   Consumption profile with min 0 / max 2 replicas (`api` 0.5 vCPU / 1 Gi, `web` 0.25 / 0.5 Gi), Atlas M0, LRS
   storage without restore or immutability, Key Vault in RBAC mode, the VNet, the environment's own route FQDN, ACS
   with an Azure-managed domain or an external SMTP server, CV import off by default, Log Analytics without alerts,
   and a resource-group budget.
2. **Names, settings and routes follow `main.bicep`.** The API gets the same set of environment variables as in
   production, and the route rules equal production's. The static tests compare both against `main.bicep` itself,
   so a later change to production that the demo does not follow fails a test.
3. **Images come from GHCR as public packages**, pulled anonymously by digest; no ACR and no registry credentials.
   The tag `demo` moves on each `up`; Terraform deploys `ghcr.io/<owner>/resumiser-<app>@sha256:…`.
4. **One command each**: `scripts/demo/up.sh` (preflight, build, push, apply, wait, test),
   `scripts/demo/test.sh` (health with a bounded cold-start retry, then `scripts/release/smoke.sh`) and
   `scripts/demo/down.sh` (destroy, purge the vault, confirm the group is gone).
5. **Local state.** It holds generated secrets, so it is git-ignored and the README says so. A commented
   `backend "azurerm"` block marks where a remote state would go for a later GitHub self-service step.

## Alternatives considered

- **Bicep for the demo, a second parameter file:** Bicep cannot create the Atlas cluster or the Entra application,
  and the M0 profile needs different resources, not different values: no ACR, no private endpoint, no alerts, no
  certificate. A second template with `if (demo)` everywhere would make production harder to read. Rejected.
- **The manual guide only:** works, but a teardown that misses the vault purge or the Entra app leaves cost or
  blocked names behind, and every rebuild is an hour of clicking. Kept as the reference; it now points here.
- **ACR Basic (the manual guide):** about 5 USD a month, the largest cost of the stand. Replaced by GHCR public
  packages (owner decision).
- **A paid Atlas tier or Flex:** no budget; M0 carries the application (decision DD-INF-04). Rejected.

## Consequences

- Two infrastructure definitions exist. The demo copies production's names, settings and routes, and the static tests
  enforce that; production remains the source of truth.
- The demo is **not** a production rehearsal. It has no private endpoint, no backups, no alerts and no availability
  test. It scales to zero, so background jobs run only while a replica is awake. The 24-hour account-erasure SLA
  (FR-ACC-03) is therefore not guaranteed on the demo, which has no real users (DD-INF-15).
- The Atlas M0 cluster is in an EU region outside Germany (`EUROPE_WEST` by default), because Atlas offers no free
  tier in Germany West Central (DD-INF-03). EU residency (ADR-012) holds.
- **Cost (external review R1, DD-INF-21).** Azure bills an external environment in a custom VNet for one standard load
  balancer and two standard static public IPs, at any number of replicas. That is about 25.5 USD a month in Germany
  West Central (retail prices, 2026-12-02), about 26 USD in all, while the stand exists. The owner's table assumed the
  VNet was free. The profile is kept as decided, and the cost is stated in the README and in the report to the owner,
  with the saving of dropping the VNet. One subscription budget, filtered to the demo group and the platform group,
  e-mails the owner at 50 % and 100 %.

## Amendment 1 — no custom VNet (owner decision, 2026-12-02, change INF-02)

INF-01 found that an external Container Apps environment in a custom VNet is billed for one standard load balancer and
two standard static public IPs, about 25.5 USD a month at any number of replicas (DD-INF-21). The owner decided to
**drop the custom VNet** from the demo profile and keep MCP working (INF-02 O-1).

- The environment runs in the Azure-managed network: no VNet, subnet, public IP or load balancer of ours, and no
  platform resource group.
- The API trusts forwarded headers from every address (`ReverseProxy__TrustedNetworks__0 = 0.0.0.0/0`, `__1 = ::/0`).
  Without that it would see plain HTTP from the proxy's address: OpenIddict in Production rejects non-HTTPS requests,
  so MCP's OAuth endpoints would fail, HSTS would be missing, and every tester would share the per-address limits.
  `ForwardLimit` stays 1, and the container is reachable only through the ingress.
- **Residual risk, accepted by the owner for a closed beta:** the stand is public, so anyone on the internet can send a
  forged `X-Forwarded-For`. That is harmless only if Azure's ingress appends the real address, which the API reads
  (`ForwardLimit` 1). This cannot be verified offline, so `scripts/demo/test.sh` checks it on every run: 25 failed
  logins with forged addresses must hit the per-address login limit (INF-02 review R1). Then the API's audit log in
  Log Analytics must hold the line of each of the probe's failed logins, matched by the trace ID its 401 carried, and
  every address in those lines must be globally reachable unicast (IANA registries, IPv4-mapped forms normalised)
  and none of the forged ones (review D3). An
  internal address would mean that the ingress replaced the header and that testers share its limits (reviews D1,
  D2). Either failure fails the test. Production keeps the subnet rule.
- The budget covers the demo resource group. The stand costs about 0 to 1 USD a month for a few testers.

## Amendment 2 — region for the student subscription (owner decision, 2026-12-04, change INF-03)

The owner's subscription for the stand is **Job Hunt**, an Azure for Students offer. Microsoft assigns it the policy
`sys.regionrestriction`, which allows only `switzerlandnorth`, `polandcentral`, `swedencentral`, `belgiumcentral` and
`italynorth`, so nothing could be created in Germany West Central (INF-03 O-1).

- `location` defaults to **`swedencentral`** and accepts `swedencentral` or `germanywestcentral`; every other region is
  rejected at plan time. Switzerland North is outside the EU/EEA, so it is rejected although the policy allows it.
- EU residency (ADR-012 §2) holds: Sweden Central is in the EU, Atlas stays in `EUROPE_WEST` or `EUROPE_NORTH`, ACS
  keeps data location Europe. Production (`main.bicep`) stays in Germany West Central.
- Not verifiable offline: whether the student offer allows the budget and ACS e-mail. If ACS fails, the owner switches
  to `email_mode = "smtp"` (INF-03 DD-INF3-03).
- The demo now differs from production in one more setting; the static test names that difference and nothing else.

## Amendment 3 — GitHub Actions and remote state (owner decision, 2026-12-04, change INF-04)

The owner wants to run the stand from the GitHub UI of `DmitriyVetrov/resume-builder` with the logs there, as well as
from the workstation (INF-04 O-1).

- **One remote state** in Azure Blob (`<prefix>tfstate`, container `tfstate`, Entra auth, no shared keys, no public
  access, versioning), created by `scripts/demo/bootstrap.sh` outside the module. This replaces decision 5 (local
  state). The workstation and the workflow manage the same stand.
- **`.github/workflows/demo.yml`**: dispatch only, environment `demo` (deployments from `main` only), permissions
  `id-token: write`, `contents: read`, `packages: write`. Its one step, `scripts/demo/ci.sh`, writes the inputs from
  the environment's variables and runs `up.sh`, `test.sh` or `down.sh --yes` (the latter only when the prefix is typed).
- **Sign-in by OIDC** as an Entra application whose federated credential accepts only the environment `demo`; no cloud
  secret in GitHub, as production's `deploy.yml` (ADR-057). It is Owner on the subscription, because Terraform assigns
  roles; the README states the limit: whoever can push to `main` can use it.
- Images are pushed with the job's `GITHUB_TOKEN`; making them public stays a manual step.
