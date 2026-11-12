# Isolated WebView Input Lab

## Current Delivery (2026-11-12)

The user has deferred automatic input on the second PSBC login page.
Use `tests\Smoke\RunPsbcManualLogin.cmd` for the manual webpage login build.
The first native UKey password flow is unchanged. On the second bank page,
enter the password and click Login manually. This build attempts to focus the
empty password control once while the window remains active and the user has
not focused another page control. It does not reactivate a background window,
retry focus, read the webpage PIN, enter a password or submit Login.
The entry points to `artifacts\publish\win-x64-psbc-manual-focus-20261112`.
Actual bank focus behavior still needs user confirmation; offline tests do
not establish compatibility with the bank's secure input component.
`RunPsbcEventTrial.cmd` now redirects to the manual entry; historical trial
packages remain on disk and must not be mistaken for this build.
The experiments below are historical evidence, not a request to repeat bank
trials. The local fixture remains available for future synthetic-only work.

This opt-in test opens a short-lived WPF/WebView2 window and uses the existing
`WindowsWebViewSecureInput` sender and `PsbcPageLoginSubmission` state machine.
It sends only a hard-coded public test string. It does not start the launcher,
read stored credentials, use a UKey, or load/call bank components.

The fixture is embedded in the test assembly. Its fixed `.invalid` address is
served from memory through WebView2 request interception. Other resource
requests, navigations, new windows, permissions and downloads are blocked.
The lab has a unique temporary browser profile, not the application's bank
profile. Synthetic-only profile directories remain under
`%TEMP%\UsbWebLauncher-InputLab` to allow asynchronous WebView shutdown.

## Run

Close the launcher first. Do not type or switch windows during the test.
The test activates its own window once; focus loss stops it without recovery.
It is excluded from normal nonhardware test runs and is reported as skipped
without its dedicated opt-in.
Run from an interactive desktop. Background tool launches can fail the native
foreground guard even when WPF or the document reports focus. Such a failure
is not a successful input trial, and the test must not weaken the guard to pass.

```powershell
$env:USB_WEB_LAUNCHER_RUN_INPUT_LAB = '1'
try {
    dotnet test tests/UsbWebLauncher.Tests/UsbWebLauncher.Tests.csproj `
        --no-restore -p:ResolveLocalProductVersion=false `
        --filter FullyQualifiedName~WindowsWebViewInputLabTests `
        --logger 'console;verbosity=detailed'
} finally {
    Remove-Item Env:USB_WEB_LAUNCHER_RUN_INPUT_LAB -ErrorAction SilentlyContinue
}
```

## Cases

| Local fixture | Expected result |
| --- | --- |
| Native password input | One send, full acceptance, one local button click |
| Focusable DIV without an accepting handler | Trusted key events observed, empty reception, no click |
| DIV with immediate synthetic capture | One send, full acceptance, one local button click |
| DIV with delayed capture and existing fixed activation wait | Events observed before readiness, no acceptance or click |
| Same delayed DIV with explicit synthetic readiness polling | One send after readiness, full acceptance, one click |
| DIV accepting only partial input | Partial reception, no resend or click |
| DIV that never becomes ready | Preparation expires, no send or click |

Every case uses a fresh document. The acceptance budget is shortened to 650 ms
in this test only. No production timing, page allowlist, input strategy or
release package is changed. Output contains categorical states and counters,
not characters, key codes, input values or lengths.

The DIV fixture updates its mask only in response to trusted keyboard events
accepted by its synthetic handler. Node tests separately verify that script
events or directly changing mask text do not count as accepted input.

## Recorded Verification (2026-11-11)

The final harness passed all seven scenarios in two consecutive independent
desktop runs. Each successful acceptance used the real production sender;
no script assignment supplied the input value. The native, immediate-capture,
and readiness-waited delayed cases each sent once and clicked once. Empty and
partial cases never clicked or resent; the never-ready case never sent.

Earlier runs also passed, but independent reruns sometimes stopped before
sending because native focus capture failed. A later read-only classification
observed `OwnerNotForeground`, including during a synthetic readiness wait.
An attempted two-second native-focus wait did not resolve this, and delaying
initial activation could also fail. Neither workaround is retained. The final
harness uses normal initial window showing, with no subsequent activation or
foreground recovery. Two passing runs do not guarantee foreground availability
on every desktop launch or identify the cause of the earlier bank failures.

The Node fixture suite passed 6/6 tests within the full 340/340 browser suite.
The .NET nonhardware suite passed 2234/2234 tests. These results are separate
from the opt-in desktop experiment and from real bank acceptance.

## Limits

This is not an emulation of PSBC's native service, encryption, driver, filtering
or JSONP protocol. A local click is not a bank login. The synthetic readiness
flag cannot be transplanted into the bank adapter. Successful delivery proves
only that the current native sender can deliver the public fixture to this
controlled WebView environment. It does not prove what happened inside the
bank component or satisfy real-login acceptance tasks.

## Scan-Code Comparison (2026-11-11)

`SyntheticPage_ComparesVirtualKeysWithScanCodes` runs six fresh-document cases:
native password input, capture DIV, and a synthetic DIV requiring the expected
physical key positions, each with virtual-key and scan-code encoding.
It uses the same guarded sender as the application, selecting the encoding
before sending, never after a failure.

The virtual-key path delivered the exact public fixture to the native and
capture controls, but the physical-position comparison was false. Scan-code
input delivered the same fixture with that comparison true. The synthetic
position-checking DIV rejected virtual-key input and accepted scan-code input.
The fixture outputs only a boolean comparison, not key values or positions.
This is an observed encoding difference, not evidence that PSBC applies
the same position check.

The final integrated run passed both desktop tests (13 scenarios total).
Two earlier runs stopped on foreground loss; they do not count as successful
comparisons. All focus guards remain enabled. Nonhardware tests passed
2349/2349 and browser tests passed 343/343. An earlier full run lacked `dotnet`
on the child-process PATH and failed nine watchdog tests; setting PATH and
rerunning resolved those environment failures.

Only the PSBC adapter can opt into the candidate through the exact process
environment value `USBWEBLAUNCHER_PSBC_INPUT_ENCODING=scan-code`. An absent
or different value retains virtual-key input. The manual-observation mode
still suppresses automatic input regardless of encoding. This opt-in does
not establish bank readiness or complete real-login acceptance.

## Paced Key-Event Trial (2026-11-12)

`SyntheticPage_ComparesLegacyKeyEvents` exercises the separate, opt-in
`WindowsWebViewEventInput` sender. It dispatches mapped `keybd_event` events
with a 20 ms interval, checking the session, native focus, keyboard layout,
IME, modifiers and page target between events. A failure releases only keys
potentially held by that attempt; it does not retry down events.
The event API has no acceptance return value. The lab records
`DispatchCompleted` separately and leaves `SystemAccepted` null.

The six cases are native input, capture DIV, physical-code capture DIV,
nonaccepting DIV, partial reception and never-ready. The last three must not
click. All cases retain the public fixture and isolated browser restrictions.

For an operator-coordinated run, enable the local start button:

```powershell
$env:USB_WEB_LAUNCHER_RUN_INPUT_LAB = '1'
$env:USB_WEB_LAUNCHER_INPUT_LAB_WAIT_FOR_START = '1'
try {
    dotnet test tests/UsbWebLauncher.Tests/UsbWebLauncher.Tests.csproj `
        --no-restore -p:ResolveLocalProductVersion=false `
        --filter FullyQualifiedName~SyntheticPage_ComparesLegacyKeyEvents `
        --logger 'console;verbosity=detailed'
} finally {
    Remove-Item Env:USB_WEB_LAUNCHER_RUN_INPUT_LAB -ErrorAction SilentlyContinue
    Remove-Item Env:USB_WEB_LAUNCHER_INPUT_LAB_WAIT_FOR_START -ErrorAction SilentlyContinue
}
```

Click `Start local test` once, then leave the mouse and keyboard untouched
until the window closes. Manual-start mode allows 120 seconds for the click
within a 180-second overall deadline; automatic mode retains its 60-second
deadline. Closing the window cancels the run. This gate is only in the local
test harness, not the bank login workflow.

After building the tests, the operator can double-click
`tests\Smoke\RunLocalEventInputLab.cmd` to run directly from the desktop,
without coordinating a tool-launched window with chat messages. This runs
only the event comparison test, uses process-local environment variables,
and keeps the result console open. Synthetic test results are saved as TRX
under `artifacts\input-lab\manual`. The `--check` argument verifies the SDK
and test assembly prerequisites without opening a test window.

Before the direct operator launch, no event-mode desktop run had passed. The first run saw a trusted key
event, then stopped with `SendFailed` and IME readiness false. IME queries
were subsequently moved off the owning dispatcher, with focus and target
checks retained; this has not yet been demonstrated to resolve that failure.
Four subsequent runs stopped before dispatch with `OwnerNotForeground`.
The first manual-start run expired while awaiting the button, before any
case or character dispatch. Two further manual-start runs also received no
click. In the last of these, a read-only UI Automation query found both the
window and enabled button onscreen; the lab reported its initial WPF active
state, but this does not establish continued native foreground ownership.
Two subsequent automatic runs stopped before any dispatch or click with
`OwnerNotForeground`. The final run's categorical snapshot showed a separate
process's Chrome-class window, with neither child nor root-owner relation to
the lab. This is not evidence that the operator caused the focus change.
No external window title, input content or account data was collected.
None of these earlier runs establishes bank compatibility.

The operator-launched TRX dated 2026-11-12 10:59:41 reports Passed.
Native input, capture DIV and physical-code capture DIV each received the
complete public fixture and submitted once. The nonaccepting and partial
cases dispatched once, timed out on acceptance, and did not click. All five
dispatch cases observed trusted events and matching physical codes.
`SystemAccepted` remains null because the event API has no acknowledgement.

The final never-ready case stopped with `Preparation=FocusLost`, not
`SyntheticReadinessTimeout`, and sent/clicked zero times. Its former broad
assertion incorrectly counted that as readiness-timeout coverage. The
assertion now requires the precise timeout category; this tightened desktop
assertion has not yet been rerun. The first five cases are usable desktop
evidence, but this run is not a complete six-case acceptance or bank proof.
It also does not establish that the earlier IME change caused the success.

The latest nonhardware .NET suite passed 2381/2381 and the browser suite
passed 343/343. These are offline regression results, not desktop acceptance.
The first bank event-path trial is recorded below; it did not receive input.
The application opt-in is the exact value
`USBWEBLAUNCHER_PSBC_INPUT_ENCODING=key-event`; it is not an automatic fallback
and does not affect the native UKey password stage.

## Separate Bank Trial

`tests\Smoke\RunPsbcEventTrial.cmd` opens the independent diagnostic package
`artifacts\publish\win-x64-psbc-key-event-20261112`. Unlike the local lab, this
is the real application and can use saved PSBC credentials after the operator
starts business. It refuses to launch alongside an existing launcher process,
selects `key-event` only for the new process, and clears manual observation.
It neither starts business nor reinstalls the authentication component.
`--check` only checks the entry files without launching anything.

The package's broker directory and launcher profiles match the successful
native-stage baseline byte-for-byte. Embedded scripts, versions and clean
payload checks passed. It is not a formal release: its 274966780-byte footprint
exceeds the unchanged 274893843-byte limit. Real bank compatibility and
verifiable readiness remain unconfirmed.

On 2026-11-12, the operator ran this candidate (PID 88660) and reported no
masked input in the second field. The actual path and DLL digests matched
the package. Categorical logs confirmed `KeyEventTrial`, successful
preparation and completed dispatch, followed by empty reception and an
approximately five-second acceptance timeout. No submission occurred.
There was no focus-loss termination in that cycle. This result does not
prove why the bank control failed to receive input, and is not a reason
to repeat the same real-credential trial or to relax the guards.

For an explicitly arranged trial, close the old application normally, open
this entry, and start one PSBC business cycle. Leave its window in front and
do not manually fill or click the second password field. Report whether it
shows masked input and whether the bank confirms login, without sending PINs,
account data or screenshots containing secrets. On failure, stop the cycle;
do not refresh, refill or repeat login to probe the outcome.
