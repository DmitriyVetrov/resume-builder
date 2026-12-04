# INF-03 — Demo stand region for the student subscription

- Status: **merged** into `main` (2026-12-04). Review R1 PASS. Acceptance PASS for every Must (`qa-report.md`); AC-INF3-05, the live run, is the owner's first `up`.
- Branch: `feat/demo-region-swedencentral` from `main` (`b055513`). Review range: `main...HEAD`.
- Decision: owner decision O-1 of 2026-12-04 ([decisions.md](decisions.md)), recorded as
  [ADR-058](../../decisions/ADR-058-terraform-demo-stand.md) Amendment 2.
- Follows INF-01 and INF-02 (merged). Not a phase; same step order and records as INF-02, in proportion. Production
  (`infrastructure/azure/`, `scripts/release/`), ADR-012 for production and the application code are unchanged.

## Goal

The demo stand can be applied to the owner's subscription **Job Hunt** (offer Azure for Students, created 2026-12-04).
That offer carries the Microsoft-assigned policy `sys.regionrestriction` ("Allowed resource deployment regions"),
which allows only `switzerlandnorth`, `polandcentral`, `swedencentral`, `belgiumcentral` and `italynorth`
(read with `az policy assignment show -n sys.regionrestriction` on 2026-12-04). The module accepts only
`germanywestcentral` (INF-01, owner's demo profile), so every Azure resource would be denied at apply.

## Change

- `location` defaults to `swedencentral` and accepts exactly `swedencentral` and `germanywestcentral`.
  Sweden Central is in the EU, so ADR-012's EU storage holds; Germany West Central stays for a subscription without
  the student policy. Every other region is rejected at plan time, including `switzerlandnorth`, which the student
  policy allows but which is outside the EU/EEA.
- Atlas is unchanged (`EUROPE_WEST` or `EUROPE_NORTH`, DD-INF-03); ACS keeps data location `Europe`.
- The README, ADR-058 Amendment 2, the decision register row and `CLAUDE.md` follow.

## Acceptance criteria

| ID | Pri | Criterion |
|---|---|---|
| AC-INF3-01 | Must | `location` defaults to `swedencentral`; `germanywestcentral` is accepted; `switzerlandnorth` and `westeurope` are rejected by the variable's validation. |
| AC-INF3-02 | Must | With the defaults, every Azure resource of the mocked apply is in `swedencentral` (`check_location`, `check_vault`), and the mutation to another region is still caught. |
| AC-INF3-03 | Must | The README's `location` row names the default, Germany West Central and the Azure for Students policy, and no longer says "All in Germany West Central". ADR-058 Amendment 2 and the register row state the change. |
| AC-INF3-04 | Must | Every INF-01/INF-02 test still passes, as amended for the region. |
| AC-INF3-05 | Should | The owner's first `up` against Job Hunt passes. **Owner's run**, not here (the stand is created in the subscription). |

## Tests (red first)

| Where | Old rule | New rule |
|---|---|---|
| `check_location`, `check_vault` (`tests/infrastructure/test_terraform_demo.py`) | every resource in `germanywestcentral` | every resource in `swedencentral` (`DEMO_LOCATION`) |
| TD-21 (new) | — | `location`'s default and allowed set; the four `inputs` runs pass; the README row |
| `inputs.tftest.hcl` | `location_other` (westeurope) fails | plus `location_default` (asserts `swedencentral`), `location_germany` (accepted), `location_switzerland` (rejected) |
| TD-08 | example values may be `germanywestcentral` | also `swedencentral` |

## Allowed paths

`infrastructure/terraform/**`, `tests/infrastructure/test_terraform_demo.py`,
`docs/blueprint/changes/INF-03-demo-region-student-subscription/**`, ADR-058 (an amendment), one row of
`docs/blueprint/DECISION-REGISTER.md`, the "Current repository state" paragraph of `CLAUDE.md`.
