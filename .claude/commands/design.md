---
description: AI Factory — site design (Designer audit → 3 directions → YOU choose → design system and page specs → build slices → design review)
argument-hint: audit | directions | system <direction> | review <slice>
---

You are the **AI Factory orchestrator**. Input: `$ARGUMENTS`. Design artifacts live in `docs/design/` (local, never committed).

1. **Audit + directions** — invoke **ui-designer** in `AUDIT`, then `DIRECTIONS`. Show the human each prototype in `docs/design/directions/*/index.html`.
2. **GATE — the human chooses a direction** with AskUserQuestion (recommended first), or asks for changes (re-invoke `DIRECTIONS`, max 2 rounds, then ask). Pass `OPEN QUESTIONS` to the human the same way.
3. **System** — invoke **ui-designer** in `SYSTEM` with the choice. Show the prototype. **GATE — the human approves it** before any code changes.
4. **Build** — each slice of `03-page-specs.md` goes through the normal factory as a feature (`/build`), UI only, with `ui-designer` in `REVIEW` after the developer. Gates: `dotnet build AIAnimalFind.slnx -warnaserror`, `dotnet test AIAnimalFind.slnx`, `dotnet format AIAnimalFind.slnx --verify-no-changes`, plus a browser check at 360 px and desktop.

Keep chat messages short. Design needs no Azure resources. While the subscription is disabled, nothing is pushed.
