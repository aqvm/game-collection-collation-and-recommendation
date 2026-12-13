# Game Library

A local-first desktop app that gathers every game you own into one trustworthy library and recommends **one game to play tonight, with an explanation**. Everything lives on your computer: a SQLite file for the library, and Windows Credential Manager for the Steam key.

What works today (Sprint 5 in progress):

- **Tonight:** set your mood with any of six sliders, or none, and reveal one game to play, with the reasons. Turn it down to reveal another, or correct how the app thinks a game plays.
- **Library:** browse, search, filter or shuffle every game in a responsive cover grid, with the mouse or the arrow keys. Select several at once with Ctrl or Shift for bulk changes. Open a game's details to see its copies, playtime, achievements and status, and why one copy is preferred.
- **Backlog:** every active game starts here, ranked by a score whose every point is explained. Pin games to put them first in your own order, drag or Alt+↑/↓ to reorder, and remove or restore without losing anything.
- **Duplicates:** the app suggests copies that look like the same game. You decide whether to merge, keep them separate, or relate them as an edition or remaster. Every decision can be undone.
- **Connections:** import your full Steam library with your own Web API key. Add games from any other platform by hand, or import them in bulk from JSON with a preview before anything is written.
- **Calm by design:** startup never contacts Steam. Background work shows what it is doing and can be cancelled. Every change can be undone (Ctrl+Z). Motion follows your Windows setting or your own choice.
- **How it plays:** background research from Steam, Wikidata and, with your own credentials, IGDB places each game on six scales. You can see the sources and correct any of them.
- **Tags:** see what each tag means on those scales and change it for every game at once, with a preview of which games would move.

Library insights, more platforms and an installer belong to later sprints (see [Sprints](docs/Sprints.md)).

## Run

```powershell
dotnet run --project src/GameLibrary.Desktop -c Release
```

To connect Steam, follow the [Steam API key guide](docs/Steam%20API%20Key%20Guide.md). For other platforms, see the [manual import format](docs/Manual%20Import.md).

To explore without touching your own library, open a disposable sandbox seeded with test games. A sandbox keeps the key in memory only and never goes online:

```powershell
./scripts/Start-UiTest.ps1
```

## Verify

```powershell
dotnet format GameLibrary.slnx --verify-no-changes
dotnet build GameLibrary.slnx -c Release
dotnet test GameLibrary.slnx -c Release
```

The desktop tests drive the real UI headlessly and save screenshots of every page to `tests/GameLibrary.Desktop.Tests/bin/<configuration>/net10.0/screenshots` (or to the folder set in `GAMELIBRARY_SCREENSHOTS`). They use invented games only.

## Learn more

- [Project plan](PROJECT-PLAN.md) and [product vision](docs/Product%20Vision.md)
- [Architecture](docs/Architecture.md) and [data model](docs/Data%20Model.md)
- [Sprint 2 rewrite assessment](docs/research/sprint-2-rewrite.md)
