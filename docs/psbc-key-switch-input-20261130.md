# PSBC Key-switch input readiness

## Evidence

- The reported failure occurs when replacing the first Key with a second Key.
  The previously fixed PSBC export navigation is independently verified by the
  user and is not changed by this input fix.
- The November 30 execution log matches the password window and reports
  `FocusLost` at `InputProcessingWait`. The input history has a zero count before
  input, but no completed-input count. This does not establish that focus loss
  caused the original empty input.
- Authentication-session teardown completes on removal. Successful and failed
  dialogs use the same EsPSBCUI process but different window threads.
- Both Caps Lock states occur in successful attempts; Caps Lock alone does not
  explain the failure.
- Read-only inspection of the installed `EsPSBCUI.exe` (SHA-256
  `82819E262001C9D9C962EDE084C3E42187EDA1C7580027FBB2C2B545E3E248BC`)
  shows a 500 ms timer refreshing its low-level keyboard hook. Normal printable
  WM_CHAR input is discarded by its secure Edit. A focused, enabled Edit is
  therefore not evidence that the hook has attached to the new dialog thread.
  The implicated timing race still requires real-device confirmation.

## Change

- After focus, IME and Caps preparation, allow 600 ms for the PSBC hook refresh
  on every matched dialog. No process-level readiness state is cached.
- Scope the wait to the existing trusted-publisher policy for EsPSBCUI and Edit
  ID 1266. Keep all existing executable hash, publisher, user/session, window,
  control-identity and foreground checks.
- Poll identity, exact input focus, empty input count and IME state throughout.
  Cancellation and the original overall deadline also apply during this wait.
- Retain one PIN batch and one submit, with submit gated on complete character
  acknowledgement. Never replay a lost batch, clear existing user input, read
  password text, restart the bank helper, or retain thread attachment while
  awaiting readiness.
- Report readiness failures as `InputReadinessWait`. Other vendors retain their
  existing timing.

## Verification Boundary

Regression tests cover consecutive dialogs in the same process, both initial
Caps states, focus loss, replacement/closure, existing input, IME changes,
cancellation, timeout, secret cleanup, and no replay of an unacknowledged batch.
These are synthetic tests, not evidence that the second physical Key now works.

Publish both the app and broker as version 1.1.46. The user must run the new app
and use its install/update-authentication-component action before testing.
Validate first Key -> removal -> second Key -> removal -> first Key without
restarting the launcher. Do not automate retries of a real bank PIN.

## Local Results

- 108 native-executor tests passed, including 12 new regression cases.
- 2,545 non-hardware .NET tests and 494 browser tests passed.
- Published 1.1.46 app and broker; the no-device startup/normal-close smoke test
  passed. The existing launcher shortcut now targets the new publish directory.
- Broker policy hash is unchanged. The installed protected broker has not been
  replaced; installation/update and actual Key-switch verification remain with
  the user.
