# Risks and Decisions

## Risk register

| Risk | Likelihood / impact | Mitigation and trigger |
|---|---|---|
| Epic/GOG lack durable consumer-library APIs | High / Critical | Feasibility gates; capability model; local/manual fallback; never capture passwords |
| Provider terms prohibit desired collection/caching | Medium / Critical | Terms review before connector/provider implementation; record allowed use and attribution |
| Canonical identity merges wrong games | High / High | Platform IDs, confidence, review queue, immutable observations, reversible merge/split history |
| Metadata research is costly, slow, or low quality | High / High | Tiered providers, low-priority budgets, provenance, confidence, overrides, incremental queue |
| Recommendation feels arbitrary | Medium / High | Deterministic baseline, complete score explanation, golden scenarios, feedback semantics |
| Background work harms responsiveness | Medium / High | Fast cached shell, bounded scheduler, cancellation, instrumentation, measured budgets |
| Cross-platform UI/packaging friction | Low / High | Avalonia renders identically through Skia; isolated OS adapters; Windows first; only claim platforms covered by CI/release tests |
| “UI juice” harms accessibility or performance | Medium / Medium | Reduced motion/sound controls, interruptible animation, semantic UI, frame-time checks |
| Documentation becomes token-heavy/stale | Medium / Medium | Hub-and-spoke notes, sprint-scoped reading, link checks, compact decisions, milestone pruning |
| External services change without notice | High / Medium | Contract fixtures, capability health, graceful degradation, connector versioning |

## Decision log

### ADR-001 — Modular local-first desktop application

- **Status:** Accepted
- **Decision:** Use a modular monolith with local SQLite persistence and OS vault secrets. No hosted backend is required.
- **Reason:** Privacy, offline utility, simpler operations, and a single-person product model.
- **Consequences:** Backup/sync is deferred; device compromise remains within the OS-account threat boundary.

### ADR-002 — C#/.NET core

- **Status:** Proposed
- **Decision:** Use current .NET LTS and C# unless the first implementation sprint reveals a blocking constraint.
- **Reason:** Existing experience, maintainability, performance, tooling, testing, and platform APIs.
- **Consequences:** Cross-platform desktop UI requires a third-party framework.

### ADR-003 — Uno Platform with C# Markup

- **Status:** Superseded by ADR-006 (2026-12-11)
- **Decision:** Use Uno code-defined UI without XAML. Keep UI replaceable through project boundaries.
- **Reason:** Meets C#, cross-platform, non-Electron, and no-XML preferences.
- **Revisit if:** Desktop accessibility, library virtualization, charting, startup/package size, Windows integration, Linux/macOS viability, or testing is materially inadequate.
- **Fallback:** Avalonia code-only; accepting its documentation ecosystem rather than adopting XAML by default.

**Validation evidence (2026-07-11):** Uno 6.5.36 compiles against .NET 10 desktop. A C#-only shell renders a 2,500-item local `ListView`, keyboard-focusable search, and activity panel. The domain/application/infrastructure projects have no Uno dependency. No exit criterion was triggered; no competing production prototype was created.

### ADR-006 — Avalonia code-only desktop UI

- **Status:** Accepted (2026-12-11)
- **Decision:** Replace Uno with Avalonia 12, UI written in C# without XAML, using ADR-003's own fallback.
- **Reason:** Avalonia is desktop-first: its controls, layout, styling and input model were designed for the desktop and render the same on Windows, macOS and Linux through Skia. Its headless platform runs the real UI in tests and renders screenshots, so journeys such as merge, reorder and undo are verified automatically rather than by hand. Code-only UI is fully supported. A thin markup layer gives typed, compiled bindings, and design tokens give one source of truth for colour, spacing, type and motion.
- **Consequences:** Most Avalonia examples are XAML, so code-only patterns are documented in `Markup/`. Compiled binding expressions cannot contain comparisons or casts; converters are used instead. Uno's broader targets (WebAssembly, mobile) are given up, and they were never goals.
- **Evidence:** 21 headless UI tests cover every page and journey. Screenshots of each page are reviewed with each change.

### ADR-007 — Every active game starts in the backlog

- **Status:** Accepted (2026-12-11)
- **Decision:** The backlog is derived, not stored: every game that is not excluded or removed is a member, ranked by `BacklogPolicy`. Only the person's choices (pin position, removal time) are stored.
- **Reason:** Matches the product intent. A derived order cannot drift out of date, and every point of the score is explained.
- **Consequences:** The legacy opt-in backlog order is not carried over by the migration. Legacy lifecycle states are kept but marked as inferred, so the person can confirm them.

### ADR-004 — Permissive open-source license

- **Status:** Proposed
- **Decision:** Use Apache License 2.0.
- **Reason:** Permissive reuse like MIT, plus an explicit patent grant and clearer contribution protections. This is helpful for a connector-heavy public project. MIT remains acceptable if extreme brevity is preferred.
- **Consequence:** Others may distribute proprietary derivatives; copyleft guarantees are not a stated goal.

### ADR-005 — Explainable recommendation baseline

- **Status:** Accepted
- **Decision:** Begin with deterministic weighted scoring and explicit gates, not opaque machine learning.
- **Reason:** Debuggability, user trust, sparse initial feedback, and explainable slider response.

### ADR-008 — Velopack installer, local-only support

- **Status:** Accepted (2026-12-20)
- **Decision:** Package with Velopack as a per-user installer, unsigned for now. Publish through GitHub releases. Check for updates only when asked, and only open the release page. Keep crash reports and diagnostics on the computer.
- **Reason:** No server, no cost, and nothing leaves the computer without the person doing it. Velopack builds from the repository with no separately installed tools.
- **Consequences:** Windows warns about an unknown publisher until releases are signed. Updating means running a newer Setup.

### ADR-009 — Epic and GOG by local import

- **Decision:** No account connection for either store. Read named files and columns of the launchers, only when asked, and add only games the person has seen and the library lacks.
- **Reason:** No official library API was found, and borrowing a launcher's client ID or session breaks the connection policy.
- **Consequences:** The formats are undocumented and can change. The list is only as fresh as the launcher left it and may include games the person does not own.

## Open decisions

- [x] ~~Confirm Uno after the first real screen and architecture checks.~~ Replaced by Avalonia (ADR-006).
- [x] Select SQLite library, migration mechanism, and OS vault abstraction: Microsoft.Data.Sqlite, numbered in-code migrations with a backup before upgrade, `ISecretVault` over Windows Credential Manager.
- [ ] Complete Steam authentication/data capability decision.
- [x] Complete Epic and GOG feasibility reports ([result](research/sprint-9-epic-gog-feasibility.md)).
- [ ] Select metadata sources after license/coverage evaluation.
- [x] Define exact manual-import JSON schema and compatibility policy ([Manual Import](Manual%20Import.md), schema version 1).
- [x] Define recommendation slider scales and calibration examples ([scoring v1](Recommendations%20and%20Research.md#slider-semantics-and-scoring-v1)).
- [x] Define opt-in crash reporting: no provider; reports stay local ([contract](Crash%20Reports.md)).
- [ ] Buy or enroll in code signing.
- [ ] Confirm Apache-2.0 before first public source release.

## Superseded ideas

- ~~Run an A/B implementation across UI frameworks.~~ Rejected as excessive; use one provisional framework with objective exit criteria.
- ~~Require all three initial connectors for the first usable build.~~ Replaced by a Steam vertical slice followed by connector feasibility/increments.

