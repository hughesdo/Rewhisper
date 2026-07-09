using System.Runtime.InteropServices;
using Rewhisper.Core.Abstractions;

namespace Rewhisper.Core.TextInsertion;

/// <summary>
/// PRIMARY text-injection strategy (§7.1): set the generated text on the clipboard and
/// synthesize Ctrl+V to the foreground window, so the result is pasted automatically. Every
/// target app (Word, Outlook, Teams, Chrome/Edge, Notepad) honors Ctrl+V, so this is the
/// uniform path, not a fallback.
///
/// Per Don's preference, the dictated text is LEFT on the clipboard (not restored): this
/// makes the auto-paste race-free (nothing overwrites the clipboard before Ctrl+V lands) and
/// lets the user paste again manually. If Ctrl+V can't be synthesized (some elevated/secure
/// windows), the floor is that the text is still on the clipboard for a manual paste.
/// </summary>
public sealed class ClipboardPasteInsertionStrategy : ITextInsertionStrategy
{
    private readonly IClipboardStrategy _clipboard;
    private nint _target;

    public ClipboardPasteInsertionStrategy(IClipboardStrategy clipboard)
    {
        _clipboard = clipboard;
    }

    /// <summary>
    /// Record the window that should receive the paste — the foreground window at the moment
    /// dictation starts (before the overlay shows). Call this on the hotkey key-down. The
    /// overlay is click-through / no-activate, but the hotkey chord (Win key) or first show
    /// can still shift foreground, so we re-focus this exact window before Ctrl+V.
    /// </summary>
    public void CaptureForegroundTarget() => _target = GetForegroundWindow();

    public async Task<InsertionResult> InsertAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text)) return InsertionResult.Failed;

        _clipboard.SetText(text);

        // Re-focus the app that had focus when dictation started, so Ctrl+V lands there and
        // not on the overlay or the desktop.
        RestoreTargetForeground();

        // Give the foreground app a moment to observe the new clipboard content, then paste.
        await Task.Delay(60, cancellationToken).ConfigureAwait(false);

        bool pasted = TrySendCtrlV();
        // Either way the dictated text stays on the clipboard (no restore).
        return pasted ? InsertionResult.Inserted : InsertionResult.LeftOnClipboard;
    }

    /// <summary>
    /// Bring the captured target window back to the foreground. SetForegroundWindow is
    /// normally blocked unless the caller owns the foreground, so we briefly attach our input
    /// thread to the target's thread — the standard way to bypass the foreground lock.
    /// </summary>
    private void RestoreTargetForeground()
    {
        if (_target == 0 || !IsWindow(_target)) return;
        if (GetForegroundWindow() == _target) return; // already focused; nothing to do

        uint targetThread = GetWindowThreadProcessId(_target, out _);
        uint thisThread = GetCurrentThreadId();
        bool attached = targetThread != thisThread && AttachThreadInput(thisThread, targetThread, true);
        try
        {
            SetForegroundWindow(_target);
        }
        finally
        {
            if (attached) AttachThreadInput(thisThread, targetThread, false);
        }
    }

    private static bool TrySendCtrlV()
    {
        const ushort VK_CONTROL = 0x11;
        const ushort VK_V = 0x56;
        const uint KEYEVENTF_KEYUP = 0x0002;

        var inputs = new INPUT[]
        {
            KeyInput(VK_CONTROL, 0),
            KeyInput(VK_V, 0),
            KeyInput(VK_V, KEYEVENTF_KEYUP),
            KeyInput(VK_CONTROL, KEYEVENTF_KEYUP),
        };

        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        return sent == inputs.Length;
    }

    private static INPUT KeyInput(ushort vk, uint flags) => new()
    {
        type = 1, // INPUT_KEYBOARD
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } },
    };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion U; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }
}
