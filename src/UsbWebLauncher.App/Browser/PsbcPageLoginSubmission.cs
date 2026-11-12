using UsbWebLauncher.Core.Authentication;

namespace UsbWebLauncher.App.Browser;

internal interface IPsbcPageLoginInput
{
    Task<bool> PrepareAsync(CancellationToken token);
    Task<string?> CheckAsync(int length, CancellationToken token);
    bool Send(ClientCertificatePin pin, CancellationToken token);
    Task<bool> SendAsync(ClientCertificatePin pin, CancellationToken token) =>
        Task.FromResult(Send(pin, token));
    Task<string?> SubmitAsync(int length, CancellationToken token);
    Task ReleaseAsync();
}

internal static class PsbcPageLoginSubmission
{
    internal static async Task<CertificateLoginResult> RunAsync(IPsbcPageLoginInput input,
        ClientCertificatePin pin, CancellationToken token,
        TimeSpan? acknowledgementTimeout = null, TimeSpan? activationDelay = null,
        Action<PsbcPageLoginDiagnostics.Sample>? observe = null)
    {
        var diagnostics = new PsbcPageLoginDiagnostics(observe);
        var stage = PsbcInputStage.Preparation;
        var length = pin.AsMemory().Length;
        if (length is < 6 or > 20)
        {
            diagnostics.Record(stage, PsbcInputOutcome.Unsupported);
            return CertificateLoginResult.Unsupported;
        }
        try
        {
            diagnostics.Record(stage, PsbcInputOutcome.Started);
            token.ThrowIfCancellationRequested();
            if (!await input.PrepareAsync(token))
            {
                diagnostics.Record(stage, PsbcInputOutcome.Failed);
                return CertificateLoginResult.InputNotReady;
            }
            diagnostics.Record(stage, PsbcInputOutcome.Prepared);
            stage = PsbcInputStage.Activation;
            diagnostics.Record(stage, PsbcInputOutcome.Waiting);
            // The focus handler starts the bank's asynchronous local input service.
            await Task.Delay(activationDelay ?? TimeSpan.FromMilliseconds(350), token);
            var initial = await input.CheckAsync(length, token);
            diagnostics.Record(stage, PsbcPageLoginDiagnostics.Classify(initial));
            if (initial != "empty") return CheckFailure(initial);
            token.ThrowIfCancellationRequested();
            stage = PsbcInputStage.Sending;
            diagnostics.Record(stage, PsbcInputOutcome.Started);
            if (!await input.SendAsync(pin, token))
            {
                diagnostics.Record(stage, PsbcInputOutcome.Failed);
                return CertificateLoginResult.SendFailed;
            }
            diagnostics.Record(stage, PsbcInputOutcome.Sent);
            stage = PsbcInputStage.Acceptance;
            diagnostics.Record(stage, PsbcInputOutcome.Waiting);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(acknowledgementTimeout ?? TimeSpan.FromSeconds(5));
            try
            {
                while (true)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    var status = await input.CheckAsync(length, deadline.Token).WaitAsync(deadline.Token);
                    // A completed script task may race the deadline or ignore cancellation.
                    deadline.Token.ThrowIfCancellationRequested();
                    diagnostics.Record(stage, PsbcPageLoginDiagnostics.Classify(status));
                    if (status == "filled") break;
                    if (status is not ("empty" or "pending")) return CheckFailure(status);
                    await Task.Delay(50, deadline.Token);
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                diagnostics.Record(stage, PsbcInputOutcome.TimedOut);
                return CertificateLoginResult.AcceptanceTimeout;
            }
            token.ThrowIfCancellationRequested();
            stage = PsbcInputStage.Submission;
            diagnostics.Record(stage, PsbcInputOutcome.Started);
            var submitted = await input.SubmitAsync(length, token) == "submitted";
            diagnostics.Record(stage, submitted ? PsbcInputOutcome.Submitted : PsbcInputOutcome.Unknown);
            return submitted
                ? CertificateLoginResult.Submitted : CertificateLoginResult.SubmissionUnknown;
        }
        catch (OperationCanceledException)
        {
            diagnostics.Record(stage, stage == PsbcInputStage.Submission
                ? PsbcInputOutcome.Unknown : PsbcInputOutcome.Cancelled);
            if (stage == PsbcInputStage.Submission) return CertificateLoginResult.SubmissionUnknown;
            throw;
        }
        catch
        {
            diagnostics.Record(stage, stage == PsbcInputStage.Submission
                ? PsbcInputOutcome.Unknown : PsbcInputOutcome.Failed);
            if (stage == PsbcInputStage.Submission) return CertificateLoginResult.SubmissionUnknown;
            if (stage == PsbcInputStage.Sending) return CertificateLoginResult.SendFailed;
            throw;
        }
        finally
        {
            // Never resend keys, including after partial input or ambiguous completion.
            try { await input.ReleaseAsync(); }
            catch { diagnostics.Record(PsbcInputStage.Release, PsbcInputOutcome.Failed); }
        }
    }

    private static CertificateLoginResult CheckFailure(string? status) => status switch
    {
        "host-target-changed" or "host-focus-lost" or "page-target-changed" or
            "document-focus-lost" or "control-focus-lost" or "attempt-submitted" or
            "filled" or "pending" => CertificateLoginResult.TargetChanged,
        "waiting" or "page-not-ready" or "capture-inactive" or "capture-stopped" =>
            CertificateLoginResult.InputNotReady,
        "unsupported" or "page-unsupported" => CertificateLoginResult.Unsupported,
        _ => CertificateLoginResult.Failed
    };
}
