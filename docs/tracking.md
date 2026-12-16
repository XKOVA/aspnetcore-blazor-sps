# Implementation Status

[Acceptance criteria](implementation-plan.md)

| ID | Owner | Status | Evidence or next check |
| --- | --- | --- | --- |
| SPS-01 | Maintainers | In progress | Independent locked project builds. Initial preview clean export passed. Recheck with final candidate. |
| SPS-02 | Maintainers | Local checks passed | Desktop and narrow preview payment, keyboard receipt, accessibility and origin refusal tested. |
| SPS-03 | Maintainers | In progress | Signed Microsoft Entra ID fixtures passed. Microsoft.Data.SqlClient 8.0.0 builds. Local SQL Server and emulated identity checks passed. Live directory validation is pending. |
| SPS-04 | Maintainers | In progress | Synthetic tests cover changed payment terms, chain readiness and unknown outcomes. Live funding and payment checks pending. |
| SPS-05 | Maintainers | In progress | Clean candidate installation passed. Public NuGet restore and hosted CI are pending. |
| SPS-06 | Maintainers | Pending | No live compatibility claims. |

See [compatibility evidence](compatibility.md) for the tested revision and outstanding checks.

The preview guide is available from the header. The local Chromium suite passed three guide cases on a separate preview server, including both viewport sizes, keyboard navigation, current-work recovery, missing controls and focus inside the receipt. Navigation leaves application actions to the user. See [the tour tests](../tests/browser/guide.spec.mjs). This evidence covers synthetic preview only.

The [optional webhook handler](webhooks.md) verifies signed raw bytes and records encrypted deliveries. Synthetic checks cover malformed deliveries and delayed acknowledgement. Qualify resource reads with a real sandbox observer key before enabling this feature for a live test.
