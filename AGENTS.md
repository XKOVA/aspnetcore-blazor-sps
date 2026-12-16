# Member Wallet Contributor Guide

Read the [README](README.md), [plan](docs/implementation-plan.md) and [status](docs/tracking.md). Keep this starter independently installable. Use .NET SDK 10.0.405. Restore the exact pinned versions using the README commands. Run `dotnet build tests --no-restore`, `dotnet run --project tests --no-build` and `npm test` after browser test setup.

- Keep domain rules in `src/Domain`, HTTP/session checks in `src/Infrastructure`, and the Blazor UI in `src/Components`. The browser bridge in `src/wwwroot` sends same-origin requests only.
- Preserve separate preview and sandbox entry points. No provider credentials, connection strings, local archives, test sessions or live captures belong in the repository. Preview data never grants live authority.
- Determine member authority on the server. Preserve origin, CSRF, exact issuer and subject, fresh action proof, reviewed terms, receipt ownership, decimal precision and idempotency. Never replay an uncertain payment. Confirm from authoritative state.
- Check keyboard, narrow-screen and error paths. Keep errors dismissible and inputs intact. Do not sign or submit anything through a tour.
- Keep actual compatibility evidence separate from listed plans. Do not publish from a working tree.

Read the [sandbox setup](docs/sandbox.md) before changing Entra, SQL Server or signing behavior. Use a dedicated disposable SQL Server database for storage checks. Keep the single-tenant issuer, nonce, PKCE and fresh policy checks intact. Separate signed synthetic fixture evidence from actual SSO.

Run `npm ci --ignore-scripts` and `npm run build` before the .NET build. Keep the TourKit guide preview-only. Only a chapter identifier goes from the Blazor view into the guide. Use in-memory storage and explicit user action at every handoff. Never include form values, recorder, analytics or automatic submissions. Run `npm test` for both isolated preview suites. Review the generated licenses when dependencies change.
