# INF-03 Acceptance

Walked on 2026-12-04, as for INF-02: the Terraform toolchain, mocked `terraform test`, the policy checks over the
mocked apply, and the region policy read from the owner's subscription (`az policy assignment show -n
sys.regionrestriction`, subscription Job Hunt). **No stand was created.** External review R1: PASS (`code-review.md`).

| ID | Pri | Result | Evidence |
|---|---|---|---|
| AC-INF3-01 inputs | Must | PASS | `inputs.tftest.hcl`: `location_default` (resource group in `swedencentral`), `location_germany` accepted, `location_switzerland` and `location_other` rejected by `var.location`; TD-21 checks the default and the exact allowed set. |
| AC-INF3-02 resources in the region | Must | PASS | TD-02 `check_location` and `check_vault` with `swedencentral`; TD-03: the mutation to `westeurope` is still caught. |
| AC-INF3-03 records | Must | PASS | TD-21: the README `location` row names `swedencentral`, `germanywestcentral` and Azure for Students; "All in Germany West Central" is gone. ADR-058 Amendment 2 and the register row are updated. |
| AC-INF3-04 earlier tests | Must | PASS | INF-01 suite 22 tests OK; `terraform test` 29/29. |
| AC-INF3-05 live `up` on Job Hunt | Should | **BLOCKED** | The owner's first `scripts/demo/up.sh`. Not verifiable offline: whether the student offer allows the budget and ACS e-mail (DD-INF3-03). |
