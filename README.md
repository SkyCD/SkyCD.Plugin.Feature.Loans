# Loans for SkyCD

Loans tracks borrowers and catalog lending history, adds loan indicators and search fields, and imports and exports vCard contacts. Install **Loans** from the SkyCD Marketplace. The host migrates existing bundled Loans data during discovery.

## Build and test

Use the .NET 10 SDK. Clone the SkyCD host at `main` into `.host/SkyCD`, or set `SkyCDHostRoot` to an existing checkout. Restore with `dotnet restore --locked-mode`, then run `dotnet test --configuration Release --no-restore`.

See [LICENSE](LICENSE) and [NOTICE](NOTICE).
