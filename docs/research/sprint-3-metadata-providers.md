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
| Steam player tags (store pages) | Voted tags, most voted first | No documented API; read from the store page or through SteamSpy | Unclear; reading a public store page for personal use is the same data the person sees | **Use**, via the store page, at a polite rate, for Steam games only |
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

## Still to confirm

- The exact current wording of the Steam, IGDB and Wikidata terms, to be read directly and recorded here before each adapter ships. The findings above come partly from secondary sources.
