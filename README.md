# Game Library

A local-first desktop app that gathers every game you own into one trustworthy library and recommends **one game to play tonight, with an explanation**. Everything lives on your computer: a SQLite file for the library, and Windows Credential Manager for the Steam key.

To install, see [releases](docs/Releases.md). For help, see [support](SUPPORT.md). What the app keeps and sends is in the [privacy notice](PRIVACY.md).

What works today:

- **Yours to keep:** back up and restore the library, delete everything, and save a diagnostic report that names no games.
- **Charts:** genres by count and by hours, games by status and platform, and how well each game is understood, each with a table.
- **Home:** one thing worth knowing about your collection each time you open the app, with what was counted and the games behind it.
- **Tonight:** set your mood with any of six sliders, or none, and reveal one game to play, with the reasons. Turn it down to reveal another, or correct how the app thinks a game plays.
- **Library:** browse, search, filter or shuffle every game in a responsive cover grid, with the mouse or the arrow keys. Select several at once with Ctrl or Shift for bulk changes. Open a game's details to see its copies, playtime, achievements and status, and why one copy is preferred.
- **Backlog:** every active game starts here, ranked by a score whose every point is explained. Pin games to put them first in your own order, drag or Alt+↑/↓ to reorder, and remove or restore without losing anything.
- **Duplicates:** the app suggests copies that look like the same game. You decide whether to merge, keep them separate, or relate them as an edition or remaster. Every decision can be undone.
- **Connections:** import your full Steam library with your own Web API key. Bring in Epic and GOG games from what their launchers keep on this computer, after seeing the list. Covers come from Steam, the Epic and GOG launchers' own art, or IGDB by title if you connected it. Add games from any other platform by hand, or import them in bulk from JSON with a preview before anything is written.
- **Calm by design:** startup never contacts Steam. Background work shows what it is doing and can be cancelled. Every change can be undone (Ctrl+Z). Motion follows your Windows setting or your own choice.
- **How it plays:** background research from Steam, Wikidata and, with your own credentials, IGDB places each game on six scales. You can see the sources and correct any of them.
- **DLC:** check a game to see which DLC it has, tick what you own, and see about what the missing gameplay DLC would cost at full price. Games missing some are flagged on their covers, can be filtered to, and are mentioned on Tonight.
- **Tags:** see what each tag means on those scales and change it for every game at once, with a preview of which games would move.

More platforms belong to later sprints (see [Sprints](docs/Sprints.md)).

## Juice

Press **Ctrl+7** to open Settings. Choose **Reduced** for still cards, **Standard** for light feedback, **Unrestrained** for a bigger performance, or **Deranged** for spinning covers, rainbow trails and a deck that practically explodes. Reduce motion overrides all four levels. Follow Windows respects the system animation setting at startup.

New profiles start on **Standard** with **sound on** at 28%. Saved settings take precedence. Mute the effects or adjust their volume independently of Windows. All sounds are synthesized locally.

Each sidebar destination has its own sound. Selecting a cover plays a short pick and a chime when it lands in the details pane. **Settings → Hover music** offers 36 short arrangements, including Beethoven’s Ode to Joy and the central theme from Holst’s Jupiter. Moving between controls plays the notes at your own tempo.

**Randomize hover music on startup** is on by default. The app draws once per launch. Pick a different tune at any time, or turn off randomization to return to your last manual pick. **Off** silences just the hover notes and stays silent across launches, even with randomization on.

Drag a slider quickly to stretch its handle and hit an end to squeeze out droplets. Pinned rows swing as you carry them and click as they change slots. Sending a game to Purgatory opens a fiery rift. Restore the game or undo the change to see it return.

Open the bell beside **Recent activity** in the top bar to review the last 50 notifications from this session. Opening marks them read. You can undo eligible changes, dismiss individual entries or clear the list. **Ctrl+Z** still works after clearing notifications.

Try shuffling in quick succession, spinning the cards with a fast scroll, right-clicking a game or clicking the medal after finishing a game. On Tonight, lower Intensity for an aurora or raise it for fireworks. Moving between Thinking and Vibing turns sharp facets into long trails of light.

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
.\test.ps1
```

The desktop tests drive the real UI headlessly and save screenshots of every page to `tests/GameLibrary.Desktop.Tests/bin/<configuration>/net10.0/screenshots` (or to the folder set in `GAMELIBRARY_SCREENSHOTS`). They use invented games only.

## Learn more

- [Project plan](PROJECT-PLAN.md) and [product vision](docs/Product%20Vision.md)
- [Architecture](docs/Architecture.md) and [data model](docs/Data%20Model.md)
- [Sprint 2 rewrite assessment](docs/research/sprint-2-rewrite.md)
