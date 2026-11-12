namespace UsbWebLauncher.App.Browser;

internal sealed class PsbcManualLoginFocus
{
    private bool _finished;
    private bool _inspecting;

    public async Task<CertificateLoginPageState> InspectAsync(
        Func<Task<string?>> inspect, Func<bool> canFocus, Func<Task> focus, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_finished) return CertificateLoginPageState.ManualLogin;
        if (_inspecting) return CertificateLoginPageState.WaitingForPage;
        _inspecting = true;
        try
        {
            if (!canFocus())
            {
                _finished = true;
                return CertificateLoginPageState.ManualLogin;
            }
            var status = await inspect();
            token.ThrowIfCancellationRequested();
            if (!canFocus()) status = "manual";
            if (status == "waiting") return CertificateLoginPageState.WaitingForPage;

            // No retry after a focus side effect, including an exception or lost script response.
            _finished = true;
            if (status == "ready") await focus();
            token.ThrowIfCancellationRequested();
            return CertificateLoginPageState.ManualLogin;
        }
        catch (OperationCanceledException)
        {
            _finished = true;
            throw;
        }
        catch
        {
            _finished = true;
            return CertificateLoginPageState.ManualLogin;
        }
        finally { _inspecting = false; }
    }
}
