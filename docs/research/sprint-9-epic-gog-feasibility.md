# Epic and GOG feasibility (2026-12-20)

**Recommendation:** no account connection for either store. Import from files the launchers already keep on this computer: opt-in, read-only, previewed, and correctable. Manual entry and JSON import stay as the fallback. One import feature covers both stores, so Sprints 9 and 10 can become one.

## What the stores offer

| Question | Epic | GOG |
|---|---|---|
| Official way for another app to list a library | None found. Epic staff said in January 2025 there is [no API for library details](https://forums.unrealengine.com/t/how-to-retrieve-game-library-details-and-purchase-dates-via-epic-games-api/2245578) | None found. The [SDK ticket](https://docs.gog.com/sdk-encrypted-tickets/) confirms one game's licence to its developer |
| How other tools do it | Legendary and Playnite [use the launcher's own client ID](https://raw.githubusercontent.com/derrod/legendary/master/legendary/api/egs.py) and private services | Heroic [uses Galaxy's client ID and secret](https://raw.githubusercontent.com/Heroic-Games-Launcher/heroic-gogdl/main/gogdl/auth.py); Playnite uses a web session |
| Terms | The [Terms of Service](https://cdn1.epicgames.com/eulatracking-download/epicgames_tos/en/v2/r6/11807f59e3a9791c73e10754aa377d94.pdf) bar bots and reverse engineering. No clause found about reading local files | A [third party's excerpts](https://github.com/zarcsis/OpenSacred/issues/2598) of the March 2026 agreement bar automation and non-public server areas. Not read at source |
| Official data export | A download exists; whether it lists games is unverified | On request by email; current contents unverified |
| Wishlist | No responsible route found | Not found locally (not verified) |

Borrowing a launcher's credentials or session is ruled out: it is what the [connection policy](../Integrations.md#connection-policy) forbids.

## What is on the development computer

Only names of tables and fields, counts, and one title comparison were read. No credentials.

**GOG Galaxy** (`%ProgramData%\GOG.com\Galaxy\storage\galaxy-2.0.db`, SQLite, schema 41):

| Platform in Galaxy | Releases | DLC | With playtime |
|---|---|---|---|
| GOG | 176 | 7 | 2 |
| Epic | 194 | 2 | 19 |
| Steam | 460 | 2 | 350 |
| Added by hand | 98 | 0 | 0 |

All are marked owned and have a title. Galaxy's Epic connection is now **disconnected**, so its Epic list is old.

**Epic's new launcher** (`%LOCALAPPDATA%\com.epicgames.eglv2`):

- `cache\prod\catalog-cache.json` (last written 2026-12-14): 585 entries, of which 511 are base games. Fields include title, ID, namespace, categories, `mainGameItem` and `entitlementType`. No playtime or achievements.
- 184 of Galaxy's 192 Epic base games appear in it. That suggests it is the whole library, **but does not prove it**: a [community report](https://github.com/stephenstirling/porta/pull/17) says the older launcher's cache could list unowned items.
- `installations.jsonl`: installed games only.
- The old `%ProgramData%\Epic\EpicGamesLauncher` folder **does not exist**. Sprint 8's launcher detection looked only there and missed this launcher; it now checks both.

## Proposed capability

| Capability | Epic | GOG |
|---|---|---|
| Owned games | From the catalog cache, as candidates the person confirms | From Galaxy |
| Installed games | Yes | Yes |
| DLC | Entries with `mainGameItem` | Galaxy's DLC flag |
| Playtime, last played | Only through Galaxy, if connected there | From Galaxy |
| Achievements, wishlist | Not supported | Not in this increment |

## Risks and controls

| Risk | Control |
|---|---|
| Undocumented files change (Epic's launcher was just rebuilt; GOG announced a redesigned client) | Check the shape first and refuse clearly; keep what was imported |
| Credentials sit beside the data | Read only named files and columns. Never the Epic `auth` folder, Galaxy's `ProductAuthorizations` table or `ProductSettings.password` |
| Cached list includes unowned or expired items | Preview every import and let the person untick |
| Stale data | Show each file's date |
| Galaxy is writing while we read | Open read-only; its write-ahead log makes this possible, but it is untested while Galaxy runs |
| Personal data in the repository | Test fixtures are built from invented games |

Reading a person's own files on their own computer is not addressed by the terms found. That is a judgement, not legal advice.

## Built

The reader, run on this computer, counted 512 Epic and 164 GOG games. 189 of Galaxy's 191 Epic games matched the launcher's by ID. Only new games are added: unticked ones are offered again next time, and playtime of games already imported is not refreshed. Galaxy's hand-added entries are not read.

## Cover art (added 2026-12-21)

Both launchers name artwork: Epic in `keyImages` (`DieselGameBox`), Galaxy in its `originalImages` piece. Only HTTPS addresses at the stores' own hosts are used. On a copy of the development computer's library this covered 602 of 611 games that had none.

## Not verified

- Whether the Epic catalog cache matches the library shown in the launcher.
- GOG's current agreement at source (its help site refused the fetch).
- A machine with only Epic's older launcher: its layout is known from other projects, not seen here.
