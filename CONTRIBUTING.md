# Contributing

Use a focused non-`main` branch. Before committing, fast-forward from `origin/main`, then run `dotnet format GameLibrary.slnx --verify-no-changes`, `dotnet build GameLibrary.slnx -c Release`, and `.\test.ps1`.

Do not add credentials, Steam API responses, account IDs, or diagnostic exports to the repository. Connector changes require sanitized fixtures and a capability report.
