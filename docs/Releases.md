# Releases

## Installing

Run `aqvm.GameLibrary-win-Setup.exe` from the [releases page](https://github.com/aqvm/game-collection-collation-and-recommendation/releases). It installs for the signed-in Windows user, needs no administrator rights and no separate .NET install.

The installer is **not signed yet**, so Windows SmartScreen warns that the publisher is unknown: choose **More info**, then **Run anyway**. To check the download first, compare it with `SHA256SUMS.txt` from the same release:

```powershell
Get-FileHash .\aqvm.GameLibrary-win-Setup.exe -Algorithm SHA256
```

A matching checksum shows the file is the one published. It does not prove who published it; a signature would.

## Where things live, and uninstalling

| What | Where |
|---|---|
| The program | `%LOCALAPPDATA%\aqvm.GameLibrary` |
| Library, covers, logs, backups | `%LOCALAPPDATA%\GameLibrary` |
| Steam and IGDB keys | Windows Credential Manager |

Uninstalling from Windows Settings removes the program, its shortcuts and the saved keys. It keeps the library, so reinstalling finds it again. To remove everything, choose **Settings → Delete everything** in the app before uninstalling.

## Channels and updates

- **Stable** is the latest GitHub release. A pre-release on GitHub is a **preview**: the app does not offer it.
- Nothing updates by itself and nothing is checked at launch. **Settings → Check for a newer version** asks GitHub, and offers the release page if there is one. Installing the new Setup over the old keeps the library.
- A newer version upgrades the library format when first opened, after keeping a backup. Older versions refuse to open a newer format.
- Versions are `major.minor.patch`. A release that changes the library format raises at least the minor number.

## Making a release

1. Set `<Version>` in `src/GameLibrary.Desktop/GameLibrary.Desktop.csproj` and merge it to `main`.
2. Push a tag such as `v0.8.0`. The Release workflow tests, builds the installer and leaves a **draft** release.
3. Go through the checks below with the draft's installer, then publish it.

To build locally: `./scripts/Build-Installer.ps1`. Output goes to `artifacts/release`, with checksums and a list of dependencies. Once there is a certificate, pass `-SignParams`.

## Release checks

Automated: format, build with no warnings, all tests (migrations, backup and restore, diagnostic redaction, accessibility), and secret scanning in CI. Also run `dotnet list GameLibrary.slnx package --vulnerable --include-transitive`.

By a person, on a Windows user account or virtual machine that has never run the app:

- [ ] Install with the Setup file; the app opens on the welcome.
- [ ] Connect Steam or import games; background work says what it is doing.
- [ ] Back up, change something, restore; the change is gone and the app restarted by itself.
- [ ] Preview and save a diagnostic report, and read it.
- [ ] Delete everything; the app restarts empty and Credential Manager has no `GameLibrary.` entries.
- [ ] Uninstall; the program folder and shortcuts are gone.
- [ ] Walk through with Narrator and keyboard only, and with motion reduced.
- [ ] Scroll, shuffle and drag a large library and watch for stutter.
