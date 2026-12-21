# Privacy notice

Game Library is local-first. It does not require an account with us, send analytics by default, or upload a library to our servers.

## Steam connection data

When the user requests a Steam sync, the app sends the user’s SteamID and personal Steam Web API key over HTTPS to Steam. The key is stored only in Windows Credential Manager. The local SQLite database stores Steam observations, normalized games/copies, sync status, exclusions, and user lifecycle corrections on the user’s device.

The app does not display a saved key, write it to logs, include it in backups or diagnostics, or share it with third parties. Steam data is stored only on the user’s local device, in the country or region where that device is located.

## DLC

The app asks Steam’s public store which DLC a game has and what each costs: in the background after each launch, one game at a time, again after 30 days, and when the user presses **Check for DLC** or **Check all for DLC**. It sends the game’s app ID and no key or SteamID. **Stop checking** ends a round. If the user has connected IGDB, the app also sends IGDB the DLC’s app IDs, with the user’s own Twitch credentials, to learn which are expansions. It also reads, on this computer only, Steam’s list of the DLC files installed for that game. What the user ticks as owned stays in the local database.

## Backups, diagnostics and crash reports

**Back up** writes a file where you choose. It holds your library and Steam ID, but no keys or covers. Before a restore, the library being replaced is kept in the data folder's `backups`.

A **diagnostic report** is built only when you ask, shown to you in full, and saved where you choose. It holds versions, counts, settings, states and the app's redacted log: no titles, account numbers, keys or paths. **Crash reports** are off unless you turn them on, and stay on this computer ([what they hold](docs/Crash%20Reports.md)). The app never sends either.

## Checking for a newer version

Only when you press **Check for a newer version**, the app asks GitHub for the latest release. The request carries the app's name and version and nothing about you or your library; GitHub sees your IP address, as any website does.

## Epic and GOG

Only when you press **Look for games**, the app reads two things on this computer: the Epic Games launcher's cached list of games, and from GOG Galaxy's database the GOG and Epic games you own, their titles, playtime and picture addresses. It reads no sign-in, password or token, and writes nothing to either launcher. You see the list before anything is added. After you have imported, the app reads the same files again while an Epic or GOG game in your library still has no cover.

## Cover art

Covers are downloaded and kept on this computer. Steam games' come from Steam. Epic and GOG games' come from the image addresses their launchers name, on `epicgames.com` and `gog.com`, so those services see your IP address and which pictures you ask for. If you have connected IGDB, the app sends IGDB the titles of games that still have no cover, with your own Twitch credentials, and downloads what it finds.

## First run

To say which launchers are installed, the app looks for whether Steam, Epic Games and GOG Galaxy are present. It reads nothing of theirs for this.

## User choices

The **Disconnect Steam** control can remove the saved key and, independently, delete Steam observations, copies, games, and everything about DLC. Removing either does not send a deletion request to Steam.

**Delete everything** removes the library, covers, logs, crash reports, the backups in the data folder and every saved key. Uninstalling removes the saved keys and keeps the library.

## Source-data notice

Steam data is provided as is and as available. It may be incomplete, delayed, unavailable, or inaccurate. Game Library is not affiliated with or endorsed by Valve or Steam.
