# Member Wallet and SPS Payments

Follow a direct payment from Alice to Bob using an ASP.NET Core and Blazor application. The default **synthetic preview** works offline after dependency setup. A separate [sandbox entry](docs/sandbox.md) uses Microsoft Entra ID, SQL Server and the XKOVA sandbox. Live compatibility remains unverified.

## Run the Preview

Use .NET SDK 10.0.405. The projects pin `XKOVA.SDK` and `XKOVA.Browser` at exactly `0.1.0-alpha.1` and restore them from nuget.org.

Use Node.js 22.23.4 and npm to build the local preview guide before the .NET build.

```sh
npm ci --ignore-scripts
npm run build
dotnet restore tests --locked-mode --source https://api.nuget.org/v3/index.json
dotnet run --project src --no-restore
```

Open [the local wallet](https://localhost:7443). The server generates a temporary self-signed certificate for loopback and leaves the system trust store unchanged. Set `WALLET_PORT` to select another port. Keep this example on your development machine.

1. Choose **Sign In as Alice**, then **Create Wallet**.
2. Choose **Request Funding**, then **Check Status** to credit 10 simulated dUSDC.
3. Save a payment review for Bob. Check the amount and fee. **Simulate Authorization** and **Simulate Signing** are separate steps.
4. Check status again and open the receipt. **Switch to Bob** to see the recipient's balance. Try failed or unknown outcomes to see the funds reservation and reconciliation rules.

The **Unknown** scenario holds the funds until the same saved payment resolves. Each browser session has its own in-memory ledger. Refreshing keeps the session while the server runs. The ledger expires in 30 minutes or on restart. Sign-out hides the member's activity. Switching is a preview-only feature.

## Test

After restore, run the following commands. The browser tests use Node.js, npm and a fresh Chromium context. They start a second local listener on port 17443. Set `E2E_PORT` if needed.

```sh
dotnet build tests --no-restore
dotnet run --project tests --no-build
npx playwright install chromium
npm test
```

### SQL Server Checks

Use a disposable SQL Server database named `wallet_tests` with permission to create tables and indexes. Set `WALLET_TEST_SQLSERVER` to its Microsoft.Data.SqlClient connection string in the test process only. Use an isolated x64 server and a verified encrypted connection. Run `dotnet run --project tests --no-build` again and verify the expiry purge check appears. The tests apply [migration 001](src/Migrations/001_records.sql) and delete expired records. Never point this setting at a shared application database. With the variable unset only the in-process checks run.

The [record store](src/Infrastructure/RecordStore.cs) encrypts each record with AES-GCM and authenticates the storage namespace and opaque reference. SQL Server session-owned application locks serialize callbacks. An awaited checkpoint commits before any subsequent network call. The lock connection has pooling and transparent reconnect disabled. [Member stores](src/Infrastructure/MemberStores.cs) separate login, session, ceremony and intent records.

## Code Map

- [Microsoft Entra verification](src/Infrastructure/Provider.cs) and [member callbacks](src/Infrastructure/MemberLogin.cs) check identity before binding a session.
- [Asset catalog and chain checks](src/Infrastructure/SandboxAssets.cs), [payment intents](src/Infrastructure/SandboxPayments.cs) and [signing](src/Infrastructure/PaymentSigning.cs) keep financial authority server-side.
- [Sandbox endpoints](src/Infrastructure/SandboxEndpoints.cs) connect the [Blazor application](src/Components/Sandbox.razor) to the SDK. Status refresh reads the exact resource. Optional [signed deliveries](docs/webhooks.md) trigger an independent observer read.

- [Member workspace](src/Components/Wallet.razor) renders the next action from the last server response.
- [Wallet models](src/Domain/Wallet.cs) convert exact decimal amounts to and from integer base units.
- [Preview ledger](src/Domain/PreviewWallet.cs) models review expiry, fresh authorization, held funds and settlement. The reference generator comes from XKOVA.Browser.
- [Preview endpoints](src/Infrastructure/PreviewEndpoints.cs) bind the browser to an opaque cookie with XKOVA.SDK member helpers and enforce origin and CSRF validation.
- [Implementation plan](docs/implementation-plan.md) and [status](docs/tracking.md) distinguish preview coverage from sandbox qualification.

Licensed under [Apache-2.0](LICENSE).

After restoring, run `node scripts/check.mjs` to review source hygiene and the dependency inventory. See [dependencies and reporting](docs/dependencies.md). The Windows CI definition targets the published packages and remains unverified until those versions are on NuGet.

## Guided Preview

Choose **Start Guided Tour** to begin at the current task. Use **Next** and **Back** to read the explanation. **Try This Step** moves focus to the real control. You enter the values, switch roles and perform each action. **Pause Tour** keeps the current task available. **Resume Tour** and **End Tour** leave your records intact. The guide runs only in synthetic preview and forgets its position on reload. Reopening it uses the saved application state.

The Blazor component publishes a chapter name. [Chapter text and targets](guide/chapters.js) stay separate from application commands. Run `npm run build` after editing the guide and before rebuilding the application. The second browser suite starts a fresh preview server on `E2E_TOUR_PORT`, which defaults to the ordinary test port plus 100. Keep both loopback ports free.

See [tested versions and limits](docs/compatibility.md) for the current Windows, SQL Server and identity results.
