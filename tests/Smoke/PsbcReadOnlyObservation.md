# PSBC Read-Only Page Observation

This is an explicitly scheduled diagnostic session, not an automatic-login
acceptance run. Do not start it until the operator agrees to a new business
cycle and the previous launcher has stopped and exited normally.

## Entry And Operator Steps

Use the independently verified diagnostic build recorded in the change's
`implementation-notes.md`. The launching process must set
`USBWEBLAUNCHER_PSBC_INPUT_TRACE=manual` for the child process. Restore the
parent's previous environment value afterwards. Do not start the EXE directly:
without that exact environment value, normal webpage automation remains enabled.
Verify the new process path, file version and the categorical `ProcessStarted`
observation record before asking the operator to start business.

Manual observation pauses webpage PIN entry and login clicks only. Native
certificate authentication, including its existing saved-PIN path, remains
enabled. Do not describe this business cycle as credential-free.

1. After the diagnostic window has been verified, select PSBC and start business
   once. Do not refresh, restart or retry a failed cycle.
2. On the bank login page, do not enter a webpage PIN or click login. Report
   that the page is visible, then wait for the initial read-only sample.
3. Only when separately prompted, click the empty password control once,
   without typing. This allows a comparison of inactive and manually focused
   categorical states without a webpage credential attempt.
4. Stop business and exit normally after the observation. Do not send
   screenshots with identities or credentials.

## Collection Boundary

The existing observer runs only after a successful top-level HTTP 200 load on
the exact allowed login route. It reports only field/mask categories and
focus/connection/stopped/busy states. It never focuses a field, reads accounts,
enters keys, calls a private service or clicks login.

The new host observer considers only GET responses at the three exact public
static script URLs previously recorded in the change notes. It neither
refetches resources nor reads request bodies, cookies, arbitrary headers,
HTML, JSONP service responses or raw DOM. Query strings, fragments, changed
bundle names, redirects, errors and non-JavaScript MIME types do not qualify.

WebView requires requesting the response stream during its response event.
The observer retains a bounded number of stream handles, but application code
does not read their bytes until the successful allowed-document gate passes.
A challenge/failed navigation discards the handles without consuming content.
Comparison runs off the UI thread and examines at most 256 KiB plus one
overflow byte. There are at most twelve stream acquisitions per observer,
at most three retained per navigation, and a two-second comparison budget.
WebView itself may buffer response content before this application read cap.
Late streams are disposed; a late blocking read is allowed to finish before
its stream is disposed, without publishing its result or retrying.

Only fixed resource names and result categories leave memory:

| Result | Meaning |
| --- | --- |
| `MatchesSnapshot` | An observed response's bytes match the recorded public snapshot |
| `DifferentContent` | The bytes do not match; the cause is not inferred |
| `NotObserved` | No qualifying response was seen; this does not prove absence |
| `Unavailable` | Stream/status/type/budget prevented a comparison |
| `TooLarge` | Application comparison size limit reached |
| `RepeatedResponse` | Multiple responses make the single-resource observation ambiguous |

No script contents, computed digests, byte counts, arbitrary URLs or exception
messages are persisted. Known reference digests are fixed public-source metadata.
The response event does not establish execution, frame/initiator identity or
strict navigation provenance; an old in-flight response can arrive after a
navigation. A match is therefore corroborating browser-response evidence,
not proof that a particular control executed those bytes or is ready to receive
input. The collected classifications never authorize PIN entry.

If collection was disabled at navigation start, each qualifying response event
rechecks the current allowed document and navigation state. This allows future
stream handles to be retained when a route changes during parsing, before the
first ready snapshot. Bytes still cannot be read before successful HTTP 200
completion on the exact login route. A successful allowed login snapshot can
also re-enable collection. Failed/challenge documents, cancellation and disposal
cannot re-enable it. Responses missed earlier are not recovered or fetched again.
`NotObserved` can therefore reflect late activation of the collector and must
not be interpreted as a missing bank resource.

## Offline Verification

Unit tests cover strict allowlisting, HTTP/MIME gates, no reads before document
completion, cancellation/navigation/disposal, late streams, duplicate responses,
size/count/time bounds, and content-free serialization.

`WindowsPsbcStaticScriptLabTests` is an opt-in Hardware-category WebView test.
It uses the same opt-in as the isolated input lab but sends no keys. All fixture
requests, including public-looking script URLs, are intercepted locally; all
other requests/navigation/popups/downloads/permissions are denied. No real
bank source, stored credential, bank profile or bank component is used.

The second test uses the production WPF observer with an in-memory typed log
sink. Its bank-looking top-level and resource URLs are also intercepted locally.
It changes a synthetic non-login hash route to the exact login route without a
new document navigation, verifies three `NotObserved` results, then requests
three local fixture scripts and verifies three `DifferentContent` results.
There are no keys, credentials, real-bank requests or production log writes.

Four additional parser-loading fixtures exercise the same production observer:
scripts at the login route; scripts at the allowed root before a login transition;
scripts still on an excluded route (which remain `NotObserved`); and an excluded
route changing to login during parsing before script responses arrive. The last
case reproduced three incorrectly missing responses before the response-time
document recheck. All cases assert one document, three script requests, no
refetch, and no state or comparison output before successful completion.
These are six opt-in tests in total.

```powershell
$env:USB_WEB_LAUNCHER_RUN_INPUT_LAB = '1'
try {
    dotnet test tests/UsbWebLauncher.Tests/UsbWebLauncher.Tests.csproj `
        --no-restore -p:ResolveLocalProductVersion=false `
        --filter FullyQualifiedName~WindowsPsbcStaticScriptLabTests
} finally {
    Remove-Item Env:USB_WEB_LAUNCHER_RUN_INPUT_LAB -ErrorAction SilentlyContinue
}
```

These tests verify response-stream handling and the WPF observer's synthetic
route-transition integration, not real-bank execution or any input readiness/
compatibility signal. Task 1.4 and real-login acceptance remain
unfinished until independent real evidence satisfies their requirements.
