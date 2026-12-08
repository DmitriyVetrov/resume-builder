# MCP-01 Test results

Environment: Debian 13 (Linux 6.12), .NET SDK 10.0.301 with Testcontainers (Mongo replica set and Azurite
from `infrastructure/images.lock`), Node 24 on the host for Vitest, Playwright in the pinned `PLAYWRIGHT` image
against `vite preview` on 127.0.0.1:4173. Branch `feat/mcp-server`, stacked on `feat/cv-import` (DD-MCP-15).

## Contract — 2026-11-21 (step 2)

| Command | Exit | Result |
|---|---|---|
| `bash docs/phases/P02/tests/suite.cmd` | 0 (script) | `npm test`: 67 tests, 66 pass, **1 fail: AC-P02-12**. oasdiff against `main` reports `4 changes: 3 error, 1 warning`, all `response-property-enum-value-added` for `before_agent_edit` (report in `contract-changelog.md`). This is expected on this branch (DD-MCP-27). Everything else passes, including the four inventory rows, `xPhaseSet`, `verified` and `rootFields` 1.3.0. The Microsoft.OpenApi reader reports `errors=0`; its 4 warnings come from the N-18 negative check. The script does not stop on a failing step. |
| `npm run generate:api && npm run typecheck` (in `frontend/`) | 0 | Types regenerated from 1.3.0; typecheck clean. |

## Red — 2026-11-21 (step 4)

| Command | Exit | Result |
|---|---|---|
| `dotnet build ResumeBuilder.slnx -c Release -warnaserror` (in `backend/`) | 0 | Builds with the new `ResumeBuilder.Mcp` and `ResumeBuilder.Mcp.Tests` projects, OpenIddict 7.8.0, MCP SDK 2.3.1 and MongoDB.Driver 3.13.0 (DD-MCP-16). |
| `dotnet test tests/ResumeBuilder.Mcp.Tests -c Release` | 1 | 102 tests: **96 failed, 6 passed**. Every failure is an assertion on missing behaviour: the converter returns empty, the operations return the document unchanged, the projections are empty, `Validate` returns null and `CanRebase` returns false. The 6 passes are expected: CAT-01…CAT-04 check the committed `contracts/mcp/tools.json` itself, and MD-14 and MD-10 "empty" are the empty-input cases that an empty stub already satisfies. |
| `dotnet test tests/ResumeBuilder.Api.Tests -c Release --filter "FullyQualifiedName~Mcp01"` | 1 | 63 tests: **63 failed**. The failures are `Expected Created / BadRequest / OK / Unauthorized, Actual NotFound` (62) and one empty collection: `/oauth/register`, `/oauth/authorize`, `/mcp` and the well-known documents do not exist yet. Host, containers and harness start, and registration, sign-in and the clock work. |
| `dotnet test tests/ResumeBuilder.Api.Tests -c Release --filter "FullyQualifiedName~P13SecurityTests"` | 1 | 7 tests: S02 and S04 fail on the four new matrix rows (404, not 401). S01 passes with the rows added (DD-MCP-30). |
| `dotnet test tests/ResumeBuilder.Api.Tests -c Release --filter "ContractDrift\|InProcessContract\|P07ContractTests\|P06ContractTests\|LoggingTests"` | 0 | 12 passed: these suites hold against contract 1.3.0 unchanged. |
| `dotnet test tests/ResumeBuilder.Architecture.Tests -c Release` | 1 | 14 tests: **1 failed**, AR-02 `McpLoggingCallsContainOnlyOperationalScalarFields` (the adapter has no tool log template yet). AR-01 passes: the project structure is already in place. `ProjectReferencesFollowLayerDirection` passes with the Api → Mcp edge allowed (DD-MCP-30). |
| `npx vitest run src/features/oauth-consent src/features/account/connected-apps.test.tsx src/features/account/return-path.test.tsx src/features/editor/VersionHistory.test.tsx src/entities/template/catalogue.test.ts src/app/routes.test.tsx src/app/api-routes.test.ts` (in `frontend/`) | 1 | **14 failed, 10 passed.** Failing on missing elements or values: FC-01…FC-04 (6), FA-01…FA-03 (4), FV-01, FR-01, FL-01 (return to consent) and WI-01. Passing as guards: FT-01 (2: `templates.json` already equals the registry), the three FL-01 rejection cases (current behaviour), WI-02, and the three existing route tests. |
| `npm run typecheck` and `npx eslint` over the new files (in `frontend/`) | 0 | Clean. |
| `npm run build` (in `frontend/`), then `npx playwright test mcp-consent.spec.ts` (Playwright image) | 1 | 15 tests (E-01…E-04 light and dark × 3 browsers): **15 failed**, all `element(s) not found` or click timeouts on the consent heading, Approve/Deny and the Connected apps region. `vite preview` starts and the mocked routes answer. |

Test-plan changes found at red, recorded here and in `test-plan.md`:
- AU-20 tests a refresh for another resource (`invalid_target`). A token for another audience cannot be minted through the flow, because AU-09 rejects such a request at authorization.
- FA-04 needs no new test: `archive.test.ts` already asserts that `account-data.json` equals the export body, so `connectedApps` passes through; AA-06 covers the server side.
- CAT-05 (the embedded catalogue equals the file) and AR-02 (the adapter's log guard) are added.
- WI-01/WI-02 moved to `frontend/src/app/api-routes.test.ts` (DD-MCP-35).

## Green — 2026-11-21 (step 5)

| Command | Exit | Result |
|---|---|---|
| `dotnet test tests/ResumeBuilder.Mcp.Tests -c Release` (in `backend/`) | 0 | 102/102 (MD, DOC, CAT). |
| `dotnet test tests/ResumeBuilder.Api.Tests -c Release --filter "FullyQualifiedName~Mcp01\|FullyQualifiedName~P13SecurityTests"` | 0 | 70/70: the 63 MCP-01 integration tests (AU, EP, TL, CC, SN, AA, RL, LG) and the P13 matrix with the four new rows. Five test mistakes and one library behaviour corrected on the way (DD-MCP-36). |
| `bash scripts/ci/backend.sh` (restore locked, build `-warnaserror`, `dotnet format --verify-no-changes`, all tests) | 1 | Architecture 14/14, Mcp 102/102, Toolchain 3/3, Api **410/418**. The 8 failures are `P06FixtureTests` (`csrf_token_invalid` after login under that fixture's Development host). **They are pre-existing:** the same 8 fail on `feat/cv-import` (6756a96) in a clean worktree, with the MCP-01 code absent, and with the connector switched off on this branch. Possibly the machine's Development key ring (`~/.aspnet/DataProtection-Keys`, created 2026-11-03) against the fixture's fake clock; not investigated further and left alone. Everything else passes, including the P04 host tests (DD-MCP-38), P07's host inventory (35 operations), the in-process OpenAPI inventory and P13 D05 (majority writes). |
| `npx vitest run`, `npm run typecheck`, `npx eslint .` (in `frontend/`) | 0 | 633/633 in 64 files; typecheck and lint clean. |
| `bash scripts/ci/e2e.sh` | 1 | Frontend job green; Playwright **397 passed, 12 failed**: library E04 (3 widths) and editor E10 in chromium, firefox and webkit, the known `main` failures since `1d405e3` (CLAUDE.md; TPL-01 `qa-report.md`). `mcp-consent.spec.ts`: 15/15 (E-01…E-04 light and dark × 3 browsers). The script stops before the rendering gate, run below. |
| `bash scripts/ci/rendering.sh` | 0 | `RESULT PASS reference`, `RESULT PASS export checks`, G2 24 passed, `RESULT PASS G2`. MCP-01 touches no rendering code. |
| `bash docs/phases/P02/tests/suite.cmd` (rerun after green) | 0 (script) | 66/67; AC-P02-12 is the expected oasdiff report (DD-MCP-27); reader `errors=0`. |

`phase-handoff-check.py` checks numbered phases only and was not run, as for TPL-01 and IMP-01.

## Review R1 fixes — 2026-11-21

| Command | Exit | Result |
|---|---|---|
| `dotnet test tests/ResumeBuilder.Mcp.Tests -c Release` (red, the new tests only added) | 1 | 120 tests: 17 failed (DOC-19 ×15 cases, DOC-19 create, MD-17 ×2), all on assertions about the missing behaviour; 103 passed. |
| `dotnet test tests/ResumeBuilder.Api.Tests --filter "TL09\|AU23"` (red) | 1 | 3 failed: TL-09 (no validation error: the name was cleared), AU-23 ×2 (a refresh token was issued). |
| `dotnet test tests/ResumeBuilder.Mcp.Tests -c Release` (green) | 0 | 120/120. |
| `dotnet test tests/ResumeBuilder.Api.Tests --filter "FullyQualifiedName~Mcp01\|FullyQualifiedName~P13SecurityTests"` (green) | 0 | 73/73. |

## Review D1 fix — 2026-11-21

| Command | Exit | Result |
|---|---|---|
| `dotnet test tests/ResumeBuilder.Mcp.Tests -c Release` (red, tests only) | 1 | 132 tests: 11 failed, the null cases of DOC-19 (null read as omitted or defaulted); the "null where allowed" case passed, as it should before and after. |
| `dotnet test tests/ResumeBuilder.Mcp.Tests -c Release` (green) | 0 | 132/132. |
| `dotnet test tests/ResumeBuilder.Api.Tests --filter "FullyQualifiedName~Mcp01\|FullyQualifiedName~P13SecurityTests"` (green) | 0 | 73/73, TL-09 with the `set_contacts` null case. |

## Rebase and merge — 2026-11-21

`feat/mcp-server` rebased onto `main` at `d81cc1c` (IMP-01 and IMP-02 merged): 15 commits, one conflict in the
`CLAUDE.md` state line (resolved by hand); `tests/e2e/real-stack/proxy.mjs` merged automatically, keeping both the
`.mjs` type (IMP-01 DD-IMP-28) and the MCP/OAuth routes (DD-MCP-35). New tip `4984fc4` (was `bcc0889`), merged into
`main` with `--no-ff` as `cffc9cb`, whose tree is identical to `4984fc4`. Not pushed.

| Command (at `4984fc4`) | Exit | Result |
|---|---|---|
| `bash docs/phases/P02/tests/suite.cmd` | 0 (script) | 66/67; AC-P02-12 is the expected oasdiff report (DD-MCP-27), as before the rebase; reader `errors=0`. |
| `bash scripts/ci/local.sh frontend` | 0 | 69 files / 670 tests, build, web image, OSV "No issues found". |
| `bash scripts/ci/local.sh backend` | 1 | Architecture 14, Mcp 132, Toolchain 3 passed; Api 423 passed, 8 failed — all `P06FixtureTests`, which fail identically on `main` (IMP-02 `test-results.md`). |

## Fix DD-MCP-39 (`offline_access` in the request) — 2026-12-08

The first real Claude client on the demo stand got "This connection request is not valid" on the consent page:
`/api/v1/oauth/consent` answered 400 for `scope=resumes:read resumes:write offline_access` (API logs, 4 attempts,
2026-12-08 21:50–21:54 UTC). Branch `fix/mcp-offline-access-scope`. Test AU-24 replays that request.

| Command (from `backend/`) | Exit | Result |
|---|---|---|
| `dotnet test tests/ResumeBuilder.Api.Tests --filter "FullyQualifiedName~Mcp01AuthTests.AU24\|FullyQualifiedName~Mcp01AuthTests.AU10\|FullyQualifiedName~Mcp01AuthTests.AU11"` (red) | 1 | 2 passed; AU-24 failed on its assertion: `Assert.Equal() Failure: Expected: 200, Actual: 400` (the consent description), the same answer as on the stand. |
| `dotnet test tests/ResumeBuilder.Api.Tests --filter "FullyQualifiedName~Mcp01\|FullyQualifiedName~P13SecurityTests"` (green) | 0 | 74/74 (73 before, plus AU-24). |
| `bash scripts/ci/local.sh backend` (green, from the repository root) | 0 | Architecture 14, Mcp 132, Toolchain 3, Api 445: all passed. |
