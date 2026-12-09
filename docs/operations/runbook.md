# Operations Runbook

Owner: operations. Started in P13 (AC-P13-17); P15 put every production setting into code (`infrastructure/azure/main.bicep`, `infrastructure/atlas/`, ADR-057) and added sections 10–13. What only the owner can do with credentials is in `docs/operations/release-checklist.md`. Every procedure here keeps to `.claude/rules/03-security-privacy.md`: no resume content, contact data, password, token or photo bytes in a log, ticket or chat.

Sources: NFR-08…NFR-14, ADR-009, ADR-012, ADR-016, ADR-033, ADR-036, ADR-038, ADR-039 (and its P13 amendment), `docs/phases/P13/decisions.md`.

## 1. Backup policy (NFR-10)

| Store | Setting | Value | Why |
|---|---|---|---|
| MongoDB Atlas cluster | Continuous cloud backup (point-in-time restore) | on; restore window **7 days** | RPO ≤ 1 min: the oplog is shipped continuously |
| MongoDB Atlas cluster | Snapshot schedule | daily, retained **30 days**; no longer retention tier | "Daily backups kept 30 days"; ADR-039 §4 needs every backup gone within 30 days |
| MongoDB Atlas cluster | Region and snapshot copies | Azure Germany West Central; copies only to Germany North | ADR-012 |
| Storage account, container `photos` | Blob versioning, soft delete, point-in-time restore | versioning on; soft delete **30 days**; point-in-time restore **29 days** (must be below soft delete) | Blob side of NFR-10 |
| Storage account | Replication | GRS paired Germany West Central → Germany North | ADR-012 |
| Container `deletion-ledger` | Outside every restore; lifecycle rule deletes after **35 days**; time-based immutability (append-only) **35 days** | ADR-039 §4: the ledger survives the restore it is applied to |

The application side of RPO is already enforced: every write is acknowledged with `w: majority` (resume writes also `j: true`), and nothing in the code can weaken it (P13 test D05). A connection string must not carry a `w=` option; the stores override it anyway.

The Blob rows are in `infrastructure/azure/main.bicep` (with a lifecycle rule that deletes previous photo versions after 30 days, so a deleted photo does not outlive the backup window, ADR-039 §4); the Atlas rows are `infrastructure/atlas/cluster.json` and `backup-schedule.json`, applied by `scripts/release/atlas-apply.sh <project-id>`. Both are asserted by `tests/infrastructure/test_azure_iac.py` and `test_atlas_policy.py`. At go-live, record the effective values (the Atlas schedule `atlas-apply.sh` prints, `az storage account blob-service-properties show -n <account> -g <rg>`) in the release record (checklist R-30).

## 2. Restore and reconciliation (ADR-039 §4)

A restore brings back data users deleted. Reconciliation deletes it again **before traffic resumes**. Never skip step 5.

1. Open an incident. Record the target time and the reason. No user data in the record.
2. Stop traffic and the jobs: set the web and API ingress to zero traffic (or scale both apps to 0 replicas). The jobs run inside the API replicas, so scaling the API to 0 stops them too.
3. Restore the database: Atlas point-in-time restore of the cluster to the target time (same cluster, or a new one that the API then points to).
4. Restore the photos: `az storage blob restore` for the storage account with `--blob-range photos/` only, to the nearest time not after the database's. **Never include `deletion-ledger`.** If the two times differ, step 6 of the reconciliation removes blobs the database no longer knows.
5. Reconcile: run the API image once as a Container Apps job, with the API's configuration and secrets:
   ```bash
   dotnet ResumeBuilder.Api.dll reconcile-restore
   ```
   It builds the host, runs ADR-039 §4 steps 1–6, logs one line, and exits without starting Kestrel or any job:
   ```text
   restore_reconciled ledger_loaded=… accounts_erased=… resumes_purged=… photos_deleted=… photo_references_cleared=… trash_purged=… snapshots_deleted=… orphan_photos=… orphan_owners=…
   ```
   Exit 0: done. Exit 1 (`restore_reconciliation_failed`): fix the cause (usually store connectivity) and run it again. It is idempotent; a second run after a successful one reports zeros.
6. Restore traffic. Record the counts from step 5 in the incident, nothing else.

What reconciliation does, in order: load the ledger's blob copy into the restored `deletion_ledger` collection; erase every ledgered account; delete every ledgered resume with its snapshots and photos; delete every ledgered photo's blobs and clear it from any restored resume (its version moves, so open tabs get the ADR-029 notice); purge trash older than 30 days and snapshots older than 30 days; delete blobs of owners that do not exist and photos no resume references. A resume in the trash is live: its photo is kept (DD-P13-05).

**Drill.** The automated drill is `P13RestoreTests.D02` (`dotnet test backend/tests/ResumeBuilder.Api.Tests --filter D02`): a real `mongodump`/`mongorestore` and a photo-container restore over an erased account, a resume deleted from the trash, a resume purged by the job, a removed photo and a replaced photo. Run it after any change to the lifecycle code. P15 ran this procedure step by step with the release images on the rehearsal stack (`bash scripts/release/rehearse.sh restore-drill`, evidence `docs/phases/P15/qa-evidence/restore-drill.log`); the owner repeats it against a staging copy of the production cluster before go-live (checklist R-33).

**Known gap (DD-P15-25).** A deletion request lives only on the account record until the purge job ledgers it (≤ 15 min, ≤ 24 h if the purge keeps failing). A restore to a time **before** the request, done **before** the purge ran, brings the account back with no record of the request. Before a restore, look for `account_purge_pending` in the hours before the target time; after it, ask any user who reports a lost deletion request to request it again.

## 3. Lifecycle jobs

| Job (lease name) | Period | Does | Disable on a replica |
|---|---|---|---|
| `account-purge` | 15 min | Erases accounts whose deletion was requested (FR-ACC-03, ≤ 24 h) | `Accounts__DeletionWorker__Enabled=false` |
| `resume-lifecycle` | 15 min | Finishes interrupted purges and photo removals | `Resumes__LifecycleWorker__Enabled=false` |
| `trash-expiry` | 1 h | Purges resumes trashed more than 30 days ago (ADR-016) | `Resumes__TrashExpiryWorker__Enabled=false` |

Each job runs under a lease in the `job_leases` collection (DD-P13-03): one replica runs a given period; a lease lasts one period and is taken over when it expires, so a crashed replica delays a job by at most one period. To force a run, delete the job's row from `job_leases`; the next tick of any replica takes it. The e-mail outbox worker (1 min) claims each message on its own and needs no lease.

## 4. Operational events

All are counts or fixed names, never content (P13 tests O01, O02). Log Analytics keeps them **30 days** in the EU (workspace `<prefix>-logs`, retention 30 days, Germany West Central; container logs land in `ContainerAppConsoleLogs_CL`, column `Log_s`).

| Event | Level | Meaning | Action |
|---|---|---|---|
| `account_purge_pending {PendingCount} of {DueCount}` | Warning | Some due erasures failed this run | Alert if it repeats for 4 runs (1 h): the 24 h bound is at risk |
| `account_deletion_notice_undelivered` | Warning | The deletion notice could not be sent; the erasure went on | None per event; watch the mail provider |
| `account_mail_delivery_failed {FailedCount} … {LongDeferralCount} …, last error {ErrorKind}` | Warning | Verification or reset mail is being retried; `ErrorKind` names the last failure by type only, e.g. `SmtpException(MustIssueStartTlsFirst) <- AuthenticationException` (sign-in or TLS), `SmtpException(GeneralFailure) <- SocketException(ConnectionRefused)` (server unreachable), `InvalidOperationException` (body unreadable with this key ring, §5) | Alert when `LongDeferralCount` > 0 |
| `resume_lifecycle_pending {PendingCount} of {AttemptedCount}` | Warning | Purges or photo removals did not finish | Alert if it repeats for 4 runs |
| `trash_expiry_pending {PendingCount} of {AttemptedCount}` | Warning | Expired resumes are hidden but not yet deleted | The lifecycle job retries; alert if it repeats |
| `scheduled_job_failed {Job}` | Warning | A job threw | Check store connectivity |
| `restore_reconciled {Counts}` | Information | Section 2, step 5 | Copy the counts into the incident |
| `client_event {Type} {Code} {ResumeId} {EngineVersion}` | Information | Browser-reported PDF failures and preview/PDF mismatches (NFR-13) | Track the rate per `EngineVersion` after a release |
| `request_failed internal_error …` | Error | Unhandled request failure, trace ID only | Investigate by trace ID |
| `security_audit {Action} {Outcome} {AccountId} {TraceId} {ClientIp} {At}` | Information | T-RE-01 (DD-P15-05): `login`, `reauthenticate`, `password_change`, `password_reset`, `account_deletion_request`, `data_export`; `AccountId` is `-` for a failed login. The security log of ADR-039 §5 (30 days) | Answer a disputed action by account ID; never export it with an e-mail address. Failed logins feed `login-failures` |

Framework categories are silent by design (P04 C-1). Readiness (`/api/v1/health/ready`) answers 503 while MongoDB is unreachable; the platform's probe sends no cookie.

## 5. Data-protection keys (ADR-036)

The key ring protects session tickets, antiforgery tokens and the bodies of unsent mail. Keys live 90 days; a new key is created before the old one expires, and old keys stay in the ring to read what they protected.

- Production keeps the ring in the blob `dataprotection/keys.xml`, wrapped by the Key Vault key `data-protection` through the apps' managed identity (`Accounts__DataProtection__BlobContainer`, `…__KeyVaultKeyId`, `…__ManagedIdentityClientId`, set by the Bicep; DD-P15-06). Every replica shares it. **The API refuses to start in Production with no persisted ring.** The `dataprotection` container is never restored (§2 restores `photos/` only). Locally, `Accounts__DataProtection__KeyDirectory` points at a directory.
- Mail queued before an emergency rotation cannot be read any more. It is deferred like a failed send, never deleted, and the mail behind it keeps flowing (DD-P15-27); it shows in `account_mail_delivery_failed` and, after the fast-retry window, in the `mail-deferred` alert. Ask affected users to request the link again.
- **Routine rotation** is automatic. Check quarterly that a key newer than 90 days exists in the ring.
- **Emergency rotation** (a key may be exposed): revoke every key in the ring (key manager `RevokeAllKeys`, with a reason), restart the API replicas. Effects: every session ends (users log in again), every open form needs a fresh CSRF token (the client retries once by itself, DD-P13-17), and pending verification or reset mail can no longer be read: ask affected users to request it again. No user data is lost. Rotate the Key Vault wrapping key too.

## 5a. MCP connector: grants and keys (ADR-056, change MCP-01)

The OAuth authorization server stores clients, grants and tokens in MongoDB (`openiddict.*` collections). Tokens are opaque references whose payload is protected by the same data-protection ring (§5, DD-MCP-20); no other key exists.

- **Revoke one user's grants:** the user disconnects in Account settings → Connected apps, or changes or resets the password (all grants end). Account deletion ends them at once and the purge removes the records.
- **Revoke every grant** (suspected token theft): set every row of `openiddict.authorizations` to `status: "revoked"` and every row of `openiddict.tokens` to `status: "revoked"`; validation checks both on every call, so it takes effect immediately. Users reconnect from their AI app.
- **Key rotation:** routine and emergency rotation of the ring (§5) also invalidates every access and refresh token and every unused authorization code. Clients get 401 and run the authorization flow again; nothing else is lost.
- **Registrations:** dynamic registration mints a client per connection; `oauth-client-cleanup` (hourly, lease) deletes clients older than 24 hours with no grant and prunes ended tokens and grants (DD-MCP-18).
- **Ingress routes** (the environment's route config in the Bicep, ADR-057 §2): besides `/api/*`, route `/mcp`, `/oauth/authorize`, `/oauth/token`, `/oauth/register`, `/oauth/revoke`, `/.well-known/oauth-authorization-server` and `/.well-known/oauth-protected-resource/mcp` to the API (`contracts/mcp/oauth.json`); `/oauth/consent` stays on the web image. `Accounts__PublicBaseUrl` must be the public origin: it is the OAuth issuer and the token audience (`{base}/mcp`).
- **Rate limits:** `mcp-read` 600 and `mcp-write` 120 per user per hour, `oauth-register` 20 per IP and `oauth-token` 60 per client per hour, per replica (§8).

## 6. EU residency checks (ADR-012, NFR-09)

Run before go-live (checklist R-31) and after any infrastructure change. Every answer must be an EU region.

```bash
az resource list --resource-group <rg> --query "[].{name:name, type:type, location:location}" -o table   # germanywestcentral or germanynorth only
az storage account show -n <account> --query "{primary:primaryLocation, secondary:secondaryLocation}"
az monitor log-analytics workspace show -g <rg> -n <workspace> --query "{location:location, retention:retentionInDays}"
atlas clusters describe <cluster> --output json | jq '.replicationSpecs[].regionConfigs[] | {providerName, regionName}'   # AZURE / GERMANY_WEST_CENTRAL
az communication email domain show … # ACS Email data location: Europe (ADR-034)
curl -sI https://<host>/ | grep -i content-security-policy   # connect-src 'self': the browser can reach no other origin
```

The application side is tested: the browser can reach only its own origin (CSP, DD-P13-18, and the E2E network audits), and the backend has no outbound HTTP client (architecture test AR01); its only peers are the configured MongoDB, Blob and SMTP endpoints.

## 7. Transport and edge

- Ingress: HTTPS only, HTTP redirected (`allowInsecure: false` on both apps, in the Bicep; `smoke.sh` checks the redirect). The API and the web image send HSTS (`max-age=31536000; includeSubDomains`); `__Host-` cookies are `Secure`.
- Trusted proxies: set `ReverseProxy__TrustedNetworks__0=<ingress CIDR>` (or `ReverseProxy__TrustedProxies__N` for single addresses). Without it, client addresses in rate limits and security logs are the ingress's.
- The web image sends the CSP, `X-Frame-Options: DENY`, `nosniff`, `Referrer-Policy: no-referrer` and a restrictive `Permissions-Policy`; hashed assets are cached for a year, `index.html` is revalidated.

## 8. Rate limits (ADR-038)

The limits of ADR-038 §2 apply per replica for the in-process counters (`global`, `auth-login` per IP, `auth-email` per IP, `doc-write`, `photo-upload`, `data-export`, `client-events`). With N replicas the effective limit is up to N × the table. Login back-off per account and mail per address are in MongoDB and hold across replicas (DD-P13-10). Production runs 2–4 API replicas, so **N = 4**: the in-process limits are at most 4× the table (DD-P15-12). Change `maxReplicas` in the Bicep and this line together.

## 9. Retention decisions

- Accounts that never verify are not expired automatically in v1 (DD-P13-09): they can hold resumes (ADR-013), and the user can delete the account. Revisit if sign-up abuse appears in the `auth-email` counters.
- Exports are never stored (ADR-039). The data archive is built in the browser (FR-ACC-04).

## 10. Deployment (ADR-057 §5–§6, DD-P15-40, DD-P15-41)

**First release only, before anything else** (from a workstation with `az login` and the variables below; DD-P15-41, DD-P15-42):
1. `bash scripts/release/deploy.sh --infrastructure` deploys the template without the apps (`deployApps=false`): registry, Key Vault, storage, network, logs, alerts, and the e-mail domain **unlinked**. `atlasPrivateLinkServiceId` may still be empty.
2. Atlas: `bash scripts/release/atlas-apply.sh <project-id>`, create the Atlas private endpoint service for this VNet, put its resource ID into the parameters as `atlasPrivateLinkServiceId`, and run step 1 again (it adds the endpoint).
3. Verify the e-mail domain (SPF, DKIM, DMARC records; checklist R-34).
4. Write the secrets the API reads, one command each. `--file` keeps the value out of the shell history and `--output none` keeps it off the screen and out of any captured session:
   ```bash
   az keyvault secret set --vault-name <prefix>-vault -n mongo-connection  --file mongo-connection.txt  --output none
   az keyvault secret set --vault-name <prefix>-vault -n smtp-password     --file smtp-password.txt     --output none
   az keyvault secret set --vault-name <prefix>-vault -n anthropic-api-key --file anthropic-api-key.txt --output none
   shred -u mongo-connection.txt smtp-password.txt anthropic-api-key.txt
   ```
   (`blob-connection` is written by the template.)
5. Release normally (below). The first normal release creates the apps, their route and certificate, and links the verified e-mail domain.

**Every release** is the GitHub workflow **deploy** (`.github/workflows/deploy.yml`), started by hand on the commit to release, in the `production` environment (required reviewers; the concurrency group `production` runs one release at a time). It runs `scripts/release/deploy.sh`:

1. Logs in to Azure with the job's OIDC token (federated credential; no secret anywhere).
2. Looks the registry up in the resource group: absent, it stops and asks for step 1 above; a failed lookup stops; it never creates or changes the registry. Any failure up to step 4 says that the apps were not touched.
3. Builds both images from the commit (`--pull --no-cache`), scans them (`scan-images.sh`; any unwaived finding stops the release), pushes them, and reads each pushed digest from the registry. Every image reference that reaches Azure is `<host>/<path>@sha256:<digest>`.
4. **Publishes the release record before anything changes** (git SHA, both digests, `status: pending`) between `RELEASE RECORD BEGIN` and `RELEASE RECORD END` in the job log and in the job summary.
5. Deploys `infrastructure/azure/main.bicep` with those digests and `release=<git sha>`. The template switches `api` before `web`; each app changes revision only when the new one passes readiness.
6. Runs `scripts/release/smoke.sh <public origin>` and marks the record `deployed` (job summary). The job succeeds only after that mark.

**It never rolls back by itself.** A failure before step 5 says the apps were not touched. A failure in step 5 or 6 stops the job and prints how to roll back or retry with `rollback.sh` (§11); the apps may then be on two releases. A smoke failure on the **first** release has nothing to return to: stop both apps (Container Apps *stop*: `az rest --method post --url "https://management.azure.com/subscriptions/<sub>/resourceGroups/<rg>/providers/Microsoft.App/containerApps/<api|web>/stop?api-version=2025-07-01"`), fix, and release again.

The same script runs from a workstation with an `az login` and the variables it names; never at the same time as a workflow run. Rehearsal: `bash scripts/release/rehearse.sh deploy-drill` (evidence `docs/phases/P15/qa-evidence/deploy-drill.log`).

**Compatibility rule.** Rollback assumes the previous release can read what the new one wrote. Contract changes are additive (ADR-006); a change that is not additive needs its own rollback plan in its ADR before it ships.

## 11. Rollback

1. Take the record of the release to return to: the job summary of its **deploy** run (`status: deployed`), saved as a file. To retry a release that stopped half way, save the record its job log printed (`pending`).
2. Run `bash scripts/release/rollback.sh <record.json>` from a workstation with `az login` and the variables of §10. It checks both image references and the git SHA, never rebuilds, and deploys that record **whatever is running**, including two apps left on different releases by a failed deploy.
3. The smoke test runs again. If it fails, the job prints the command again; choose an older record or stop the apps (§10) and open an incident (§12).

Sessions survive a rollback when both releases share the key ring (every release from P15 on). Data written by the newer release stays.

## 12. Incident response

**Severity.**

| Level | Meaning | Examples | Response |
|---|---|---|---|
| SEV-1 | Users cannot work, or data or security is at risk | `availability` alert, failed release smoke, suspected key or token exposure, cross-user data seen | Now, any hour |
| SEV-2 | A function is broken or a legal deadline is at risk | `purge-pending` (24 h erasure), `mail-deferred`, `login-failures`, `request-failed` | Same working day |
| SEV-3 | Degraded, no deadline | `lifecycle-pending`, `trash-pending`, `pdf-failures`, `job-failed` once | Next working day |

**Roles.** The owner is incident lead and decides on rollback, restore and notification. One person acts, one writes the incident record; with one person on duty, write as you act.

**First steps.**
1. Open an incident record: time, alert or report, severity. **No user data in it**: account IDs and trace IDs only, never an e-mail address, resume content or token (`.claude/rules/03-security-privacy.md`).
2. Contain: a bad release → rollback (§11); a suspected key exposure → emergency rotation (§5) and revoke every grant (§5a); abuse → check `security_audit` and the rate-limit counters; a store outage → readiness answers 503 and the platform stops routing, so watch the `availability` alert.
3. Restore only by §2, never by hand edits of the database.
4. Close with the cause, the fix and any follow-up; for SEV-1, a short written review within a week.

**Personal data breach (GDPR Art. 33/34).** If personal data may have been exposed, lost or altered, the owner as controller assesses it at once. A breach that is likely to put people at risk is reported to the supervisory authority **within 72 hours** of becoming aware of it, and the people affected are told without undue delay when the risk is high. Keep the facts, effects and actions in the incident record whether or not it is reported. Sub-processors are listed in `docs/operations/sub-processors.md`.

**Communication.** Users hear about an outage longer than 30 minutes or any data issue that affects them, in plain words, by e-mail from the product's sender; never with another user's data.

## 13. Alerts (DD-P15-11)

All rules notify the owner's action group (`alertEmail`). Queries read `ContainerAppConsoleLogs_CL` for app `api`. Thresholds are starting values; revisit them after the first month of production counts (checklist R-40).

| Alert | Fires when | Severity | First action |
|---|---|---|---|
| `purge-pending` | `account_purge_pending` ≥ 4 in 1 h | SEV-2 | Store connectivity; the 24 h erasure (FR-ACC-03) is at risk |
| `lifecycle-pending` | `resume_lifecycle_pending` ≥ 4 in 1 h | SEV-3 | Blob connectivity; the job retries |
| `trash-pending` | `trash_expiry_pending` ≥ 2 in 2 h | SEV-3 | As above |
| `mail-deferred` | `account_mail_delivery_failed` with `LongDeferralCount` > 0 in 1 h | SEV-2 | ACS status and the SMTP secret; after a key rotation, expected (§5) |
| `job-failed` | any `scheduled_job_failed` in 15 min | SEV-3 (SEV-2 if it repeats) | Store connectivity |
| `request-failed` | ≥ 5 `request_failed` in 5 min | SEV-1 | Trace IDs in the log; roll back if a release just went out |
| `login-failures` | ≥ 50 `security_audit login failure` in 5 min, all accounts | SEV-2 | T-SP-02: the per-account back-off holds; look at the spread of `ClientIp`; consider a temporary block at the edge |
| `pdf-failures` | ≥ 20 `client_event … export_failed` in 1 h | SEV-3 | Compare with the release time and `EngineVersion` (NFR-13) |
| `availability` | readiness fails from 2 of 3 EU test locations (every 5 min) | SEV-1 | NFR-11 (99.5 % a month is 3.6 h): check the apps, Mongo, the certificate |
