# P15 Code Review

External reviewer: Codex CLI 0.166.0, `codex exec --sandbox read-only` with `.claude/review-prompt.md` (ADR-051, AGENT-WORKFLOW "External review").

## Full review — `git diff main...ac5a24f` (2026-11-22)

Reviewer output, verbatim:

- **major — `scripts/release/deploy.sh:50–51`**. If the API update succeeds but the web update fails, `set -e` exits on the failed deployment command before the smoke test and rollback logic at lines 59–63. The API can remain on the candidate release while the web stays on the previous release. Handle deployment failures after any resource may have changed by attempting rollback to the captured prior release, and fail closed if the prior state could not be captured.

The P15 test results record assertion-based red states and green runs; I found no weakened test or changed path outside the phase’s allowed paths. I made no changes.

Verdict: FAIL

### Operator notes on the full review

- **major (deploy.sh, a failed deployment skips rollback): fixed test-first.** PL04 (two tests in `tests/infrastructure/test_release_policy.py`, against an `az` stub) was red on its assertions: no rollback after a failed `az deployment group create`, and a deployment attempted although the running release could not be read. `deploy.sh` now reads the running release with `az containerapp list` (empty for an app that does not exist yet, the first release; a failed listing exits before any change), and a failed deployment or a failed smoke both go through one `roll_back` that deploys the captured record or says there is none. PL04 and the rest of `test_release_policy.py` pass (8 tests); shellcheck clean.

## Delta 1 — `git diff ac5a24f..31aca49 -- scripts/release/deploy.sh tests/infrastructure/test_release_policy.py`

Reviewer output, verbatim:

- **major — [scripts/release/deploy.sh](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:30):** If only one Container App exists or returns an image—for example, `api` has a digest but `web` is absent—the script saves an incomplete prior record and proceeds. If deployment then partially switches the API and fails, rollback is attempted with the incomplete record; `rollback.sh` rejects it, leaving the API switched. **Fix:** Before deployment, accept either two valid prior image digests or both apps absent for a first release; otherwise stop before making changes. Add a test for a partial prior state.

- **info — [docs/phases/P15/tests/test-results.md](/home/dmytro/git/work/resumiser/docs/phases/P15/tests/test-results.md:166):** The recorded passing suite predates this delta, and the results do not record a red run or exact command for the new rollback and fail-closed tests. Record the targeted test’s red and green runs.

Verdict: FAIL

### Operator notes on delta 1

- **major (a partly running release is captured and proceeds): fixed test-first.** New test `test_pl04_a_partly_running_release_stops_the_deploy_and_a_first_release_proceeds` was red (`'deployment group create' unexpectedly found` with only `api` running). `deploy.sh` now accepts two digests or both apps absent (the first release, which then has nothing to roll back to and says so); anything else exits before any change, naming runbook §11. `test_release_policy.py` 9 tests OK; shellcheck clean.
- **info (red and green runs of the new tests not recorded): done** in `tests/test-results.md`, "Step 6 — fixes".

## Delta 2 — `git diff 31aca49..b23f6c0 -- scripts/release/deploy.sh tests/infrastructure/test_release_policy.py docs/phases/P15/tests/test-results.md`

Reviewer output, verbatim:

- **major — [scripts/release/deploy.sh](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:34):** The guard accepts any pair of digest-pinned images, even if they belong to different releases. If an earlier deployment switches the API before the web app and then fails or is interrupted, both apps still have valid digests. A later deploy captures that mixed pair as `previous`; if its own deployment or smoke check fails, rollback redeploys the mixed pair. Validate that the pair is a known complete release before capturing it, and add a test with two valid but mismatched image digests. The new test at [test_release_policy.py](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:217) covers a missing web image, not this partial-rollout state.

Verdict: FAIL

### Operator notes on delta 2

- **major (two digests of different releases accepted): fixed test-first, for the whole class (DD-P15-34).** Delta 1's finding (one app missing) and this one (a mixed pair) are both "the captured state is not one release". Both apps now carry a `release` tag set by the same deployment as their images; `deploy.sh` accepts only two digests with one release tag, or no app yet; `rollback.sh` hands the record's SHA to the deploy. New tests: `test_pl04_two_digests_of_different_releases_stop_the_deploy`, `test_pl05_rollback_hands_the_records_release_to_the_deploy`; `check_apps` asserts the tag in the compiled template. The stub now answers image and tag per app.

## Delta 3 — `git diff b23f6c0..cbb909f -- scripts/release/{deploy,rollback}.sh infrastructure/azure/main.bicep … tests/infrastructure/{test_release_policy,test_azure_iac}.py docs/…`

Reviewer output, verbatim:

- **Major — [scripts/release/deploy.sh](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:37):** If an Azure deployment updates the API but fails before updating the web app, their release tags differ. The automatic rollback then calls `rollback.sh`, which invokes `deploy.sh --images`; this same guard rejects the mixed live state before deploying the recorded images. The runbook’s §11 recovery command also fails for this state. Let an explicit rollback from a validated release record proceed when live tags differ, and add a regression test showing it restores both apps.

Verdict: FAIL

### Operator notes on delta 3 — ceiling reached

- **The review ceiling of ADR-051 Amendment 2 is reached** (one full review and three deltas) with this major finding standing. Per AGENT-WORKFLOW "A FAIL verdict", the phase stops at `IN_REVIEW` and is reported to the owner (ADR-051 §C.6). No verdict is written here by the operator.
- **major (the guard blocks an explicit rollback of a mixed pair): fixed test-first, NOT re-reviewed** (DD-P15-35). `test_pl06_an_explicit_rollback_restores_a_mixed_pair` and `test_pl06_a_rollback_record_must_name_its_release` were red (no deployment from a valid record over a mixed pair; a record named `running` was deployed), and pass after the change: `rollback.sh` validates a 40-character `gitSha` and sets `DEPLOY_FROM_RECORD`; `deploy.sh` skips the live-state guard for such a validated record and keeps it for every normal deploy. `test_release_policy.py` 13 tests OK; shellcheck clean.
- The three majors of the deltas are one theme, the integrity of the rollback target; each fix was narrower than the theme, which is why each delta found the next case. The owner's options: lift the ceiling for one more delta over `scripts/release/deploy.sh`, `scripts/release/rollback.sh` and PL06; or accept the fix as is and waive the remaining review.

## Delta 4 — owner-authorised (DD-P15-36), `xhigh`: `git diff main...0e1c632 -- scripts/release/{deploy,rollback,lib}.sh tests/infrastructure/test_release_policy.py` with runbook §10–§11

Reviewer output, verbatim:

## Findings

- **Major — [deploy.sh](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:39), [rollback.sh](/home/dmytro/git/work/resumiser/scripts/release/rollback.sh:15):** The deploy preflight accepts any non-empty matching `release` tag, while rollback requires a 40-character lowercase hex SHA. If both running apps have the same 40-character non-hex tag, deploy captures it as `previous.json` and proceeds. If the candidate then fails after switching one app, automatic rollback rejects that captured record and leaves the apps mixed. Bicep only enforces a minimum tag length. Validate the tag as a commit SHA before deployment and test that a malformed matching tag is rejected before any change.

- **Minor — [rollback.sh](/home/dmytro/git/work/resumiser/scripts/release/rollback.sh:9):** The digest regex accepts `@sha256:<64 hex>`—an empty repository name—which is neither a registry digest nor a local image ID. That record passes validation, then is sent to Azure as an image reference and can fail during rollback. Require a non-empty repository for registry digests, and test this malformed record.

- **Minor — [runbook.md](/home/dmytro/git/work/resumiser/docs/operations/runbook.md:135):** On a first release, a smoke failure has no previous release to deploy. `deploy.sh` logs that there is no earlier release and exits, leaving the candidate in place; the runbook currently says it deploys the previous record. Document this first-release case and its recovery path.

- **Info — [test_release_policy.py](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:224):** State coverage is incomplete. The tests cover the normal guard for a missing web app and a mixed pair, plus a mocked automatic rollback after deployment failure. They do not test explicit rollback from no apps, a complete pair, or a one-app state; smoke failure; or rollback failure. The failure test checks arguments passed to a stub, not the resulting live state. Add stateful tests for those paths. The invalid-record tests cover missing fields, a tag, and an invalid SHA, but not malformed digest references.

- **Minor — [test-results.md](/home/dmytro/git/work/resumiser/docs/phases/P15/tests/test-results.md:205):** The results stop at delta 3; there is no recorded red state or exact command and exit code for the owner-authorized fourth delta. Add the delta 4 red/green evidence as required by the TDD record.

## State audit

| State | Code and test coverage |
|---|---|
| First release: no apps | Accepted by the guard. Test covers a failed deployment with no rollback target, but not a successful deploy or explicit rollback from this state. |
| Both apps on one release | Accepted; the failed-deployment test exercises capture. No explicit rollback test from this state. |
| One app missing | Normal deploy rejects the tested case where the web app is absent. API absent and explicit rollback from either one-app state are untested. |
| Different release digests | Normal deploy rejects the mixed pair; explicit rollback from it is tested. |
| Deployment fails mid-way | Code attempts automatic rollback; the test checks mocked rollback arguments, while a separate test checks explicit rollback from a mixed pair. No test models the full partial-deployment recovery. |
| Smoke test fails | Code attempts automatic rollback, but this path is untested. |
| Invalid record | Several invalid forms are rejected, but the empty-repository digest above is accepted. |
| Rollback itself fails | Code logs the failure and exits nonzero. This outcome is untested; the runbook gives no specific recovery steps for a failed rollback. |

I reviewed the requested diff and phase materials; I did not run the tests.

Verdict: FAIL

### Operator notes on delta 4

The one delta the owner authorised is used; the findings below are fixed test-first and **not re-reviewed**. The phase stays at `IN_REVIEW` for the owner (ADR-051 §C.6).

- **major (a matching tag that is no commit is accepted): fixed.** The guard now requires the shared release tag to be a 40-character lowercase hex commit, the same rule `rollback.sh` applies.
- **minor (empty repository in a digest): fixed.** `rollback.sh` accepts `<repository>@sha256:<64 hex>` or a bare local image ID `sha256:<64 hex>` only.
- **minor (first-release smoke failure, runbook): fixed.** Runbook §10 step 6 describes the first release (nothing to roll back to: fix forward or scale to zero), and new step 7 says what to do when the automatic rollback fails too.
- **info (state coverage, stub arguments instead of live state): done.** New `ReleaseStateTests` (PL07, 7 tests, 13 subtests) run the real `deploy.sh` and `rollback.sh` against a **stateful** fake `az` whose apps' images and release tags change with each deployment: first release (success; failed smoke with nothing to return to), a deployment that switches the API and fails (ends on one complete release), a failed smoke (rolled back), a rollback that fails too (says so, fails), an explicit rollback from every state (no apps, one release, API only, web only, mixed pair), the guard refusing every state that is not one release (including a malformed matching tag) with no deployment and the state unchanged, and invalid records (empty repository, tag, no commit) refused before any deployment. A `RELEASE_SMOKE` seam replaces the smoke test in these tests only.
- **minor (delta-4 evidence not recorded): done** in `tests/test-results.md`, "Delta 4".
- The deploy drill reran through the changed `rollback.sh`: exit 0, `DEPLOY DRILL PASS`.

## Delta 5 — owner-authorised (DD-P15-38, DD-P15-39), `gpt-6.2-astra` at `xhigh` on a Plus account: `git diff main...502bb9e -- scripts/release/{deploy,rollback,lib}.sh tests/infrastructure/test_release_policy.py` with runbook §10–§11

Reviewer output, verbatim:

**Blocker — A normal deploy refuses a healthy existing release.** I ran the exact preflight query through Azure CLI 2.88.0’s installed JMESPath evaluator and TSV formatter. It emits `image\nrelease\n`. Bash `read` consumes the first line, leaving the release tag empty, so the second normal production deployment stops before applying anything. Both test doubles manufacture `image\trelease\n` and conceal the failure. Read structured JSON, or project a list of rows, and test the actual query and output shape for both a healthy pair and an empty group. [deploy.sh:30](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:30) · [test_release_policy.py:295](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:295)

**Major — PL07 can pass without exercising recovery.** The mid-deployment test starts on A and accepts a nonzero exit with both apps on A. A preflight refusal satisfies both assertions. The smoke-failure test also accepts that early exit, checks only tags, and configures smoke to fail on the rollback too. The failed-rollback test makes both deployments fail before either app changes. Script the outcomes per attempt and assert the intermediate mixed or candidate pair, the exact final digests and tags, and whether rollback smoke succeeded. Also assert the final apps after first-release smoke failure. [test_release_policy.py:298](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:298) · [test_release_policy.py:351](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:351)

**Major — Matching Git SHAs can identify two different builds.** Releasing the same commit twice rebuilds both images. If the second build produces different digests and stops after switching the API, both apps still carry the same valid SHA. The guard accepts the second API with the first web image and can save that pair for automatic rollback. PL07 derives each image digest from the SHA, so it cannot represent this state. Bind the release identity to the exact digest pair and test two builds of one commit interrupted between apps. [deploy.sh:39](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:39) · [test_release_policy.py:315](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:315)

**Major — The preflight reads the requested image even when an older revision serves traffic.** If API B is ready and web B is still provisioning, the web app can advertise template B while web A continues serving. Capturing those templates records B as the recovery target before both revisions have passed readiness. Require each app’s latest revision to be ready and verify its image before capture. Give the fake separate requested and ready revisions for this case. [deploy.sh:30](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:30) · [Azure single-revision traffic behavior](https://learn.microsoft.com/en-us/azure/container-apps/revisions)

**Major — A validated record can contain an image Azure cannot deploy.** A valid API digest paired with a bare local web image ID passes `rollback.sh` and reaches the production template. The API can switch before the web image pull fails. A malformed repository such as `registry.example//web` followed by a digest also passes. Conversely, the capture guard accepts an empty repository that rollback rejects. Apply one production image-reference check to capture, records and direct `--images` input. Permit local IDs only for rehearsal and assert zero deployments for invalid production records. [rollback.sh:10](/home/dmytro/git/work/resumiser/scripts/release/rollback.sh:10) · [deploy.sh:38](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:38) · [Registry reference grammar](https://github.com/distribution/reference/blob/main/reference.go)

**Major — A first deployment that stops after creating the API has no recorded recovery input.** The candidate record is written only after Azure reports success. With just the API present, the next normal deploy refuses to proceed and §11 asks for a record that no successful release has produced. Persist the candidate digests and SHA before applying the template, identify that record as pending, and test recovery from the resulting API-only state using that saved record. [deploy.sh:79](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:79) · [runbook.md:144](/home/dmytro/git/work/resumiser/docs/operations/runbook.md:144)

**Major — The first production build needs the registry before the template creates it.** Starting with the resource group in the go-live checklist, `az acr show` fails before execution reaches the Bicep deployment that provisions ACR. PL07 starts with `--images`, skipping this dependency. Provide an executable registry bootstrap before the first push and test the ordinary no-argument entry point from that starting state. [deploy.sh:66](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:66) · [main.bicep:78](/home/dmytro/git/work/resumiser/infrastructure/azure/main.bicep:78)

**Major — Overlapping workstation releases can overwrite each other’s rollback target.** Both invocations write `release-records/previous.json` and reopen it on failure. If the second invocation captures the first candidate during its smoke check, the first can then roll back to its own failed candidate. Keep the captured record in a per-run path and serialize deployments to the same environment across supported entry points. [deploy.sh:31](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:31) · [deploy.sh:52](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:52)

**Major — A failed smoke assertion can disclose contact data in the release log.** `expect_status` prints the first 300 response bytes. If login after account deletion unexpectedly returns an authenticated `200`, the session response includes the account email and the helper writes it to stderr. Log the operation and status codes only, and test that a response-body canary stays out of stdout and stderr. [lib.sh:24](/home/dmytro/git/work/resumiser/scripts/release/lib.sh:24) · [smoke.sh:55](/home/dmytro/git/work/resumiser/scripts/release/smoke.sh:55)

**Minor — Two documented recovery actions fail in the states they address.** After first-release smoke failure, Azure’s minimum allowed `maxReplicas` is 1, so `--max-replicas 0` cannot take the candidate offline. After a mixed rollout, rerunning the workflow on the old commit invokes normal deploy, which encounters the mixed-state guard and never consumes the validated record. Document the Container Apps stop operation for both apps and direct rollback through `rollback.sh <record.json>`. [runbook.md:135](/home/dmytro/git/work/resumiser/docs/operations/runbook.md:135) · [runbook.md:145](/home/dmytro/git/work/resumiser/docs/operations/runbook.md:145) · [Azure scaling limits](https://learn.microsoft.com/en-us/azure/container-apps/scale-app) · [Container Apps stop operation](https://learn.microsoft.com/en-us/rest/api/resource-manager/containerapps/container-apps/stop?view=rest-resource-manager-containerapps-2025-07-01)

PL07 does compare both final images and tags after explicit rollback from no apps, a complete pair, either single-app state, and a mixed pair. It also checks that normal deploy leaves malformed matching tags untouched. Add that malformed-tag state to the explicit rollback matrix. [test_release_policy.py:376](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:376)

The phase record contains the exact targeted red and green commands. My independent unittest run exited 1 because the read-only sandbox provided no writable temporary directory. The CLI-format reproduction and shell syntax checks completed. The working tree is clean. [test-results.md:222](/home/dmytro/git/work/resumiser/docs/phases/P15/tests/test-results.md:222)

Verdict: FAIL

### Operator notes on delta 5

- **The blocker is confirmed:** `az version --query "[\`a\`, \`b\`]" -o tsv` prints `a` and `b` on two lines; only a list of rows (`[[a, b]]`) prints one tab-separated line. `deploy.sh`'s preflight therefore reads an empty release tag for every healthy pair and refuses every normal deployment after the first. The fake `az` of PL04–PL07 printed the tab-separated shape and hid it: the tests asserted my assumption about Azure, not Azure.
- Reviewer's unittest run failed only on the read-only sandbox (no writable temporary directory); the same tests pass outside it (`tests/test-results.md`, Delta 4).
- Nothing is changed yet. The authorised delta is used; the phase stays at `IN_REVIEW` and the response to these findings is the owner's decision (ADR-051 §C.6).

### Operator response to delta 5 (owner decision DD-P15-40: simplify)

The release automation was simplified instead of patched case by case:
- **blocker (preflight misreads Azure CLI TSV), majors on readiness, mixed builds of one commit and concurrent capture:** the live-state preflight and its capture are **removed**; `deploy.sh` no longer reads what is running.
- **major (PL07 passes without exercising recovery):** the automatic rollback the tests exercised is removed; PL04–PL07 are replaced by `ReleaseFlowTests` (PL04–PL09) for the new flow.
- **major (records accept undeployable images):** one rule, `image_ref_ok` in `lib.sh` (`<registry>/<path>@sha256:<64 hex>`, every component non-empty; local IDs only with `REHEARSAL=1`), for records, `--images` and the digests read back after a push (PL07).
- **major (first deployment stopping after the API has no record):** the record is written with `status: pending` **before** the deployment (PL04 asserts it existed when `az deployment group create` ran), per run, with a unique name.
- **major (registry needed before the template creates it):** `deploy.sh` creates `<prefix>registry` when `az acr show` fails, before the first push (PL08, no-argument entry point).
- **major (concurrent runs overwrite the rollback target):** per-run record paths; one release at a time through the workflow's concurrency group; runbook §10 says never run a workstation deploy alongside it.
- **major (smoke helper logs response bodies):** `expect_status` prints the operation and status only (PL09 with a canary).
- **minor (runbook recovery commands):** §10 uses the Container Apps stop operation instead of zero replicas; §11 rolls back through `rollback.sh <record>`, which deploys whatever is running.
- Tests `test_release_policy.py` 12 OK; shellcheck clean; deploy drill rerun `DEPLOY DRILL PASS`. ADR-057 §5 amended.

## Delta 6 — `gpt-6.2-astra` at `xhigh` (part of the owner's option 1, DD-P15-40): `git diff 7f2ea5a..2e14d9a -- scripts/release/ tests/infrastructure/test_release_policy.py docs/operations/runbook.md docs/blueprint/decisions/ADR-057-…`

Reviewer output, verbatim:

1. **major — The replacement tests lost coverage of explicit rollback from a partial deployment.** Removing the automatic-rollback tests follows DD-P15-40. Explicit rollback from an API-only or mixed state is still required. `FakeCloud` returns success and empty output for every unrecognized Azure command, so a reintroduced live-state guard could pass PL06 and refuse a real mixed release. Make unexpected live-state reads fail the test. Exercise a deployment that stops after the API switches, confirm smoke was skipped, then run `rollback.sh` with a saved record and verify both requested digests and the release SHA. [test_release_policy.py:193](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:193) · [PL06:266](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:266)

2. **major — A failed workflow loses the pending record as a usable file.** I reproduced a deployment failure with `GITHUB_STEP_SUMMARY` set. The job logged the SHA and digests, but emitted no pending JSON or summary. The printed record path belongs to the hosted runner, and `rollback.sh <its record>` is a shell placeholder. On a first rollout that stops after creating the API, the operator must reconstruct the record by hand. Publish the complete pending JSON before calling Azure. Document how to save it for a retry and how to select an earlier deployed record for rollback. Have PL05 feed the published JSON back to `rollback.sh` from a fresh workspace. [deploy.sh:62](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:62) · [runbook.md:133](/home/dmytro/git/work/resumiser/docs/operations/runbook.md:133) · [GitHub-hosted runner lifecycle](https://docs.github.com/en/actions/concepts/runners/github-hosted-runners)

3. **major — The first release still has a Key Vault bootstrap dependency.** Starting with the empty resource group in R-30, the first template deployment creates the vault and also creates an API that references three owner-supplied secrets. R-33 and R-34 tell the owner to write those secrets into that vault, but the procedure gives them no point at which the vault exists before the API needs them. PL08 stubs the entire template application as successful. Add a first-release step that provisions the vault, lets the owner populate it, and only then deploys the apps. [runbook.md:134](/home/dmytro/git/work/resumiser/docs/operations/runbook.md:134) · [main.bicep:87](/home/dmytro/git/work/resumiser/infrastructure/azure/main.bicep:87) · [API secret references:327](/home/dmytro/git/work/resumiser/infrastructure/azure/main.bicep:327) · [release-checklist.md:36](/home/dmytro/git/work/resumiser/docs/operations/release-checklist.md:36)

4. **major — A registry lookup failure triggers a write to an existing registry.** I simulated a transient `acr show` failure with the registry already present. The script suppressed the diagnostic, invoked `acr create`, and continued through deployment. Scope the lookup to `RESOURCE_GROUP`, create only after confirmed absence, and propagate authorization or service errors. PL08 should cover an existing registry and a failed lookup as well as first creation. [deploy.sh:41](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:41)

5. **major — A normal release can record a digest from the wrong repository.** `RepoDigests[0]` can identify another repository when a workstation image has several local references. A staging registry reference passes `image_ref_ok` and can reach ARM even though the push went to production ACR. The Docker fake always manufactures the expected repository. Capture the manifest digest from each push or query the exact ACR repository and tag, then construct the record with that repository. Test with a foreign digest listed first. [deploy.sh:54](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:54) · [Docker’s `RepoDigests` definition](https://github.com/moby/moby/blob/master/api/types/image/image_inspect.go)

6. **major — Production image validation still admits undeployable inputs.** With `REHEARSAL=1` inherited and the ordinary production deploy target selected, a valid API reference plus a bare local web image ID reached `az deployment group create`. A web reference with registry host `bad_host.example:443` also passed. Either can leave the API switched before the web image pull fails. Make the Azure entry point always require a valid registry reference, validate the hostname separately from repository components, and permit local IDs only on the rehearsal deploy path. Add both cases to PL07 with zero Azure deployments expected. [lib.sh:30](/home/dmytro/git/work/resumiser/scripts/release/lib.sh:30) · [deploy.sh:29](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:29) · [Registry reference grammar](https://github.com/distribution/reference/blob/main/regexp.go)

7. **major — Rollback combines fields from separate invalid records.** I supplied two consecutive JSON objects, the first containing the SHA and API image and the second containing only the web image. The three independent `jq` reads assembled them into a release and invoked Azure. This can deploy a pair that appeared in no single record. Parse exactly one JSON object in one read and validate its three required string fields together. Keep compatibility with older records that lack `status`. [rollback.sh:13](/home/dmytro/git/work/resumiser/scripts/release/rollback.sh:13)

8. **major — A failed record update can report a successful release.** I forced the final `jq` invocation to fail after smoke passed. The script exited **0**, printed `released`, and left the record `pending`. Bash exempts the left side of `&&` from `set -e`, so execution reaches the success messages. Make both writing and renaming the updated record mandatory before publishing success. Test a failed final write. [deploy.sh:76](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:76)

9. **major — Smoke can still copy response data into the release log.** `expect_status` now keeps the body private. The OAuth metadata assertion separately interpolates the received `.issuer` into its failure message. I reproduced a response-body canary appearing in stderr through that branch. The same assertion accepts an issuer with the expected origin as a prefix. Compare the issuer exactly to the configured public origin, emit a fixed diagnostic, and run the canary test through the metadata failure path. [smoke.sh:33](/home/dmytro/git/work/resumiser/scripts/release/smoke.sh:33) · [PL09:311](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:311) · [OAuth contract](/home/dmytro/git/work/resumiser/contracts/mcp/oauth.json:4)

10. **minor — A fresh build can claim another Git commit.** A no-argument deployment now honors an inherited `RELEASE_GIT_SHA` while building the current checkout. I verified that it wrote the supplied SHA into the deployed record even though `HEAD` differed. Derive the SHA from `HEAD` for builds and use the record-supplied SHA only in `--images` mode. [deploy.sh:24](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:24)

11. **minor — Pre-deployment failures omit the promised recovery guidance.** A failed scan exited before deployment and printed no rollback guidance. The failure handler covers only ARM and smoke. Report which stage failed and whether the apps were touched. For failures after deployment starts, give the operator a runnable command with the documented filename for the selected recovery record. [deploy.sh:48](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:48) · [failure handler:63](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:63)

The removed preflight makes delta 5’s flat-list TSV bug, same-SHA capture ambiguity, requested-versus-serving revision capture, and shared `previous.json` overwrite moot. The workflow serializes GitHub runs. Workstation deploys and rollbacks still depend on operator coordination. The runbook now uses Azure’s documented stop operation and directs rollback through `rollback.sh`. [deploy.yml:13](/home/dmytro/git/work/resumiser/.github/workflows/deploy.yml:13) · [runbook.md:137](/home/dmytro/git/work/resumiser/docs/operations/runbook.md:137) · [Azure Container Apps stop operation](https://learn.microsoft.com/en-us/rest/api/resource-manager/containerapps/container-apps/stop?view=rest-resource-manager-containerapps-2025-07-01)

The phase record includes the targeted red and green commands. My direct unittest run exited 1 because `FakeCloud` drops `TMPDIR` and its child scripts tried the read-only `/tmp`. Forwarding the writable temporary directory into those subprocesses yielded **12/12 passing**. Shell syntax checks passed. All fault checks used local doubles, and the working tree remained clean. [test-results.md:235](/home/dmytro/git/work/resumiser/docs/phases/P15/tests/test-results.md:235) · [test_release_policy.py:215](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:215)

Verdict: FAIL

### Operator notes on delta 6

- The reviewer confirms delta 5's blocker and four majors are moot under the simplified design (TSV preflight, same-SHA capture, requested-versus-serving revision, shared `previous.json`).
- Nine new majors and two minors, most reproduced by the reviewer with local fault injection. Nothing is changed yet; the phase stays at `IN_REVIEW` for the owner (ADR-051 §C.6).

### Operator response to delta 6 (owner decision DD-P15-41)

1. **Tests lost explicit rollback after a mid-way stop:** `FakeCloud` is now strict (any Azure command the flow should not use fails and is logged as unexpected); PL05 stops a deployment mid-way, asserts smoke did not run, then repairs it from the **published** record in a fresh workspace and checks the digests and SHA deployed.
2. **Pending record lost on a hosted runner:** the record is printed between `RELEASE RECORD BEGIN/END` and written to the job summary before Azure is called (PL04 asserts it was published when the deployment ran); runbook §10–§11 say how to save it for a retry or pick an earlier `deployed` one.
3. **Key Vault bootstrap:** new Bicep parameter `deployApps` (apps, route and certificate conditional; `check_apps` asserts it); first release is `deploy.sh --infrastructure`, then the secrets, then a normal release (runbook §10, checklist R-30). This replaces DD-P15-40's registry creation.
4. **Registry lookup writes on failure:** no registry write remains. `az acr show -g` absent → stop and ask for `--infrastructure`; any other error → stop; nothing pushed or deployed (PL08 both cases).
5. **Digest from the wrong repository:** digests come from `az acr repository show` for the exact pushed repository and tag (PL09 lists a foreign local digest first).
6. **Undeployable references:** `image_ref_ok` validates the host as DNS labels (no underscore) and path components separately; `deploy.sh` never accepts a local image ID; `rollback.sh` accepts one only on the rehearsal path (`REHEARSAL=1` **and** `RELEASE_DEPLOY`) (PL07 both cases, zero deployments).
7. **Fields from several records:** `rollback.sh` reads the file once with `jq -s`, requires exactly one object with three string fields (PL07 two objects, non-string field).
8. **Failed final write reported as success:** marking the record is required before the success message; failure exits 1 (PL10).
9. **Smoke issuer diagnostic:** exact comparison with the origin (or origin plus `/`), fixed message (PL11 through a local metadata server with a canary issuer).
10. **(minor) build claims another commit:** a build always uses `HEAD`; `RELEASE_GIT_SHA` only with `--images` (PL09).
11. **(minor) pre-deployment failures:** each stage before the deployment says the apps were not touched (PL06).

`test_release_policy.py` 16 OK, `test_azure_iac.py` 5 OK, `test_release_docs.py` OK, shellcheck clean, Bicep lint clean, deploy drill `DEPLOY DRILL PASS`. The `deployApps` assertion of `check_apps` was added together with the Bicep change (no separate red run).

## Delta 7 — final review of the round (DD-P15-41), `gpt-6.2-astra` at `xhigh`: `git diff ed6b56f..ebcfc1f -- scripts/release/ tests/infrastructure/{test_release_policy,test_azure_iac}.py infrastructure/azure/main.bicep docs/operations/{runbook,release-checklist}.md docs/blueprint/decisions/ADR-057-…`

Reviewer output, verbatim:

Delta 7 fixes the lost pending record. I recovered the published JSON from a failed deployment and passed it unchanged to `rollback.sh` in a fresh workspace. The script submitted both original digests and the original SHA, then ran smoke. The first-release procedure and several regression tests still have major defects.

1. **major — The normal-release tests pass with three broken implementations.** I ran separate in-memory changes that queried the API tag for the web digest, moved the scan after both pushes, and sent `deployApps=false` on a normal release. The relevant tests passed in every case. The last change could smoke the previously running apps and mark the candidate deployed. Give each repository and tag a distinct expected digest, restore the scan-before-push assertion, assert zero pushes after a failed scan, and require `deployApps=true` on normal releases and rollbacks. [test_release_policy.py:197](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:197) · [PL06:292](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:292) · [PL09:353](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:353)

2. **major — The recovery test edits the published record before using it.** PL05 replaces `gitSha` and expects the replacement. The smoke-failure case also lost its assertion that the record stays `pending`, and the tests never set `GITHUB_STEP_SUMMARY`. A regression that publishes a `deployed` record after failed smoke would leave that case green. Pass the published record unchanged, verify its exact SHA and digests at deployment, restore the pending-status and no-rebuild assertions, and parse the summary an operator would save. [test_release_policy.py:279](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:279) · [smoke-failure case:284](/home/dmytro/git/work/resumiser/tests/infrastructure/test_release_policy.py:284)

3. **major — The first infrastructure step consumes prerequisites scheduled for later.** From an empty environment, R-30 requires the Atlas private-link service ID that R-33 creates. The same template creates a customer-managed email domain and immediately links it to Communication Services, before R-34 verifies it. Microsoft requires verification before linking. Obtain the Atlas service ID before R-30, create the email domain during bootstrap, and defer its link until verification. Test the compiled template for both release stages. [runbook.md:128](/home/dmytro/git/work/resumiser/docs/operations/runbook.md:128) · [Atlas endpoint:278](/home/dmytro/git/work/resumiser/infrastructure/azure/main.bicep:278) · [email-domain link:469](/home/dmytro/git/work/resumiser/infrastructure/azure/main.bicep:469) · [Microsoft’s linking prerequisites](https://learn.microsoft.com/en-us/azure/communication-services/quickstarts/email/connect-email-communication-resource)

4. **major — Invalid registry addresses still reach deployment.** With a valid API reference, I supplied a web reference using port `65536`, then one using a 64-character DNS label. Both rollbacks exited zero against the fake and submitted an ARM deployment. Either invalid web address can leave the API switched before the web image pulls. Enforce DNS length limits and the usable port range. Add both cases to PL07 with zero deployments expected. [lib.sh:31](/home/dmytro/git/work/resumiser/scripts/release/lib.sh:31)

5. **major — The new secret-provisioning command prints the secret value.** When the operator selects one of the three names and supplies its file, Azure CLI’s default JSON output includes the value. A captured terminal session therefore retains the credential. Give one command per secret with `--file` and `--output none`. The literal pipes in the current example also have shell meaning. [runbook.md:130](/home/dmytro/git/work/resumiser/docs/operations/runbook.md:130) · [Microsoft’s guidance for secret output](https://learn.microsoft.com/en-us/cli/azure/format-output-azure-cli?view=azure-cli-latest#none-output-format)

6. **minor — Smoke accepts an issuer with a trailing newline.** Bash strips the newline during command substitution. With that JSON response, the actual smoke script advanced to session bootstrap. A different host and an origin-prefix lookalike both produced the fixed diagnostic without exposing the canary. Compare `.issuer` inside `jq` and add the newline case to PL11. [smoke.sh:34](/home/dmytro/git/work/resumiser/scripts/release/smoke.sh:34)

7. **minor — Some pre-deployment failures still omit recovery guidance.** An unwritable `GITHUB_STEP_SUMMARY` exited 1 with zero deployments and no message confirming the apps were untouched. Authentication and subscription selection also bypass `untouched`. Route these failures through stage-specific diagnostics and exercise publication failure in PL06. [deploy.sh:42](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:42) · [deploy.sh:85](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:85)

8. **minor — Direct `--images` can assign the wrong commit to older digests.** Omitting `RELEASE_GIT_SHA` caused the script to publish the current checkout’s SHA for a pair supplied from an earlier record. Require the SHA in image-only mode. `rollback.sh` already supplies it. [deploy.sh:32](/home/dmytro/git/work/resumiser/scripts/release/deploy.sh:32)

**Verification.** Delta 6’s registry lookup failure, multi-object record rejection, failed final record write, and inherited-SHA build cases passed. The phase record gives the release-policy red and green commands. The operator records that the Bicep condition assertion had no separate red run. My release-policy run passed 15 of 16 tests. The sandbox blocked PL11’s loopback socket, so I checked its issuer path separately with a local `curl` double. All five IaC tests, all five release-document tests, and shell syntax checks passed. The working tree is clean. [test-results.md:249](/home/dmytro/git/work/resumiser/docs/phases/P15/tests/test-results.md:249) · [operator response:204](/home/dmytro/git/work/resumiser/docs/phases/P15/review/code-review.md:204)

**info — Supervised first deployment.** At R-39, record ACR pull authorization, both serving revisions, certificate issuance, and the public route serving those revisions before accepting smoke. Those observations require Azure. [release-checklist.md:42](/home/dmytro/git/work/resumiser/docs/operations/release-checklist.md:42)

Verdict: FAIL

### Operator notes on delta 7

- Delta 6's registry, record, final-write and commit findings are confirmed fixed; the published record round-trips through `rollback.sh` in a fresh workspace. Five majors and three minors remain (three test-strength findings from the reviewer's own mutation runs, first-release prerequisites, secret output in a runbook command, registry-address limits). Nothing changed yet; the phase stays at `IN_REVIEW` for the owner (ADR-051 §C.6).

### Operator response to delta 7 (owner decision DD-P15-42) — not re-reviewed, review waived by the owner

1. **Tests passed three broken implementations:** the fake answers a distinct digest per repository; PL09 asserts each repository's own digest, scan before push and `deployApps=true`; PL04 and PL05 assert `deployApps=true` and never `false` on a release or rollback; PL06 asserts no push after a failed scan.
2. **Recovery test edited the record:** PL05 now rolls back with the pending record **exactly** as the job summary holds it (`GITHUB_STEP_SUMMARY` set in every test), checks its SHA and digests at deployment and no rebuild; the smoke-failure case asserts the record stays `pending` and no `deployed` summary exists.
3. **First-release prerequisites:** `atlasPrivateLinkServiceId` defaults to empty and the endpoint is created only once it is set; the e-mail domain is linked to Communication Services only when `deployApps` is true, so the bootstrap creates it unlinked until it is verified (`check_atlas_endpoint`, `check_email`; red then green). Runbook §10 gives the full order (infrastructure, Atlas and its endpoint, domain verification, secrets, first release); checklist R-30, R-33, R-34 follow it.
4. **Registry addresses:** DNS labels of at most 63 characters, names of at most 253, ports 1–65535 (PL07: 65536, 0, a 64-character label refused; 63 and 65535 accepted).
5. **Secret printed:** one `az keyvault secret set … --file … --output none` per secret, no pipes, files shredded after.
6. **(minor) issuer with a trailing newline:** compared inside `jq` (PL11 trailing-newline case).
7. **(minor) diagnostics before the deployment:** OIDC token, login, subscription and record publication (file and job summary) all stop with "the apps were not touched" (PL06: unwritable summary, failing `az`).
8. **(minor) `--images` without a commit:** refused with exit 2 (PL07).
- **info (supervised first deployment):** R-39 now lists the checks (ACR pull, serving revisions, certificate, route).

`test_release_policy.py` 16 OK, `test_azure_iac.py` 5 OK, `test_release_docs.py` OK, shellcheck clean, Bicep lint clean, deploy drill `DEPLOY DRILL PASS`.

**Review status:** the owner waived the independent review of these fixes (DD-P15-42, ADR-051 §C.6). The last reviewer verdict above remains `FAIL`, as written by the reviewer; the waiver is the owner's decision recorded in `decisions.md`, not a verdict.
