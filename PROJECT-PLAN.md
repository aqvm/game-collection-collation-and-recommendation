# Game Library Project Plan

> [!abstract] Mission
> Build a joyful, local-first desktop application that unifies a person's game ownership, reveals surprising truths about their library, and recommends exactly one game worth playing tonight.

## Start here

- [[docs/Product Vision|Product vision and principles]]
- [[docs/Architecture|Architecture and technology decisions]]
- [[docs/Data Model|Domain and data model]]
- [[docs/Integrations|Platform integration strategy]]
- [[docs/Manual Import|Manual ownership import schema]]
- [[docs/Recommendations and Research|Recommendations and metadata research]]
- [[docs/Experience and Visualizations|Experience, statistics, and visualizations]]
- [[docs/Security and Privacy|Security and privacy]]
- [[docs/Engineering Handbook|Engineering and documentation practices]]
- [[docs/Risks and Decisions|Risks, open questions, and decision log]]
- [[docs/Sprints|Incremental sprint roadmap]]

## Current status

| Area | Status | Next decision or result |
|---|---|---|
| Product discovery | Complete for initial planning | Validate assumptions with working software |
| Repository | Sprints 0–8 merged to `main`; Epic and GOG import on `sprint-9-epic` | Try the import on a real library, and [the installer](docs/Releases.md#release-checks) |
| Distribution | Unsigned per-user installer, backup and restore, local diagnostics | A code-signing certificate, and a fresh-machine check |
| UI stack | Avalonia 12, code-only (ADR-006), with headless UI tests and screenshots | Screen-reader pass and real-window frame time |
| First connector | Steam import, offline cache, and fixture tests implemented; used on a real library | DLC ownership is unproven (Sprint 6 gate) |
| Epic and GOG | No account connection; [local import](docs/research/sprint-9-epic-gog-feasibility.md) built | Check the list against what each launcher shows |
| Manual ownership and identity | JSON import with preview, manual entry, reversible merge/split/keep-separate, relationships, explained backlog | See the [rewrite assessment](docs/research/sprint-2-rewrite.md) |
| Recommendation system | Researched traits, personal tag meanings and an explained one-game pick on Tonight | Credited play does not change scores yet |

## Product outcomes

1. A user can see a trustworthy unified library without surrendering credentials or library data to a hosted service.
2. Duplicate ownership and cross-platform wishlist flags are visible on canonical game records.
3. Excluded games remain recoverable but influence nothing else.
4. The application recommends one game at a time and explains the evidence, slider fit, and learned preferences behind it.
5. Background synchronization and research never block startup and always report meaningful progress.
6. The home screen repeatedly creates moments of discovery through accurate, second-order library insights.

## Near-term definition of usable

The first usable deliverable imports a real Steam library into a local database, normalizes it, supports search and browsing, displays a canonical game detail page, and permits durable user corrections. It does not need Epic, GOG, an installer, or a sophisticated recommendation engine yet.

## Non-goals

- A storefront, purchasing flow, or competing launcher.
- Launching games directly; platform deep links may be offered later.
- Storefront/browser purchase interception.
- Multi-user or household profiles.
- Mandatory cloud accounts, cloud storage, or paid metadata services.
- Perfect automated identity matching without review or correction.

## Working rules

- Each sprint must leave the application working and demonstrably more useful.
- Sprint boundaries express coherent increments, not fixed calendar commitments.
- External integrations are adapters around a stable core and may degrade independently.
- User edits outrank inferred metadata; observed platform facts remain traceable.
- Completed work and superseded decisions are marked, not silently erased. Git retains fine-grained history; these notes retain decision-relevant history.
- Implementation chats should read this index plus only the notes linked by their assigned sprint.
