# MCP-01 External review

Reviewer: Codex CLI 0.166.0, `codex exec --sandbox read-only` with `.claude/review-prompt.md` (ADR-051).

## R1 — full review, `git diff feat/cv-import...HEAD` at 484dd03 (2026-11-21)

Findings and verdict verbatim:

Findings

- **Major** — [`DocumentOperations.cs`](/home/dmytro/git/work/resumiser/backend/src/ResumeBuilder.Mcp/DocumentOperations.cs:70). A `update_header` call with an existing resume and `"fullName": 42` is silently treated as an empty string: `Str` returns `null`, then `?? ""` clears the user’s name. The custom MCP call handler passes arguments directly to the operations, so the advertised input schema does not protect this path. Validate argument types and return a `validation` tool error; add a wire-level test proving malformed input leaves the resume unchanged.

- **Major** — [`McpMarkdown.cs`](/home/dmytro/git/work/resumiser/backend/src/ResumeBuilder.Mcp/McpMarkdown.cs:343). A valid contract URL such as `https://example.com/a)` is emitted unescaped as `[x](https://example.com/a))`. Parsing closes the link at the first `)`, changing its URL and leaving an extra `)` as text. Escape or encode closing parentheses in URLs, and add a round-trip test for a valid URL with an unmatched closing parenthesis.

- **Major** — [`OAuthClientRegistry.cs`](/home/dmytro/git/work/resumiser/backend/src/ResumeBuilder.Infrastructure/OAuth/OAuthClientRegistry.cs:58). If a DCR client requests only `authorization_code` (or omits `grant_types`, which defaults to that value), the registration response advertises only that grant, but the stored client still receives refresh-token permission. The authorization handler also adds `offline_access` unconditionally, so a code exchange can issue a refresh token the client did not register for. Make stored permissions and refresh-token issuance match the accepted grant list, or reject registrations that omit `refresh_token`.

The test-results record gives exact red and green commands and reports assertion failures in the red state. I found no weakened or deleted assertions in the changed tests; however, the malformed-type case above is not covered. I did not run tests.

Verdict: FAIL

### Operator: what was fixed after R1

All three major findings were fixed test-first (red, then green, in `test-results.md`):

1. **Argument types.** Every argument read in `DocumentOperations` checks the JSON type and throws a `validation` tool error naming the argument (`fullName`, `contacts[0].text`, `start.year`, …); nothing falls back to a default. New: DOC-19 (15 unit cases over every tool's fields, `create_resume` included) and TL-09 (wire level: `update_header` with `"fullName": 42` is a validation error and the stored resume is byte-identical).
2. **URLs with unmatched parentheses.** The writer escapes `\`, `(` and `)` in link URLs, and the parser reads those escapes; unescaped balanced parentheses still nest. New: MD-17 (three URLs, including an unmatched `)`, an unmatched `(` and a backslash).
3. **Refresh tokens and registered grants.** A client gets the refresh-token grant and `offline_access` only if it registered `refresh_token`, and the authorize endpoint adds `offline_access` only for such a client. New: AU-23 (grant types omitted, and `["authorization_code"]` only: no refresh token, the access token works).

## D1 — delta, `git diff 484dd03..e58b591 -- backend docs/blueprint/changes/MCP-01-mcp-server` (2026-11-21)

Findings and verdict verbatim:

- **Major** — [DocumentOperations.cs](/home/dmytro/git/work/resumiser/backend/src/ResumeBuilder.Mcp/DocumentOperations.cs:319). `Present` treats explicit `null` as if the property were omitted, although several tool fields are non-nullable in `contracts/mcp/tools.json`. For example, `set_contacts` with `"contacts": null` reaches line 77 as an empty list and can erase every contact; `update_header` with `"fullName": null` reaches line 70 and clears the name. Return a `validation` error for explicit null on non-nullable fields, while preserving null where the schema allows it. Add tests for these cases; DOC-19 and TL-09 currently cover other wrong types but not null.

The recorded red and green results include exact commands. I found no weakened or deleted assertions in this delta. The refresh-grant and URL round-trip fixes appear sound. No `Codex-Task:` commits were present in `main..HEAD`.

Verdict: FAIL

### Operator: what was fixed after D1

An explicit `null` is now a `validation` error on every field `tools.json` does not declare nullable (names, titles, texts, items, contacts, entries, booleans, positions, years), and it still clears the value where the schema allows null (`placement`, contact `url`, `labels` and its fields, `start`, `end`, `month`). New: DOC-19 null cases (11) and DOC-19 "null where allowed" (4 fields), and TL-09 extended at the wire level: `set_contacts` with `"contacts": null` is a validation error and the stored resume is unchanged.

## D2 — delta, `git diff e58b591..655f3ac -- backend docs/blueprint/changes/MCP-01-mcp-server` (2026-11-21)

Findings and verdict verbatim:

No findings. The D1 change rejects explicit null for non-nullable fields while preserving null for the contract’s nullable fields. The new unit cases use a sample with existing contacts and record the expected validation errors; the test results document the failing red state and green runs. I reviewed the recorded results but did not run tests. `git diff --check` reported no issues.

Verdict: PASS

### Operator

The review closed at D2 (two of the three deltas of ADR-051 Amendment 2). No minor or info findings were raised, so there are no follow-ups from the review itself; the design follow-ups (CIMD, error redirects for PKCE and resource errors) are in `decisions.md` (DD-MCP-17, DD-MCP-31, DD-MCP-36).

## Fix DD-MCP-39 — review 2026-12-08

`codex exec --sandbox read-only` with `.claude/review-prompt.md` over `git diff main...HEAD` of
`fix/mcp-offline-access-scope` (red `b8f0592`, green `7d2bbb8`). No findings: AU-24 reproduces the failure seen on
the demo stand and covers consent, token issuance and MCP access; existing tests unchanged; resource-scope
validation and the refresh-grant restriction of review R1 preserved; within allowed paths; `git diff --check` clean.

Verdict: PASS
