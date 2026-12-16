# Member Wallet and SPS Implementation Plan

Build a sandbox-only ASP.NET Core and Blazor example for developers adding a wallet and a direct payment to an existing member portal. Use synthetic state in preview. Use Microsoft Entra ID OIDC identity, XKOVA-hosted authorization, sandbox assets and encrypted SQL Server persistence in sandbox mode. Never expose a tenant key or member session to a browser.

| ID | Deliverable | Exit criteria |
| --- | --- | --- |
| SPS-01 | Independent application | Exact NuGet references, reproducible clean build, preview isolated from network and credentials. |
| SPS-02 | Preview | Complete sign-in, wallet, funding, recipient, quote, review, authorization, signing and receipt with synthetic state. Reject stale actions and handle pending, failed and unknown outcomes. |
| SPS-03 | Sandbox member identity | Verified issuer, subject, PKCE, nonce, origin and session binding. Encrypt durable sessions and transactions. Prove refresh, recovery, concurrent callbacks and logout. |
| SPS-04 | Sandbox money movement | Verify network, asset precision and wallet ownership, chain readiness, idempotency and review. Separate fresh proof, hosted signing, receipt and settlement. Prove safe reconciliation for ambiguous operations and lifecycle events. |
| SPS-05 | Developer acceptance | Standalone preview and sandbox setup guides, provider recipes, Console grants, license notices, build, local tests, SQL Server, browser, accessibility, public-source checks and minimal CI. |
| SPS-06 | Compatibility | Retain exact runtime and package versions and tested sandbox results. Confirm funding and payment, provider coverage and receipt reconciliation before claiming support. |

Production deployment, identity linking by email, wallet key export and automatic retries of transfers are out of scope.
