# ADR-056 — MCP server: a resume connector for the user's own AI client

- Status: **Accepted** (owner decisions O-1 to O-5, 2026-11-21; details `DELEGATED-DEFAULT` in `docs/blueprint/changes/MCP-01-mcp-server/decisions.md`)
- Decider: Owner (scope, the P1/X1 question, residency, release authentication, sequencing); Operator (architecture, contract, limits, details, delegated, ADR-051 S-5).
- Date: 2026-11-21 (change MCP-01, outside the phase sequence).
- Source IDs: TECHNICAL-SPEC §2 P1, §3.2 X1, X7; §5.7 (rich text); §10 (document model and limits); FR-PRV-02; NFR-09. ADR-010 (one client-side layout engine), ADR-012 and its Amendment 1 (residency), ADR-029 (conflict flow), ADR-036 (session and CSRF), ADR-038 (limits), ADR-055 (CV import); contract 1.2.0.
- Work package: `docs/blueprint/changes/MCP-01-mcp-server/`.

## Context

The owner wants users to work on their resumes from an AI client such as Claude (claude.ai, Claude Desktop,
Claude Code) through a Model Context Protocol (MCP) server. Typical requests:

- "Here is my CV, build a resume from it with a business-style template."
- "Change my headline."
- "Replace the certificates."
- "Update the description of my current job."

Facts this decision rests on:

1. **One write path.** Document content is written only by `replaceResumeDocument`
   (`PUT /resumes/{id}/document`). The request carries the whole `ResumeDocument`, `If-Match` and
   `Idempotency-Key`. The browser editor keeps all knowledge of *which* section or entry changed and sends
   the full document after a 750 ms debounce (`frontend/src/features/editor/autosave.ts`).
2. **One stored row per resume.** A resume is a single MongoDB row in `resumes`. Its `document` field is the
   contract's `ResumeDocument` as JSON. A write is `ReplaceOne` filtered by `_id`, `ownerId` and `version`, so
   ownership and optimistic concurrency are enforced in the database filter
   (`backend/src/ResumeBuilder.Infrastructure/MongoResumeStore.cs`).
3. **Generic sections.** "Summary", "Experience" and "Certificates" are not types. A section is one of
   `text`, `inline`, `list` or `entries`, and the user types its title. The headline is
   `header.headline`, not a section. Every `id` is a client-made UUID, unique within the resume (R-4).
4. **Rich text is an AST** of paragraphs, one-level bullet lists, text runs with bold, italic and underline,
   links and line breaks (§5.7).
5. **Layout runs only in the browser** (ADR-010). The server cannot report page count or overflow.
6. **Template names and descriptions live only in the frontend** (`frontend/src/entities/template/t1.ts` to
   `t4.ts`). The contract knows `T1`–`T4` as an enum.
7. **Authentication** today is a first-party session cookie plus CSRF header only (ADR-036).

### Source conflict: P1 and X1

TECHNICAL-SPEC §2 P1: "The product never writes, rewrites, scores or suggests resume content … no 'fix my
resume'". §3.2 X1 excludes "any AI assistant: generated bullet points, skills, summaries, 'Refine with…',
rewrite, tone change".

A connector does not generate text itself. The words come from the user's own AI client, which the user
chose and directs. But the server would still ship guidance (instructions and prompts) to that client. A
server-shipped prompt such as "make my resume better" or "rewrite the bullets" would make the product an
AI assistant in X1's sense.

TECHNICAL-SPEC outranks ADRs (PROJECT-CHARTER, "Source-of-truth hierarchy"). This conflict is therefore
recorded here for the owner (O-1), not reconciled silently.

## Decision

### 1. Scope and the P1/X1 position (owner decision O-1)

Recommended: **O-1 (a), a content-neutral connector.** X1 stays in force for the product.

- The server stores what the client sends and generates no text.
- Its `instructions` and prompts tell the model to keep the user's wording and to change content only when
  the user asks for that change in the conversation.
- No server prompt asks the model to rewrite, improve, tailor, score or suggest.

The user may still ask their own AI to rewrite something. That is the user's tool acting on the user's
instruction, as a text editor would. Unlike IMP-01 there is no source text to run a verbatim check against,
so neutrality is a property of what the server ships, not something the server enforces on the content.

The alternative O-1 (b) is an owner override of X1 for the MCP channel only, which would allow
server-shipped prompts that improve or tailor content.

The connector covers content only: header, sections, entries, plus template and accent when a resume is
created (O-3). Layout settings, photo, trash, purge and account operations are not exposed in v1.

### 2. Hosting: an in-process adapter, not a separate service

- **One new Presentation adapter** `backend/src/ResumeBuilder.Mcp`. It depends on Application only (the same
  direction rule as `ResumeBuilder.Api`), and the API process hosts it.
- **Endpoint:** `https://<host>/mcp`, Streamable HTTP transport, **stateless** (no MCP session state, so it
  scales out like the API on Container Apps).
- **SDK:** the official MCP C# SDK (`ModelContextProtocol.AspNetCore`, pinned at the plan step), targeting the
  MCP specification revision current at that step (2025-11-25 at the time of writing).
- **Tools call `IResumeUseCases` directly** (`GetAsync`, `ListAsync`, `CreateAsync`, `ReplaceDocumentAsync`,
  `CreateSnapshotAsync`). Validation, ownership, version checks, idempotency records, limits and automatic
  snapshots are therefore the same code the HTTP endpoints run.

Reason: MCP's authorization rules forbid a server from passing the client's token through to an upstream
API. A separate MCP service would need a token exchange (RFC 8693) and a second credential to call the API.
In-process, there is one resource server and one token audience, and no second hop.

The OpenAPI contract stays the single source of truth for the browser ↔ API boundary. The MCP tool catalogue
is a second public interface, so it gets the same treatment:

- it is kept under `contracts/mcp/` (the tool JSON Schemas, plus the template catalogue of §4);
- it is versioned and needs the same approval as `contracts/**`;
- a server test asserts that the served `tools/list` equals the file byte for byte.

### 3. Authorization: OAuth 2.1 with the API as authorization server (owner decision O-4)

Recommended for release: **OAuth 2.1 following the MCP authorization specification.** Personal access tokens
are not offered: claude.ai and Claude Desktop connectors expect OAuth, and users should not copy secrets.

- **Discovery.**
  - `/mcp` answers an unauthenticated request with `401` and a `WWW-Authenticate` header that points to the
    Protected Resource Metadata (RFC 9728, `/.well-known/oauth-protected-resource/mcp`).
  - That document names the authorization server, which publishes RFC 8414 metadata.
- **Client registration.** Client ID Metadata Documents, with Dynamic Client Registration (RFC 7591) as a
  fallback. The plan step verifies which methods the target clients support.
- **Flow.**
  - Authorization code with PKCE `S256` only.
  - Resource indicator (RFC 8707); the token audience is the `/mcp` resource URI.
  - Exact redirect-URI match.
- **Login and consent.** Login is the existing first-party login, unchanged. Consent is a new frontend page.
  It shows the client's name *and* its redirect host, because a dynamically registered name is unverified,
  and it lists the requested scopes.
- **Scopes:** `resumes:read` and `resumes:write`.
- **Tokens.**
  - Opaque reference access tokens stored server-side, so revocation is immediate; lifetime 1 hour.
  - Rotating refresh tokens; lifetime 30 days, refreshed on use.
  - Token values are never logged.
- **Library:** OpenIddict (pinned) with its MongoDB stores, behind Infrastructure. No hand-written token
  cryptography (rule 03).
- **Bearer tokens are accepted on `/mcp` only.** Every existing operation keeps `sessionCookie` + `csrfHeader`
  and rejects a bearer token.
- **Revocation.**
  - A "Connected apps" list in Account settings revokes a grant.
  - Changing the password revokes every grant.
  - Account deletion revokes grants and purges the OAuth records with the account.
  - The account data export (FR-ACC-04) lists the connected apps.
- **Who may connect:** the same rule as browser sign-in (a verified account).

### 4. Tool catalogue v1

Full list with inputs and outputs: `docs/blueprint/changes/MCP-01-mcp-server/tool-catalogue.md`. In brief:

| Group | Tools |
|---|---|
| Read | `list_resumes`, `get_resume_outline`, `get_section`, `list_templates` |
| Create | `create_resume` (a whole resume in one call) |
| Header | `update_header`, `set_contacts` |
| Sections | `add_section`, `update_section`, `remove_section`, `move_section` |
| Entries | `add_entry`, `update_entry`, `remove_entry`, `move_entry`, `replace_entries` |

**Rules shared by every tool:**

- **The model never handles UUIDs it invents.** The adapter makes every new `id`; the outline returns
  existing ids.
- **Text uses a strict Markdown subset** on input and output, so a read-then-write round trip is lossless:
  - paragraphs separated by a blank line;
  - `- ` for a one-level bullet;
  - `**bold**`, `*italic*`, `<u>underline</u>`, `[text](https://…)`;
  - a trailing `\` for a line break.

  A strict tokenizer converts it to the contract AST, never through HTML. An unknown construct stays literal
  text.
- **Dates** are `{ "year": 2021, "month": 3 }`, `{ "year": 2021, "month": null }` or `"present"`.
- **Defaults are filled in by the adapter, not the model:** `hidden: false`, `placement: null`,
  `listColumns: null`, `labels: null`, and on create the template's default layout and `dateFormat`.
- **Writes are read-modify-write over `ReplaceDocumentAsync`:**
  1. Every write tool requires `expectedVersion` (taken from the outline).
  2. On a version mismatch the adapter rebases **once**, and only if the elements the call targets
     (header fields, the section, the entry, or the section order for a move) are identical in the base and
     the latest version.
  3. Otherwise it returns a conflict that tells the model to read the outline again.

  This also makes a retried `add_entry` safe: the first attempt changed the target section, so the retry
  cannot rebase.
- **Every write returns** `{ resumeId, version, warnings, editorUrl }`. Validation failures come back as tool
  errors with the field path and the limit, phrased for the model (for example
  `entries[2].title: at most 150 characters, got 163`).
- **Annotations:** `readOnlyHint` on the read tools; `destructiveHint` on `remove_*` and `replace_entries`,
  so clients ask the user first.
- **`list_templates`** reads `contracts/mcp/templates.json`, which holds id, name, a short description,
  columns and sidebar side, and accent names. A frontend test asserts that the names and accent names match
  `entities/template`, so the two sides share data through `contracts/`, not code.

### 5. Server-shipped guidance

- **`instructions`** (sent at `initialize`) explain the model:
  - four section types and how a CV maps to them (summary → `text`, experience and education → `entries`,
    skills → `list`, languages → `inline`; the headline is a header field);
  - start from `get_resume_outline` and pass `expectedVersion`;
  - keep the user's wording and invent no facts, dates or numbers;
  - layout and pagination are visible only in the editor, so finish by giving the user `editorUrl`;
  - if the user has the resume open in the editor with unsaved edits, a write turns those edits into a
    conflict copy (ADR-029), so ask the user to let the editor save first.
- **One prompt, `import_resume`** (argument `template`, optional): "Structure the attached CV into a resume
  with `create_resume`, keeping its wording; ask which template if none is given."
- **No resources in v1.** Clients support tools more widely, and `get_resume_outline` / `get_section` cover
  the same need. `resume://{id}` resources may be added later without a breaking change.

### 6. Safety net: a snapshot before an agent edit

Before an MCP write, the adapter creates a snapshot with a new reason `before_agent_edit` when the resume has
no snapshot of that reason in the last 30 minutes. The user can undo a whole agent session from the existing
version history.

This adds the value `before_agent_edit` to `SnapshotSummary.reason` and to `CreateSnapshotRequest` on the
server side only. The browser keeps sending `before_export`. The version history gains a label for it.

### 7. Limits

- The document limits apply unchanged (R-12 is 50,000 code points; field lengths; 100 sections).
- New per-user policies `mcp-read` and `mcp-write`. Values are set at the plan step; the starting proposal is
  600 reads and 120 writes per hour. Above the limit the tool answers with a "rate limited" error that
  carries the wait time.
- `create_resume` counts against the existing per-user resume limit.

## Alternatives considered

- **A separate MCP service that calls the HTTP API.** Keeps the contract as the only seam, but MCP forbids
  token passthrough, so it needs a token exchange, a second credential and a second deployable. Rejected for
  v1.
- **A local stdio server with a personal access token.** Easy for Claude Code, but unusable from claude.ai
  and Claude Desktop connectors, and users would handle long-lived secrets. Rejected.
- **Granular `PATCH` operations in the OpenAPI contract.** The browser does not need them (it sends whole
  documents), and the in-process adapter patches through Application. Rejected.
- **One generic `patch_resume` tool with JSON Patch.** Index paths such as `/sections/3/content/entries/2`
  are brittle for a model and shift under concurrent edits. Rejected.
- **Exposing the full `ResumeDocument` AST to the model.** Many tokens, frequent schema errors, and the
  model would have to invent UUIDs. Rejected in favour of the Markdown subset and adapter-made ids.
- **Structuring CVs through the IMP-01 endpoint** (`import_cv` → our Haiku call). The model in the client
  already structures the text, so a second model, a second cost and a second sub-processor transfer add
  nothing. Rejected.
- **Server-side layout feedback** (page count, overflow). This would need the same TypeScript engine running
  in Node behind the adapter. It would be the same engine, not a second one, so FR-PRV-02 would hold, but it
  amends ADR-010 and is a change of its own. Deferred.
- **Writing to MongoDB directly with `$set` on paths.** It bypasses domain validation, idempotency and
  snapshots. Rejected.

## Rationale

The in-process adapter reuses every rule the API already enforces and avoids MCP's token passthrough
problem. A small, typed tool set mirrors how the editor already changes a document (by section and by entry)
while keeping the one write path. Adapter-made ids, the Markdown subset and server defaults move every error
a model tends to make out of its hands. A content-neutral connector keeps P1 and X1 intact unless the owner
decides otherwise.

## Consequences

- **Backend:**
  - a new project `ResumeBuilder.Mcp` (tools, Markdown ↔ AST converter, rebase rule, defaults, template
    catalogue reader);
  - OpenIddict and its MongoDB stores in Infrastructure, with new collections for applications,
    authorizations and tokens;
  - bearer authentication registered for `/mcp` only;
  - architecture tests gain the new project's dependency rule.
- **Contract 1.3.0 (additive):**
  - consent operations for the frontend: get an authorization request, approve, deny;
  - "connected apps" operations: list, revoke;
  - the OAuth protocol endpoints and well-known documents, inventoried with their rate-limit policies;
  - the snapshot reason `before_agent_edit`.

  The `excludedTokens` guard and the inventory test gain explicit rows, as IMP-01 did.
- **`contracts/mcp/`:** `tools.json` and `templates.json`, under contract approval.
- **Frontend:**
  - the consent page;
  - "Connected apps" in Account settings;
  - the `before_agent_edit` label in version history;
  - the template catalogue test.
- **Web image:** nginx routes for `/mcp`, `/oauth/*` and `/.well-known/oauth-*` to the API.
- **Operations:** a runbook entry for revoking all grants and rotating OAuth signing and encryption keys.
- **Follow-up for the owner:** TECHNICAL-SPEC §3.1 may name the connector, and §2 P1 / §3.2 X1 may be
  annotated with the O-1 outcome.

## Security/privacy impact

- **New external surface.** The OAuth authorization server and `/mcp`. The change's threat model covers:
  - the confused deputy (consent per client, exact redirect URIs, PKCE);
  - phishing through an unverified client name (the redirect host is shown);
  - token theft (short-lived, audience-bound, revocable, never logged);
  - CSRF on the consent page (the existing CSRF header);
  - open redirects.
- **Resume content leaves our system to the user's AI provider** at the user's request (O-2). This is not
  our sub-processor, and ADR-012 Amendment 1 does not cover it. The consent page says so in one line: "Your
  resume content will be shared with <client> and the AI service it uses."
- **Logging.** Tool arguments and results are resume content and are never logged. Only tool name, status,
  duration, version and the safe user id are logged, the same rule as IMP-01's safe-log fields.
- **Prompt injection.** A resume's own text, for example from an imported hostile CV, can carry
  instructions to the user's model. The tools are scoped to the user's own data and destructive tools are
  annotated, so the impact is limited to that user's resumes, which snapshots can restore. The instructions
  tell the model that tool results are data.
- **Owner authorization** is unchanged: every tool calls the use cases with the token's user id, and the
  store filters by `ownerId`.

## Owner and date

Owner (O-1 (a) content-neutral connector, X1 kept; O-2 (a) user-initiated transfer with the consent notice;
O-3 (a) content only; O-4 (a) OAuth 2.1; O-5 (b) before P14), 2026-11-21. Operator (details,
`DELEGATED-DEFAULT`), 2026-11-21.

## Plan-step refinements (operator, 2026-11-21)

These narrow §3 without changing its intent; the reasons are in the change's `decisions.md`.

- **Registration** is Dynamic Client Registration only (DD-MCP-17). Client ID Metadata Documents are a
  follow-up: they need a server-side fetch of client URLs.
- **Consent runs in the SPA in two passes over `/oauth/authorize`** (DD-MCP-19), because the session cookie is
  `SameSite=Strict` and does not reach the first, cross-site pass.
- **Tokens use OpenIddict's Data Protection formats** over the key ring the API already persists (DD-MCP-20),
  so the key rotation of §Consequences is the data-protection ring's.
- **The protocol surface is recorded in `contracts/mcp/oauth.json`** (DD-MCP-21); consent and connected apps
  are `/api/v1` operations in `openapi.yaml`.
- **Unused registrations are deleted** after 24 hours (DD-MCP-18).
