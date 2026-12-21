# Crash reports

Off unless you tick **Settings → Keep a report on this computer if Game Library closes unexpectedly**.

## What a report holds

- the app version, the time, the Windows version and the .NET version;
- for the failure and each underlying cause: the exception's type name and the names of the methods it passed through.

## What it never holds

Exception messages, game titles, account numbers, keys, file paths, or anything from your library. Messages are left out because they can quote any of these.

## Where it goes

A text file in `%LOCALAPPDATA%\GameLibrary\crashes`. The newest five are kept. **Nothing is sent.** The next launch tells you a report was written. To share one, use **Settings → Preview a diagnostic report**, which includes it, save the file and attach it to an issue yourself.

**Delete everything** removes the reports. A failure too early or too severe for .NET to report, such as running out of memory, may leave none.
