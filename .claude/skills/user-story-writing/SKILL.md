---
name: user-story-writing
description: How to write epics, INVEST user stories and Gherkin acceptance criteria for the AIAnimalFind lost & found pets platform, including domain glossary and mandatory negative/authorization scenarios.
---

# User story writing

## Domain glossary (use these words consistently)
- **Listing** — a post of type `Lost` or `Found`. Status: `Draft → Active → Matched → Closed` (or `Removed` by moderator).
- **Owner** — user who lost a pet. **Finder** — user who found/saw a pet. **Reporter** — author of any listing.
- **Sighting** — Found listing where the animal was only seen, not taken.
- **Match candidate** — AI-proposed Lost↔Found pair with a **score** 0–1. **Confirmed match** — confirmed by owner.
- **Species** (dog, cat, bird, other), **breed**, **colour/markings**, **size**, **chip number**, **collar**.
- **Last-seen location / found location** — point + radius; public location is fuzzed.
- Roles: `Visitor` (anonymous), `User`, `Moderator`, `Admin`.

## Story format
`As a <role> I want <capability> so that <benefit>.` — one user goal per story, INVEST, size S/M/L.
Split by: workflow step, role, data variation, happy vs. edge, CRUD op, platform (admin vs public).

## Acceptance criteria rules
- Gherkin. Concrete data (`Given a Lost listing for a "cat" last seen 2 km away`), no vague words ("fast", "easy").
- Each story: ≥1 happy path, ≥1 validation/edge, ≥1 **authorization** (who must be denied), and empty state if UI.
- State numbers: limits (max photos, sizes, lengths), time windows, radius, pagination.
- Observable outcomes only (UI, API response, notification, audit entry) — not implementation.

## Always consider for this product
- Privacy: exact address & phone never public; reveal on consent; GDPR delete/export.
- Abuse: spam listings, fake finders (scams asking for reward), offensive photos → moderation & reporting.
- Emotion & urgency: mobile-first, minimal required fields, quick posting, clear next steps.
- AI transparency: show why something is a match (similarity, distance, days), allow "not my pet" feedback.
- Audit for moderator/admin actions.

## Example
```gherkin
Scenario: Moderator removes an offensive listing
  Given an Active Found listing "L-17" reported 3 times
  And I am signed in as a Moderator
  When I remove "L-17" with reason "Offensive content"
  Then "L-17" is no longer visible in public search
  And the reporter receives a notification with the reason
  And an audit entry records moderator, time, reason

Scenario: Regular user cannot access moderation
  Given I am signed in as a User
  When I open "/admin/listings"
  Then I see "Access denied" and no listing data is returned
```
