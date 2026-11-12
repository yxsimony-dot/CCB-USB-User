using System.IO;
using System.Security.Cryptography;

namespace UsbWebLauncher.App.Browser;

internal enum PsbcStaticScript { SecureInput, LoginBundle, JQuery }
internal enum PsbcStaticScriptResult { NotObserved, MatchesSnapshot, DifferentContent, Unavailable, TooLarge, RepeatedResponse }

// These are public static resources inspected on 2026-11-11, not login/service endpoints.
internal sealed class PsbcStaticScriptTrace : IDisposable
{
    internal const int MaximumBytes = 256 * 1024;
    private readonly Dictionary<PsbcStaticScript, Entry> _entries = new();
    private CancellationTokenSource _navigation = new();
    private bool _enabled;
    private bool _disposed;
    private int _attempts;

    internal sealed record Sample(PsbcStaticScript Script, PsbcStaticScriptResult Result);
    private sealed class Entry(Task<Stream?>? pending, PsbcStaticScriptResult? result)
    {
        internal Task<Stream?>? Pending = pending;
        internal PsbcStaticScriptResult? Result = result;
    }

    internal static PsbcStaticScript? Identify(string? uri, string? method) =>
        method != "GET" ? null : uri switch
        {
            "https://corpebankcdn.psbc.com/dist/script/writeObject.js" => PsbcStaticScript.SecureInput,
            "https://corpebankcdn.psbc.com/dist/js/chunk-a27ac326.e93cd2dc.js" => PsbcStaticScript.LoginBundle,
            "https://corpebankcdn.psbc.com/dist/script/jquery-3.5.1.min.js" => PsbcStaticScript.JQuery,
            _ => null
        };

    internal static bool IsObservationDocument(Uri? page) => page is { IsAbsoluteUri: true } &&
        page.Scheme == "https" && page.Host == "corpebank.psbc.com" && page.Port == 443 &&
        page.UserInfo.Length == 0 && page.AbsolutePath == "/" && page.Query.Length == 0 &&
        page.Fragment is "" or "#" or "#/" or "#/login" or "#/login?tab=ukeyLogin";

    internal void Reset(Uri? page)
    {
        if (_disposed) return;
        _navigation.Cancel();
        _navigation.Dispose();
        _navigation = new();
        DiscardEntries();
        _enabled = IsObservationDocument(page);
    }

    internal void UpdateDocument(PsbcTraceNavigationState state, Uri? page)
    {
        // The route may change during parsing, before the first ready snapshot.
        // Only retain future response handles here; reads still require HTTP 200.
        _enabled = !_disposed &&
            state is (PsbcTraceNavigationState.Navigating or
                PsbcTraceNavigationState.WaitingForLogin or PsbcTraceNavigationState.Ready) &&
            IsObservationDocument(page);
    }

    internal void Record(string? uri, string? method, int status, string? contentType,
        Func<Task<Stream>> open)
    {
        if (_disposed || !_enabled || Identify(uri, method) is not { } script) return;
        if (_entries.TryGetValue(script, out var existing))
        {
            if (existing.Pending is { } pending) _ = DisposeLateStreamAsync(pending);
            existing.Pending = null;
            existing.Result = PsbcStaticScriptResult.RepeatedResponse;
            return;
        }
        // Do not retain response objects for errors, redirects or non-script content.
        var javascript = contentType?.Split(';', 2)[0].Trim().ToLowerInvariant()
            is "application/javascript" or "text/javascript" or "application/x-javascript";
        var canRead = status == 200 && javascript && _attempts < 12;
        if (canRead) _attempts++;
        // WebView requires requesting the stream inside the response event. Retain
        // only its handle here; consume no bytes before the document's HTTP 200 gate.
        _entries.Add(script, new(canRead ? OpenStreamAsync(open) : null,
            canRead ? null : PsbcStaticScriptResult.Unavailable));
    }

    private static async Task<Stream?> OpenStreamAsync(Func<Task<Stream>> open)
    {
        try { return await open(); }
        catch { return null; }
    }

    // The WPF caller only invokes this after the allowed top-level document completes with HTTP 200.
    internal async Task<IReadOnlyList<Sample>> SnapshotAsync(PsbcTraceNavigationState documentState,
        CancellationToken token, Uri? currentPage)
    {
        if (_disposed || documentState != PsbcTraceNavigationState.Ready ||
            !WpfPsbcCertificateLoginPage.IsAllowedPage(currentPage)) return [];
        token.ThrowIfCancellationRequested();
        // A completed document may reach the login route without another navigation
        // start. Re-arm here, but do not recover or refetch responses missed earlier.
        _enabled = true;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _navigation.Token);
        var currentToken = linked.Token;
        foreach (var pair in _entries.ToArray())
        {
            currentToken.ThrowIfCancellationRequested();
            var entry = pair.Value;
            if (entry.Pending is not { } pending) continue;
            entry.Pending = null;
            var result = await ReadAsync(pair.Key, pending, currentToken);
            currentToken.ThrowIfCancellationRequested();
            // Another response may arrive while the original stream is pending.
            entry.Result ??= result;
        }
        currentToken.ThrowIfCancellationRequested();
        return Enum.GetValues<PsbcStaticScript>().Select(script => new Sample(script,
            _entries.TryGetValue(script, out var entry)
                ? entry.Result ?? PsbcStaticScriptResult.Unavailable
                : PsbcStaticScriptResult.NotObserved)).ToArray();
    }

    private static async Task<PsbcStaticScriptResult> ReadAsync(PsbcStaticScript script,
        Task<Stream?> pending, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        Stream? stream = null;
        Task<PsbcStaticScriptResult>? comparison = null;
        try
        {
            deadline.Token.ThrowIfCancellationRequested();
            stream = await pending.WaitAsync(deadline.Token);
            if (stream is null) return PsbcStaticScriptResult.Unavailable;
            var readToken = deadline.Token;
            comparison = Task.Run(() => CompareAsync(script, stream, readToken), readToken);
            return await comparison.WaitAsync(readToken);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return PsbcStaticScriptResult.Unavailable; }
        finally
        {
            if (stream is not null && comparison is { IsCompleted: false })
                _ = DisposeAfterComparisonAsync(comparison, stream);
            else if (stream is not null) stream.Dispose();
            else _ = DisposeLateStreamAsync(pending);
        }
    }

    private static async Task DisposeLateStreamAsync(Task<Stream?> pending)
    {
        try { (await pending)?.Dispose(); }
        catch { }
    }

    private static async Task DisposeAfterComparisonAsync(Task comparison, Stream stream)
    {
        try { await comparison; }
        catch { }
        finally
        {
            try { stream.Dispose(); }
            catch { }
        }
    }

    private void DiscardEntries()
    {
        foreach (var entry in _entries.Values)
            if (entry.Pending is { } pending) _ = DisposeLateStreamAsync(pending);
        _entries.Clear();
    }

    internal static async Task<PsbcStaticScriptResult> CompareAsync(PsbcStaticScript script,
        Stream stream, CancellationToken token)
    {
        var buffer = new byte[8192];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            var total = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var read = await stream.ReadAsync(buffer.AsMemory(0,
                    Math.Min(buffer.Length, MaximumBytes + 1 - total)), token);
                if (read == 0) break;
                total += read;
                if (total > MaximumBytes) return PsbcStaticScriptResult.TooLarge;
                hash.AppendData(buffer, 0, read);
            }
            return ClassifyDigest(script, hash.GetHashAndReset());
        }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }

    internal static PsbcStaticScriptResult ClassifyDigest(PsbcStaticScript script, ReadOnlySpan<byte> digest)
    {
        var expected = script switch
        {
            PsbcStaticScript.SecureInput => "8557E762400DA68C578747079B26CEF1BBE427394710D90F447114AC5BBA004F",
            PsbcStaticScript.LoginBundle => "234B3E5A1D1C06FAD1FCD34B2A9180CDF79D17F91EE24992AB12317559495AA7",
            PsbcStaticScript.JQuery => "F7F6A5894F1D19DDAD6FA392B2ECE2C5E578CBF7DA4EA805B6885EB6985B6E3D",
            _ => null
        };
        if (expected is null || digest.Length != 32) return PsbcStaticScriptResult.Unavailable;
        return digest.SequenceEqual(Convert.FromHexString(expected))
            ? PsbcStaticScriptResult.MatchesSnapshot : PsbcStaticScriptResult.DifferentContent;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _enabled = false;
        _navigation.Cancel();
        _navigation.Dispose();
        DiscardEntries();
    }
}
