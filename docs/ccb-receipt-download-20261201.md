# CCB receipt attachment routes without an LH suffix

## Evidence

On December 1, 2026, the 1.1.49 session recorded statement download completion
at 14:59:34. Receipt export then reached the download action at 14:59:35, but
never invoked verify-download. The bank-named PDF was saved at 14:59:36.
Its Zone.Identifier contained these addresses, without query or fragment:

- Host: `https://xc.b2b3.ccb.com/NCCB/NECV6FileDownload_08`
- Referrer: `https://xc.b2b3.ccb.com/NCCB/NECV6B2BMainPlat_08_FW`

ReceiptDownloadPolicy required an LH suffix, so the attachment was left to the
browser's default download handling while the export receiver kept waiting.
This is distinct from the statement target recognition fixed in 1.1.49.

## Change

- Accept numeric receipt attachment routes with or without the LH suffix.
- Preserve exact HTTPS origin, port, userinfo, query and fragment restrictions.
- Preserve live run/source verification, MIME filtering, PDF signature checks,
  atomic publication, cancellation and timeout behavior.
- Continue rejecting FW-suffixed receipt attachment routes; those are not the
  observed receipt endpoint.

## Verification And Delivery

- The expanded policy/receiver suite failed before the fix: 9 failed, 73 passed.
- After the fix, all 2,626 non-hardware .NET tests and 494 browser tests passed.
- Regression coverage includes both bank origins, deferred ownership,
  completion, unverified sources, invalid MIME types and invalid PDF bytes.
- App and broker were published as 1.1.50.0 into the existing
  `artifacts/publish/win-x64-ccb-fw-download-20261201` directory, replacing
  1.1.49 there without retaining another release copy.
- The existing main shortcut still targets that directory.
- The no-device startup and normal-close smoke test passed.

Results and original pre-smoke logs are under
`artifacts/test-results/ccb-receipt-download-20261201`.
Existing bank PDFs were not modified. No real authentication or export was
triggered. Real bank verification remains pending: reopen the main shortcut,
update the authentication component using the environment-install action to
refresh executable bindings, then retry export.
