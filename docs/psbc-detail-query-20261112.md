# PSBC Detail Query, Step 2

Extends the confirmed Home > Account Management > Detail Query navigation.
The combined export command snapshots the selected month and download directory before navigation,
reads the account list in displayed order, and queries each account once.
Dates use the existing current-year policy: first through last calendar day,
including leap years; future months are rejected before navigation.
Empty results now save PNG evidence; populated results still do not download
statements or receipts. This stage does not change the default
account, change authentication, or alter the CCB export path.

## Page Contract

Checked against the user's screenshot and public static PSBC bundle
`https://corpebankcdn.psbc.com/dist/js/chunk-da7552fa.bfefcdc4.js`
(local diagnostic copy: `artifacts/diagnostics/psbc-public-detail.js`) and
`https://corpebankcdn.psbc.com/dist/js/chunk-2f0d764a.c8d21a0f.js`
(local diagnostic copy: `artifacts/diagnostics/psbc-public-date-range.js`).
No authenticated API requests were issued during development.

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
  Populated-result statement/receipt downloads remain out of scope.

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
