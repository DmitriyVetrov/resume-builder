# INF-03 Decisions

## Owner decision

| ID | Decision |
|---|---|
| O-1 | 2026-12-04. The owner created the subscription **Job Hunt** (Azure for Students, no card) for Resumiser and the other job-hunt projects, and agreed to move the demo stand to a region that subscription allows, as recommended. This changes the "Region" row of the demo profile in `docs/operations/terraform-demo-stand-task.md` for the demo only. The owner also agreed that if ACS e-mail is not available on the student offer, the stand switches to `email_mode = "smtp"` (already supported, no change here). |

## Operator decisions (`DELEGATED-DEFAULT`)

| ID | Question and options | Decision and reason | Source |
|---|---|---|---|
| DD-INF3-01 | Which region? Options: the five the student policy allows (`switzerlandnorth`, `polandcentral`, `swedencentral`, `belgiumcentral`, `italynorth`). | **`swedencentral`.** Switzerland is outside the EU/EEA (ADR-012 requires EU/EEA storage). Of the EU ones, Sweden Central is a long-established region with Container Apps on the Consumption workload profile, Key Vault, Storage, Log Analytics and budgets; Belgium Central is new. Latency to the Atlas cluster in `EUROPE_WEST` (Netherlands) is acceptable for a demo. | `az policy assignment show -n sys.regionrestriction`, 2026-12-04; ADR-012 |
| DD-INF3-02 | Allowed set: only `swedencentral`, all four EU regions of the policy, or `swedencentral` plus `germanywestcentral`? | **`swedencentral` and `germanywestcentral`.** The validation stays a short allow-list that the tests check exactly. Germany West Central stays for a subscription without the student policy (the original owner profile). Poland Central and Italy North are left out until someone needs them, rather than accepted untested. | INF-01 DD-INF-03 (narrow inputs) |
| DD-INF3-03 | The budget and ACS may not be available on Azure for Students (the portal shows "Current cost: Not available"). Change them now? | **No.** It cannot be checked offline, and the owner chose to switch to SMTP only if ACS fails. The README's troubleshooting already covers ACS on a free subscription. If the budget fails at the owner's first `up`, that is a follow-up change with the observed error. | owner O-1 |
