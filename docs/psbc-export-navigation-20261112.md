# PSBC Export Navigation, Step 1

Scope: for the Postal Savings Bank selection only, the existing combined export
button clicks the top Home navigation, waits for Home, opens Account Management
by its mouseenter handler, and clicks Account Query > Detail Query. It stops
there. No date, account, query, download, or receipt operation is implemented.
The CCB export path is unchanged.

The selectors and routes were checked against the locally saved bank public
bundle at `artifacts/diagnostics/psbc-public-app.js` and the user's screenshot:

- Top navigation: `.menu-header-div-new .ui-menu-item`.
- Home: `#/index`, active top navigation, visible main container, no loading mask.
- Expanded menu: `.ui-submenu-popover-new.visible`.
- Account Query grouping: `.ui-submenu-up` and its sibling descendants.
- Detail Query: `#/eBank/AccManage/AccQ/DetailedQ`.
- Menu labels ignore the bank's nested recommendation badges.

Each run consumes Home, hover, and Detail Query actions before invoking bank
handlers. Stages have 30-second bounds and respect session cancellation. Hidden,
disabled, duplicate, wrong-origin, and login targets are rejected or time out.
Cleanup removes only the run state, without navigating.

Verification:

- 15 new synthetic DOM tests passed; all 373 browser tests passed.
- All 2417 non-Hardware .NET tests passed, including six new navigation cases.
- Release publish succeeded. Existing NuGet vulnerability-feed warnings remain.
- The independent 1.1.31 test package reached Smoke Ready and exited normally.
- Its broker and broker policy are byte-identical copies from the prior 1.1.30
  manual-focus package; no broker registration or installation was performed.
- Existing application packages and the root shortcut were not replaced.

Test executable:
`artifacts/publish/win-x64-psbc-export-navigation-20261112/UsbWebLauncher.App.exe`.
This new path may require Install Environment to refresh the local broker binding.
Live authenticated bank navigation still requires user verification. Synthetic
tests and the startup smoke test do not establish that the live page was tested.
