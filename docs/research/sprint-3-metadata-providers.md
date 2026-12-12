# Sprint 3 — metadata provider evaluation (2026-12-12)

Sprint 3 gives every game values on the six recommendation scales, with sources and confidence. This note decides where that evidence may come from. It is the sprint's first item, and the rule from [Recommendations and Research](../Recommendations%20and%20Research.md) applies: terms are reviewed before any integration.

## What each scale needs

| Scale | Evidence | Needs a provider? |
|---|---|---|
| Familiar ↔ novel | How much a game's tags and genres overlap with the games you have played most | Tags only; the comparison is local |
| Thinking ↔ vibing | Tags such as Puzzle, Strategy, Turn-Based against Relaxing, Atmospheric, Casual | Tags |
| Short ↔ long session | Tags such as Roguelike, Arcade, Short against Open World, Grand Strategy, MMO | Tags |
| Relaxing ↔ intense | Tags such as Cozy, Relaxing against Difficult, Souls-like, Horror, Fast-Paced | Tags |
| Short completion ↔ long commitment | Typical time to finish | A time-to-beat source |
| Recently acquired ↔ long neglected | When the game arrived and when it was last played | No: already in the library |

Two scales are computed from data the app already holds. Three need good tags. One needs time-to-beat data. The best tags for mood and pace are the ones players apply on Steam, because there are many and they are voted on.

## Candidates

| Source | Gives | Access | Terms as found | Verdict |
|---|---|---|---|---|
| Steam store app details | Genres, categories (single-player, co-op…), release date, short description | No key; undocumented but long-stable endpoint; reported limit about 200 requests per 5 minutes | No published terms for this endpoint found; it is Valve's own public store data | **Use first** for Steam games, cached, slowly |
| Steam player tags | Voted tags with weights | Steam Web API `IStoreBrowseService/GetItems`; no key; many games per call | Steam Web API Terms of Use | **Use** (built) |
| SteamSpy | Tag votes per app | Open API, about 1 request per second | Third-party estimate service; terms not found | Fallback only if store pages fail |
| Wikidata | Genres, series, platforms, and IDs that link Steam, GOG and Epic entries | Open SPARQL endpoint; no key | Structured data is CC0 (to be confirmed on the licensing page before shipping) | **Use** for identity linking and genres on all platforms |
| IGDB (Twitch) | Genres, themes, game modes, perspectives, and time-to-beat data | Needs your own Twitch app ID and secret (Twitch account with 2FA); about 4 requests per second | Free for non-commercial use; commercial use needs a partnership and attribution | **Use if you supply credentials**; best source for non-Steam games and completion time |
| HowLongToBeat | Completion times | No official API; unofficial wrappers break when the site changes | Terms not confirmed; automated access likely unwelcome | **Do not use** |
| RAWG | Genres, tags | Key required; free tier needs a visible backlink wherever data is shown | Commercial terms disputed between sources | **Do not use**; IGDB covers the same ground with clearer terms |
| PCGamingWiki | Technical data (settings, fixes), some genres | Open MediaWiki/Cargo API | Content CC BY-NC-SA 3.0 | Not needed for the six scales; revisit for later features |

## Proposal

1. Build provider ports first, so every source is an adapter that can be removed without touching the scoring.
2. Steam store details and player tags for Steam games, slowly and cached, with the store's own rate limit respected.
3. Wikidata for cross-platform identity and genres.
4. IGDB, only when credentials are supplied, for non-Steam games and time to beat.
5. A tag-to-scale mapping, versioned like `BacklogPolicy`, so every value can show which tags produced it.
6. Without a time-to-beat source, completion length is estimated from tags and flagged as low confidence.

## Decisions (2026-12-12)

- **IGDB: yes.** The person will create a Twitch developer app. The client secret is stored in Windows Credential Manager, like the Steam key, and IGDB research runs only when credentials are present.
- **Steam store data and player tags: yes**, read slowly, cached, Steam games only.
- **No AI step.** Traits come only from the sources above and the person's own corrections. The research pipeline has no place for a model call.

## Built (2026-12-12)

- **Steam (`SteamStoreMetadata`).** Player tags and their vote weights come from Steam's public Web API (`IStoreBrowseService/GetItems`, names from `IStoreService/GetTagList`), not from store pages. No key is needed or sent. One call covers up to 50 games. Vote weights become strengths relative to each game's most-voted tag.
- **Wikidata (`WikidataMetadata`).** One SPARQL query finds up to 50 games by Steam app ID (P1733) and returns their English genre labels. Only digit-only IDs reach the query text.
- Both pass on "slow down" replies (HTTP 429 or 503, with any `Retry-After`) as `SourceBusyException`, for the research queue to honour.
- Both were checked live against Portal 2, Stardew Valley and Dark Souls III. Those three games' real tags are now calibration tests for `TraitPolicy`.

## Terms confirmed

- **Steam Web API Terms of Use** (July 2010): at most 100,000 calls a day; Steam data may be shown to end users for their personal use; the app must not suggest that Valve endorses it. These calls fall under the terms the person already accepted for their key.
- **Wikidata licensing:** structured data is CC0 (public domain), and no attribution is required. Query service limits: 60 seconds of processing per client per minute, 5 parallel queries per IP, and "429" replies with `Retry-After` must be honoured.
- **IGDB and the Twitch Developer Services Agreement** (last modified 4 December 2024; read 12 December 2026): IGDB is free for non-commercial use. Keys must be kept secret and may not be shared. Rate limits must not be exceeded or worked around; IGDB allows 4 requests a second and 8 open at once. Displays of the data need a clear path to the source and appropriate attribution, so every IGDB reason names IGDB and each game links to its IGDB page. Twitch data must be deleted on termination or on request, so disconnecting IGDB deletes everything it told the app. Evidence from each source is kept separately and attributed, never blended into a single unattributed list.

## IGDB as built

- Login is Twitch's client-credentials flow. The secret travels only in the form body over HTTPS; the token is held in memory and renewed before it expires, or once after a 401.
- Games are matched by Steam app ID through `external_games`, keeping only links whose `external_game_source` (or the older `category`) is 1, Steam's identifier. This value is taken from IGDB's enum documentation, and the first real run matched nearly every Steam game with it.
- Each batch of 50 games costs three requests (links, games, times to beat), spaced at least 350 ms apart.
- Genres count fully, themes at 0.8, perspectives and modes at 0.5, and at most 12 keywords at 0.4. The "normally" time (falling back to "hastily") becomes the main-story time to beat, which settles the Commitment scale.
- Games owned only outside Steam are not yet matched; matching by title needs care to avoid confident mistakes.

## Still to confirm
- The Wikimedia User-Agent policy. The app sends a generic `GameLibrary/0.2 (+local desktop app)` and no personal contact details.
