# CCB FW statement download recognition

The 1.1.49 delivery below was subsequently replaced in place by 1.1.50.
See `ccb-receipt-download-20261201.md` for the receipt fix and current delivery.

## Evidence

On December 1, 2026, the statement download windows at 14:44:49 and 14:45:25
were logged with expectedTarget=false and expectedSource=true. The downloaded
PDFs' origin metadata identified this endpoint, with query strings omitted:

`https://xc.b2b3.ccb.com/NCCB/NECV6B2BMainPlat_08_FW`

The download policy accepted only LH targets. FW downloads therefore did not
enter the owned statement-download completion flow.

## Change

- Accept both LH and FW statement download targets.
- Preserve HTTPS same-origin, source-page, MIME and PDF-signature checks.
- Cover both supported CCB origins and reject malformed routes, cross-origin
  requests, userinfo, alternate ports and non-HTTPS requests.

## Verification

- Before the fix, the expanded policy suite had 5 failures and 45 passes.
- After the fix, all 2,600 non-hardware .NET tests and 494 browser tests passed.
- The no-device startup and normal-close smoke test passed.
- App and broker were published as 1.1.49.0 to
  `artifacts/publish/win-x64-ccb-fw-download-20261201`.
- The main launcher shortcut now targets the new executable.
- Removal of the 52 old publish directories was blocked by execution policy;
  those directories remain. Source, bank documents and diagnostic logs were
  not deleted.

Original logs were backed up under
`artifacts/test-results/ccb-fw-download-20261201/before-smoke`.
The passing .NET result is `non-hardware-verified.trx` in the parent directory.
The earlier `non-hardware.trx` includes environment failures caused by dotnet
missing from child-process PATH; the verified run corrected that environment.

Real bank export still requires user verification. Open the updated shortcut
and update the authentication component using the environment-install action
to refresh executable bindings before retrying the export. No real bank
authentication, PIN retry or protected broker installation was performed.
