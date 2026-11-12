using System.Text;
using System.Text.Json;
using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class PsbcStaticScriptTraceTests
{
    private const string ScriptUri = "https://corpebankcdn.psbc.com/dist/script/writeObject.js";
    private static readonly Uri Login = new("https://corpebank.psbc.com/#/login");
    private static Task<Stream> Content() =>
        Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes("SYNTHETIC_SECRET")));

    [Theory]
    [InlineData(ScriptUri, "GET", 0)]
    [InlineData("https://corpebankcdn.psbc.com/dist/js/chunk-a27ac326.e93cd2dc.js", "GET", 1)]
    [InlineData("https://corpebankcdn.psbc.com/dist/script/jquery-3.5.1.min.js", "GET", 2)]
    [InlineData(ScriptUri, "POST", null)]
    [InlineData(ScriptUri + "?account=SYNTHETIC_SECRET", "GET", null)]
    [InlineData(ScriptUri + "#SYNTHETIC_SECRET", "GET", null)]
    [InlineData("http://corpebankcdn.psbc.com/dist/script/writeObject.js", "GET", null)]
    [InlineData("https://user@corpebankcdn.psbc.com/dist/script/writeObject.js", "GET", null)]
    [InlineData("https://corpebankcdn.psbc.com:444/dist/script/writeObject.js", "GET", null)]
    [InlineData("https://corpebankcdn.psbc.com.evil.test/dist/script/writeObject.js", "GET", null)]
    [InlineData("https://corpebankcdn.psbc.com/dist/js/chunk-a27ac326.newhash.js", "GET", null)]
    [InlineData("https://corpebank.psbc.com/login", "GET", null)]
    [InlineData("http://127.0.0.1/startSafeInput", "GET", null)]
    [InlineData(null, null, null)]
    public void OnlyExactPublicScriptAddressesQualify(string? uri, string? method, int? expected) =>
        Assert.Equal((PsbcStaticScript?)expected, PsbcStaticScriptTrace.Identify(uri, method));

    [Theory]
    [InlineData("https://corpebank.psbc.com/")]
    [InlineData("https://corpebank.psbc.com/#/")]
    [InlineData("https://corpebank.psbc.com/#/login")]
    [InlineData("https://corpebank.psbc.com/#/login?tab=ukeyLogin")]
    public void AllowsOnlyObservationDocuments(string uri) =>
        Assert.True(PsbcStaticScriptTrace.IsObservationDocument(new Uri(uri)));

    [Theory]
    [InlineData("https://corpebank.psbc.com/?account=SYNTHETIC_SECRET#/login")]
    [InlineData("https://corpebank.psbc.com/#/index")]
    [InlineData("https://corpebank.psbc.com/#/login?tab=userLogin")]
    [InlineData("https://corpebank.psbc.com/other#/login")]
    [InlineData("https://user@corpebank.psbc.com/#/login")]
    [InlineData("https://corpebank.psbc.com:444/#/login")]
    [InlineData("http://corpebank.psbc.com/#/login")]
    [InlineData("https://example.com/#/login")]
    public async Task ForeignDocumentsNeverReadContent(string uri)
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(new Uri(uri));
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => throw new Exception("must not read"));
        Assert.Empty(await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, new Uri(uri)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://corpebank.psbc.com/?synthetic=1")]
    [InlineData("https://corpebank.psbc.com/#/index")]
    public async Task SuccessfulLoginAfterInitiallyDisabledCollectionReportsMissingObservations(string? initial)
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(initial is null ? null : new Uri(initial));
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => throw new Exception("must not open"));
        var navigation = new PsbcInputTraceNavigation();
        navigation.Starting(2);
        navigation.Completed(2, true, 200, Login);
        var samples = await trace.SnapshotAsync(navigation.State(Login), default, Login);
        Assert.Equal(3, samples.Count);
        Assert.All(samples, sample => Assert.Equal(PsbcStaticScriptResult.NotObserved, sample.Result));

        trace.Record(ScriptUri, "GET", 200, "text/javascript", Content);
        Assert.Equal(PsbcStaticScriptResult.DifferentContent,
            (await trace.SnapshotAsync(navigation.State(Login), default, Login))[0].Result);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task CurrentAllowedDocumentRetainsFutureResponseBeforeFirstSnapshot(int stateValue)
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(new Uri("https://corpebank.psbc.com/#/index"));
        var missedOpens = 0;
        trace.Record(ScriptUri, "GET", 200, "text/javascript",
            () => { missedOpens++; return Content(); });
        Assert.Equal(0, missedOpens);
        trace.UpdateDocument((PsbcTraceNavigationState)stateValue, Login);
        var stream = new ObservedStream(Encoding.UTF8.GetBytes("synthetic fixture"));
        var opens = 0;
        trace.Record(ScriptUri, "GET", 200, "text/javascript",
            () => { opens++; return Task.FromResult<Stream>(stream); });
        Assert.Equal(1, opens);
        Assert.Equal(0, stream.Position);
        Assert.Empty(await trace.SnapshotAsync(PsbcTraceNavigationState.Navigating, default, Login));
        Assert.Equal(0, stream.Position);
        Assert.Equal(PsbcStaticScriptResult.DifferentContent,
            (await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login))[0].Result);
        Assert.Equal(1, opens);
        Assert.Equal(0, missedOpens);
    }

    [Fact]
    public async Task DocumentUpdateNeverEnablesFailedUnknownOrForeignDocuments()
    {
        using var trace = new PsbcStaticScriptTrace();
        var opens = 0;
        foreach (var state in new[] { PsbcTraceNavigationState.Unloaded,
            PsbcTraceNavigationState.Challenge, PsbcTraceNavigationState.LoadFailed,
            PsbcTraceNavigationState.ForeignDocument, (PsbcTraceNavigationState)99 })
        {
            trace.Reset(Login);
            trace.UpdateDocument(state, Login);
            trace.Record(ScriptUri, "GET", 200, "text/javascript",
                () => { opens++; return Content(); });
            Assert.Equal(0, opens);
        }
        foreach (var page in new Uri?[] { null, new("https://example.com/#/login"),
            new("https://corpebank.psbc.com/?synthetic=1#/login"),
            new("https://corpebank.psbc.com/#/index") })
        {
            trace.Reset(Login);
            trace.UpdateDocument(PsbcTraceNavigationState.Navigating, page);
            trace.Record(ScriptUri, "GET", 200, "text/javascript",
                () => { opens++; return Content(); });
            Assert.Equal(0, opens);
        }
        Assert.All(await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login),
            sample => Assert.Equal(PsbcStaticScriptResult.NotObserved, sample.Result));
        trace.Dispose();
        trace.UpdateDocument(PsbcTraceNavigationState.Ready, Login);
        trace.Record(ScriptUri, "GET", 200, "text/javascript",
            () => { opens++; return Content(); });
        Assert.Equal(0, opens);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FailedCompletionDiscardsReenabledResponseAndRejectsLateResponses(int stateValue)
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(null);
        trace.UpdateDocument(PsbcTraceNavigationState.Navigating, Login);
        var stream = new ObservedStream(Encoding.UTF8.GetBytes("synthetic fixture"));
        var opens = 0;
        trace.Record(ScriptUri, "GET", 200, "text/javascript",
            () => { opens++; return Task.FromResult<Stream>(stream); });
        Assert.Equal(1, opens);
        Assert.Equal(0, stream.Position);
        trace.Reset(null);
        await stream.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var state = (PsbcTraceNavigationState)stateValue;
        trace.UpdateDocument(state, Login);
        trace.Record(ScriptUri, "GET", 200, "text/javascript",
            () => { opens++; return Content(); });
        Assert.Equal(1, opens);
        Assert.Empty(await trace.SnapshotAsync(state, default, Login));
        Assert.Equal(0, stream.Position);
        Assert.All(await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login),
            sample => Assert.Equal(PsbcStaticScriptResult.NotObserved, sample.Result));
    }

    [Fact]
    public async Task CancellationAfterDocumentUpdateNeverReadsRetainedResponse()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(null);
        trace.UpdateDocument(PsbcTraceNavigationState.Navigating, Login);
        var stream = new ObservedStream(Encoding.UTF8.GetBytes("synthetic fixture"));
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => Task.FromResult<Stream>(stream));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            trace.SnapshotAsync(PsbcTraceNavigationState.Ready, cancelled.Token, Login));
        trace.Dispose();
        await stream.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, stream.Position);
    }

    [Theory]
    [InlineData("https://example.com/#/login")]
    [InlineData("https://corpebank.psbc.com/?synthetic=1#/login")]
    [InlineData("https://corpebank.psbc.com/#/index")]
    [InlineData("https://corpebank.psbc.com/#/login?tab=userLogin")]
    [InlineData("https://corpebank.psbc.com/")]
    [InlineData(null)]
    public async Task EvenEnabledCollectionCannotReadOutsideExactCompletedLogin(string? page)
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        var stream = new ObservedStream(Encoding.UTF8.GetBytes("synthetic fixture"));
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => Task.FromResult<Stream>(stream));
        Assert.Empty(await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default,
            page is null ? null : new Uri(page)));
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public async Task NonReadyDocumentCannotReenableCollection()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(null);
        foreach (var state in Enum.GetValues<PsbcTraceNavigationState>().Where(x =>
            x != PsbcTraceNavigationState.Ready))
        {
            Assert.Empty(await trace.SnapshotAsync(state, default, Login));
            trace.Record(ScriptUri, "GET", 200, "text/javascript",
                () => throw new Exception("must not open"));
        }
        var samples = await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login);
        Assert.Equal(3, samples.Count);
        Assert.All(samples, sample => Assert.Equal(PsbcStaticScriptResult.NotObserved, sample.Result));
    }

    [Fact]
    public async Task CancellationCannotReenableCollection()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(null);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            trace.SnapshotAsync(PsbcTraceNavigationState.Ready, cancelled.Token, Login));
        trace.Record(ScriptUri, "GET", 200, "text/javascript",
            () => throw new Exception("must not open"));
        Assert.All(await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login),
            sample => Assert.Equal(PsbcStaticScriptResult.NotObserved, sample.Result));
    }

    [Fact]
    public async Task ChallengeContentIsDiscardedAndNotRecoveredWhenLoginBecomesReady()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        var stream = new ObservedStream(Encoding.UTF8.GetBytes("synthetic fixture"));
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => Task.FromResult<Stream>(stream));
        Assert.Empty(await trace.SnapshotAsync(PsbcTraceNavigationState.Challenge, default, Login));
        trace.Reset(null);
        await stream.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var samples = await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login);
        Assert.Equal(3, samples.Count);
        Assert.All(samples, sample => Assert.Equal(PsbcStaticScriptResult.NotObserved, sample.Result));
        Assert.Equal(0, stream.Position);
        trace.Dispose();
        Assert.Empty(await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login));
    }

    [Fact]
    public async Task RetainsStreamAtResponseButReadsOnlyAfterReadyAndNeverReopensIt()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        var calls = 0;
        var stream = new ObservedStream(Encoding.UTF8.GetBytes("synthetic fixture"));
        trace.Record(ScriptUri, "GET", 200, "application/javascript; charset=utf-8",
            () => { calls++; return Task.FromResult<Stream>(stream); });
        Assert.Equal(1, calls);
        Assert.Equal(0, stream.Position);
        Assert.Empty(await trace.SnapshotAsync(PsbcTraceNavigationState.Challenge, default, Login));
        Assert.Equal(0, stream.Position);
        var samples = await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login);
        Assert.Equal(1, calls);
        Assert.Equal(PsbcStaticScriptResult.DifferentContent, samples[0].Result);
        Assert.Equal(PsbcStaticScriptResult.NotObserved, samples[1].Result);
        Assert.Equal(samples, await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(302, "text/javascript")]
    [InlineData(412, "text/javascript")]
    [InlineData(500, "text/javascript")]
    [InlineData(200, "text/html")]
    [InlineData(200, "application/json")]
    [InlineData(200, null)]
    public async Task FailedOrNonScriptResponsesNeverOpenContent(int status, string? type)
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        trace.Record(ScriptUri, "GET", status, type, () => throw new Exception("must not read"));
        Assert.Equal(PsbcStaticScriptResult.Unavailable,
            (await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login))[0].Result);
    }

    [Fact]
    public async Task ResetDropsPendingResponseWithoutReadingIt()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        var stream = new ObservedStream(Encoding.UTF8.GetBytes("synthetic fixture"));
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => Task.FromResult<Stream>(stream));
        trace.Reset(null);
        await stream.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, stream.Position);
        Assert.Empty(await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, null));
        trace.Reset(Login);
        Assert.All(await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login), sample =>
            Assert.Equal(PsbcStaticScriptResult.NotObserved, sample.Result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDiscardsResultAndDisposesLateStream(bool dispose)
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        var pending = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => pending.Task);
        var snapshot = trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login);
        if (dispose) trace.Dispose();
        else trace.Reset(Login);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => snapshot);
        var stream = new ObservedStream([]);
        pending.SetResult(stream);
        await stream.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public async Task SessionCancellationNeverReadsContent()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        var stream = new ObservedStream(Encoding.UTF8.GetBytes("synthetic fixture"));
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => Task.FromResult<Stream>(stream));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            trace.SnapshotAsync(PsbcTraceNavigationState.Ready, cancelled.Token, Login));
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public async Task RepeatedResponsesAreAmbiguousAndNotReadAgain()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        var pending = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => pending.Task);
        var snapshot = trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login);
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => throw new Exception("must not read"));
        pending.SetResult(await Content());
        Assert.Equal(PsbcStaticScriptResult.RepeatedResponse, (await snapshot)[0].Result);
        Assert.Equal(PsbcStaticScriptResult.RepeatedResponse,
            (await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login))[0].Result);
    }

    [Fact]
    public async Task BoundsReadsAcrossNavigationResets()
    {
        using var trace = new PsbcStaticScriptTrace();
        var calls = 0;
        for (var i = 0; i < 20; i++)
        {
            trace.Reset(Login);
            trace.Record(ScriptUri, "GET", 200, "text/javascript", () => { calls++; return Content(); });
            await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login);
        }
        Assert.Equal(12, calls);
    }

    [Fact]
    public async Task SlowStreamCannotBlockObservationAndIsDisposedAfterLateReadCompletes()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        var stream = new SlowStream();
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => Task.FromResult<Stream>(stream));
        try
        {
            var result = await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login)
                .WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(PsbcStaticScriptResult.Unavailable, result[0].Result);
            Assert.False(stream.Disposed.Task.IsCompleted);
        }
        finally { stream.PendingRead.TrySetResult(0); }
        await stream.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Theory]
    [InlineData(0, "8557E762400DA68C578747079B26CEF1BBE427394710D90F447114AC5BBA004F")]
    [InlineData(1, "234B3E5A1D1C06FAD1FCD34B2A9180CDF79D17F91EE24992AB12317559495AA7")]
    [InlineData(2, "F7F6A5894F1D19DDAD6FA392B2ECE2C5E578CBF7DA4EA805B6885EB6985B6E3D")]
    public void RecognizesOnlyKnownDigests(int scriptId, string digest)
    {
        var script = (PsbcStaticScript)scriptId;
        Assert.Equal(PsbcStaticScriptResult.MatchesSnapshot,
            PsbcStaticScriptTrace.ClassifyDigest(script, Convert.FromHexString(digest)));
        Assert.Equal(PsbcStaticScriptResult.DifferentContent,
            PsbcStaticScriptTrace.ClassifyDigest(script, new byte[32]));
        Assert.Equal(PsbcStaticScriptResult.Unavailable,
            PsbcStaticScriptTrace.ClassifyDigest(script, []));
        Assert.Equal(PsbcStaticScriptResult.Unavailable,
            PsbcStaticScriptTrace.ClassifyDigest((PsbcStaticScript)99, new byte[32]));
    }

    [Fact]
    public async Task ReadsAtMostLimitPlusOneByte()
    {
        using var stream = new MemoryStream(new byte[PsbcStaticScriptTrace.MaximumBytes * 2]);
        Assert.Equal(PsbcStaticScriptResult.TooLarge,
            await PsbcStaticScriptTrace.CompareAsync(PsbcStaticScript.SecureInput, stream, default));
        Assert.Equal(PsbcStaticScriptTrace.MaximumBytes + 1, stream.Position);
    }

    [Fact]
    public async Task OnlyCategoriesReachLogEvenForSensitiveUnexpectedContentOrException()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        trace.Record(ScriptUri, "GET", 200, "text/javascript", Content);
        var sample = (await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login))[0];
        var json = PsbcInputTrace.Serialize(PsbcTraceEvent.StaticScript, 1,
            PsbcTraceNavigationState.Ready, staticScript: sample)!;
        Assert.DoesNotContain("SYNTHETIC_SECRET", json);
        Assert.DoesNotContain(ScriptUri, json);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(new[] { "Script", "Result" },
            document.RootElement.GetProperty("staticScript").EnumerateObject().Select(x => x.Name));
        trace.Reset(Login);
        trace.Record(ScriptUri, "GET", 200, "text/javascript", () => throw new IOException("SYNTHETIC_SECRET"));
        Assert.Equal(PsbcStaticScriptResult.Unavailable,
            (await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login))[0].Result);
    }

    [Fact]
    public async Task NeverReadsContentBeforeSuccessfulAllowedDocumentCompletion()
    {
        using var trace = new PsbcStaticScriptTrace();
        trace.Reset(Login);
        var calls = 0;
        var stream = new ObservedStream(Encoding.UTF8.GetBytes("synthetic fixture"));
        trace.Record(ScriptUri, "GET", 200, "text/javascript",
            () => { calls++; return Task.FromResult<Stream>(stream); });
        foreach (var state in Enum.GetValues<PsbcTraceNavigationState>().Where(x =>
            x != PsbcTraceNavigationState.Ready))
            Assert.Empty(await trace.SnapshotAsync(state, default, Login));
        Assert.Equal(1, calls);
        Assert.Equal(0, stream.Position);
        await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, default, Login);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void SerializerRejectsUnknownCategoriesAndWrongNavigationState()
    {
        var sample = new PsbcStaticScriptTrace.Sample(PsbcStaticScript.SecureInput,
            PsbcStaticScriptResult.MatchesSnapshot);
        Assert.Null(PsbcInputTrace.Serialize(PsbcTraceEvent.StaticScript, 1, PsbcTraceNavigationState.Challenge,
            staticScript: sample));
        Assert.Null(PsbcInputTrace.Serialize(PsbcTraceEvent.State, 1, PsbcTraceNavigationState.Ready,
            staticScript: sample));
        Assert.Null(PsbcInputTrace.Serialize(PsbcTraceEvent.StaticScript, 1, PsbcTraceNavigationState.Ready));
        Assert.Null(PsbcInputTrace.Serialize(PsbcTraceEvent.StaticScript, 1, PsbcTraceNavigationState.Ready,
            staticScript: sample with { Script = (PsbcStaticScript)99 }));
        Assert.Null(PsbcInputTrace.Serialize(PsbcTraceEvent.StaticScript, 1, PsbcTraceNavigationState.Ready,
            staticScript: sample with { Result = (PsbcStaticScriptResult)99 }));
    }

    private sealed class ObservedStream(byte[] bytes) : MemoryStream(bytes)
    {
        internal readonly TaskCompletionSource Disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override void Dispose(bool disposing)
        {
            // Leave the fixture readable so the test can check no bytes were consumed.
            Disposed.TrySetResult();
        }
    }

    private sealed class SlowStream : MemoryStream
    {
        internal readonly TaskCompletionSource<int> PendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(PendingRead.Task);
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Disposed.TrySetResult();
        }
    }
}
