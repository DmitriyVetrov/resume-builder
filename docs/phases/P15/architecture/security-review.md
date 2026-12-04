# P15 Release Security Review

Baseline: the P01 register (`docs/phases/P01/architecture/threat-model.md` §4) and P13's re-review (`docs/phases/P13/architecture/threat-model-review.md`). Reviewed by the operator on 2026-11-22 against the release candidate on the rehearsal stack; the independent check is the external review (`review/code-review.md`). "Go-live" marks a control that is in code and tested here but takes effect only when the owner applies it (`docs/operations/release-checklist.md`).

## Every threat in the register

| Threat | Mitigation as released | Evidence | Status |
|---|---|---|---|
| T-SP-01 password guessing | Per-account back-off after 5 failures, per-IP login limit | P06 tests; P13 credential-stuffing check | Closed |
| T-SP-02 credential stuffing | Back-off keyed by account in MongoDB (holds across addresses and replicas); **failure-rate alert** `login-failures` (≥ 50 failed logins in 5 min) fed by `security_audit login failure` | DD-P13-29; AU02; `test_azure_iac.py` `check_alerts`; runbook §13 | Closed (alert active at go-live) |
| T-SP-03 session theft or fixation | Server sessions, `__Host-` strict secure cookies, rotation at login, HSTS from API and web | P06; P13 S05; smoke checks HSTS and the HTTPS redirect | Closed |
| T-SP-04 token theft or replay | Hashed single-use tokens in the URL fragment, expiry | P06 | Closed |
| T-SP-05 drafts saved into the wrong account | Local drafts keyed by account, cleared on sign-out | P06, P08 | Closed |
| T-SP-06 phishing imitating our mail | Mail only from the verified ACS domain with SPF, DKIM and DMARC (go-live DNS, checklist R-34); mails carry only links to the product's own domain | ADR-034; `main.bicep` ACS domain `CustomerManaged` | Closed (go-live DNS) |
| T-SP-07 address squatting | Verification before export and archive; "account already exists" mail to the real owner | ADR-013, P06 | Closed |
| T-TA-01 lost update | `If-Match` versions, 412 and the conflict copy | P07, P08 | Closed |
| T-TA-02 hostile documents | Closed schemas, size and depth limits | P02, P07 | Closed |
| T-TA-03 hostile link schemes | Scheme allow-list in model, preview and PDF | P07, P09, P11, P12 | Closed |
| T-TA-04 hostile images | Magic bytes, header dimension check, re-encode | P13 U01–U05 | Closed |
| T-TA-05 CSRF | Antiforgery on every unsafe call, single-flight bootstrap | P13 S08; KR01 (a CSRF token from one replica accepted by the other) | Closed |
| T-TA-06 supply chain | Lock files, digest-pinned images (now also the .NET SDK, ASP.NET runtime and k6), SHA-pinned actions, OSV on lock files **and on both release images** | `security.sh`; `scan-images.sh`; IMG01 | Closed |
| T-TA-07 idempotency misuse | Keys scoped to user and bound to the request hash | P07, P08 | Closed |
| T-RE-01 disputed security actions | `security_audit` events with account ID, action, outcome, time, trace ID and forwarded IP for login, re-authentication, password change and reset, deletion request and export, 30 days in Log Analytics | AU01–AU07; `test_azure_iac.py` `check_logs` | Closed |
| T-RE-02 disputed data loss | Majority writes, replay, local queue | P13 D05, RS01, RS02 | Closed |
| T-ID-01 account enumeration | Uniform answers and timing | P06 | Closed |
| T-ID-02 cross-user disclosure | Owner checks, private containers, API-mediated photos, `no-store` | P07; P13 S01–S04; `check_storage` (no public access) | Closed |
| T-ID-03 tokens in URLs | Fragments, `Referrer-Policy: no-referrer` | P06; smoke checks the web headers | Closed |
| T-ID-04 photo metadata | Re-encode | P07 | Closed |
| T-ID-05 content in logs | Allow-listed events; the new `security_audit` carries IDs and an address only | P13 O01/O02; AU07 canaries | Closed |
| T-ID-06 local data for the next user | Cleared on sign-out | P06, P08, P11 | Closed |
| T-ID-07 third-party leakage | CSP `connect-src 'self'`, bundled fonts | P13 L03; smoke checks the CSP | Closed |
| T-ID-08 residency | Every regional resource restricted to Germany West Central, storage pair Germany North, ACS Europe, Atlas Germany West Central with copies to Germany North; Anthropic for CV import is the documented exception (ADR-012 Amendment 1) | `check_location`, `check_email`, `test_atlas_policy.py`; runbook §6 commands at go-live (R-31) | Closed (go-live evidence R-31) |
| T-ID-09 restore resurrects erased data | Dual ledger, reconciliation before traffic | P13 D02–D04; P15 restore drill with the release images | Closed; residual below |
| T-ID-10 secret leakage | gitleaks on tree and history; no secret in Bicep, parameters, images or workflow; Key Vault references only | `security.sh`; IAC13; IMG01; PL01 | Closed |
| T-ID-11 XSS | CSP `script-src 'self'`, closed rich-text schema | P05, P09, P11, P13 | Closed |
| T-ID-12 export interception | Re-auth, verified address, `no-store`, 3/h | P13 | Closed |
| T-DS-01 auth flooding and mail bombing | Per-IP and per-address limits | P06; ADR-038 | Closed |
| T-DS-02 write flooding | `doc-write` limit, size limits | P07; load test (100 users, autosave every 3 s, no 429) | Closed |
| T-DS-03 storage exhaustion | Upload limits, orphan sweep, previous photo versions deleted after 30 days | P13; `check_ledger_retention` | Closed |
| T-DS-04 victim lock-out | Back-off is a delay, not a lock; reset always works | P06 | Closed |
| T-DS-05 expensive validation | Bounded parsers | P04, P07 | Closed |
| T-DS-06 client freeze | Layout engine budget | P11 | Closed |
| T-EP-01 object-level authorization | Every operation classified and tested | P13 S01–S04 | Closed |
| T-EP-02 function-level authorization | Anonymous and unverified access tested per operation | P13 S01–S04 | Closed |
| T-EP-03 mass assignment | Closed request schemas | P02, P07 | Closed |
| T-EP-04 export gate bypass | Server enforces verification | P12, P06 | Closed |
| T-EP-05 a compromised API container reaches too far | Chiseled image: no shell or package manager, non-root UID 1654; one managed identity with Key Vault **Crypto User** and **Secrets User** on one vault and **AcrPull**, nothing else; Mongo over the Atlas private endpoint; no outbound HTTP client except the CV import provider | IMG01, IMG02; `check_registry_and_vault`; `check_atlas_endpoint`; P13 AR01 | Closed |
| T-EP-06 CI compromise deploying code | Deploy is manual (`workflow_dispatch`) in a protected environment with required reviewers; OIDC bound to that environment, no secret; pinned actions; read-only contents permission; images scanned before push | PL01; `deploy.sh`; checklist R-32 (environment protection and federated credential at go-live) | Closed (go-live settings R-32) |

## Surface added by P15

| Surface | Threat | Mitigation | Residual |
|---|---|---|---|
| `security_audit` events | IP addresses are personal data | 30-day retention, no e-mail or content, privacy notice says so | Accepted, legitimate interest (privacy notice) |
| Key ring in Blob, Key Vault wrap | Ring readable by anyone with the storage key | Wrapped by the Key Vault key; the storage key is itself a Key Vault secret; ring never restored | Accepted |
| Production refuses an unpersisted ring | A misconfiguration stops the API | Fails at start, visible in the deploy's smoke; the previous release keeps serving | None |
| Outbox deferral of unreadable mail (DD-P15-27) | A wrong ring on one replica could drop mail | Deferred, never deleted; visible in `mail-deferred` | None |
| Platform FQDNs of the apps | The API answers on `api.<env>.azurecontainerapps.io` too | `__Host-` cookies are bound to the custom domain; CORS is not enabled; the API answers there only what it answers on the domain | Accepted |
| Deploy workflow | A reviewer approves a bad commit; a deploy stops half way | The smoke stops the job and prints the rollback command; rollback by record whatever is running (runbook §11, DD-P15-40); the smoke helper never logs a response body | Accepted |
| Rehearsal ingress trusts `X-Forwarded-For` from the k6 container | Spoofed client addresses | Rehearsal only, one fixed container address; production trusts the infrastructure subnet only (`check_api_settings`) | None in production |

## Residual found in P15

**A deletion request lost by a restore (DD-P15-25, T-ID-09).** The request is recorded only on the account until the purge job ledgers it (≤ 15 min, ≤ 24 h if the purge fails). A restore to a time before the request, done before the purge ran, brings the account back. Rated low: it needs a restore inside a short window, and the runbook (§2) tells the operator how to find affected users. Closing it means ledgering the request itself, a change to ADR-039 §2; recorded for the owner in the release checklist (R-41), not a blocker.

## Result

Every threat in the P01 register has a final status. No blocker or critical threat is open. T-RE-01, carried from P13, is closed by the `security_audit` events; T-SP-02's alert, T-ID-08's residency and T-EP-05/T-EP-06's platform controls are in the Bicep and the workflow and take effect when the owner applies them at go-live.
