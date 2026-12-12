# Manual ownership import

Game Library accepts schema version 1 JSON for games that a connected platform cannot report. The canonical schema is [`manual-import.schema.json`](manual-import.schema.json).

In the app, open **Connections → Import from JSON**, choose a file or paste its contents, and select **Preview**. For a single game, use **Connections → Add a game**. A test sandbox imports a file named `seed.json` placed in its folder once, into an empty library.

Every import is validated and previewed before any database change. If any record fails validation, no record is committed. Platform/product pairs must be unique inside the file. Missing product IDs are supported for one-off manual ownership and are assigned a local identifier.

```json
{
  "version": 1,
  "games": [{
    "title": "Example Game",
    "platform": "DRM-free",
    "productId": null,
    "ownership": "Owned",
    "playtimeMinutes": 90,
    "playtimeProvenance": "User supplied",
    "state": "Playing",
    "excluded": false,
    "note": "Imported from a personal inventory"
  }]
}
```

Imported entries are user-provided facts, not replacement observations from a platform. Identity merges, splits, relationships, lifecycle changes, and backlog choices remain reviewable, reversible user decisions.

Use the lifecycle names `Unknown`, `Unplayed`, `Playing`, `Paused`, `Done`, `Abandoned`, `Endless`, or `Playtest`. Numeric enum values are rejected. Each game requires `title`, `platform`, `ownership`, `state`, and `excluded`; optional playtime requires nonempty provenance when supplied.

Notes are stored with the platform copy, displayed in game details, and retained through merge/split review. On a later import, omit `note` (or use `null`) to retain it, supply a string to replace it, or use an empty string to clear it. Records without a product ID create a new copy on every import; retain a stable platform/product ID for repeatable updates.
