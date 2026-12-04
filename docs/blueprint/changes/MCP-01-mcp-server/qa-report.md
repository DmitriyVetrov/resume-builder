# MCP-01 Acceptance

Walked on 2026-11-21 against the running system:
- **The stack:** the P13 real-stack harness (`docs/phases/P13/qa-evidence/qa-stack.sh`, run from a copy on port 4192, because 4190 is on the Fetch standard's blocked-port list). It runs Compose `mongo`, `azurite` and `mailpit`, the Release API in **Production** with `Accounts__PublicBaseUrl=http://localhost:4192`, and the acceptance proxy `tests/e2e/real-stack/proxy.mjs` in front of `frontend/dist`.
- **The client:** a script, `qa-evidence/acceptance.mjs`, plays the AI client end to end. Output: `qa-evidence/acceptance.out`, **30/30 checks pass**.
- **The browser:** a real browser (the pinned Playwright image, `qa-evidence/browser.mjs`) walks the consent page and Connected apps (screenshots in `qa-evidence/`).
- **Test evidence:** in `test-results.md`. **External review:** closed at D2 with PASS (`code-review.md`).
- **Data:** all synthetic.

| ID | Pri | Result | Evidence |
|---|---|---|---|
| AC-MCP-01 OAuth | Must | PASS | Real stack:<br>- `401` with `resource_metadata`, the PRM and AS metadata (`S256` only, `none`, `registration_endpoint`, `iss` supported).<br>- DCR, including the rejection of a non-loopback `http` redirect.<br>- Pass 1 → `/oauth/consent?<same query>` → the SPA login → consent → Approve → the client callback with `code`, `state` and `iss`.<br>- Token exchange with opaque tokens; a reused code is rejected and revokes; refresh rotates, and reuse revokes the grant.<br>Tests: AU-01…AU-23. Deviation: missing or `plain` PKCE and a foreign resource are answered with a 400 page naming the error, not an error redirect (DD-MCP-36). |
| AC-MCP-02 bearer only on `/mcp` | Must | PASS | Real stack: a bearer token on `GET /api/v1/resumes` → 401. Test: EP-04 over every contract operation. |
| AC-MCP-03 catalogue | Must | PASS | Real stack: `initialize` returns the instructions; `tools/list` returns 16 tools. Tests: EP-01 (equal to `tools.json`), CAT-01…CAT-05, DOC-01…DOC-30, TL-01…TL-09. |
| AC-MCP-04 Markdown round trip | Must | PASS | MD-01…MD-17, including the P09 corpus and URLs with unmatched parentheses (review R1). |
| AC-MCP-05 concurrency | Must | PASS | Real stack: after an editor `PUT`, a stale agent call on another section rebases and one on the edited section returns `conflict`. Tests: DOC-24…DOC-28, CC-01…CC-04 (ADR-029's 412 and the conflict copy, nothing lost). |
| AC-MCP-06 ownership and scope | Must | PASS | Real stack: a `resumes:read` token cannot write (`forbidden`). Tests: TL-05 (every tool with another user's token → `not_found`, resume unchanged), EP-03. |
| AC-MCP-07 snapshot | Must | PASS | Real stack: the version history lists `1:before_agent_edit` and `2:auto` after the first agent write. Tests: SN-01…SN-03, FV-01 (label "Before an AI edit"). |
| AC-MCP-08 no secrets in logs | Must | PASS | Real stack: the Production API log (116 lines) holds none of the access and refresh tokens, the code, the verifier, the password or the resume text; each `mcp_tool` line carries tool, status, duration, version and user ID only. Tests: LG-01 (every level, every category), AR-02. |
| AC-MCP-09 contract 1.3.0 | Must | PASS | P02 suite 66/67. AC-P02-12 is the expected oasdiff report for `before_agent_edit` on this branch (DD-MCP-27, as TPL-01's T4); it passes on `main` after the merge. Types regenerated; EP-05 (routes = `oauth.json`). |
| AC-MCP-10 account | Must | PASS | Real stack:<br>- Connected apps lists the grants.<br>- The data export lists them and holds no token.<br>- Revoke → 204, and the token stops at once.<br>- Browser: the grant appears in Account settings → Connected apps (`connected-apps.png`).<br>Tests: AA-01…AA-06 (password change and reset revoke everything; deletion revokes at once and the purge removes the records), FA-01…FA-03, E-03, E-04 (axe clean light and dark, keyboard, three browsers). |
| AC-MCP-11 template catalogue | Must | PASS | FT-01: `templates.json` equals the registry and the new-resume defaults. |
| AC-MCP-12 manual QA with a real client | Should | **OPEN** | The protocol part ran against the real stack, but as a scripted client: create from a CV-shaped payload, three element edits, the snapshot to undo from, and the consent page in a real browser. What has not run is a real Claude client. claude.ai and Claude Desktop connectors need the server on a public HTTPS URL, which P15 provides. Claude Code identifies itself with a Client ID Metadata Document, and v1 offers DCR only (DD-MCP-17), so it is covered only if it falls back to DCR. Next: run it on the first public deployment, or once CIMD is added. |
| AC-MCP-13 rate limits | Should | PASS | RL-01, RL-02 (`rate_limited` with `retryAfterSeconds`), AU-18 (`oauth-register`, `oauth-token` with `Retry-After`). |
| AC-MCP-14 registration cleanup | Must | PASS | AA-07. |

**Verdict:** PASS for every Must criterion and for AC-MCP-13. AC-MCP-12 (Should) is open until a real Claude client can reach the server.

**Merge:** `feat/mcp-server` is stacked on `feat/cv-import` (DD-MCP-15). It merges into `main` after IMP-01, which waits for AC-IMP-08 (the owner's Anthropic key). Rebase on `feat/cv-import` first if IMP-01 changes.

## Known limits and follow-ups

- **CIMD** (Client ID Metadata Documents) is the first follow-up. MCP 2026-07-28 deprecates DCR, but keeps it for at least twelve months (DD-MCP-17, DD-MCP-31).
- **PKCE and resource errors** are a 400 page, not an error redirect (DD-MCP-36).
- **Production needs `Accounts__PublicBaseUrl`.** Without it the connector is off (DD-MCP-38). P15 also routes `/mcp`, `/oauth/*` and `/.well-known/oauth-*` to the API (runbook §5a).
- **No server-side layout feedback** (ADR-056, Alternatives): `editorUrl` sends the user to the preview.

## Outside MCP-01

These fail identically on the base branch and are pre-existing:
- 8 `P06FixtureTests` (`csrf_token_invalid` under that fixture's Development host). They fail on `feat/cv-import` and with the connector off. A possible cause is this machine's Development key ring; it was not touched.
- E2E library E04 and editor E10 in three browsers: the known `main` failures since `1d405e3`.
