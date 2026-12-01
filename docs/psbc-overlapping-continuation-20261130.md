# PSBC overlapping navigation continuation

## Evidence

The user confirmed the preceding Key-switch input fix works. This report instead
shows HTTP 412 followed by ConnectionAborted during authentication.

The November 30 local session 6 log records:

- 18:32:34: navigation 2 selects a certificate.
- 18:32:37: the native prompt broker reports Success / Completed.
- 18:32:38: navigation 2 returns 412; automatic navigation 4 begins.
- 18:32:49.735: automatic navigation 7 starts on the same PSBC origin.
- 18:32:49.780: superseded navigation 4 reports ConnectionAborted; the host
  incorrectly ends the entire authentication attempt.
- 18:32:50.884: navigation 7 completes successfully with HTTP 200.

The control's single-active-session tracker discarded navigation 7's start.
Independently, the host accepted only one continuation navigation after 412.
No account identifiers, certificate contents or PIN values are needed to
reproduce the ordering.

## Change

- The host explicitly authorizes replacement only for a validated PSBC
  continuation, after certificate selection and a qualifying initial 412.
- The control can replace that session only before its terminal event and with
  no outstanding certificate-request deferrals. Each replacement needs fresh
  host approval; other browser sessions retain their existing serialization.
- The original operation follows new automatic HTTPS PSBC navigation IDs.
  Superseded completion callbacks cannot finish or fail the current operation.
- Keep the original fixed continuation timeout, authentication attempt,
  cancellation rules and one-shot PIN budget. Do not issue another Navigate.
- Foreign origins, user-initiated navigation, reused IDs and repeated
  certificate requests remain rejected. The final current navigation must
  complete successfully with HTTP 200 on the bank origin.
- Preserve the previously verified export and native prompt readiness fixes.

## Verification

- The new overlapping-navigation host regression failed twice before the fix,
  for both a stale success callback and a stale failure callback.
- 108 focused host, tracker and business-authentication tests passed.
- 2,564 non-hardware .NET tests and 494 browser script tests passed.
- Tracker tests cover replacement authorization, old callbacks, binding tasks,
  deferral ownership and disposal. Integration tests exercise tracker plus host
  continuation with stored and manual credentials without another PIN submit.
- Published app and broker version 1.1.47 to
  `artifacts/publish/win-x64-psbc-continuation-20261130`.
- The no-device startup and normal-close smoke test passed.
- Original logs and the 1.1.46 shortcut were preserved under
  `artifacts/test-results/psbc-continuation-before-smoke-20261130-184033`.

Actual bank authentication with the reported Key remains user verification.
Close the old app, open the updated launcher shortcut, and install/update the
authentication component from the new build before testing. No real PIN retry
or protected broker installation was performed during this fix.
