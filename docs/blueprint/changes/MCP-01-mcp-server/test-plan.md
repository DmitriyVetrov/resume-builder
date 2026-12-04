# MCP-01 Test plan

Acceptance criteria are in [plan.md](plan.md). Levels: backend unit (xUnit, `ResumeBuilder.Mcp.Tests`, no
host), backend integration (xUnit, `ResumeBuilder.Api.Tests/Mcp01*.cs`, the in-process host over a real
Mongo replica set and Azurite from Testcontainers, as P07), architecture (`ResumeBuilder.Architecture.Tests`),
contract (P02 suite), frontend unit (Vitest, jsdom), E2E (Playwright, three browsers, `/api` mocked as in
every fixture spec), web image checks. The full OAuth flow runs against the real host in the integration
tests; the E2E spec covers the two pages.

MCP calls in the integration tests are plain JSON-RPC `POST /mcp` requests (`Accept: application/json,
text/event-stream`), so the tests assert the wire format rather than an SDK client's view of it.

## Mapping

| AC | Checks |
|---|---|
| AC-MCP-01 | AU-01…AU-22 |
| AC-MCP-02 | EP-04 (every `/api/v1` operation of the inventory with a bearer token and no cookie answers exactly as with no credentials) |
| AC-MCP-03 | EP-01 (`tools/list` = `tools.json`), CAT-01…CAT-04, DOC-01…DOC-30, TL-01…TL-08 |
| AC-MCP-04 | MD-01…MD-16 |
| AC-MCP-05 | DOC-24…DOC-28 (rebase rule, pure), CC-01…CC-04 (over the host) |
| AC-MCP-06 | TL-05 (every tool with user B's token on user A's resume), EP-03 (read scope cannot write) |
| AC-MCP-07 | SN-01…SN-03 |
| AC-MCP-08 | LG-01 |
| AC-MCP-09 | P02 suite (step 2), EP-05 (`oauth.json` routes are served), types regenerated |
| AC-MCP-10 | AA-01…AA-06 (backend), FA-01…FA-04 (frontend), E-03, E-04 |
| AC-MCP-11 | FT-01 |
| AC-MCP-12 | Manual, `qa-report.md` |
| AC-MCP-13 | RL-01, RL-02, AU-18 |
| AC-MCP-14 | AA-07 |

## Backend unit — `backend/tests/ResumeBuilder.Mcp.Tests/`

### `MarkdownTests.cs` — the Markdown subset ↔ AST converter

| ID | Case |
|---|---|
| MD-01 | A plain paragraph; two paragraphs separated by a blank line; leading and trailing blank lines ignored |
| MD-02 | `**bold**`, `*italic*`, `<u>underline</u>` and every combination nested, e.g. `***x***`, `**<u>*x*</u>**` |
| MD-03 | `[text](https://example.com)` → `link`; link text with marks; `mailto:` and `tel:` |
| MD-04 | A link whose URL fails the contract's `SafeUrl` (`javascript:`, spaces, > 2048) stays literal text |
| MD-05 | `- a` lines → one `bulletList` block; a paragraph then bullets then a paragraph → three blocks |
| MD-06 | A trailing `\` → `lineBreak` inside the paragraph and inside a bullet |
| MD-07 | Unknown constructs stay literal: `# x`, `> x`, `` `x` ``, `1. x`, nested `  - x`, `__x__`, an unclosed `**x` |
| MD-08 | Raw HTML other than `<u>` stays literal text: `<b>x</b>`, `<script>`, `<u onclick=…>` |
| MD-09 | Escapes: `\*`, `\[`, `\<`, `\\` produce the literal character; AST text containing `*`, `[`, `<`, `\` or a leading `- ` is escaped on output |
| MD-10 | Round trip AST → Markdown → AST is identity over every `RichText` fixture in `tests/fixtures/` that P09 uses, and over generated combinations of marks, links and breaks |
| MD-11 | Round trip Markdown → AST → Markdown is identity over the canonical forms of MD-01…MD-06 |
| MD-12 | Adjacent runs with equal marks merge, as the editor's normaliser does; empty runs are dropped |
| MD-13 | The one-line form (list items, inline sections): bullets and blank lines are a `validation` error with the field path; a line break is allowed |
| MD-14 | An empty string → no blocks for `text`, one empty paragraph for `inline`, an empty item text for `list` |
| MD-15 | CRLF and lone CR are treated as LF |
| MD-16 | Determinism: the same input gives the same AST and the same output, byte for byte |

### `DocumentOperationsTests.cs` — what each tool does to a `ResumeDocument` (pure)

| ID | Case |
|---|---|
| DOC-01 | `create_resume`: template defaults from `templates.json` (layout, margins on all four sides, accent default 0), `dateFormat` `MonthYearLong`, `showPhoto` true, `bodyFont` null; every id a new UUID; `createdIds` in input order |
| DOC-02 | `create_resume`: section and entry defaults (`hidden` false, `placement` null, `listColumns` null, `labels` null, `pageBreakBefore` false, omitted text `""`, omitted dates null) |
| DOC-03 | `update_header`: only the given fields change |
| DOC-04 | `set_contacts`: order as given; a known `contactId` keeps its id; an unknown `contactId` is `not_found`; a new contact gets a new id |
| DOC-05 | `add_section` for each of the four types with its content; `position` 0, middle, end and omitted |
| DOC-06 | `add_section` with content of another type (`items` on `text`, `entries` on `list`, …) is `validation` naming the field |
| DOC-07 | `add_section` `inline` with two paragraphs is `validation` (R-3) |
| DOC-08 | `update_section`: title, hidden, placement; `text` on text and inline; `items` replaces list items with new ids |
| DOC-09 | `update_section` with `text` on a list or entries section, or `items` on a text section, is `validation` |
| DOC-10 | `remove_section`, `move_section` (to 0, to the end, a position past the end is `validation`) |
| DOC-11 | `add_entry`, `update_entry` (partial: absent fields unchanged, an explicit `null` date clears it), `remove_entry`, `move_entry` |
| DOC-12 | Entry tools on a non-entries section are `validation` |
| DOC-13 | `replace_entries`: every entry replaced, new ids, labels unchanged |
| DOC-14 | Unknown `sectionId` or `entryId` is `not_found` naming the kind |
| DOC-15 | Dates: `{year, month}`, `{year, month: null}`, `"present"` (end only), null; `"present"` as a start is `validation` |
| DOC-16 | Limits come back from `ResumeDocumentRules` as `validation` with the JSON path in tool terms, the limit and the actual length, e.g. `entries[2].title: at most 150 characters, got 163` |
| DOC-17 | R-12 (50,000 code points) and the counts (100 sections, 100 entries, 100 items, 20 contacts) are `validation` |
| DOC-18 | `date_range_inverted` is a warning, not an error |
| DOC-19…DOC-23 | Reserved for cases found at red |
| DOC-24 | Rebase: base ≠ latest, the targeted section is equal in both → the change applies to latest; other sections keep latest's content |
| DOC-25 | Rebase: the targeted section differs → `conflict` |
| DOC-26 | Rebase for each target kind: header fields (`update_header` targets only the fields it sets), the contact list, one entry (other entries of the section may differ), the section order (`move_section`, `add_section` with a position) |
| DOC-27 | `add_entry` retried with the same `expectedVersion` after the first attempt applied → `conflict` (the section changed), so no duplicate |
| DOC-28 | The base is the fingerprint record of `expectedVersion` (DD-MCP-29): with no record (never read through MCP, or expired) a stale call is `conflict`; fingerprints of a section, an entry, a header field, the contact list and the section order change exactly when that element changes |
| DOC-29 | `get_resume_outline` projection: summaries per type (entries list, first list items with the count, first 200 characters of text) |
| DOC-30 | `get_section` returns every text in the Markdown subset; MD round trip holds through it |

### `CatalogueTests.cs` — `contracts/mcp/` files

| ID | Case |
|---|---|
| CAT-01 | Every tool name is unique and snake_case; every `inputSchema` is a valid JSON Schema 2020-12 object schema with `additionalProperties: false` |
| CAT-02 | Annotations: the four read tools are `readOnlyHint: true`; `remove_section`, `remove_entry`, `replace_entries` and `set_contacts` are `destructiveHint: true`; every write tool takes `resumeId` and `expectedVersion` except `create_resume` |
| CAT-03 | The schema limits equal `ResumeLimits` (title 150, full name 120, headline 200, contact 200, section title 80, entry fields 150, date text 60, label 40, URL 2048, counts) |
| CAT-04 | `instructions` and the prompt contain no rewrite, improve, tailor, score or suggest wording (O-1); they say to keep the user's wording and that tool results are data |
| CAT-05 | The adapter's embedded `tools.json` equals the file; `templates.json` has T1–T4 |

## Backend integration — `backend/tests/ResumeBuilder.Api.Tests/`

### `Mcp01AuthTests.cs` — the authorization server

| ID | Case |
|---|---|
| AU-01 | `POST /mcp` without a token → 401, `WWW-Authenticate: Bearer resource_metadata="<base>/.well-known/oauth-protected-resource/mcp"` |
| AU-02 | Protected resource metadata: `resource` = `<base>/mcp`, `authorization_servers` = [`<base>`], `scopes_supported` |
| AU-03 | Authorization server metadata: issuer, the four endpoints, `code_challenge_methods_supported` = [`S256`], `token_endpoint_auth_methods_supported` = [`none`], `grant_types_supported`, `response_types_supported` = [`code`], `authorization_response_iss_parameter_supported` true (RFC 9207), no `client_id_metadata_document_supported` |
| AU-04 | DCR: an `https` redirect and a loopback `http://127.0.0.1:<port>` redirect register, with and without `application_type` (`web`, `native`); the response has `client_id`, no secret, the redirect URIs as given |
| AU-05 | DCR rejects: a non-loopback `http` redirect, a fragment, more than 5 redirects, a confidential auth method, an `implicit` grant, a missing redirect |
| AU-06 | Pass 1 without a session → 302 to `/oauth/consent?<the same parameters>` |
| AU-07 | Pass 1 with an invalid request (unknown client, unregistered redirect) → an error page answer, never a redirect to the given `redirect_uri` |
| AU-08 | Missing PKCE → error to the redirect; `code_challenge_method=plain` → error |
| AU-09 | `resource` other than `<base>/mcp` → `invalid_target` |
| AU-10 | `getOAuthConsent` → 200 with name, redirect host, scopes, resource; with an invalid request → 400 `oauth_request_invalid` |
| AU-11 | Full flow: register → pass 1 → decide approve → pass 2 with the session → 302 to the redirect with `code`, `state` and `iss` → token exchange with the verifier → `access_token`, `refresh_token`, `expires_in` 3600, `token_type` Bearer → `tools/list` with the token → 200 |
| AU-12 | Deny → pass 2 → 302 to the redirect with `error=access_denied` and `state` |
| AU-13 | A decision of user A does not authorize user B's pass 2 (B gets the consent redirect) |
| AU-14 | A decision for another `code_challenge` (or scope, or redirect) does not match |
| AU-15 | A decision is used once: a second pass 2 redirects to consent again; a decision older than 5 minutes does not match |
| AU-16 | Token exchange with a wrong verifier → `invalid_grant`; a code used twice → `invalid_grant` and the tokens of the first exchange are revoked |
| AU-17 | Refresh rotation: a refresh returns a new refresh token; reusing the old one → `invalid_grant` and the grant's tokens (including the new access token) are revoked |
| AU-18 | Rate limits: `oauth-register` and `oauth-token` answer 429 above their limits |
| AU-19 | An access token after 1 hour (test clock) → 401; `/oauth/revoke` of an access token → the next call 401 |
| AU-20 | A refresh asking for another `resource` → `invalid_target` (a token for another audience cannot be minted through the flow: AU-09 rejects it at authorization) |
| AU-21 | `decideOAuthConsent` without CSRF → 403 `csrf_token_invalid`; unverified account → 403 `email_not_verified`; body > 16 KB → 413 |
| AU-22 | A token of an account pending deletion → 401 |

### `Mcp01EndpointTests.cs`

| ID | Case |
|---|---|
| EP-01 | `tools/list` result `tools` equals `contracts/mcp/tools.json` `tools` (JSON equality after canonical ordering of keys) |
| EP-02 | `initialize` returns `serverInfo` and `instructions` from `tools.json`; `prompts/list` and `prompts/get import_resume` return the prompt with the template argument filled in |
| EP-03 | A token with only `resumes:read` calls a write tool → a tool error `forbidden` (insufficient scope), nothing written; read tools work |
| EP-04 | For every `/api/v1` operation in the contract inventory: a request with `Authorization: Bearer <valid token>` and no cookie answers the same status and problem code as the same request with no credentials |
| EP-05 | The host's routes outside `/api/v1` equal `contracts/mcp/oauth.json` `endpoints` (method and path) |
| EP-06 | `GET /mcp` → 405 (stateless: no server-initiated stream); a batch or a malformed JSON-RPC body → a JSON-RPC error, not a 500 |

### `Mcp01ToolTests.cs`

| ID | Case |
|---|---|
| TL-01 | `create_resume` stores a document that validates against the contract's `ResumeDocument`; `editorUrl` is `<base>/resumes/{id}/edit`; the resume appears in `listResumes` |
| TL-02 | `get_resume_outline` and `get_section` over the created resume |
| TL-03 | A sequence of element edits, each returning the next `version`; the stored document matches |
| TL-04 | `list_resumes` pages with `nextCursor`; trashed resumes are absent |
| TL-05 | Every tool with user B's token on user A's resume → `not_found`; A's resume unchanged |
| TL-06 | A trashed resume → `trashed` for every write tool |
| TL-07 | `create_resume` at the 200-resume limit → `limit_reached` |
| TL-08 | Error results are `isError: true` with `{error: {code, message, path?}}`; the message carries no submitted text |

### `Mcp01ConcurrencyTests.cs`

| ID | Case |
|---|---|
| CC-01 | The editor writes section X (PUT); the agent updates section Y with the old `expectedVersion` → applied, both edits kept |
| CC-02 | The editor writes section X; the agent updates X with the old version → `conflict`; the editor's edit kept |
| CC-03 | `add_entry` repeated with the same `expectedVersion` → one entry, the second call `conflict` |
| CC-04 | The agent writes; the editor's queued PUT with the old `If-Match` → 412 with the current version (ADR-029 then makes the conflict copy); the agent's write and the editor's document both survive (the copy is created with `createResume`) |

### `Mcp01SnapshotTests.cs`

| ID | Case |
|---|---|
| SN-01 | The first agent write makes a `before_agent_edit` snapshot of the version before the write |
| SN-02 | A second write within 30 minutes makes none; after 30 minutes (test clock) the next write makes one |
| SN-03 | `listSnapshots` shows the reason; `createSnapshot` from the browser still makes `before_export` |

### `Mcp01AccountTests.cs`

| ID | Case |
|---|---|
| AA-01 | `listConnectedApps` lists the user's grants with name, redirect host, scopes and time; another user's grants are absent |
| AA-02 | `revokeConnectedApp` → 204, the access and refresh tokens stop working; another user's grant → 404 |
| AA-03 | A password change revokes every grant |
| AA-04 | A password reset revokes every grant |
| AA-05 | Account deletion: tokens stop working at once; the purge removes the user's authorizations, tokens and fingerprint records |
| AA-06 | `exportAccountData` lists the connected apps and no token |
| AA-07 | `oauth-client-cleanup`: a client registered 25 hours ago without an authorization is deleted; one with an authorization and one registered 1 hour ago are kept |

### `Mcp01OperationsTests.cs`

| ID | Case |
|---|---|
| RL-01 | `mcp-write` over its limit (limits lowered by configuration in the test host) → tool error `rate_limited` with `retryAfterSeconds` |
| RL-02 | `mcp-read` likewise; the limits are per user |
| LG-01 | After a full flow and one call of every tool with a marker in each text argument, the captured log (every level, every category) contains no marker, no access or refresh token, no authorization code and no code verifier; tool log lines carry tool name, status, duration, version and the safe user id only |

### Architecture

| ID | Case |
|---|---|
| AR-01 | `ResumeBuilder.Mcp` references Application and Domain, never Infrastructure; Domain and Application reference neither Mcp nor OpenIddict nor the MCP SDK |
| AR-02 | The adapter's log calls carry operational fields only (`Tool`, `Version`, `UserId` join the list) |

## Frontend unit

| ID | File | Case |
|---|---|---|
| FC-01 | `features/oauth-consent/consent.test.tsx` | The page shows the client name, "not verified", the redirect host, the scopes in words and the notice "Your resume content will be shared with <client> and the AI service it uses." |
| FC-02 | same | Approve posts `decideOAuthConsent` with the query's values and then navigates to `/oauth/authorize?<the same query>` |
| FC-03 | same | Deny posts `deny` and navigates the same way |
| FC-04 | same | Signed out → `/login?returnTo=<the consent URL>`; 400 `oauth_request_invalid` → an error message and no buttons; 403 `email_not_verified` → the verify message |
| FA-01 | `features/account/connected-apps.test.tsx` | Account settings lists connected apps with name, host, scopes and date; empty state |
| FA-02 | same | Disconnect asks for confirmation, calls `revokeConnectedApp`, removes the row and announces it |
| FA-03 | same | A failed revoke shows an error and keeps the row |
| FA-04 | `features/account/archive.test.ts` (existing) | `account-data.json` equals the export body, so `connectedApps` passes through; no new test (AA-06 covers the server) |
| FV-01 | `features/editor/VersionHistory.test.tsx` | `before_agent_edit` is labelled "Before an AI edit" |
| FL-01 | `features/account/account.test.tsx` | `safeReturnPath` admits `/oauth/consent?…` with its query and still rejects other paths and other origins |
| FR-01 | `app/routes.test.tsx` | `/oauth/consent` renders the consent page |
| FT-01 | `entities/template/catalogue.test.ts` | `contracts/mcp/templates.json` names, accent names and defaults equal `TEMPLATES` definitions; `newResumeDefaults` equal `blankResumeDocument()` (language, date format, show photo, body font) |

## E2E — `tests/e2e/mcp-consent.spec.ts` (Chromium, Firefox, WebKit)

| ID | Case |
|---|---|
| E-01 | Consent approve: the page under a mocked session and `getOAuthConsent`; Approve → the browser requests `/oauth/authorize?<the same query>` (intercepted) |
| E-02 | Consent deny → the same navigation after a `deny` decision |
| E-03 | Account settings → Connected apps → Disconnect → the row is gone |
| E-04 | axe clean (WCAG 2.1 AA) on the consent page and on Connected apps, light and dark; Approve, Deny and Disconnect reachable by Tab |

## Routing (DD-MCP-35) — `frontend/src/app/api-routes.test.ts`

| ID | Case |
|---|---|
| WI-01 | The dev proxy forwards every route of `oauth.json` to the API, and not `/oauth/consent` (the acceptance proxy is checked in step 7) |
| WI-02 | The web image serves `/oauth/consent` from the SPA fallback under `frame-ancestors 'none'`, with no `/oauth` location of its own |

## Changed checks (approved test changes, DD-MCP-22, DD-MCP-30)

- Contract suite: done in step 2 (`contract-changelog.md`).
- `ContractDriftTests` / `InProcessContractTests` gain the four operations through the inventory they read;
  `LoggingTests` keep their assertions.
- The P13 security matrix gains the rows for `/mcp` and `/oauth/*`.
- `VersionHistory` keeps its two labels; FV-01 adds the third.

## Test budget

About 150 backend cases (MD 16, DOC 30, CAT 4, AU 22, EP 6, TL 8, CC 4, SN 3, AA 7, RL 2, LG 1, AR 1, plus
parameterised rows), about 14 frontend cases, 4 E2E cases × 3 browsers, 2 web image checks.

## Suite

`docs/blueprint/changes/MCP-01-mcp-server/suite.cmd`: the backend job (`bash scripts/ci/local.sh backend`),
the frontend job, the E2E job (fixture suite including `mcp-consent.spec.ts`) and the P02 contract suite, one at a time.
