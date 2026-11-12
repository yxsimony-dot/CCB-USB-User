using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class PsbcExportNavigationTests
{
    [Fact]
    public async Task WaitsForHomeBeforeDetailsAndAlwaysReleasesState()
    {
        var calls = new List<string>();
        var runs = new List<string>();
        var homeCalls = 0;
        var navigation = new PsbcExportNavigation((operation, run, _) =>
        {
            calls.Add(operation);
            runs.Add(run);
            return Task.FromResult(operation switch
            {
                "ensure-home" => ++homeCalls == 1 ? "waiting" : "home-ready",
                "open-details" => "details-ready",
                _ => "disposed"
            });
        }, (_, _) => Task.CompletedTask);

        await navigation.OpenAsync(_ => { }, default);

        Assert.Equal(["ensure-home", "ensure-home", "open-details", "dispose"], calls);
        Assert.Single(runs.Distinct());
    }

    [Theory]
    [InlineData("unsupported")]
    [InlineData("ambiguous")]
    [InlineData("failed")]
    public async Task HomeFailureNeverOpensDetails(string status)
    {
        var calls = new List<string>();
        var navigation = new PsbcExportNavigation((operation, _, _) =>
        {
            calls.Add(operation);
            return Task.FromResult(status);
        });
        await Assert.ThrowsAsync<StatementExportException>(() => navigation.OpenAsync(_ => { }, default));
        Assert.Equal(["ensure-home", "dispose"], calls);
    }

    [Fact]
    public async Task CancellationAfterHomeDoesNotOpenDetails()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = new List<string>();
        var navigation = new PsbcExportNavigation((operation, _, _) =>
        {
            calls.Add(operation);
            if (operation == "ensure-home") cancellation.Cancel();
            return Task.FromResult("home-ready");
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            navigation.OpenAsync(_ => { }, cancellation.Token));
        Assert.Equal(["ensure-home", "dispose"], calls);
    }

    [Fact]
    public async Task AlreadyCancelledNeverClicks()
    {
        var calls = new List<string>();
        var navigation = new PsbcExportNavigation((operation, _, _) =>
        {
            calls.Add(operation);
            return Task.FromResult("disposed");
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            navigation.OpenAsync(_ => { }, new CancellationToken(true)));
        Assert.Equal(["dispose"], calls);
    }
}
