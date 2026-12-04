# MCP-01 — MCP server

- Status: **merged** into `main` (2026-11-21, `cffc9cb`, after rebasing onto `main` with IMP-01/IMP-02): steps 1–7 done, external review PASS at D2, acceptance PASS
  for every Must (`qa-report.md`; AC-MCP-12, a Should, open for a real Claude client). Merges into `main` after IMP-01. Owner decisions O-1 (a), O-2 (a), O-3 (a), O-4 (a),
  O-5 (b) were taken on 2026-11-21 ([decisions.md](decisions.md)).
- Branch: `feat/mcp-server`, stacked on `feat/cv-import` (DD-MCP-15); it merges into `main` after IMP-01.
  Review range: `feat/cv-import...HEAD`.
- Decision: [ADR-056](../../decisions/ADR-056-mcp-server.md) (`Accepted`); tool design in
  [tool-catalogue.md](tool-catalogue.md).
- Not a phase: no phase ID, no `TRACEABILITY.md` change. It follows the ADR-051 step order (plan → contract →
  test plan → red → green → external review → acceptance → merge), with its records in this folder, as
  UI-01, TPL-01 and IMP-01 did.

## Goal

A signed-in user connects Resumiser to their own AI client (claude.ai, Claude Desktop, Claude Code) through
OAuth. From the conversation they can then:

- create a resume from a CV the client has read;
- change the header, sections and entries one element at a time;
- open the result in the editor to check the preview and export.

Every write goes through the same use cases, validation, ownership and version checks as the editor. An
agent session can be undone from the version history.

## Requirements in force

- TECHNICAL-SPEC §2 P1 and §3.2 X1 as decided by O-1. §10 (document model and limits), §5.7 (rich text).
- ADR-010 (layout only in the browser; no server layout feedback), ADR-012 and its Amendment 1 with O-2,
  ADR-029 (no acknowledged edit lost; conflict copy in the editor), ADR-036 (session and CSRF unchanged for
  the browser), ADR-037 (idempotency), ADR-038 (limits), FR-ACC-04 (data export lists connected apps).
- Rule 03: no resume content, tokens or codes in logs; owner authorization on every operation; the threat
  model covers the authorization server.
- NFR-06 (WCAG 2.1 AA) for the consent page and Connected apps.

## Acceptance criteria (draft)

| ID | Pri | Criterion |
|---|---|---|
| AC-MCP-01 | Must | OAuth: discovery (`401` with `WWW-Authenticate` → protected resource metadata → authorization server metadata), dynamic client registration (DD-MCP-17), authorization code with PKCE `S256` only, resource indicator and audience check, exact redirect URI, consent approve and deny through the two-pass flow (DD-MCP-19), refresh rotation with reuse detection, revocation. Negative tests: no PKCE, `plain` PKCE, wrong audience, wrong redirect, a non-loopback `http` redirect at registration, a decision of another user or for another `code_challenge`, a reused decision, expired, revoked or reused tokens. The served protocol routes equal `contracts/mcp/oauth.json` (DD-MCP-21). |
| AC-MCP-02 | Must | Bearer tokens are accepted on `/mcp` only; every existing operation still requires the session cookie and CSRF and rejects a bearer token (asserted over the inventory). |
| AC-MCP-03 | Must | `tools/list` equals `contracts/mcp/tools.json` byte for byte. Each tool has unit tests over the document operations it performs, including type mismatches, limits and unknown ids. |
| AC-MCP-04 | Must | The Markdown subset round-trips losslessly against the contract AST for every inline and block construct, underline and links included. Unknown constructs stay literal. Raw HTML never becomes markup. |
| AC-MCP-05 | Must | Concurrency: a stale `expectedVersion` with untouched targets rebases once; touched targets return `conflict`; a retried `add_entry` does not duplicate; an editor with unsynced edits gets ADR-029's conflict copy, and nothing is lost (integration test). |
| AC-MCP-06 | Must | Ownership: a token of user A never reads or writes user B's resume (every tool). Scope `resumes:read` cannot call a write tool. |
| AC-MCP-07 | Must | A `before_agent_edit` snapshot exists before the first agent write in 30 minutes, and none is made within that window. The version history shows its label. |
| AC-MCP-08 | Must | No tool argument, result, token or authorization code appears in logs (marker scan). |
| AC-MCP-09 | Must | Contract 1.3.0: consent and connected-apps operations, OAuth endpoints inventoried, snapshot reason; the contract suite passes; generated types regenerated. |
| AC-MCP-10 | Must | Account: Connected apps lists and revokes grants; a password change or reset revokes every grant; account deletion revokes the grants and purges the OAuth records; the data export lists connected apps. E2E, axe-clean, keyboard reachable. |
| AC-MCP-14 | Must | Unused registrations older than 24 hours are deleted by `oauth-client-cleanup` (DD-MCP-18); a client with an authorization is kept. |
| AC-MCP-11 | Must | `templates.json` matches the frontend's template names, accent names and new-resume defaults (frontend test). |
| AC-MCP-12 | Should | Manual QA with a real client (Claude Desktop or claude.ai custom connector): connect, build a resume from a CV, three element edits, undo from the version history. Screenshots and a tally go in `qa-report.md`. |
| AC-MCP-13 | Should | Rate limits `mcp-read` and `mcp-write` answer with `rate_limited` and the wait time. |

## Allowed paths (fixed at the plan step)

- `contracts/openapi/openapi.yaml`, `contracts/openapi/CHANGELOG.md`, `contracts/mcp/**` (new).
- `tests/contract/checks/inventory-security.test.mjs`, `tests/contract/checks/lint.test.mjs`. These get
  inventory rows, the `x-phase` set, excluded-token allowances and the version, as IMP-01's DD-IMP-02 and
  DD-IMP-03 did.
- `backend/src/ResumeBuilder.Mcp/**` (new), `backend/ResumeBuilder.slnx`,
  `backend/src/ResumeBuilder.Infrastructure/OAuth/**` (new), `backend/Directory.Packages.props` and the
  affected `*.csproj` and `packages.lock.json` files (the MCP SDK and OpenIddict).
- `backend/src/ResumeBuilder.Api/Program.cs` (wiring), the API's safe-log definitions,
  `backend/src/ResumeBuilder.Api/appsettings*.json`.
- Account deletion, data export and password change or reset, only where they must purge, list or revoke OAuth
  records: `backend/src/ResumeBuilder.Application/Accounts/**`, `backend/src/ResumeBuilder.Infrastructure/AccountDeletion.cs`,
  `backend/src/ResumeBuilder.Api/AccountEndpoints.cs`; `backend/src/ResumeBuilder.Infrastructure/ScheduledJobs.cs`
  (the cleanup job, DD-MCP-18).
- `backend/src/ResumeBuilder.Application/OAuth/**` (new: the consent and connected-apps ports and use cases),
  `backend/src/ResumeBuilder.Api/OAuthEndpoints.cs` (new), `backend/src/ResumeBuilder.Domain/Resumes/` only for the
  snapshot reason.
- `backend/src/ResumeBuilder.Application/Resumes/ResumeUseCases.cs` and `ResumeJson.cs`, only for the
  `before_agent_edit` snapshot (a reason parameter on the server-side snapshot creation).
- `backend/tests/ResumeBuilder.Mcp.Tests/**` (new), `backend/tests/ResumeBuilder.Api.Tests/Mcp01*.cs`,
  `backend/tests/ResumeBuilder.Architecture.Tests/**` (the new project's rule), the P13 security matrix row.
- `frontend/src/features/account/**` (Connected apps; `safeReturnPath` admits `/oauth/consent`),
  `frontend/src/features/oauth-consent/**` (new),
  `frontend/src/features/editor/VersionHistory.tsx` and its test (the label), `frontend/src/app/` route
  registration and its test, `frontend/src/shared/api/**` (regenerated types and calls),
  `frontend/src/entities/template/` (the catalogue test only).
- Routing (DD-MCP-35): `frontend/vite.config.ts` (dev proxy), `tests/e2e/real-stack/proxy.mjs` (acceptance host),
  `frontend/src/app/api-routes.test.ts`. `frontend/nginx.conf` is not changed.
- Added at red (DD-MCP-32): `backend/src/ResumeBuilder.Application/Mcp/**`, `backend/src/ResumeBuilder.Infrastructure/Mcp/**`,
  `backend/src/ResumeBuilder.Application/Resumes/ResumePorts.cs`, `backend/src/ResumeBuilder.Infrastructure/MongoResumeStore.cs`.
- Existing tests changed as data (DD-MCP-30, DD-MCP-37): `backend/tests/ResumeBuilder.Api.Tests/P13SecurityTests.cs`,
  `frontend/src/features/account/account.test.tsx`, `frontend/src/app/routes.test.tsx` (one new case).
- `tests/e2e/mcp-consent.spec.ts`, `tests/e2e/playwright.config.ts` (test list), `tests/fixtures/mcp/**`,
  `tests/e2e/README.md` (the new spec's line).
- `docs/blueprint/changes/IMP-01-cv-import/**` is not touched; nor is any file IMP-01 owns, beyond the lines
  above.
- `.env.example` (placeholders only), `docs/operations/runbook.md` (grant revocation, key rotation).
- `docs/blueprint/decisions/ADR-056-*`, `docs/blueprint/DECISION-REGISTER.md`,
  `docs/blueprint/changes/MCP-01-mcp-server/**`, `CLAUDE.md` (repository state line).

## Threat model (authorization server and `/mcp`)

| Threat | Mitigation | Check |
|---|---|---|
| Authorization code interception | PKCE `S256` required for every client; `plain` and missing rejected | AC-MCP-01 negatives |
| Confused deputy (a client reuses another's consent) | A decision is bound to user, client, redirect URI, scopes, resource and `code_challenge`, single use, 5 minutes | AC-MCP-01 negatives |
| Phishing with an unverified client name | Consent shows the redirect host beside the name, and says the name is not verified | consent component test |
| Open redirect via `redirect_uri` | Exact match against the registered list; registration admits only `https` and loopback; errors before validation are shown, never redirected | AC-MCP-01 negatives |
| CSRF on the decision | `decideOAuthConsent` is session + CSRF like every other mutation; the second pass carries no state that a third party can forge | contract inventory; endpoint test |
| Clickjacking the consent page | The web image's CSP `frame-ancestors 'none'` already covers every SPA route | web image check |
| Token theft and replay | Opaque reference tokens, 1 h, audience-bound to `/mcp`, revocable at once; refresh rotation with reuse detection revokes the grant | AC-MCP-01 |
| Token leakage in logs | Only safe fields logged; marker scan over captured logs | AC-MCP-08 |
| Bearer token used against the browser API | Bearer authentication is registered for `/mcp` only | AC-MCP-02 |
| Cross-user access | Every tool calls the use cases with the token's subject; the store filters by owner | AC-MCP-06 |
| Registration flooding | Per-IP limit; unused clients deleted after 24 h | AC-MCP-13, AC-MCP-14 |
| Prompt injection from resume text | Tools scoped to the user's own data; destructive annotations; snapshots; instructions say tool results are data | AC-MCP-07, catalogue test |
| SSRF | No server-side fetch of client URLs (no CIMD in v1, DD-MCP-17) | design |

## Slices

| # | Slice | Check |
|---|---|---|
| S1 | Contract 1.3.0 plus `contracts/mcp/tools.json` and `templates.json` | P02 contract suite; a tools.json schema lint |
| S2 | OAuth authorization server: OpenIddict, Mongo stores, discovery, registration, PKCE, resource indicator, opaque tokens, refresh rotation, revocation, the two-pass consent, the cleanup job | `Mcp01Auth*` backend tests |
| S3 | `/mcp` endpoint: SDK wiring, stateless transport, bearer on `/mcp` only, scopes, safe logs, rate limits | `Mcp01Endpoint*` tests; the bearer-elsewhere inventory test |
| S4 | Document tools: Markdown ↔ AST converter, id making, defaults, read-modify-write with the rebase rule, error mapping, `before_agent_edit` snapshots | `ResumeBuilder.Mcp.Tests` |
| S5 | Frontend: consent page, Connected apps, version-history label, template catalogue test | component tests |
| S6 | E2E: connect consent approve and deny, revoke from Connected apps; integration: agent write versus editor with unsynced edits | `tests/e2e/mcp-consent.spec.ts`, three browsers; backend integration test |
| S7 | Web image routes and the runbook entry | web image checks |

## Test budget

- New: ~4 backend test files (~60 cases), ~3 frontend test files (~20 cases), 1 E2E file (~4 cases × 3
  browsers).
- Existing: every suite unchanged in assertions, except the contract inventory, version and excluded-token
  rows.

## Risks

- **The authorization server is the largest new attack surface.** Mitigation: use OpenIddict, write no
  token cryptography; threat-model it at the plan step; negative tests in AC-MCP-01; external review focus.
- **Clients differ in which registration method they support** (CIMD or DCR). Mitigation: verify the target
  clients at the plan step and support both if needed.
- **An agent write turns the user's unsaved edits into a conflict copy.** Mitigation: nothing is lost
  (ADR-029); the instructions ask the model to let the editor save first; AC-MCP-05.
- **The model writes plausible but wrong content.** Mitigation: content-neutral guidance (O-1),
  `before_agent_edit` snapshots, destructive-tool annotations.
- **No layout feedback**, so a resume may overflow a page unnoticed. Mitigation: `editorUrl` after every
  write; server layout is deferred (ADR-056, Alternatives).
- **SDK and specification churn** (MCP revisions). Mitigation: pin the SDK; record the spec revision in
  `tools.json`; contract tests.

## Codex worker tasks

Candidate (ADR-051 Amendment 3), at green only: the Markdown ↔ AST converter in S4. It is a small, pure
module with a fixed test file, so a brief can be exact.
