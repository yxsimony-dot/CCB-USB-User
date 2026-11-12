using System.Runtime.InteropServices;
using UsbWebLauncher.Core.Authentication;
using UsbWebLauncher.Windows.Authentication.NativePrompt;

namespace UsbWebLauncher.Windows.Authentication;

// Explicit PSBC diagnostic alternative, not used by the native UKey dialog.
// keybd_event has no acknowledgement; true means dispatched, never accepted.
public sealed class WindowsWebViewEventInput
{
    private readonly IWebViewSecureInputNative _guard;
    private readonly IWebViewEventNative _events;
    private readonly WindowsWebViewSecureInput _focus;

    public WindowsWebViewEventInput() : this(new WebViewSecureInputNative(), new WebViewEventNative()) { }
    internal WindowsWebViewEventInput(IWebViewSecureInputNative guard, IWebViewEventNative events)
    {
        _guard = guard;
        _events = events;
        _focus = new WindowsWebViewSecureInput(guard);
    }

    public IntPtr Prepare(IntPtr owner, uint browserProcess) => _focus.Prepare(owner, browserProcess);
    public bool IsCurrent(IntPtr owner, uint browserProcess, IntPtr target) =>
        _focus.IsCurrent(owner, browserProcess, target);

    public async Task<bool> SendAsync(IntPtr owner, uint browserProcess, IntPtr target,
        ClientCertificatePin pin, Func<bool> sessionCurrent, CancellationToken token,
        Func<bool, Task<bool>> targetCurrent)
    {
        token.ThrowIfCancellationRequested();
        bool Current() => sessionCurrent() && IsCurrent(owner, browserProcess, target);
        // The IME query sends a bounded cross-process window message. Keep the
        // owning dispatcher pumping while WebView processes the preceding key.
        Task<bool> ImeReady() => Task.Run(() => _guard.IsInputMethodReady(target), token);
        if (!Current() || !_guard.AreModifiersReleased() || !await ImeReady() ||
            !await targetCurrent(false)) return false;
        token.ThrowIfCancellationRequested();
        if (!Current() || !_guard.AreModifiersReleased()) return false;
        using var secret = new ClearableSecretBuffer(pin.AsMemory().Span);
        var inputs = _guard.Build(secret, target);
        if (inputs is null) return false;
        var mapped = new EventKey[inputs.Length];
        var held = new bool[256];
        var sequence = new bool[256];
        try
        {
            var layout = _events.Layout(target);
            if (layout == IntPtr.Zero || inputs.Length == 0) return false;
            // Validate the entire sequence before any key side effect.
            for (var i = 0; i < inputs.Length; i++)
            {
                var key = inputs[i].Data.Keyboard;
                if (inputs[i].Type != NativePromptInput.KeyboardType || key.VirtualKey is 0 or > 254 ||
                    (key.Flags & ~NativePromptInput.KeyUpFlag) != 0) return false;
                var scan = _events.Map(key.VirtualKey, layout);
                var prefix = scan >> 8;
                if ((scan & 0xff) == 0 || prefix is not (0 or 0xe0)) return false;
                var up = (key.Flags & NativePromptInput.KeyUpFlag) != 0;
                if (sequence[key.VirtualKey] == !up) return false;
                sequence[key.VirtualKey] = !up;
                mapped[i] = new EventKey((byte)key.VirtualKey, (byte)scan,
                    key.Flags | (prefix == 0xe0 ? 1u : 0u));
            }
            if (sequence.Any(value => value)) return false;
            for (var i = 0; i < mapped.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!Current() || !await ImeReady() || !await targetCurrent(i != 0)) return false;
                token.ThrowIfCancellationRequested();
                if (!Current() || _events.Layout(target) != layout ||
                    !_events.ModifiersMatch(held[NativePromptInput.ShiftVirtualKey])) return false;
                var key = mapped[i];
                var up = (key.Flags & NativePromptInput.KeyUpFlag) != 0;
                // Retain a possible down event on exceptions so finally releases it.
                if (!up) held[key.VirtualKey] = true;
                _events.Send(key);
                if (up) held[key.VirtualKey] = false;
                if (i + 1 < mapped.Length) await _events.DelayAsync(token);
            }
            token.ThrowIfCancellationRequested();
            return Current() && await targetCurrent(true) && Current();
        }
        finally
        {
            // Only release keys from this attempt, even on focus loss/cancellation.
            foreach (var key in mapped)
            {
                if (key.VirtualKey == 0 || !held[key.VirtualKey]) continue;
                held[key.VirtualKey] = false;
                try { _events.Send(key with { Flags = key.Flags | NativePromptInput.KeyUpFlag }); }
                catch { /* No down-event retry after an ambiguous native call. */ }
            }
            Array.Clear(held);
            Array.Clear(sequence);
            Array.Clear(mapped);
            Array.Clear(inputs);
        }
    }
}

internal readonly record struct EventKey(byte VirtualKey, byte ScanCode, uint Flags);

internal interface IWebViewEventNative
{
    IntPtr Layout(IntPtr target);
    uint Map(ushort key, IntPtr layout);
    bool ModifiersMatch(bool shiftHeld);
    void Send(EventKey key);
    Task DelayAsync(CancellationToken token);
}

internal sealed class WebViewEventNative : IWebViewEventNative
{
    public IntPtr Layout(IntPtr target) => GetKeyboardLayout(GetWindowThreadProcessId(target, out _));
    public uint Map(ushort key, IntPtr layout) => MapVirtualKeyExW(key, 4, layout);
    public bool ModifiersMatch(bool shiftHeld)
    {
        if (((GetAsyncKeyState(0x10) & 0x8000) != 0) != shiftHeld) return false;
        foreach (var key in new[] { 0x11, 0x12, 0x5b, 0x5c, 0x14 })
            if ((GetAsyncKeyState(key) & 0x8000) != 0) return false;
        return true;
    }
    public void Send(EventKey key) => keybd_event(key.VirtualKey, key.ScanCode, key.Flags, UIntPtr.Zero);
    public Task DelayAsync(CancellationToken token) => Task.Delay(20, token);

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyExW(uint key, uint mapType, IntPtr layout);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
