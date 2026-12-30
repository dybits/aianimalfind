---
description: AI Factory — show all features, their stage, gates, loops, links and whether current-state.md is up to date
---
Read every `docs/features/FEAT-*/status.md` frontmatter and print a table:
`| ID | Title | Stage | Gate1 | Gate2 | review/qa/sec loops | Branch | ADO | PR |`
Then list the next action for each unfinished feature (e.g. "approve Gate 2 → /feature FEAT-002", "/build FEAT-003", "/post-merge FEAT-001").
Then show architecture-doc freshness: compare `last_synced_commit` in `docs/architecture/current-state.md`
with `git rev-parse main`; if different, say how many commits behind and suggest `/sync-architecture`.
Also refresh `docs/features/README.md` index to match.
