# Demo stand on Azure (Terraform)

A disposable copy of Resumiser for a few beta testers: one command creates it and checks that it works, another
removes it. For a few testers it costs **about 0 to 1 USD a month** (see Cost). It is **not** production. Production is `infrastructure/azure/main.bicep` and
`scripts/release/` (ADR-057), and nothing here changes them. Why the demo differs: [ADR-058](../../docs/blueprint/decisions/ADR-058-terraform-demo-stand.md).

```bash
scripts/demo/up.sh      # build, push, create or update, wait, test   (about 15-25 minutes the first time)
scripts/demo/test.sh    # health with a cold-start wait, then the release smoke test
scripts/demo/down.sh    # remove everything (asks first; --yes to skip; --delete-packages also deletes the images)
```

## What it creates

All in one region, **Sweden Central** by default (see `location`), in one resource group `<prefix>-demo`, with the names of the production template:

| Resource | Name | Demo profile |
|---|---|---|
| Container Apps environment | `<prefix>-apps` | Workload-profiles mode with the Consumption profile only, in the Azure-managed network (no VNet of its own, ADR-058 Amendment 1). The mode is set explicitly: without it Azure creates an Express environment, which refuses Key Vault references (DD-INF4-18) |
| Container apps | `api`, `web` | api 0.5 vCPU / 1 GiB, web 0.25 / 0.5 GiB, **0 to 2 replicas**, images from GHCR by digest |
| HTTP route configuration | `public` | `/api/`, `/mcp`, `/oauth/*`, `/.well-known/` → `api`; `/` → `web`; address `https://public.<environment domain>` |
| Managed identity | `<prefix>-apps` | Key Vault Crypto User and Secrets User on the vault |
| Key Vault | `<prefix>-vault` | RBAC mode, key `data-protection` (RSA 2048), secrets `mongo-connection`, `blob-connection`, `smtp-password`, `anthropic-api-key`; purge protection off |
| Storage account | `<prefix>store` | LRS, private, containers `photos`, `deletion-ledger`, `dataprotection`, 7-day soft delete |
| Log Analytics | `<prefix>-logs` | 30 days, daily cap 0.15 GB; no App Insights, no alerts |
| E-mail (`email_mode = "acs"`) | `<prefix>-email`, `<prefix>-communication` | Azure-managed domain, sender `DoNotReply@<id>.azurecomm.net`; Entra app `<prefix>-smtp` |
| Budget | `<prefix>-demo-budget` | monthly, over `<prefix>-demo`; mails `alert_email` at 50 % and 100 % |
| MongoDB Atlas | project `<prefix>-demo`, cluster `<prefix>-m0` | free M0 on Azure in `EUROPE_WEST` (Netherlands); network access 0.0.0.0/0; user `<prefix>-api` with a generated password |

Every generated value (the database password, the storage key, the SMTP client secret) goes straight from Terraform
into Key Vault. You never type or see one.

## Prerequisites

Tools on your machine (Linux or macOS):

- Terraform **1.11 or newer**: `terraform version`.
- Azure CLI: `az login`, then `az account set --subscription <id>`.
- Docker with buildx (Docker Desktop or Docker Engine with the buildx plugin), running.
- `jq`, `curl`, `git`, `python3` (for `test.sh`'s address check), and the GitHub CLI `gh` (or a token in `GHCR_TOKEN`).

Accounts and rights:

1. **Azure subscription** where you are *Owner* (Terraform assigns roles, which *Contributor* cannot), and an Entra
   tenant that lets you create app registrations (only for `email_mode = "acs"`). The first run registers the resource
   providers it needs (`Microsoft.App`, `Microsoft.Communication`, `Microsoft.Consumption`, `Microsoft.OperationalInsights`).
2. **MongoDB Atlas**: an organisation (its ID is under *Organization Settings*) and an organisation API key with the
   role *Organization Project Creator*. Export it before `up` and `down`:
   ```bash
   export MONGODB_ATLAS_PUBLIC_API_KEY=<public key>
   export MONGODB_ATLAS_PRIVATE_API_KEY=<private key>     # or MONGODB_ATLAS_CLIENT_ID / MONGODB_ATLAS_CLIENT_SECRET
   ```
   If your organisation requires an API access list, add your own IP address to the key.
3. **GitHub token with `write:packages`** for pushing to `ghcr.io/<github_owner>`: either
   `gh auth login --scopes write:packages` (or `gh auth refresh --scopes write:packages`), or
   `export GHCR_TOKEN=<classic token with write:packages>`. For `down.sh --delete-packages`, `gh` also needs `delete:packages`.
4. **Make the two GHCR packages public, once.** A new package is private, and GitHub has no API to change that. On the
   first run, `up` pushes the images, finds that Container Apps could not pull them, and stops **before changing
   anything in Azure**. It prints two links: `https://github.com/users/<github_owner>/packages/container/package/resumiser-api`
   and `…/resumiser-web`. On each page: *Package settings → Danger Zone → Change visibility → Public*, type the name,
   confirm. Then run `up` again. The images hold the built application and no secrets. Anyone who knows the name can
   pull them until you delete them (`down.sh --delete-packages`).

## Inputs

Copy `terraform.tfvars.example` to `terraform.tfvars` in this folder (git-ignored) and fill it in. Secrets are
**environment variables only**, never a file.

| Variable | Required | Default | Meaning |
|---|---|---|---|
| `subscription_id` | yes | | The Azure subscription (`az account show --query id -o tsv`). `up` stops if `az` is on another one. |
| `prefix` | yes | | 3–11 lowercase letters. Names everything; storage and vault names are global, so choose something unusual. |
| `github_owner` | yes | | Your GitHub user name in lowercase: the images are `ghcr.io/<github_owner>/resumiser-api` and `-web`. |
| `alert_email` | yes | | Receives the budget mails. |
| `atlas_org_id` | yes | | Atlas organisation ID (24 characters). |
| `location` | no | `swedencentral` | `swedencentral` or `germanywestcentral`; other values are rejected. The default is the EU region nearest Germany that an **Azure for Students** subscription may use: its policy `sys.regionrestriction` allows only five regions, and not Germany West Central (INF-03). Check yours with `az policy assignment list --query "[?name=='sys.regionrestriction'].parameters"`. |
| `atlas_region` | no | `EUROPE_WEST` | `EUROPE_WEST` (Netherlands) or `EUROPE_NORTH` (Ireland): the only EU regions with free M0 on Azure. |
| `budget_amount` | no | `10` | Monthly budget in the subscription's billing currency. |
| `email_mode` | no | `acs` | `acs` (Azure Communication Services, Azure-managed domain) or `smtp` (any SMTP server). |
| `smtp_host` | for `smtp` | | SMTP server; STARTTLS on `smtp_port`. |
| `smtp_port` | no | `587` | SMTP port. |
| `smtp_username` | for `smtp` | | SMTP user. |
| `smtp_password` | for `smtp` | | **Secret**: `export TF_VAR_smtp_password=…` |
| `smtp_sender` | for `smtp` | | The From address your server accepts. |
| `anthropic_api_key` | no | empty | **Secret**, optional: `export TF_VAR_anthropic_api_key=…` turns CV import on. Empty stores the placeholder `disabled`: the app runs and import fails. |
| `entra_owner_ids` | no | set by `bootstrap.sh` | Entra object IDs that also own the SMTP application of `email_mode = "acs"`: you and the workflow's identity, so either can update or delete it. `bootstrap.sh` writes them to `owners.auto.tfvars.json` (git-ignored). |
| `api_image`, `web_image` | no | set by `up` | `ghcr.io/<github_owner>/resumiser-<app>@sha256:…`. `up` writes them to `images.auto.tfvars.json` (git-ignored), so later `terraform plan` and `down` need no arguments. |

## Commands

From the repository root:

```bash
cp infrastructure/terraform/terraform.tfvars.example infrastructure/terraform/terraform.tfvars   # once; edit it
export MONGODB_ATLAS_PUBLIC_API_KEY=… MONGODB_ATLAS_PRIVATE_API_KEY=…
scripts/demo/bootstrap.sh <owner/repo>   # once: remote state and GitHub Actions (see GitHub Actions)
scripts/demo/up.sh
```

`scripts/demo/up.sh` does, and stops with a message at the first failure:

1. **Preflight:** tools present; Terraform reads your inputs; `az` is on `subscription_id`; Atlas key and GitHub token
   present; Docker running.
2. **Build** both images from the checked-out commit with `scripts/release/build-images.sh` (for `linux/amd64`).
3. **Push** them to `ghcr.io/<github_owner>/resumiser-api:demo` and `…-web:demo`, and read each pushed digest back from
   the registry.
4. **Anonymous pull check:** if a package is private, stop with the instructions above.
5. **`terraform apply`** with the digests, so every change becomes a new revision. If the apply fails, it retries once
   after 60 s, because a new Key Vault role can take minutes to apply.
6. **Wait** until each app's latest revision is ready (10 minutes at most).
7. **`scripts/demo/test.sh`** on the public address: liveness and readiness, retried for up to 5 minutes
   (`DEMO_READY_TIMEOUT`), because the apps start from zero replicas. Then `scripts/release/smoke.sh`: it signs up a
   synthetic `@example.invalid` account, creates and trashes a resume, and deletes the account. It needs no delivered
   e-mail. Last, it checks that a forged `X-Forwarded-For` does not reach the API, and that the API's audit log
   records your public address (see Cost, "Why there is no VNet"; up to 10 minutes while the logs arrive).

It ends with `UP PASS https://public.<…>.swedencentral.azurecontainerapps.io`: give that address to the
testers. Run `up` again after every change you want to show. Run `scripts/demo/test.sh` at any time, with no
arguments (it reads the address from Terraform) or with an origin.

## Cost

Expected: **about 0 to 1 USD a month** for a few testers. Everything is a free tier, or pay-per-use with a free
allowance. Prices are Microsoft's retail list prices for Germany West Central, read from `prices.azure.com` on
2026-12-02 (Sweden Central's are about the same); check them in the [Azure pricing calculator](https://azure.microsoft.com/pricing/calculator/).

| Item | Price | A month |
|---|---|---|
| Container Apps (Consumption) | Min 0 replicas: nothing while unused. Each subscription gets 180,000 vCPU-seconds, 360,000 GiB-seconds and 2 million requests free a month, about 66 hours with both apps awake; then 0.000024 USD per vCPU-second and 0.000003 USD per GiB-second (≈ 0.08 USD an hour, both apps). | 0 for a few testers |
| Log Analytics | The first 5 GB a month are free, and the daily cap of 0.15 GB stays under them; then 2.99 USD per GB. | 0 |
| Key Vault, storage (LRS), ACS e-mail | 0.03 USD per 10,000 vault operations, ≈ 0.02 USD per GB stored, 0.00025 USD per mail; the Azure-managed domain is free. | cents |
| Identity, Entra app, budget, outbound traffic up to 100 GB, GHCR public packages, Atlas M0 | Free. | 0 |

**Why there is no VNet** (ADR-058 Amendment 1, owner decision of 2026-12-02). An environment in its own VNet is
billed for one standard load balancer and two standard static public IPs: 0.025 + 2 × 0.005 USD an hour, about
25.5 USD a month, even with zero replicas. In the Azure-managed network none of that is billed to you. The price is
one setting. The API now trusts the `X-Forwarded-For` and `X-Forwarded-Proto` headers from every address
(`ReverseProxy__TrustedNetworks__0 = 0.0.0.0/0`, `__1 = ::/0`), instead of only from its own subnet. Without that it
would see plain HTTP: MCP's OAuth endpoints (HTTPS only in Production) and HSTS would fail, and all testers would
share one address's limits. The container is reachable only through Azure's ingress, and the API reads only the last
address in the header, which should be the one the ingress adds. **The stand is public, so the risk is that
anyone on the internet**, not only a tester, sends a forged header. If the ingress passed it through, the caller could choose
the address the API sees, get around the per-address limits (login, sign-up mails) and blur the audit log. That rests
on how Azure's ingress treats the header, which cannot be checked offline, so **test.sh checks it on every run** (`scripts/demo/test.sh`),
in two steps:

1. 25 failed logins with 25 forged addresses must hit the login limit of one address (10 a minute). Otherwise a
   forged address reached the API. (Your own address is then limited for a minute.)
2. The API's **audit log in Log Analytics** must hold the line of every probe login that got a 401, found by the
   trace ID that the 401 answer and the audit line share. Every address in those lines must be a globally reachable
   public address, judged by Python's `ipaddress` against IANA's special-purpose registries, and none may be one of
   the forged ones. An internal address means the ingress replaced the header with its own, and all testers would
   share one address's limits. Logs arrive within minutes, so this step can take up to 10 minutes (`DEMO_LOG_TIMEOUT`).

If either fails, the test fails and says not to give the stand to testers. The owner accepted the remaining risk for a
closed beta; it is not acceptable for real users. Production keeps the subnet rule.

The **budget** (`budget_amount`, default 10) covers the resource group and mails you at 50 % and 100 %. It alerts and
never stops anything. An Azure free trial gives credit for 30 days; after that the subscription must be upgraded to
pay-as-you-go. Look at *Cost Management → Cost analysis* for the group a day after the first `up`.

## GitHub Actions

The same commands run from GitHub: **Actions → demo → Run workflow**, choose `up`, `test` or `down` (for `down`, type
the prefix into *confirm*). The log of every stage is in the run. The workflow is
[`.github/workflows/demo.yml`](../../.github/workflows/demo.yml). Its one step, `scripts/demo/ci.sh`, writes the inputs
and runs `up.sh`, `test.sh` or `down.sh --yes`, the same scripts as on your machine; there is no separate CI
version to keep in step. Locally you keep using `scripts/demo/*.sh` directly.

**Once, from your machine** (after `terraform.tfvars` is filled in and the secrets are exported as for `up`):

```bash
az login --tenant <tenant id> && az account set --subscription <subscription id>
gh auth login                                        # an admin of the repository
scripts/demo/bootstrap.sh DmitriyVetrov/resume-builder
```

`scripts/demo/bootstrap.sh` is safe to run again (it adds only what is missing and refreshes the variables and secrets).
It creates:

1. the remote state (see State and secrets) and gives you access to it; a local `terraform.tfstate` is moved there;
2. an Entra application `<prefix>-github-demo` that GitHub signs in as with OIDC, so no Azure password is stored in
   GitHub. Its federated credential accepts only runs in the environment `demo` of that repository. It gets **Owner**
   on the subscription, because Terraform assigns roles, creates the budget and registers resource providers, and
   Microsoft Graph *Application.ReadWrite.OwnedBy*, which lets it create and delete only applications it owns (the
   SMTP application of `email_mode = "acs"`);
3. the GitHub environment `demo`, which only `main` may deploy to, with the variables `AZURE_CLIENT_ID`,
   `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` and `DEMO_BACKEND_HCL`, and the secrets `DEMO_TFVARS_JSON` (your inputs:
   they hold your e-mail, and a public repository's run logs are public, so the workflow also masks each contact
   detail in them) and, from your shell, the Atlas key, and `TF_VAR_anthropic_api_key` and `TF_VAR_smtp_password` if
   set. Change an input: edit `terraform.tfvars` and run `bootstrap.sh` again. Before anything else it removes every
   deployment policy of `demo` except the branch `main`;
4. both you and the workflow's identity as owners of the SMTP application (`entra_owner_ids`), so switching between
   your machine and GitHub never locks one of them out of it.

Limits of the Owner role: only people with write access to the repository can start the workflow, it starts only by
hand, and only `main` can use the environment. Anyone who can push to `main` can make the workflow do anything in the
subscription; keep the repository's write access to yourself.

Images: the workflow pushes with its own `GITHUB_TOKEN`. If a package was first pushed from your machine, give the
repository access once: *Package settings → Manage Actions access → Add repository → Write*. The packages must still
be public (Prerequisites 4); the first `up` from either place stops with the two links if they are not.

Atlas: GitHub's runners have changing addresses. If your Atlas organisation requires an API access list for its keys,
the workflow cannot reach Atlas; turn that requirement off for the organisation or run from your machine.

## Teardown

```bash
scripts/demo/down.sh                     # asks you to type the prefix
scripts/demo/down.sh --yes               # no question
scripts/demo/down.sh --yes --delete-packages   # also delete both GHCR packages
```

It runs `terraform destroy`, which removes the resource group with everything in it,
the Atlas project and cluster with all data, and the Entra application. It then purges the soft-deleted Key Vault,
so the name `<prefix>-vault` can be reused at once, and checks that the resource group is gone. It ends with `DOWN PASS`.
The Terraform state then holds no resources. The state account keeps earlier versions of the state blob, with their
secrets; delete them in the portal (*Storage account → Containers → tfstate → demo.tfstate → Versions*) if you want
them gone. `down` leaves the state resource group `<prefix>-tfstate` in place; delete it by hand when you are done
with the stand for good.

To pause instead: do nothing. With 0 replicas the apps cost nothing while unused; storage and Key Vault cost cents.

## State and secrets

Terraform keeps its state in **Azure Blob**: container `tfstate`, blob `demo.tfstate` of the storage account
`<prefix>tfstate` in the resource group `<prefix>-tfstate` (INF-04). Your workstation and the GitHub workflow use the
same state, so either can update or remove what the other created. `infrastructure/terraform/backend.hcl` (git-ignored)
names the account; `scripts/demo/bootstrap.sh` writes it, and the workflow writes its own from the environment's
variables. Terraform locks the blob during a run, so a workstation run and a workflow run cannot overlap.

**The state holds secrets**: the database password, the storage account key, the SMTP client secret, and your SMTP
password and Anthropic key if set. The account allows no public blob access and no shared keys; only you and the
workflow's identity have *Storage Blob Data Contributor* on it. Blob versioning keeps earlier states (a damaged state
can be restored from a version). The scripts and Terraform outputs never print a secret.

## Differences from production

The demo profile (ADR-058) has no custom domain or certificate, no VNet of its own (so the API trusts forwarded
headers from every address, see Cost), no private endpoint to Atlas, an M0 instead of a dedicated cluster, no backups,
no point-in-time restore, no immutability, no alerts and no availability test, and it scales to zero. With zero replicas, background jobs run only while a replica is awake: the account purge, trash
expiry, the e-mail outbox and the OAuth cleanup. So the 24-hour erasure promise (FR-ACC-03) is **not** kept on the demo. Use it only with
testers who know it is a test system. Atlas pauses a free cluster after 30 days without connections.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `test`: "the ingress honours a forged X-Forwarded-For", "the API recorded the forged address …", or "… which is not your public address" | The ingress does not treat the header as the demo assumes (ADR-058 Amendment 1). Do not give the stand to testers; `down` it and report. The first two mean anyone can choose the address the API sees. The third means all testers share one address's limits. |
| `test`: "the probe's failed logins did not reach Log Analytics" | The logs are late, or the daily log cap (0.15 GB) is used up until tomorrow. Run `scripts/demo/test.sh` again in a few minutes. |
| `test`: "the address check is inconclusive" | Your address was already at its login limit (10 a minute) when the probe began. Wait a minute and run `scripts/demo/test.sh` again. |
| `up` stops: "these GHCR packages are private" | Expected on the first run. Make both packages public (Prerequisites, step 4), then run `up` again. |
| `preflight: …` | The message names the missing tool, login, key or input. |
| Apply fails with `403` on a Key Vault key or secret | A new role assignment has not reached Key Vault yet. `up` retries once; if it fails again, wait a few minutes and run `up` again. |
| Apply fails on the e-mail domain or the SMTP username, or mail never arrives | ACS e-mail may be unavailable on a free-trial subscription. Set `email_mode = "smtp"` with your mail provider's SMTP server (port 587, an app password in `TF_VAR_smtp_password`) and run `up` again. The Azure-managed domain sends at most 5 mails a minute and 10 an hour, and its mail often lands in spam. |
| Apply fails on the Atlas cluster: region or tier not available | Set `atlas_region = "EUROPE_NORTH"` and run `up` again. Atlas lists free M0 on Azure only in a few regions. |
| Atlas `403` or "IP address not on access list" for the API key | Give the key *Organization Project Creator*, and add your IP address to the key's API access list if your organisation requires one. |
| Readiness never answers 200, or a revision is not ready | Look at the API's log: portal → resource group → `<prefix>-logs` → *Logs*: `ContainerAppConsoleLogs_CL \| where ContainerAppName_s == "api" \| order by TimeGenerated desc`. `Mongo configuration is missing`: the `mongo-connection` secret. `Production needs a persisted data-protection key ring`: the `Accounts__DataProtection__*` settings. A Key Vault `403`: the identity's roles; restart the revision after a few minutes. A Mongo timeout after a month without testers: the Atlas cluster was paused; resume it in the Atlas UI. |
| `public_origin`: "The route configuration's FQDN is not public.<environment default domain>" | Azure built the route address differently from Microsoft's documented form. The API would put a wrong URL into its links, so the apply stops (decision DD-INF-05). Report it; the fix is to set `Accounts__PublicBaseUrl` from the route FQDN with a second apply. |
| `StorageAccountAlreadyTaken` or a vault name in use | The names are global. Choose another `prefix`. A vault of your own from an earlier run is purged by `down`; to purge one by hand: `az keyvault purge --name <prefix>-vault --location <location>`. |
| The smoke test fails at "HTTP is redirected to HTTPS" | The route configuration did not redirect plain HTTP. The demo works over HTTPS anyway. Report it, because the redirect is a production requirement. |
| `down` fails half way | Run it again: `terraform destroy` continues with what is left. |
| Apply fails on container app `api`: `ExpressKeyVaultSecretsNotSupported` | The environment was created as an Express environment, by the code before DD-INF4-18 (2026-12-05). Since then the environment is a different Terraform resource of the same name, so the old one must go first: run `down` (in the workflow, `confirm` = the prefix), then `up`. |
