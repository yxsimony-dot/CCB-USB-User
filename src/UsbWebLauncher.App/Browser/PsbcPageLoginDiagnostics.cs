using System.Diagnostics;

namespace UsbWebLauncher.App.Browser;

internal enum PsbcInputStage { Preparation, Activation, Sending, Acceptance, Submission, Release }
internal enum PsbcInputOutcome
{
    Started, Prepared, Waiting, Empty, Partial, Complete, Sent, Submitted,
    Unsupported, Failed, TimedOut, Cancelled, Unknown,
    HostTargetChanged, HostFocusLost, PageNotReady, PageUnsupported, PageTargetChanged,
    AttemptSubmitted, AttemptNotStarted, DocumentFocusLost, ControlFocusLost,
    CaptureInactive, CaptureStopped, InvalidRequest, InvalidFeedback, ScriptFailed
}

internal sealed class PsbcPageLoginDiagnostics(Action<PsbcPageLoginDiagnostics.Sample>? observer = null)
{
    internal sealed record Sample(string Stage, string Outcome, long ElapsedMs);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private PsbcInputStage? _stage;
    private PsbcInputOutcome? _outcome;

    internal void Record(PsbcInputStage stage, PsbcInputOutcome outcome)
    {
        if (!Enum.IsDefined(stage) || !Enum.IsDefined(outcome) ||
            (_stage == stage && _outcome == outcome)) return;
        if (_stage != stage) _clock.Restart();
        _stage = stage;
        _outcome = outcome;
        var sample = new Sample(stage.ToString(), outcome.ToString(), _clock.ElapsedMilliseconds);
        try
        {
            if (observer is null) CertificateLoginDiagnostics.Write("psbc-page-input-state", sample);
            else observer(sample);
        }
        catch { /* Observation must not affect authentication. */ }
    }

    internal static PsbcInputOutcome Classify(string? status) => status switch
    {
        "empty" => PsbcInputOutcome.Empty,
        "pending" => PsbcInputOutcome.Partial,
        "filled" => PsbcInputOutcome.Complete,
        "waiting" => PsbcInputOutcome.Waiting,
        "unsupported" => PsbcInputOutcome.Unsupported,
        "failed" => PsbcInputOutcome.Failed,
        "host-target-changed" => PsbcInputOutcome.HostTargetChanged,
        "host-focus-lost" => PsbcInputOutcome.HostFocusLost,
        "page-not-ready" => PsbcInputOutcome.PageNotReady,
        "page-unsupported" => PsbcInputOutcome.PageUnsupported,
        "page-target-changed" => PsbcInputOutcome.PageTargetChanged,
        "attempt-submitted" => PsbcInputOutcome.AttemptSubmitted,
        "attempt-not-started" => PsbcInputOutcome.AttemptNotStarted,
        "document-focus-lost" => PsbcInputOutcome.DocumentFocusLost,
        "control-focus-lost" => PsbcInputOutcome.ControlFocusLost,
        "capture-inactive" => PsbcInputOutcome.CaptureInactive,
        "capture-stopped" => PsbcInputOutcome.CaptureStopped,
        "invalid-request" => PsbcInputOutcome.InvalidRequest,
        "invalid-feedback" => PsbcInputOutcome.InvalidFeedback,
        "script-failed" => PsbcInputOutcome.ScriptFailed,
        _ => PsbcInputOutcome.Unknown
    };

    internal static string InspectionStatus(string? status) => status switch
    {
        "ready" or "waiting" or "unsupported" or "failed" => status,
        _ => "unknown"
    };
}
