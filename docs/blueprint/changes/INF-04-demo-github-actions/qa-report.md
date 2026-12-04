# INF-04 Acceptance

Walked on 2026-12-04: the Terraform toolchain, mocked `terraform test`, the policy checks over the mocked apply, the
scripts with stub `az`, `gh`, `terraform`, `docker` and `curl` (TSV and JSON answers as the real CLI prints them),
`read_inputs` with real Terraform and the backend block in place, actionlint and shellcheck. **Nothing reached Azure,
Entra, Atlas or GitHub**; the bootstrap and the first workflow run are the owner's. External review: R1 FAIL (four
major, one minor), D1 FAIL (one major), D2 PASS (`code-review.md`).

| ID | Pri | Result | Evidence |
|---|---|---|---|
| AC-INF4-01 remote state | Must | PASS | TD-00 (active partial backend, `use_azuread_auth` only), TD-07 (`backend.hcl`, `terraform.tfvars.json` ignored), TD-24 (`-backend-config=backend.hcl`; without it the preflight names `bootstrap.sh`). |
| AC-INF4-02 workflow | Must | PASS | TD-22 (dispatch only, `command`/`confirm`, environment `demo`, three permissions, concurrency, SHA pins, one run step, inputs not expanded into a command, secrets only as `env`, the inputs JSON a secret, actionlint clean); TD-23 (outside Actions, missing inputs, unknown command, `down` without or with a wrong prefix all refuse; contact details masked first). |
| AC-INF4-03 OIDC sign-in | Must | PASS | TD-24: in Actions `az login --federated-token` before `init` and `ARM_USE_OIDC=true` for Terraform, in `up.sh` and `down.sh`; no login on a workstation; a missing ID, token or failed login stops the preflight; no token printed; `test.sh` signs in again right before the audit-log query. |
| AC-INF4-04 bootstrap | Must | PASS | TD-25: environment reconciled to the branch `main` first (wildcard, extra branch and tag `main` removed); state storage without public or shared-key access, versioning, container by Entra auth; federated credential for `environment:demo`; Owner and blob roles scoped right; Graph permission and consent; variables IDs only; the inputs and keys as secrets via stdin; owners of the SMTP application, also for one that already exists; `backend.hcl`; a second run creates nothing; no secret or e-mail on a command line or in the output. TD-26: inputs read with real Terraform before any state exists. |
| AC-INF4-05 records | Must | PASS | TD-15: README "GitHub Actions" (bootstrap, Run workflow, Owner and its limits, Manage Actions access, the Atlas access list, environment `demo`) and the remote state section; `entra_owner_ids` in Inputs. ADR-058 Amendment 3, the register row, `CLAUDE.md`. |
| AC-INF4-06 earlier tests | Must | PASS | INF-01 suite 27 tests OK; `terraform test` 30/30; release and static workflow policies OK. |
| AC-INF4-07 live | Should | **BLOCKED** | The owner: `scripts/demo/bootstrap.sh DmitriyVetrov/resume-builder`, then Actions → demo → Run workflow → `up`. |

Not verifiable offline: whether GitHub's OIDC token reaches Azure with the federated credential as configured, whether
the student tenant lets the owner grant admin consent, whether the Atlas organisation requires an API access list,
and the GHCR package link on the first push from the workflow.
