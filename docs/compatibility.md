# Compatibility and Test Scope

Tested source revision `ab42f44d9f52f60f6eef6df543c15e749351bd44` uses .NET SDK 10.0.405, .NET 10.0.16, Microsoft.Data.SqlClient 8.0.0 and `XKOVA.SDK` and `XKOVA.Browser` `0.1.0-alpha.1`. This release restores both from nuget.org. The committed lock files record the content hashes of the tested packages.

| Check | Result | Scope |
| --- | ---: | --- |
| Application tests | 80 per OS | Windows 11 ARM64 and macOS. Synthetic inputs. |
| SQL Server 2025 Developer 17.0.5075.4 | 13 additional | Real database on emulated Linux x64. Checks cover session isolation, encrypted persistence, callback serialization, recovery and expiry. |
| Chromium preview | 3 | Playwright 1.65.2 with synthetic data. |
| [Entra Local](https://github.com/cmaneu/entra-local/tree/51d41c7e25352e7e11a38e66642effb4687a6ed7) | 5 | Provider client only. Login, fresh authentication, changed subject refusal, PKCE and refusal when required authentication methods are missing. |

The preview covers wallet creation, funding, payment review, fresh authorization, separate signing and receipt display. Tests also reject changed terms and guard uncertain outcomes.

## Reproduce the Database Checks

Use a disposable database named `wallet_tests` on an isolated x64 SQL Server. Provide a database-scoped login with permission to create the test schema, read and write records, and acquire application locks. Set `WALLET_TEST_SQLSERVER` through a process-scoped secret provider to a Microsoft.Data.SqlClient connection string with verified encryption. Never use a shared database. [The tests](../tests/SqlServer.cs) apply migrations and change data.

After building the test project, run `dotnet run --project tests --no-build` from the starter root. Expect 119 checks with the database configured and 97 without it. Remove the test variable and dispose of the dedicated database after use.

## Outstanding Verification

The [SQL Server container support matrix](https://learn.microsoft.com/en-us/sql/linux/quickstart-install-connect-docker) excludes emulation. The Windows tests ran without a database. Hosted Windows CI with LocalDB and public NuGet restore remain pending.

The emulator tests cannot validate Microsoft Entra tenant policies or establish an XKOVA session. Use the [sandbox guide](sandbox.md) with a dedicated directory to verify member binding, wallet readiness, funding, payment signing and final settlement. No live or production compatibility is claimed.

## Preview Guide

The guide adds three Chromium cases to the original preview suite. The tests use a fresh process and synthetic sessions at 375 and 1320 pixels. TourKit React 0.2.0 is bundled locally. See [the dependency notices](dependencies.md) and [guide instructions](../README.md#guided-preview).

## Webhook Checks

The optional webhook path adds 17 local delivery cases and nine SQL Server assertions to the baseline counts above. Use the database variable from this guide for the combined suite. [Webhook verification](webhooks.md) uses synthetic deliveries. Live endpoint acceptance remains open.
