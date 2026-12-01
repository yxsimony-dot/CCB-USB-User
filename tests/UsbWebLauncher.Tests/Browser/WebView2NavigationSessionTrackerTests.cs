using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class WebView2NavigationSessionTrackerTests
{
    [Fact]
    public async Task ApprovedContinuation_TracksReplacementAndIgnoresOldTerminal()
    {
        using var sessions = new WebView2NavigationSessionTracker();
        Assert.True(sessions.TryBeginUntrackedNavigation(4, Task.CompletedTask));
        sessions.AllowPsbcContinuationReplacement(4);
        var binding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.True(sessions.TryBeginUntrackedNavigation(7, binding.Task));
        Assert.False(await sessions.CompleteNavigationAsync(4));
        Assert.True(sessions.TryEnterCertificateRequest(out var lease, out var actualBinding));
        Assert.Same(binding.Task, actualBinding);
        Assert.False(actualBinding.IsCompleted);
        var terminal = sessions.CompleteNavigationAsync(7);
        Assert.False(terminal.IsCompleted);
        binding.SetResult();
        lease!.Dispose();
        Assert.True(await terminal);
        Assert.False(await sessions.CompleteNavigationAsync(7));
    }

    [Fact]
    public async Task ReplacementRequiresExplicitApprovalForEachNavigation()
    {
        using var sessions = new WebView2NavigationSessionTracker();
        Assert.True(sessions.TryBeginUntrackedNavigation(4, Task.CompletedTask));
        Assert.False(sessions.TryBeginUntrackedNavigation(7, Task.CompletedTask));
        sessions.AllowPsbcContinuationReplacement(1);
        Assert.False(sessions.TryBeginUntrackedNavigation(7, Task.CompletedTask));
        sessions.AllowPsbcContinuationReplacement(4);
        Assert.False(sessions.TryBeginUntrackedNavigation(4, Task.CompletedTask));
        Assert.True(sessions.TryBeginUntrackedNavigation(7, Task.CompletedTask));
        Assert.False(sessions.TryBeginUntrackedNavigation(9, Task.CompletedTask));
        Assert.True(await sessions.CompleteNavigationAsync(7));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutstandingCertificateDeferral_CannotBeReassigned(bool terminalStarted)
    {
        using var sessions = new WebView2NavigationSessionTracker();
        Assert.True(sessions.TryBeginUntrackedNavigation(4, Task.CompletedTask));
        sessions.AllowPsbcContinuationReplacement(4);
        Assert.True(sessions.TryEnterCertificateRequest(out var lease, out _));
        var terminal = terminalStarted ? sessions.CompleteNavigationAsync(4) : null;
        Assert.False(sessions.TryBeginUntrackedNavigation(7, Task.CompletedTask));
        lease!.Dispose();
        Assert.True(await (terminal ?? sessions.CompleteNavigationAsync(4)));
    }

    [Fact]
    public void DisposedTracker_CannotReplaceOrAttributeCertificate()
    {
        using var sessions = new WebView2NavigationSessionTracker();
        Assert.True(sessions.TryBeginUntrackedNavigation(4, Task.CompletedTask));
        sessions.AllowPsbcContinuationReplacement(4);
        sessions.Dispose();
        Assert.False(sessions.TryBeginUntrackedNavigation(7, Task.CompletedTask));
        Assert.False(sessions.TryEnterCertificateRequest(out _, out _));
    }
}
