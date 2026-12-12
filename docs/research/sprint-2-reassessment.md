# Sprint 2 reassessment — 2026-09-08

The working tree contains a functioning desktop implementation substantially beyond the old planning-only project summary. Sprint 0 foundations and fixture-backed Steam import are present. Most Sprint 2 workflows exist; the checked roadmap previously overstated acceptance. Preserve the current opt-in backlog behavior until its conflict with the original all-active-games default is resolved.

## Changes from this review

- Manual imports now report null records, missing required fields, invalid enums, and direct-store validation failures before writing. Preview and commit use the same trimmed product identity. Lifecycle names in the schema match the application.
- Merge requests reject missing or already-merged identities. Split requires multiple copies, changes only the canonical identity, and retains platform facts, lifecycle state, and exclusion. The desktop dialog now lets the user choose the copy.
- Achievement completion requires a matched unlocked/total pair on the same copy. Empty normalized titles do not produce identity matches.
- Artwork downloads have an entry limit of the smaller of 8 MiB and total cache capacity, unique temporary files, cleanup on failure/cancellation, and validated cache keys. Concurrent downloads through the shared cache instance cannot collide on temporary filenames.
- Backlog order saves transactionally, validates current membership, and preserves calculated rank and manual priority. Dragging can reach the last position. Adding unplayed games preserves other curated entries.
- Schema migration 7 adds durable manual-copy notes. Notes appear in library/backlog details and follow the copy through identity changes.

## Validation

Run the repository CI commands in README and `.github/workflows/ci.yml`. Regression coverage includes malformed imports, rollback after a platform-fact conflict, stale merges, exclusion-preserving splits, note persistence, cross-copy achievement evidence, bounded/concurrent artwork downloads, and atomic backlog ordering.

Final local results: `dotnet format --verify-no-changes --no-restore` passed; Release solution build passed with zero warnings/errors; all 29 tests passed (18 added regression cases, 11 existing tests). `git diff --check` passed. Desktop interaction and live Steam acceptance were not run.

NuGet restore and Uno SDK signature verification require network access in this environment. Tests use synthetic records and temporary databases; they do not contact a personal Steam account or modify the user's library.

## Remaining work, in order

1. Run the Sprint 2 desktop demo with a disposable library: manual import preview, copy selection/split, merge, relationships, backlog drag and keyboard position entry, exclusion/recovery, and reopen. Confirm keyboard/focus, reduced motion, and large-library responsiveness. A compiler pass does not demonstrate these journeys.
2. Resolve backlog policy: the implementation defaults entries to Removed and offers explicit restoration; the original plan says every active game starts in the backlog. The current calculated score is only `100000 - summed copy playtime`, not the broader intent/neglect/confidence design.
3. Extend identity acceptance to relationship remapping and user intent when merging existing curated records. Current split preserves exclusion/state but is not a complete reversal of every pre-merge override. Relationship removal and an inspectable identity audit UI remain absent.
4. Lifecycle automation still needs durable override provenance and conservative handling of stale/unknown activity. User state edits are stored, but there is no audit/override layer preventing subsequent explicit auto-assignment from replacing an editable state.
5. Evaluate metadata providers before integration, then implement Sprint 3 provenance, trait assessments, research queue/resource limits, correction history, and readiness reporting. Sprint 4 scoring depends on that evidence; it is not implemented.
6. Validate Steam with a live authorized account. Non-Steam connection cards currently store configuration only; launcher discovery and ownership connectors are future work. Continue later roadmap items only after their feasibility gates.

The prior Sprint 1 reassessment is historical and should not be read as the current implementation status.
