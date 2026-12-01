# PSBC same-origin authentication continuation

## Evidence

The user reported another Key failing in 1.1.47 after the previous input and
overlapping-navigation fixes. Session 9 on November 30 records:

- 18:49:32: navigation 2 starts and selects the certificate.
- 18:49:34: the native prompt broker reports Success / Completed.
- 18:49:35: navigation 2 returns HTTP 412; navigation 4 is accepted.
- 18:49:41: navigation 7 starts on the PSBC origin and the continuation is rejected.

There is no intervening navigation 4 terminal callback, cancellation, timeout
or second certificate request. The old log did not record IsUserInitiated, so
the gesture-related cause is inferred from the remaining rejection conditions,
not directly observed. An isolated WebView fixture found that timer-triggered
reload, replace, assignment and anchor-click navigation all report false.
It did not reproduce the real bank flow or prove a particular user action.

## Change

This supersedes the user-gesture restriction documented for 1.1.47 in
`psbc-overlapping-continuation-20261130.md`.

- Within an already-qualified PSBC HTTP 412 continuation, allow a fresh
  same-origin navigation ID regardless of its user-gesture flag.
- Retain the original authentication attempt, fixed continuation deadline,
  cancellation and one-shot certificate/PIN budget.
- Keep exact HTTPS origin checks, superseded-callback handling, rejection of
  reused navigation IDs and repeated certificate requests, and the final
  successful HTTP 200 requirement.
- Record navigation kind, gesture flag and safe rejection reason, without
  full URLs, account information or PIN values.
- Preserve the preceding native-input and export fixes.

## Verification And Delivery

- Both new host regressions failed before the fix and passed afterward.
- 131 focused host, tracker and authentication integration tests passed.
- 2,587 non-hardware .NET tests and 494 browser script tests passed.
- Integration coverage includes stored/manual credentials, overlapping starts
  and both gesture flags without another PIN submission.
- Origin rejection, failed final responses, repeated certificate requests,
  timeout and cancellation remain covered.
- The opt-in offline native WebView navigation lab passed separately.
- App and freshly published broker both report version 1.1.48.0 in
  `artifacts/publish/win-x64-psbc-origin-continuation-20261130`.
- Broker policy SHA256 is unchanged:
  `29E0D6FC9793E6767875055587AF9324C349454CD2DF3D1EE9071FE3D0E27723`.
- The no-device startup and normal-close smoke test passed.
- Existing logs, broker status and launcher shortcut were backed up under
  `artifacts/test-results/psbc-origin-before-smoke-20261130-185820`.

Real authentication with the affected Key remains user verification. Close the
old application, use the updated launcher shortcut, and install/update the
authentication component from the new build to refresh executable bindings.
No real PIN retry or protected broker installation was performed.
