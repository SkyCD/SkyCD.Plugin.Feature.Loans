# Loans for SkyCD

Loans tracks borrowers and catalog lending history, adds loan indicators and search fields, and imports and exports vCard contacts. Install **Loans** from the SkyCD Marketplace. Loans stores history on catalog items and keeps shared contacts in app-wide plugin storage. Save in a catalog format that preserves object properties to take the history to another machine. Use the same catalog password to unlock borrower names and notes there. Loans also imports lending data from supported catalog formats.

## Build and test

Use the .NET 10 SDK. Clone the SkyCD host at `main` into `.host/SkyCD`, or set `SkyCDHostRoot` to an existing checkout. Restore with `dotnet restore --locked-mode`, then run `dotnet test --configuration Release --no-restore`.

See [LICENSE](LICENSE) and [NOTICE](NOTICE).
