using UsbWebLauncher.Core.Authentication;
using UsbWebLauncher.Windows.Authentication;
using UsbWebLauncher.Windows.Authentication.NativePrompt;

namespace UsbWebLauncher.Tests.Windows;

public sealed class WindowsWebViewEventInputTests
{
    private static readonly IntPtr Owner = new(10), Target = new(20);

    [Fact]
    public async Task DispatchesOnceWithBalancedKeysAndClearsBuffers()
    {
        var guard = new Guard();
        var events = new Events();
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.True(await new WindowsWebViewEventInput(guard, events)
            .SendAsync(Owner, 100, Target, pin, () => true, default, TargetReady));
        Assert.Equal(2, events.Keys.Count);
        Assert.Equal(0u, events.Keys[0].Flags);
        Assert.Equal(NativePromptInput.KeyUpFlag, events.Keys[1].Flags);
        Assert.Equal(1, events.Delays);
        Assert.Equal(events.Keys[0].VirtualKey, events.Keys[1].VirtualKey);
        AssertCleared(guard);
        Assert.Throws<ObjectDisposedException>(() => { _ = guard.Secret!.Pointer; });
        Assert.Equal(0, guard.BatchSends);
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("session")]
    [InlineData("ime")]
    [InlineData("modifiers")]
    public async Task InitialGuardFailureNeverBuildsOrSends(string failure)
    {
        var guard = new Guard();
        var events = new Events();
        if (failure == "focus") guard.Focus = IntPtr.Zero;
        if (failure == "ime") guard.Ime = false;
        if (failure == "modifiers") guard.Modifiers = false;
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.False(await new WindowsWebViewEventInput(guard, events)
            .SendAsync(Owner, 100, Target, pin, () => failure != "session", default, TargetReady));
        Assert.Empty(events.Keys);
        Assert.Null(guard.Built);
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("ime")]
    [InlineData("layout")]
    [InlineData("modifiers")]
    [InlineData("session")]
    public async Task StateChangeAfterDownOnlyReleasesAndNeverContinues(string failure)
    {
        var guard = new Guard { MoreKeys = true };
        var events = new Events();
        var current = true;
        events.OnDelay = () =>
        {
            if (failure == "focus") guard.Focus = IntPtr.Zero;
            if (failure == "ime") guard.Ime = false;
            if (failure == "layout") events.CurrentLayout = new(999);
            if (failure == "modifiers") events.Modifiers = false;
            if (failure == "session") current = false;
        };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.False(await new WindowsWebViewEventInput(guard, events)
            .SendAsync(Owner, 100, Target, pin, () => current, default, TargetReady));
        Assert.Equal(2, events.Keys.Count);
        Assert.Equal(events.Keys[0] with { Flags = NativePromptInput.KeyUpFlag }, events.Keys[1]);
        AssertCleared(guard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationReleasesOnlyThisAttemptsHeldKeys(bool afterShift)
    {
        var guard = new Guard { Shift = afterShift };
        var events = new Events();
        using var cancel = new CancellationTokenSource();
        events.OnDelay = cancel.Cancel;
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new WindowsWebViewEventInput(guard, events)
                .SendAsync(Owner, 100, Target, pin, () => true, cancel.Token, TargetReady));
        Assert.Equal(2, events.Keys.Count);
        Assert.Equal(events.Keys[0] with { Flags = NativePromptInput.KeyUpFlag }, events.Keys[1]);
        AssertCleared(guard);
    }

    [Fact]
    public async Task ExceptionDuringDownIsNotRetriedAndStillReleases()
    {
        var guard = new Guard();
        var events = new Events { ThrowOnDown = true };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new WindowsWebViewEventInput(guard, events)
                .SendAsync(Owner, 100, Target, pin, () => true, default, TargetReady));
        Assert.Equal(2, events.Keys.Count);
        Assert.Equal(NativePromptInput.KeyUpFlag, events.Keys[1].Flags);
        AssertCleared(guard);
    }

    [Theory]
    [InlineData("missing-map")]
    [InlineData("prefix")]
    [InlineData("zero-layout")]
    [InlineData("unbalanced")]
    [InlineData("duplicate-down")]
    [InlineData("unicode")]
    public async Task InvalidSequenceNeverSendsEvenCleanup(string failure)
    {
        var guard = new Guard { Invalid = failure };
        var events = new Events();
        if (failure == "missing-map") events.Mapping = 0;
        if (failure == "prefix") events.Mapping = 0xe11d;
        if (failure == "zero-layout") events.CurrentLayout = IntPtr.Zero;
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.False(await new WindowsWebViewEventInput(guard, events)
            .SendAsync(Owner, 100, Target, pin, () => true, default, TargetReady));
        Assert.Empty(events.Keys);
        AssertCleared(guard);
    }

    [Fact]
    public async Task ExtendedMappingRetainsPrefixOnRelease()
    {
        var guard = new Guard();
        var events = new Events { Mapping = 0xe01e };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.True(await new WindowsWebViewEventInput(guard, events)
            .SendAsync(Owner, 100, Target, pin, () => true, default, TargetReady));
        Assert.Equal(1u, events.Keys[0].Flags);
        Assert.Equal(3u, events.Keys[1].Flags);
        Assert.All(events.Keys, key => Assert.Equal((byte)0x1e, key.ScanCode));
    }

    [Fact]
    public async Task OwnedShiftIsDistinguishedFromUnexpectedModifiers()
    {
        var guard = new Guard { Shift = true };
        var events = new Events();
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.True(await new WindowsWebViewEventInput(guard, events)
            .SendAsync(Owner, 100, Target, pin, () => true, default, TargetReady));
        Assert.Equal(new[] { false, true, true, true }, events.ExpectedShift);
        Assert.Equal(4, events.Keys.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PageTargetChangeCannotContinueEvenWithSameNativeWindow(bool afterDown)
    {
        var guard = new Guard { MoreKeys = true };
        var events = new Events();
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.False(await new WindowsWebViewEventInput(guard, events)
            .SendAsync(Owner, 100, Target, pin, () => true, default,
                started => Task.FromResult(afterDown && !started)));
        Assert.Equal(afterDown ? 2 : 0, events.Keys.Count);
        if (afterDown)
        {
            Assert.Equal(events.Keys[0] with { Flags = NativePromptInput.KeyUpFlag }, events.Keys[1]);
            AssertCleared(guard);
        }
        else Assert.Null(guard.Built);
    }

    private static Task<bool> TargetReady(bool started) => Task.FromResult(true);

    private static void AssertCleared(Guard guard) =>
        Assert.All(guard.Built!, key => Assert.Equal(default, key));

    private sealed class Guard : IWebViewSecureInputNative
    {
        public IntPtr Focus = Target;
        public bool Ime = true, Modifiers = true, MoreKeys, Shift;
        public string? Invalid;
        public int BatchSends;
        public NativePromptInput[]? Built;
        public ClearableSecretBuffer? Secret;
        public IntPtr CaptureFocus(IntPtr owner, uint process) => Focus;
        public bool PrepareInputMethod(IntPtr target) => Ime;
        public bool IsInputMethodReady(IntPtr target) => Ime;
        public bool AreModifiersReleased() => Modifiers;
        public NativePromptInput[] Build(ClearableSecretBuffer pin, IntPtr target)
        {
            Secret = pin;
            var keys = new List<NativePromptInput>();
            if (Shift) keys.Add(NativePromptInput.VirtualKey(0x10, false));
            keys.Add(NativePromptInput.VirtualKey(0x41, false));
            if (Invalid == "duplicate-down") keys.Add(NativePromptInput.VirtualKey(0x41, false));
            if (Invalid != "unbalanced") keys.Add(NativePromptInput.VirtualKey(0x41, true));
            if (Shift) keys.Add(NativePromptInput.VirtualKey(0x10, true));
            if (MoreKeys)
            {
                keys.Add(NativePromptInput.VirtualKey(0x42, false));
                keys.Add(NativePromptInput.VirtualKey(0x42, true));
            }
            Built = keys.ToArray();
            if (Invalid == "unicode") Built[^1].Data.Keyboard.Flags |= NativePromptInput.UnicodeKeyFlag;
            return Built;
        }
        public uint Send(NativePromptInput[] inputs) { BatchSends++; throw new InvalidOperationException(); }
    }

    private sealed class Events : IWebViewEventNative
    {
        public IntPtr CurrentLayout = new(100);
        public uint Mapping = 0x1e;
        public bool Modifiers = true, ThrowOnDown;
        public int Delays;
        public Action? OnDelay;
        public List<EventKey> Keys { get; } = [];
        public List<bool> ExpectedShift { get; } = [];
        public IntPtr Layout(IntPtr target) => CurrentLayout;
        public uint Map(ushort key, IntPtr layout) => Mapping;
        public bool ModifiersMatch(bool shiftHeld) { ExpectedShift.Add(shiftHeld); return Modifiers; }
        public void Send(EventKey key)
        {
            Keys.Add(key);
            if (ThrowOnDown && (key.Flags & NativePromptInput.KeyUpFlag) == 0)
                throw new InvalidOperationException();
        }
        public Task DelayAsync(CancellationToken token)
        {
            Delays++;
            OnDelay?.Invoke();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    }
}
