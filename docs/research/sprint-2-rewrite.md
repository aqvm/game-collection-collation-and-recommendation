# Sprint 2 rewrite — 2026-12-11

The application was rewritten from the domain up to the UI, within Sprint 2's scope and shaped for the sprints after it. The work before the rewrite is preserved on `backup/sprint-2-before-rewrite` (commit `5bf5628`).

## Why rewrite

The earlier assessment found working pieces but no passed desktop demo, an opt-in backlog at odds with the intent, a playtime-only score, lifecycle edits with no override layer, and identity changes that could not be fully reversed. Fixing these one by one would have kept the same structure that made them hard. The vision is the test: one trustworthy library first, then one game tonight, explained. Every model choice below serves that.

## What changed

- **Domain.** Lifecycle carries provenance, so the app suggests and never overrides what the person decided. The backlog is derived (ADR-007): every active game is a member, ranked by an explained score, and only pins and removals are stored. Identity decisions (merge, split, keep separate) are recorded and undone exactly; merged games stay as tombstones. Platform copies that disappear from Steam are marked missing, never deleted.
- **Persistence.** Schema version 8, with one tested upgrade path from every legacy version and a backup before migration. Each write refreshes one immutable `LibraryView`, which every page reads.
- **UI.** Avalonia, code-only (ADR-006). The design system lives in `Design/`: tokens, icons, motion that follows the Windows animation setting, and the theme. Pages: Library (cover grid, multi-select, detail pane), Backlog (hero, pins, drag and keyboard reorder, explained scores), Duplicates (candidates and decision history), Connections (Steam, manual entry, JSON import with preview), Settings. Every change can be undone from a toast or with Ctrl+Z. Background work appears in the activity bar with progress, outcome and Cancel.
- **Safety.** Startup never contacts Steam. The Steam key is stored only after the profile resolves, lives in Windows Credential Manager, and never appears in logs. A sandbox (`GAMELIBRARY_SANDBOX`) uses an in-memory vault, never goes online, and refuses any path overlapping the personal library.

## Verification

- 71 backend tests and 21 headless UI tests pass. The UI tests drive the real window: navigation, keyboard, selection, bulk actions, search and filters, purgatory, undo, reduced motion, dialogs, backlog ordering, merge, keep separate, relate, manual add, import preview, a rejected key, and connect-and-sync. Screenshots of every page are produced on each run and were reviewed.
- Release build with warnings as errors, and `dotnet format --verify-no-changes`, pass.
- The sandbox script was run: it seeds 7 games and opens the app.
- A bug found by the tests was fixed: moving a pinned game used a 0-based position where the UI passed a 1-based one, so "Move up" from second place did nothing.

## What was not verified

- A live Steam sync with a real account. The connector is exercised against a fake Steam client and fixtures only.
- The first launch against your own library. It will migrate the legacy database (version 6) to version 8, after taking a backup. The old backlog order is not carried over, and old lifecycle states become suggestions to confirm.
- Screen-reader use, and responsiveness on a library much larger than the 456 games known today.

## Next

Sprint 2 closes after the live Steam demo. Sprint 3 (metadata research) adds a research service and provider integrations behind new ports. Sprint 4 adds a recommendation policy beside `BacklogPolicy`, reading the same `LibraryView`.
