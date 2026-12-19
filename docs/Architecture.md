# Architecture

## Stack

| Concern | Choice | Reason |
|---|---|---|
| Language/runtime | .NET 10 and C#, central package management, `.slnx` | Familiar, readable, efficient, mature async/networking/testing ecosystem |
| Desktop UI | Avalonia 12, code-only (no XAML), Fluent dark theme | Desktop-first, renders identically on every OS through Skia, mature headless testing; see ADR-006 |
| View models | CommunityToolkit.Mvvm source generators | Observable properties and commands without boilerplate |
| Persistence | SQLite through Microsoft.Data.Sqlite behind store ports | Local, portable, transactional, inspectable; numbered migrations with automatic backup |
| Secrets | Windows Credential Manager behind `ISecretVault`; in-memory vault for sandboxes | Raw secrets never reach SQLite, configuration or logs |
| Background work | `ActivityCenter`: named, cancellable activities with progress and outcome | Low operational complexity; every job explains itself |
| Diagnostics | Structured local log with allow-listed fields | No titles, keys or personal data in logs |
| Tests | xUnit v3; Avalonia.Headless with Skia for real UI tests and screenshots | Behaviour-first; the UI is exercised, not mocked |

> [!decision] ADR-006 — Avalonia code-only replaces Uno
> The desktop UI is Avalonia with UI defined in C#: a small markup layer (`Markup/Ui.cs`, `Markup/View.cs`) gives typed, compiled bindings and a fluent style without XAML. Domain, Application, Infrastructure and Integrations projects have no UI dependency. See [Risks and Decisions](Risks%20and%20Decisions.md#adr-006--avalonia-code-only-desktop-ui) for the reasons.

## Why not the familiar .NET alternatives?

- WPF, WinForms, and WinUI 3 are Windows-only.
- .NET MAUI officially targets Windows and macOS desktop but not Linux.
- MAUI Blazor and Tauri use webviews; a web UI/backend split is unnecessary here.
- Uno Platform was the first choice (ADR-003). It worked, but its desktop target layered a WinUI-shaped API over Skia, its code-only UI was a secondary path to XAML, and the project had no practical way to test its UI. Avalonia offers the same reach with a desktop-first API and first-class headless testing.
- Crystal lacks a comparably mature cross-platform desktop, packaging, secure-storage, and testing ecosystem for this project.

## Logical architecture

```mermaid
flowchart LR
    UI["Desktop UI"] --> APP["Application use cases"]
    APP --> DOMAIN["Domain model and policies"]
    APP --> JOBS["Background job coordinator"]
    APP --> PORTS["Ports/interfaces"]
    PORTS --> DB["SQLite persistence"]
    PORTS --> VAULT["OS credential vault"]
    PORTS --> CONNECT["Platform connectors"]
    PORTS --> RESEARCH["Metadata providers"]
    CONNECT --> STEAM["Steam"]
    CONNECT --> EPIC["Epic"]
    CONNECT --> GOG["GOG"]
```

Dependencies point inward. The domain layer knows nothing about UI frameworks, SQLite, HTTP, or launcher files.

## Solution boundaries

- `GameLibrary.Domain`: games, copies, lifecycle with provenance, backlog curation, identity decisions and relationships, plus pure policies (lifecycle suggestions, backlog score, preferred copy, identity matching). No I/O.
- `GameLibrary.Application`: use-case services (library, curation, identity, import, Steam, artwork, activity) and the ports they need. `LibraryState` holds one immutable `LibraryView` snapshot and raises a change event after each write.
- `GameLibrary.Infrastructure`: SQLite store and migrations (including the legacy path), credential vaults, artwork cache, redacted logging, profiles.
- `GameLibrary.Integrations.Steam`: the Steam Web API client, behind `ISteamClient`.
- `GameLibrary.Desktop`: the composition root (`Composition/AppServices.cs`), design tokens, sound and theme (`Design/`), the markup layer (`Markup/`), the shell (navigation, undo, notification history, dialogs, activity bar) and one folder per feature page.
- `tests/GameLibrary.Tests`: domain, persistence, import, identity and Steam tests against temporary databases and fixtures.
- `tests/GameLibrary.Desktop.Tests`: headless UI tests and screenshots over a synthetic library.

Later sprints extend these seams rather than replacing them. Metadata research adds an Application service with its own ports and an Integrations project per provider. Recommendations add a Domain policy beside `BacklogPolicy` that reads the same `LibraryView`. Insights add a read-only feature page.

Start with a modular monolith. Do not introduce services, a local HTTP server, message brokers, or plugin loading until a demonstrated need exists.

## Responsiveness budgets

- Render the application shell from cached local data; network is never on the startup critical path.
- Begin optional jobs only after the initial window is interactive.
- Bound CPU, network concurrency, disk writes, and image processing.
- Jobs are cancellable, resumable, idempotent, and checkpointed.
- UI collections virtualize large libraries and load artwork asynchronously.
- Establish measured budgets during the first vertical slice rather than asserting fictional millisecond targets.

## Background job states

`Queued → Running → Paused/Retrying → Completed` or `Failed/Cancelled`.

Every job reports a human-readable action, item counts when knowable, last progress time, retry reason, and safe next action. A spinner alone is never adequate status.

## Distribution direction

Validate Windows first. Later release engineering should produce signed, self-contained installers and automatic update metadata for supported platforms. Packaging is delayed until the product has a stable vertical slice, but filesystem paths and OS services must be abstracted from the beginning.

## Primary references

- [Avalonia documentation](https://docs.avaloniaui.net/)
- [Avalonia headless testing](https://docs.avaloniaui.net/docs/concepts/headless/)
- [Avalonia code-only UI](https://docs.avaloniaui.net/docs/fundamentals/coded-ui)
- [.NET MAUI supported platforms](https://learn.microsoft.com/en-us/dotnet/maui/supported-platforms)
- [Tauri architecture and system webviews](https://v2.tauri.app/concept/architecture/)
