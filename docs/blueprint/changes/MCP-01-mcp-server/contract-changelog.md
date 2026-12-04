# MCP-01 — Contract change log (1.2.0 → 1.3.0)

Minor version on IMP-01's 1.2.0 (DD-MCP-15). Every 1.2.0 request stays valid. One response enum grows, which
oasdiff reports as breaking; it is handled as a pre-release breaking change (DD-MCP-27, as DD-TPL-14).

## `openapi.yaml`

- Tag `Connections`.
- `GET /account/connected-apps` (`listConnectedApps`): session; 200 `ConnectedAppList` with `Cache-Control:
  no-store`, 401, 429, default.
- `DELETE /account/connected-apps/{connectedAppId}` (`revokeConnectedApp`): session + CSRF; 204, 401, 403,
  404, 429, default.
- `GET /oauth/consent` (`getOAuthConsent`): session; the six authorization-request query parameters
  (`client_id`, `redirect_uri`, `scope`, `resource`, `code_challenge`, `code_challenge_method`, named as in
  OAuth because the page passes them through); 200 `OAuthConsentRequest` with `no-store`, 400
  `OAuthRequestInvalid`, 401, 429, default.
- `POST /oauth/consent` (`decideOAuthConsent`): session + CSRF, `x-requires-verified-email`; body
  `OAuthConsentDecision` ≤ 16 KB; 204, 400, 401, 403 `ConsentForbidden` (CSRF or unverified), 413, 415, 429,
  default.
- All four: `x-phase: MCP-01`, `x-rate-limit-policy: global`.
- Schemas `ConnectedApp`, `ConnectedAppList`, `OAuthScopeName`, `OAuthConsentRequest`,
  `OAuthConsentDecision`; responses `OAuthRequestInvalid`, `ConsentForbidden`; problem code
  `oauth_request_invalid` (400) in the catalogue; examples `ConnectedAppListExample`,
  `OAuthConsentRequestExample`, `ProblemOAuthRequestInvalid`.
- `AccountDataExport` gains the required `connectedApps` (FR-ACC-04 lists connected apps); the example has
  one.
- `SnapshotSummary.reason` gains `before_agent_edit`. `CreateSnapshotRequest.reason` stays `before_export`:
  the browser never asks for the new reason.

oasdiff against `main` (AC-P02-12, `--fail-on ERR`):

```
4 changes: 3 error, 1 warning, 0 info
error   [response-property-enum-value-added] GET /resumes/{resumeId}/snapshots          items/items/reason (200)
error   [response-property-enum-value-added] POST /resumes/{resumeId}/snapshots         reason (200)
error   [response-property-enum-value-added] POST /resumes/{resumeId}/snapshots         reason (201)
warning [response-property-enum-value-added] GET /resumes/{resumeId}/snapshots/{id}     allOf SnapshotSummary/reason (200)
```

Every change is the one enum value. There is no consumer outside this repository before P15, and the
frontend's version history gains the label in this change. AC-P02-12 therefore fails on `feat/mcp-server`
with exactly this report and passes on `main` after the merge.

## `contracts/mcp/` (new)

- `tools.json` 1.0.0: server info, `instructions`, the prompt `import_resume` and the 16 tools of
  `tool-catalogue.md` with JSON Schemas (2020-12) for input and, on write tools, output. A backend test asserts
  the served `tools/list` equals `tools` (DD-MCP-04).
- `templates.json` 1.0.0: id, name, description, columns, sidebar side, accent names and design defaults of
  T1–T4, plus the new-resume defaults (DD-MCP-08, DD-MCP-09).
- `oauth.json` 1.0.0: the protocol routes outside `/api/v1`, registration rules and token lifetimes
  (DD-MCP-21).

## Contract test changes (approved under delegation, DD-MCP-22)

- `inventory-security.test.mjs`: four inventory rows; `xPhaseSet` gains `MCP-01`; `verified` admits
  `decideOAuthConsent` beside `exportAccountData`.
- `lint.test.mjs` `rootFields`: `1.3.0`.
- `schemas.test.mjs`: the `SnapshotSummary.reason` enum row gains `before_agent_edit`.

No assertion is removed or weakened.
