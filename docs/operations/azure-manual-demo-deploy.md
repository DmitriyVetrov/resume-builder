# Manual Azure deployment — demo profile

> **Automated since INF-01:** `scripts/demo/up.sh` creates this profile with Terraform, checks it, and
> `scripts/demo/down.sh` removes it. See [`infrastructure/terraform/README.md`](../../infrastructure/terraform/README.md)
> and ADR-058. Two things differ from this guide. The images go to **GitHub Container Registry as public packages**
> (`ghcr.io/<github-owner>/resumiser-api`, `…-web`), pulled anonymously by digest, so there is no ACR and no AcrPull
> role. And the Terraform stand has **no VNet of its own** (ADR-058 Amendment 1). An environment in its own VNet, as in
> step 9 below, is billed for a load balancer and two public IPs, about 25.5 USD a month whatever the replicas, so the
> estimate below is too low for this guide (the Terraform README, Cost).

A step-by-step guide for creating the Azure side **by hand in the Azure portal** for a demo/beta deployment (no real users, R-35/R-36 deferred). It follows `infrastructure/azure/main.bicep` and keeps its names, so you can later switch to the template (or to Terraform) without renaming anything.

## What differs from the production template, and why

| Production template (`main.bicep`) | Demo profile (this guide) | Reason |
|---|---|---|
| Atlas dedicated cluster + Private Endpoint | Atlas **M0 (free)**, public access with a strong password | Private Endpoint needs M10+ (~$60/month) |
| ACR **Standard** | ACR **Basic** | ~$5 instead of ~$20/month |
| Storage **GRS** + point-in-time restore + immutability | Storage **LRS**, soft delete only | cheaper, nothing to restore in a demo |
| api 1 vCPU/2 GiB, web 0.25/0.5, **min 2 replicas** each | api 0.5/1 GiB, web 0.25/0.5, **min 0 replicas** | min 0 = you pay nothing while nobody uses it (cold start ~10–20 s) |
| Custom domain + managed certificate | the environment's own `*.azurecontainerapps.io` address | no DNS needed |
| ACS with your own verified domain | ACS **Azure-managed domain** (`*.azurecomm.net`) | no DNS needed |
| 8 log alerts, availability web test, App Insights | none | add later if you want |

Kept as in production: Germany West Central, the VNet (free), Key Vault with the data-protection key (the API refuses to start in Production without it), the user-assigned identity, Container Apps on the Consumption plan (not AKS).

**Expected cost:** roughly $5–10/month while idle (mostly the registry). Check in the [Azure pricing calculator](https://azure.microsoft.com/pricing/calculator/) and set a budget (step 0).

Placeholders below: `<prefix>` — 3–11 lowercase letters, e.g. `resumiser`; `<rg>` — resource group, e.g. `resumiser-demo`.

---

## Step 0. Subscription, tools, budget

1. Install locally: Azure CLI (`az`), Docker. Run `az login`, then `az account show` — check the subscription is the right one.
2. Register providers once (portal: *Subscriptions → your subscription → Resource providers*, or CLI):
   ```bash
   for p in Microsoft.App Microsoft.ContainerRegistry Microsoft.KeyVault Microsoft.Storage \
            Microsoft.Network Microsoft.OperationalInsights Microsoft.ManagedIdentity Microsoft.Communication; do
     az provider register -n $p; done
   ```
3. **Budget:** portal → *Cost Management → Budgets → Add*: e.g. $20/month, e-mail alerts at 50 % and 100 %.

## Step 1. Resource group

Portal → *Resource groups → Create*: name `<rg>`, region **(Europe) Germany West Central**.
Everything below goes into this group and this region (except where it says *global*). Deleting the group deletes everything (step 12).

## Step 2. Log Analytics workspace

*Log Analytics workspaces → Create*: name `<prefix>-logs`, pricing tier Pay-as-you-go. After creation: *Settings → Usage and estimated costs → Data retention* = 30 days. Optional: *Daily cap* = 0.5 GB.

## Step 3. Managed identity

*Managed Identities → Create*: name `<prefix>-apps`. Both container apps will run with it. Open it and note the **Client ID** (needed in step 9).

## Step 4. Container registry

*Container registries → Create*: name `<prefix>registry` (letters only), SKU **Basic**. Admin user: leave disabled.

After creation: *Access control (IAM) → Add role assignment* → role **AcrPull** → *Managed identity* → `<prefix>-apps`.

## Step 5. Storage account

*Storage accounts → Create*:
- name `<prefix>store`, performance Standard, redundancy **LRS**;
- *Advanced*: require secure transfer ✔, minimum TLS 1.2, **Allow enabling anonymous access on individual containers ✘**, *Enable storage account key access* ✔ (the API uses a connection string);
- *Data protection*: soft delete for blobs and containers, 7 days is enough.

After creation, *Data storage → Containers → + Container*, three private containers: `photos`, `deletion-ledger`, `dataprotection`.

Then *Security + networking → Access keys → Show* → copy **Connection string** of key1 (needed in step 7). Do not paste it anywhere else.

## Step 6. Key Vault

*Key vaults → Create*: name `<prefix>-vault`, tier Standard, *Access configuration* = **Azure role-based access control**, soft delete stays on (purge protection off, so you can re-create it with the same name after a teardown).

RBAC on the vault (*Access control (IAM) → Add role assignment*):
- **Key Vault Administrator** → yourself (otherwise you cannot add secrets in the portal);
- **Key Vault Crypto User** → managed identity `<prefix>-apps`;
- **Key Vault Secrets User** → managed identity `<prefix>-apps`.

Role assignments take 1–5 minutes to apply. Then:
- *Objects → Keys → Generate*: name `data-protection`, RSA 2048. Open its current version and copy the **Key Identifier** (`https://<prefix>-vault.vault.azure.net/keys/data-protection/<version>`), needed in step 9. (The template uses the versionless URI; either works.)
- *Objects → Secrets* — create the secrets in step 7 and step 8.

## Step 7. MongoDB Atlas (free M0)

On [cloud.mongodb.com](https://cloud.mongodb.com):
1. Create an organisation and project, then *Create cluster* → **M0 Free**, provider **Azure**, the nearest available European region (e.g. Germany West Central or Netherlands/West Europe).
2. *Database Access → Add new database user*: name e.g. `resumiser-api`, a long generated password, role *Read and write to any database*.
3. *Network Access → Add IP Address* → `0.0.0.0/0`. (Container Apps on Consumption have no fixed outbound IP. Acceptable for a demo with a strong password; production uses the Private Endpoint instead.)
4. *Connect → Drivers* → copy the `mongodb+srv://…` string, insert the user and password. Add a database name after the host, e.g. `…mongodb.net/resumiser?retryWrites=true&w=majority`.

In Key Vault create the secrets:
- `mongo-connection` = this connection string;
- `blob-connection` = the storage connection string from step 5.

## Step 8. E-mail (Azure Communication Services)

Sign-up, password reset and similar flows send e-mail, so the API needs an SMTP server.

1. *Email Communication Services → Create*: name `<prefix>-email`, data location **Europe**.
   Open it → *Provision domains → Add domain → Azure managed domain*. You get a domain like `xxxxxxxx.azurecomm.net`; the sender is `DoNotReply@xxxxxxxx.azurecomm.net`. Note both.
2. *Communication Services → Create*: name `<prefix>-communication`, data location **Europe**. Open it → *Email → Domains → Connect domain* → pick the managed domain.
3. SMTP credentials:
   - *Microsoft Entra ID → App registrations → New registration*: name `<prefix>-smtp`. In it: *Certificates & secrets → New client secret* — copy the **value** at once.
   - In `<prefix>-communication` → *Access control (IAM)* → role **Communication and Email Service Owner** (or a custom role with send permissions) → the app `<prefix>-smtp`.
   - In `<prefix>-communication` → *Email → SMTP Usernames → Add*: choose the app; username e.g. `noreply@resumiser`. (If your portal has no *SMTP Usernames* yet, the username is `<communication resource name>.<app client id>.<tenant id>`.)
4. Key Vault secrets: `smtp-password` = the client secret value.
   Also `anthropic-api-key` = your Anthropic key if you want CV import; otherwise any placeholder such as `disabled` (the app starts; only import will fail).

## Step 9. Virtual network and Container Apps environment

1. *Virtual networks → Create*: name `<prefix>-network`, address space `10.40.0.0/16`, one subnet `infrastructure` = `10.40.0.0/23`. (The VNet is free; the API trusts proxy headers only from this range.)
2. *Container Apps Environments → Create*:
   - name `<prefix>-apps`, region Germany West Central, **Environment type = Workload profiles**, keep only the *Consumption* profile (no dedicated profiles: they cost money even when idle);
   - *Monitoring*: Azure Log Analytics → `<prefix>-logs`;
   - *Networking*: Use your own virtual network = Yes → `<prefix>-network` / subnet `infrastructure`, **Virtual IP = External**.

## Step 10. Build and push the images (from your machine)

```bash
cd ~/git/work/resumiser
tag=$(git rev-parse HEAD)
bash scripts/release/build-images.sh "$tag" --release
az acr login -n <prefix>registry
for app in api web; do
  docker tag resumiser-$app:$tag <prefix>registry.azurecr.io/resumiser-$app:$tag
  docker push <prefix>registry.azurecr.io/resumiser-$app:$tag
done
```
Check in the portal: registry → *Repositories* shows `resumiser-api` and `resumiser-web`.

## Step 11. The two container apps and the routing

### 11a. App `api`

*Container Apps → Create*:
- *Basics*: name `api`, environment `<prefix>-apps`;
- *Container*: uncheck "quickstart image"; registry `<prefix>registry`, image `resumiser-api`, tag `<tag>`, **Authentication = Managed identity → `<prefix>-apps`**; workload profile Consumption; CPU 0.5, memory 1 Gi;
- *Ingress*: enabled, **Accepting traffic from anywhere**, transport HTTP, target port **8080**, insecure connections off.

Create it. The first revision will fail (no secrets yet) — that is expected. Then on the app:

1. *Identity → User assigned → Add* `<prefix>-apps` (if the wizard did not attach it).
2. *Settings → Secrets → Add*, four times, type **Key Vault reference**, identity `<prefix>-apps`:

   | Secret name | Key Vault secret URL |
   |---|---|
   | `mongo-connection` | `https://<prefix>-vault.vault.azure.net/secrets/mongo-connection` |
   | `blob-connection` | `https://<prefix>-vault.vault.azure.net/secrets/blob-connection` |
   | `smtp-password` | `https://<prefix>-vault.vault.azure.net/secrets/smtp-password` |
   | `anthropic-api-key` | `https://<prefix>-vault.vault.azure.net/secrets/anthropic-api-key` |

3. *Application → Revisions and replicas → Create new revision* → edit container `api` → *Environment variables* (source "Manual" = plain value, "Reference a secret" = secret):

   | Name | Value |
   |---|---|
   | `ASPNETCORE_ENVIRONMENT` | `Production` |
   | `Mongo__ConnectionString` | secret `mongo-connection` |
   | `Blob__ConnectionString` | secret `blob-connection` |
   | `Email__Smtp__Host` | `smtp.azurecomm.net` |
   | `Email__Smtp__Port` | `587` |
   | `Email__Smtp__EnableSsl` | `true` |
   | `Email__Smtp__Sender` | `DoNotReply@xxxxxxxx.azurecomm.net` (step 8) |
   | `Email__Smtp__Username` | the SMTP username from step 8 |
   | `Email__Smtp__Password` | secret `smtp-password` |
   | `Anthropic__ApiKey` | secret `anthropic-api-key` |
   | `Accounts__PublicBaseUrl` | `https://<public address from 11c>` — fill in after 11c, then create one more revision |
   | `Accounts__DataProtection__BlobContainer` | `dataprotection` |
   | `Accounts__DataProtection__KeyVaultKeyId` | the key identifier from step 6 |
   | `Accounts__DataProtection__ManagedIdentityClientId` | the Client ID from step 3 |
   | `ReverseProxy__TrustedNetworks__0` | `10.40.0.0/23` |

   *Health probes*: liveness HTTP GET `/api/v1/health/live` port 8080; readiness HTTP GET `/api/v1/health/ready` port 8080.
   *Scale*: min **0**, max **2**, HTTP rule 100 concurrent requests.

### 11b. App `web`

Same as `api`, with image `resumiser-web:<tag>`, CPU 0.25 / 0.5 Gi, ingress external on port 8080, probes `GET /` on 8080, scale min 0 / max 2. It needs no secrets or variables.

### 11c. One public address for both (path routing)

The web app calls the API on the same origin (cookies are `SameSite=Strict`), so `/api/…` must go to `api` and everything else to `web`. That is the environment's *HTTP route configuration*. The portal UI for it may still be in preview, so use the CLI:

```bash
cat > routes.yaml <<'EOF'
rules:
  - description: API, OAuth and MCP
    routes:
      - match: { prefix: /api/ }
      - match: { prefix: /mcp }
      - match: { prefix: /oauth/authorize }
      - match: { prefix: /oauth/token }
      - match: { prefix: /oauth/register }
      - match: { prefix: /oauth/revoke }
      - match: { prefix: /.well-known/ }
    targets:
      - containerApp: api
  - description: The single-page app
    routes:
      - match: { prefix: / }
    targets:
      - containerApp: web
EOF
az extension add -n containerapp --upgrade
az containerapp env http-route-config create -g <rg> -n <prefix>-apps -r public --yaml routes.yaml
az containerapp env http-route-config show   -g <rg> -n <prefix>-apps -r public --query properties.fqdn -o tsv
```

The last command prints the public address. Put `https://<that address>` into `Accounts__PublicBaseUrl` on `api` (11a, step 3) and create a new revision.

## Step 12. Check it works

```bash
origin=https://<public address>
curl -s $origin/api/v1/health/live
curl -s $origin/api/v1/health/ready      # 200 = Mongo and Blob reachable
bash scripts/release/smoke.sh $origin     # the release smoke test
```
Then in a browser: sign up (the confirmation e-mail arrives from `DoNotReply@…azurecomm.net`, check the spam folder), create a resume, export a PDF.

Troubleshooting:
- app → *Revisions and replicas*: the revision status and why it failed;
- app → *Monitoring → Log stream*, or *Logs* with `ContainerAppConsoleLogs_CL | where ContainerAppName_s == "api" | order by TimeGenerated desc`;
- typical errors: `Mongo configuration is missing` (secret reference or env name), `Production needs a persisted data-protection key ring` (one of the three `Accounts__DataProtection__*` variables), Key Vault 403 (role from step 6 not applied yet — wait and restart the revision), image pull error (AcrPull from step 4).

## Updating to a new version

Steps 10 with the new commit, then on each app *Create new revision* → change the image tag. Update `api` before `web`.

## Teardown (stop paying)

1. Portal → resource group `<rg>` → *Delete resource group*.
2. *Key vaults → Manage deleted vaults* → purge `<prefix>-vault` (otherwise the name stays taken for 90 days).
3. Entra ID → App registrations → delete `<prefix>-smtp`.
4. Atlas: terminate the cluster (M0 is free, so this is optional).

To pause without deleting: with min replicas 0 the apps cost nothing when idle; the registry (~$5/month) and a few cents of storage remain.
