---
id: INFRA-NNN
title: <title>
feature: FEAT-XXX | none
env: dev
scope: resourceGroup | subscription
target: <subscription / resource group>
status: awaiting_option_choice   # awaiting_option_choice | options_chosen | awaiting_approval | approved | rejected | applied | failed | rolled_back
monthly_cost_usd:
projected_monthly_total_usd:
credit_remaining_usd:
credit_months_left:
options_chosen_by:
options_chosen_at:
plan_hash: <sha256 of what-if output>
approved_by:
approved_at:
---
# INFRA-NNN — <title>

## Why

## Options (cheapest first) — chosen by human at Gate A
| Resource | Option | SKU / tier | $/month | Limits / trade-offs | Recommended | Chosen |
|---|---|---|---|---|---|---|

**Reused existing resources:** …
## Changes
| Action (Create/Modify/Delete/Replace) | Resource type | Name | SKU / size | Notes |
|---|---|---|---|---|

**Destructive actions / data-loss risk:** none | …

## What-if summary
```
<trimmed what-if output>
```
## Cost estimate (monthly, USD)
| Resource | SKU | Usage assumption | $/month |
|---|---|---|
| **This change** | | | |
| **Projected subscription total** | | | |
| **Credit left ≈ months** | | | |

**How to keep it cheap when idle:** (stop / scale to zero / delete steps)

## Security
Public exposure, identities & role assignments, secrets, network.

## Commands to run (APPLY)
```bash
```
## Rollback plan
## Apply log
