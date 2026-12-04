# Sub-processors (go-live record)

Owner: the controller (see the privacy notice). Required by ADR-012 §3 (suspended for residency by Amendment 1, kept as a record) and ADR-039. P15 drafted it from the deployed design (`infrastructure/azure/main.bicep`, `infrastructure/atlas/`, ADR-055); the owner confirms each DPA at go-live (release checklist R-36). Change this file and the privacy notice together.

| Sub-processor | Service | Personal data | Where | Contract |
|---|---|---|---|---|
| Microsoft Azure | Hosting: Container Apps, Blob Storage (photos, deletion ledger, key ring), Key Vault, Container Registry, Log Analytics, Application Insights availability test | Everything the product stores: account e-mail and password hash, resumes, photos, sessions; logs with account IDs and IP addresses (30 days) | Germany West Central; storage replicated to Germany North | Microsoft Products and Services Data Protection Addendum; EU Data Boundary |
| Azure Communication Services | Transactional e-mail (verification, password reset, account notices) | E-mail address, the message (a one-time link) | Data location Europe (ADR-034) | As above (Microsoft) |
| MongoDB Atlas | Managed database and its backups | Account and resume data; backups kept 30 days | Azure Germany West Central; snapshot copies in Germany North | MongoDB Data Processing Agreement |
| Anthropic | CV import only: turns the text extracted in the user's browser into a resume draft (ADR-055) | The text of the CV the user chose to import; never the file or a photo | United States (ADR-012 Amendment 1) | Anthropic commercial terms and Data Processing Addendum |

Not sub-processors of personal data: **GitHub** (source code and CI, fixture data only, ADR-012 §5) and the fonts and libraries bundled into the application, which make no network calls (the browser can reach only the product's origin, CSP `connect-src 'self'`).
