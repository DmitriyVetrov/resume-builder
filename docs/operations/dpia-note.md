# DPIA note (go-live)

Prepared in P15 for the controller (ADR-012, ADR-039, DD-P15-19). It is a screening note, not a full DPIA: it records why the processing is not high-risk under GDPR Art. 35 and which residual risks the controller accepts at go-live. The controller signs it off (release checklist R-36).

## Processing

Accounts (e-mail, password hash), resumes written by the user, an optional photo, security logs (account ID, IP, 30 days), and, only when the user imports a CV, the CV text sent to Anthropic. No special-category data is requested; a user may write such data into a resume on their own initiative. No profiling, no automated decision with legal effect, no tracking, no monitoring of public areas, no large-scale processing of special categories. Screening result: **no full DPIA required**, reviewed again if any of these change.

## Measures in place

| Risk | Measure | Evidence |
|---|---|---|
| Cross-user access | Owner check on every resume, photo and export operation; tested per operation | P13 S01–S04, P06/P07 tests |
| Credential theft | PBKDF2 hashing, per-account back-off, `__Host-` strict cookies, CSRF, HSTS; login-failure alert | ADR-036, ADR-038, P15 `login-failures` alert |
| Content in logs | Allow-listed events, canary test over every endpoint and job | P13 O01/O02, P15 AU07 |
| Erasure across backups | Dual deletion ledger re-applied after any restore; backups expire in 30 days | ADR-039 §4, P13 D02, P15 restore drill |
| Photo metadata | Re-encoding strips EXIF/GPS | P07 tests |
| Disputed security actions | `security_audit` events, 30 days | P15 AU01–AU07 |
| Key exposure | Key ring in Blob, wrapped by Key Vault; emergency rotation procedure | runbook §5 |

## Residual risks the controller accepts

1. **ADR-012 Amendment 1:** EU processing is suspended for the MVP for one function, CV import, which sends the extracted CV text to Anthropic in the United States. The user starts it explicitly and is told before it runs; the file and photo stay in the browser. Mitigation if this is not acceptable: disable the import or switch to an EU-hosted model (ADR-055).
2. **US-parented processors:** Microsoft and MongoDB process data in the EU under their DPAs and the EU Data Boundary, but are US companies (ADR-012). The EU-owned migration path in ADR-012 is the mitigation if required.
3. **Deletion request lost by a restore** (DD-P15-25): a restore to a time before a deletion request, taken before the purge ran (≤ 15 minutes), resurrects that account. Runbook §2 tells the operator how to find and contact affected users.
4. **No PDF/UA conformance claim** for exported PDFs (DD-P12-09): tagged, but not validated against PDF/UA.
