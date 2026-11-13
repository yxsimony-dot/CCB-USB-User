# PSBC Detail Query, Step 2

Extends the confirmed Home > Account Management > Detail Query navigation.
The combined export command snapshots the selected month and download directory before navigation,
reads the account list in displayed order, and queries each account once.
Dates use the existing current-year policy: first through last calendar day,
including leap years; future months are rejected before navigation.
Empty results save PNG evidence; populated results download the bank's all-record
statement PDF. After all statements finish, only accounts with saved statement PDFs
proceed to electronic receipt export. This stage does not change the default
account, change authentication, or alter the CCB export path.

## Populated Result PDF

- After a fresh successful query, click the top Download All > PDF item, then
  the bank's ascending transaction-date sort button once.
- Save to the snapshotted download directory as
  `MM-Company-邮储Last4-对账.pdf`, using the shared CCB naming and collision rules.
  Existing files are never overwritten. Advance only after the PDF is saved.
- Match the exact bank-generated blob anchor, expected date/count filename,
  account, company, filters and result identity. Validate the PDF signature and
  recheck the page before publishing the temporary file.
- The bank creates blobs without a MIME type; WebView can report `text/plain`.
  Accept this only with the exact owned download, PDF filename and PDF signature.
- For subsequent accounts, allow MultipleAutomaticDownloads only during the
  active PSBC PDF operation after page verification. Do not persist permission
  in the browser profile; detach the handler at the end of the operation.
- Respect the bank's 1000-row limit and stop with a message above it. Failed,
  cancelled or ambiguous downloads stop before querying another account.
- Tests use synthetic DOM, real Vue/Element controls, receiver/coordinator mocks,
  and isolated offline WebView downloads. No authenticated banking requests are
  made by the tests; live-bank acceptance remains necessary.

## Page Contract

Checked against the user's screenshot and public static PSBC bundle
`https://corpebankcdn.psbc.com/dist/js/chunk-da7552fa.bfefcdc4.js`
(local diagnostic copy: `artifacts/diagnostics/psbc-public-detail.js`) and
`https://corpebankcdn.psbc.com/dist/js/chunk-2f0d764a.c8d21a0f.js`
(local diagnostic copy: `artifacts/diagnostics/psbc-public-date-range.js`).
No authenticated API requests were issued during development.

The receipt extension also uses the public static bundle
`https://corpebankcdn.psbc.com/dist/js/chunk-d413a8f6.22e39475.js`
(local diagnostic copy: `artifacts/diagnostics/psbc-public-receipt.js`).

- Exact HTTPS origin and Detail Query route are required.
- The visible `.account-xyy .el-select.zh-searchinpNew` identifies the account
  select and its owning Vue component; `accountList` supplies display order.
- Selection uses the rendered select's input event, then the bank's existing
  `changeAccno` handler once, awaiting its migration/currency-loading promise.
  After a switch, an empty currency is filled only when its choice is unique.
  Ambiguous currency stops the run.
- Date pickers under `.date-type-xyy .dataControl-xyy.daterange-xyy`
  receive input events, respecting disabled-date rules. The `fdab` component
  is registered as `dateControlRange` but its internal name is `dateControl`.
  A DOM root's `__vue__` may point to its inner `ElFormItem` or `ElInput`
  after a child update. Resolve the owning component through bounded parent
  traversal, require the same DOM root, and require both date pickers to
  belong to that date controller. Do not treat child rerenders as replacement.
  Its `changeDate(1)` handler asynchronously calculates the month range and
  can clamp the end date. Await that promise before setting the desired end,
  then await `changeDate(2)`. Initial allowed-year calculation must also settle.
  Component model, both rendered inputs and `form.time` must match before
  the exact query button under `.zh-btnarr` is clicked.
- Populated results retain the fresh `tableData1` reference, matching
  `downAccountNo`, `loadBgnDate`, `loadEndDate` and `clickSearchBtn` checks.
  Empty results additionally require a fresh, matching bank response and
  visible no-data evidence, then wait for host screenshot acknowledgement.
  No transaction row content is read. Existing rows, disappearing loading
  masks or no-data text alone do not prove a completed empty query.
- Page replacement, list changes, visible errors, unsupported controls,
  changed parameters, and cancellation stop subsequent queries. Each account
  stage has a 90-second bound. Errors that do not expose a reliable success
  signal time out without moving on.
- Empty-result replies include only the company name and four-digit account
  suffix needed for the existing filename convention, plus status/count.
  Full account identifiers stay in transient page state, removed on cleanup.

## Verification

Synthetic DOM tests cover ordered/single accounts, asynchronous switching,
currency ambiguity, initial loading, invalid indices, stale results, empty
results, date boundaries, rejected controls, wrong routes, cancellation and
reply privacy. Coordinator tests cover ordering, immutable month snapshots,
failure/cancellation, count changes, timeout reporting and cleanup.

## 1.1.32 Regression

The user reported the command stayed at reading the account list even though
the page showed an account and dates. The original adapter selected
`.daterange-yhh`, which belongs to the unused `7575` date component in the same
detail-page bundle, rather than the rendered `fdab` component. Synthetic tests
had mirrored that incorrect assumption, so they did not catch this failure.

The correction targets the rendered component, awaits its asynchronous date
handler, and reports a specific missing/incompatible date-control error once
page initialization is complete. It does not broaden origin or route checks.
Regression cases cover actual markup, missing/replaced controls, year-range
loading, delayed/rejected date calculation, February end-date clamping and
cancellation during calculation. No downloads were added.

Previous 1.1.32 results (not proof of authenticated page compatibility):

- All 396 browser tests passed, including 23 new query cases.
- All 2430 non-Hardware .NET tests passed, including 13 new coordinator cases.
- Release publish succeeded; existing NU1900 vulnerability-feed warnings remain.
- Independent version 1.1.32 reached `USB Web Launcher [Smoke Ready]` with
  `--smoke-test-no-devices`, closed normally, and returned exit code 0.
- Broker executable and distribution policy are byte-identical to the prior
  navigation package. No broker installation, registration or binding occurred.
- Existing packages and shortcuts were not replaced.

Test executable:
`artifacts/publish/win-x64-psbc-detail-query-20261112/UsbWebLauncher.App.exe`.
The new path may require Install Environment to refresh the local broker binding.

Live authenticated bank querying is not exercised by these tests. The user
must verify the new query stage in their bank session; no download is expected.

## 1.1.33 Verification

- All 404 browser tests passed, including 31 detail-query cases.
- All 2432 non-Hardware .NET tests passed, including 15 coordinator cases.
- Release publish succeeded; existing NU1900 vulnerability-feed warnings remain.
- Executable reports file version 1.1.33.0 and product version 1.1.33.
- No-device smoke reached readiness, closed normally and returned exit code 0.
- Frozen broker executable and distribution policy hashes match 1.1.32.
  No broker installation, registration or binding occurred.
- Previous packages and shortcuts remain unchanged.

Corrected executable:
`artifacts/publish/win-x64-psbc-detail-query-fix-20261112/UsbWebLauncher.App.exe`.
For the screenshot's month 2, the expected dates are 2026-02-01 through
2026-02-28. Authenticated bank-session verification is still required.

## 1.1.33 Follow-Up Regression

The user still received the generic date-control error with both date inputs
visible. A real Vue 2.6.14 / Element UI 2.15.14 reproduction showed the prior
adapter failing after child rerenders: the date root pointed to `ElFormItem`
and date editor roots pointed to `ElInput`, not their outer components.
This reproduces a defect in 1.1.33 without claiming inspection of the user's
authenticated DOM.

1.1.34 resolves those owners through their parents with exact DOM identity,
page boundaries, controller ancestry and cycle/depth checks. It retains the
scoped selector, origin/route checks and query-result verification.
Status-only diagnostics distinguish missing/ambiguous containers (D01/D02),
controller resolution (D03), input count (D04), picker resolution (D05),
controller replacement (D06), and incompatible change handler (D07).
No account, input value, page HTML or transaction content is added to replies.

Runtime reproduction:

```powershell
node tests/Smoke/PsbcDateControlRuntime.cjs `
  artifacts/diagnostics/psbc-test-vue.js `
  artifacts/diagnostics/psbc-test-element.js
```

The two local public test bundles are Vue v2.6.14 `dist/vue.js` from
`vuejs/vue`, and `element-ui@2.15.14/lib/index.js` from its npm distribution.
They are test-only diagnostic inputs, not application dependencies. The
harness uses synthetic data and no bank requests. It verifies child rerenders
before preparation and during date editing, February input/model values,
and exactly one successful query.

## 1.1.34 Verification

- All 410 browser tests passed (37 detail-query cases).
- All 2439 non-Hardware .NET tests passed (22 coordinator cases).
- Real Vue/Element runtime reproduction passed before and after child updates.
- Release publish succeeded with the existing NU1900 feed warnings.
- File version 1.1.34.0 / product version 1.1.34 verified.
- No-device startup/normal-close smoke passed with exit code 0.
- Broker executable and distribution policy hashes match 1.1.33.
- No broker installation/binding or old-package/shortcut replacement occurred.

Executable:
`artifacts/publish/win-x64-psbc-date-owner-fix-20261112/UsbWebLauncher.App.exe`.
Authenticated bank testing remains outstanding; this step still performs
queries only, with no statement or receipt downloads.

## 1.1.35 Empty-Result Screenshots

The user confirmed date entry/querying and reported a hang on the visible
empty-result panel. The bank's special no-data branch leaves `tableData1`
and `downAccountNo` unchanged, so the previous completion rule never matched.

- A temporary observer wraps the bank's existing `$axios.post`, returns the
  original promise, and issues no additional requests. Only the two detail
  endpoints (`AMSortDetailQry.do`, `XAccTxDtlOutlQry.do`) with the selected
  account, requested dates and first page can provide evidence.
- The bank-recognized `Y1400199DC000007` marker, or a successful zero count
  with no rows, is combined with the visible queried-no-data panel,
  `clickSearchBtn`, `flag`, account identity and submitted date checks.
  Rejections, unrelated responses, duplicate queries, mismatched parameters,
  stale panels and manual changes cannot authorize a screenshot.
- The host maximizes the window, restores the bank form to the top, and
  checks that account, date controls and the entire empty panel fit in the
  visible viewport without clipping/occlusion. It can temporarily reduce
  WebView zoom down to 50%; it never rewrites the bank page for the image.
  Window state, zoom and recorded scroll positions are restored afterward.
- WebView2 captures the bank viewport only, excluding launcher controls and
  desktop content. Evidence is revalidated after capture before publishing.
  `StatementPngFile` supplies PNG validation, atomic publication, temporary
  file cleanup, and the existing non-overwriting collision suffixes.
- Naming uses the CCB factory's shared validation/sanitization rules, with
  only the bank segment changed: `02-Example Company-邮储0507-对账.png`.
  Company text containing `建行` is preserved. No separate receipt PNG is made.
- Only a successful save is acknowledged; then the next account is queried.
  Failed/cancelled captures stop the batch. The observer is restored on
  completion/disposal, and late responses cannot affect a new account/run.
  Populated-result downloads were out of scope for the original screenshot-only stage.

Verification includes synthetic DOM cases, coordinator save-order/failure
cases, PSBC naming/collision cases, real Vue/Element populated and empty
runtime cases, and an opt-in offline WPF/WebView screenshot lab. The latter
blocks all networking, uses a fresh isolated profile and synthetic accounts,
checks actual PNG pixels for both evidence regions, and verifies window/
zoom restoration. It does not inspect or control the user's bank session.

1.1.35 verification results:

- All 423 browser tests passed (50 detail-query cases).
- All 2444 non-Hardware .NET tests passed.
- Real Vue/Element runtime passed for both populated and special-code empty results.
- Offline WPF/WebView capture test passed with two actual synthetic PNGs;
  one output was visually inspected for account/date/empty-panel inclusion.
- Release publish succeeded with the existing NU1900 feed warnings.
- File version 1.1.35.0 / product version 1.1.35 verified.
- No-device startup and normal-close smoke passed.
- Frozen broker executable and distribution policy SHA256 hashes match 1.1.34.
  No broker installation/binding or existing package/shortcut replacement occurred.

Independent executable:
`artifacts/publish/win-x64-psbc-empty-screenshot-20261112/UsbWebLauncher.App.exe`.
Authenticated bank-session verification remains necessary; all development
captures used synthetic offline fixtures.

## 1.1.37 Statement PDF Verification

- All 429 browser tests passed, including 56 detail-query cases.
- All 2468 non-Hardware .NET tests passed.
- Real Vue/Element runtime passed for populated and empty results.
- Offline WPF/WebView tests passed for two account-specific PDFs and two
  framed empty-result PNGs. The PDF fixture uses untyped blobs and exercises
  the actual MultipleAutomaticDownloads permission on the second account.
- Release publish succeeded. File version 1.1.37.0 / product version 1.1.37
  and no-device startup/normal-close smoke passed.
- Broker executable and policy hashes match the existing 1.1.36 installer
  payload. No broker registration, active-bank-session interaction, existing
  package replacement, commit or formal installer build was performed.

Independent test executable:
`artifacts/publish/win-x64-psbc-statement-pdf-20261112/UsbWebLauncher.App.exe`.
Its new path may require Install Environment to refresh the local broker
binding. Authenticated bank acceptance is still outstanding.

## Receipt Export

- `pdf-saved` records eligible full accounts in document-local state only.
  Screenshot-only accounts never enter this queue. The receipt coordinator starts
  only after every statement account finishes and every PDF save is acknowledged.
  A statement-stage failure or cancellation prevents the receipt stage entirely.
- Navigate through Home > Account Management > Electronic Receipt >
  Electronic Receipt Print, using the exact group and entry. Copy the eligible
  queue before SPA navigation; a replaced document cannot resume using last-four
  matching. Full account numbers are never returned to the host or logged.
- Resolve each complete account in `AccountListAll`, independently of dropdown
  order and pagination. Clear the multiselect, page to the matching account, and
  invoke the bank's checkbox handler so account-status/currency checks still run.
  Query exactly one account with the same snapshotted first/last month dates.
- Observe only the bank's own `ErcptPrintOutl.do`/`ErcptPrintOutlMacc.do` query
  response and require matching account/date/first-page parameters. A fresh
  successful zero result or bank no-data code plus the empty panel allows a skip.
  Errors and stale results cannot be treated as empty. No receipt PNG is created.
- For populated results, use the bottom Download > PDF menu with no selected rows.
  Require a newly loaded full download list matching the queried total. Confirm
  ascending order and the bank's default one receipt per page. Respect its
  ten-second download throttle and stop above the 2000-receipt PDF limit.
- The shared PSBC download receiver validates the exact generated blob URI,
  expected receipt filename, PDF signature, account/date/filter/result identity,
  and current download state before final publication. Naming is
  `MM-Company-邮储Last4-回单.pdf`; collisions receive the existing numbered suffix.
- Receipt state and temporary observers are removed on completion, errors and
  cancellation. Shared directory/month snapshots and the CCB path are unchanged.

## 1.1.38 Receipt Verification

- All 458 browser tests passed, including receipt account/date ownership,
  malformed empty responses, cross-account rows, download confirmation and
  the bank's cross-account download throttle.
- All 2483 non-Hardware .NET tests passed.
- Real Vue/Element receipt runtime passed for populated and empty results.
- All four opt-in offline WPF/WebView tests passed. These verify actual
  statement PDFs, empty statement PNGs, receipt PDFs saved after all statements,
  and empty receipts skipped without screenshots. Networking was blocked and
  all accounts were synthetic.
- Independent Release publish succeeded. File version 1.1.38.0 and product
  version 1.1.38 were verified; no-device startup and normal-close smoke passed.
- Frozen broker executable and policy SHA256 hashes match the existing 1.1.36
  installer payload. No broker registration, active-bank-session interaction,
  existing package/shortcut replacement, commit or formal installer was made.

Independent test executable:
`artifacts/publish/win-x64-psbc-receipts-20261112/UsbWebLauncher.App.exe`.
Its new path may require Install Environment to refresh the local broker
binding. Authenticated bank acceptance is still outstanding.

## 1.1.39 Receipt Date Input Scope

The user reported that the correct month dates were visible, but the receipt
stage stopped with `date-rejected` before querying. The receipt date check
counted every input under the date controller, including Element's quick-date
radio inputs. These inputs still have layout rectangles even when transparent.
The initial offline fixtures omitted the radio group.

- Reproduced the failure before the fix in both a DOM regression and the real
  Vue/Element runtime with eight quick-date radio buttons.
- Scope input checks to the two owned date pickers, requiring exactly one
  visible input per picker. Keep the existing component values, submitted
  start/end dates and download filename date checks.
- Regression coverage confirms quick-date radios do not block querying/PDFs;
  missing/duplicate date inputs and stale submitted dates still stop the run.
- Added quick-date inputs to the offline WebView receipt fixture as well.
- All 461 browser tests, 2483 non-Hardware .NET tests and four opt-in offline
  WebView tests passed. Real Vue/Element receipt runtime passed for populated
  results and empty skips.
- Independent Release publish succeeded; file version 1.1.39.0, product version
  1.1.39 and no-device startup/normal-close smoke passed. Broker executable and
  policy hashes match the unchanged frozen payload.

Independent test executable:
`artifacts/publish/win-x64-psbc-receipt-date-fix-20261112/UsbWebLauncher.App.exe`.
No existing release, shortcut or broker registration was replaced; no commit
or formal installer was made. Live authenticated acceptance remains outstanding.

## 1.1.40 Receipt Download Ownership And Completion

The user reported a bank-named receipt PDF in the download folder while the
launcher remained at the downloading step. The exact live rejection checkpoint
was not captured, so authenticated acceptance is still required.

- Reproduced a concrete rejection path before the fix: the receipt observer
  invalidated the download on every trusted document click, including unrelated
  controls. Native input activation from a label also produces such a click.
  Observe download anchors only; keep exact blob/filename checks and the
  account/date/filter/row/list checks before claiming and publishing the PDF.
- Receipt verification now distinguishes the exact owned blob from unrelated
  downloads, even when subsequent page validation fails. An owned rejection
  cancels the download, releases the deferral and ends the task immediately
  with a fixed, human-readable checkpoint instead of falling back silently to
  the bank filename and waiting for the download timeout. Unrelated blobs
  remain untouched. Final-validation rejection still removes temporary files.
- Checkpoint replies contain no full accounts, blob URLs, transaction rows or
  raw bank error text. Existing downloaded files are not scanned or renamed.
- Expanded the optional real Vue/Element smoke runtime to execute the locally
  cached public bank `yesdownload` and row-normalization methods with synthetic
  data, a local Axios substitute and Element's real loading overlay. Four-row
  sorting, account/date parameters, anchor ownership and completion pass.
  The normal empty-result runtime also passes.
- Added unrelated native input activation to the offline WebView fixture.
  All four WebView tests pass, including named receipt PDFs after all statement
  PDFs, completion counts, empty receipt skips and absence of temporary files.
- All 474 browser tests and 2504 non-Hardware .NET tests pass in the shared
  workspace. Focused receiver tests verify immediate owned rejection both at
  admission and final publication, deferral cleanup and no saved PDF.
- Independent Release publish has file version 1.1.40.0 / product version
  1.1.40. No-device startup and normal-close smoke pass. Broker executable and
  policy hashes match the unchanged frozen 1.1.36 payload.

Independent test executable:
`artifacts/publish/win-x64-psbc-receipt-download-fix-20261112/UsbWebLauncher.App.exe`.
No existing release, shortcut, broker registration or live bank session was
modified. No commit or formal installer was made.

## 1.1.41 Receipt Confirmation Acknowledgment

The latest screenshots show the receipt download dialog still open with its
default reverse order. This establishes that confirmation had not completed,
but does not establish which guard/click prevented progress. The old generic
"downloading" message was displayed before opening the menu; it was not proof
that confirmation or a download had started.

- Activate the native ascending-order radio and wait for Vue's model update.
  Ignored activations receive at most three attempts, at least 1.25 seconds
  apart. Retain account, date, unfiltered result and complete-list checks.
- Treat calling the confirmation button as an attempt, not success. Its
  leading-only debounced bank handler closes the dialog synchronously when
  accepted. Retry only while the same validated dialog remains open, at most
  three times with the same spacing. Never retry after acceptance or for a
  replaced list/reopened dialog.
- Keep polling until the dialog is closed and the exact bank PDF anchor has
  been observed. File validation, naming, atomic publication and task completion
  remain separate checks. Do not inspect/rename pre-existing downloads.
- Surface fixed download stages in progress/error/timeout messages, including
  loading overlay, opening dialog, selecting order, confirming and generating
  the PDF. No full accounts, rows, filenames or blob URLs are added to these
  diagnostics. Existing page/loading safety checks remain in place.
- All 481 browser tests and 2504 non-Hardware .NET tests pass. Four isolated
  offline WebView tests pass; receipt fixtures intentionally ignore the first
  confirmation for each account and assert retry/acceptance counts, stage
  messages, exact named PDF contents, completion and no temporary files.
- Real Vue/Element tests pass for empty results, normal download, and ignored
  first confirmation using a modeled leading-only debounce directive. The
  populated bank-script run executes the cached bank confirmation method with
  synthetic data, local Axios and Element's loading overlay. No authenticated
  bank request was made; live acceptance and the original blocking checkpoint
  still require retesting.
- Independent Release publish reports 1.1.41.0 / 1.1.41. No-device startup and
  normal-close smoke pass. Broker executable/policy hashes match the frozen
  1.1.36 payload. Other existing shared-workspace edits were preserved.

Independent test executable:
`artifacts/publish/win-x64-psbc-receipt-confirm-fix-20261112/UsbWebLauncher.App.exe`.
No formal installer, commit, shortcut replacement or broker registration was
performed.

## 1.1.41 Stable Release Promotion (2026-11-13)

The requested formal release includes all shared-workspace source changes:
PSBC statement/receipt PDF exports and confirmation handling, current-company
detection, statement filename preview/copy, and the existing download-directory
action. The independent test executable above remains available separately.

Build the stable Windows x64 installer from the committed, clean checkout with
`build/build.ps1 -ReleaseSequence 41` and the pinned Inno Setup compiler.
Keep `build/version.json` at its sequence-based base version; the installer,
App and broker receive effective version `1.1.41`. Release output belongs in
`artifacts/releases/1.1.41`; generated binaries and local banking data remain
outside Git. The generated release manifest records the actual source commit,
automated validation results, installer hash and signing status.

This promotion does not assert authenticated bank acceptance or clean-machine
installation acceptance. It does not replace shortcuts, install/register the
broker, or publish a GitHub release.
