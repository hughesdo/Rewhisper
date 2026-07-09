using System.Runtime.InteropServices;
using System.Text;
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
///
/// An optional <c>log</c> callback records exactly what happens (target window, foreground
/// before/after re-focus, held modifiers, SendInput result) so paste failures are diagnosable.
/// </summary>
public sealed class ClipboardPasteInsertionStrategy : ITextInsertionStrategy
{
    private readonly IClipboardStrategy _clipboard;
    private readonly Action<string>? _log;
    private nint _target;

    public ClipboardPasteInsertionStrategy(IClipboardStrategy clipboard, Action<string>? log = null)
    {
        _clipboard = clipboard;
        _log = log;
    }

    /// <summary>
    /// Record the window that should receive the paste — the foreground window at the moment
    /// dictation starts (before the overlay shows). Call this on the hotkey key-down.
    /// </summary>
    public void CaptureForegroundTarget()
    {
        _target = GetForegroundWindow();
        _log?.Invoke($"[paste] captured target: {Describe(_target)}");
    }

    public async Task<InsertionResult> InsertAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text)) return InsertionResult.Failed;

        _clipboard.SetText(text);
        _log?.Invoke($"[paste] fg before re-focus: {Describe(GetForegroundWindow())}");

        RestoreTargetForeground();

        // Give the foreground app a moment to observe the new clipboard + focus, then paste.
        await Task.Delay(80, cancellationToken).ConfigureAwait(false);

        _log?.Invoke($"[paste] fg at paste: {Describe(GetForegroundWindow())}; modifiers: {HeldModifiers()}");

        bool pasted = TrySendCtrlV();
        _log?.Invoke($"[paste] result: {(pasted ? "Inserted" : "LeftOnClipboard")}");
        return pasted ? InsertionResult.Inserted : InsertionResult.LeftOnClipboard;
    }

    /// <summary>
    /// Bring the captured target window back to the foreground so Ctrl+V lands there.
    /// SetForegroundWindow is blocked unless the caller shares input state with the current
    /// foreground thread, so we attach our input thread to BOTH the current foreground thread
    /// and the target thread, relax the foreground-lock timeout, then set foreground. This is
    /// the canonical "force foreground window" bypass.
    /// </summary>
    private void RestoreTargetForeground()
    {
        if (_target == 0 || !IsWindow(_target)) { _log?.Invoke("[paste] no valid target to re-focus."); return; }
        if (GetForegroundWindow() == _target) { _log?.Invoke("[paste] target already focused."); return; }

        nint fg = GetForegroundWindow();
        uint fgThread = GetWindowThreadProcessId(fg, out _);
        uint targetThread = GetWindowThreadProcessId(_target, out _);
        uint thisThread = GetCurrentThreadId();

        // Temporarily drop the foreground-lock timeout so SetForegroundWindow is honored.
        SystemParametersInfo(SPI_GETFOREGROUNDLOCKTIMEOUT, 0, out nint prevTimeout, 0);
        SystemParametersInfo(SPI_SETFOREGROUNDLOCKTIMEOUT, 0, 0, SPIF_SENDCHANGE);

        bool a1 = fgThread != thisThread && AttachThreadInput(thisThread, fgThread, true);
        bool a2 = targetThread != thisThread && targetThread != fgThread && AttachThreadInput(thisThread, targetThread, true);
        bool ok;
        int err;
        try
        {
            ShowWindow(_target, SW_SHOW);
            BringWindowToTop(_target);
            ok = SetForegroundWindow(_target);
            err = Marshal.GetLastWin32Error();
        }
        finally
        {
            if (a1) AttachThreadInput(thisThread, fgThread, false);
            if (a2) AttachThreadInput(thisThread, targetThread, false);
            SystemParametersInfo(SPI_SETFOREGROUNDLOCKTIMEOUT, 0, prevTimeout, SPIF_SENDCHANGE);
        }
        _log?.Invoke($"[paste] SetForegroundWindow -> {ok} (attach fg={a1}, target={a2}, err={err})");
    }

    private const uint SPI_GETFOREGROUNDLOCKTIMEOUT = 0x2000;
    private const uint SPI_SETFOREGROUNDLOCKTIMEOUT = 0x2001;
    private const uint SPIF_SENDCHANGE = 0x02;
    private const int SW_SHOW = 5;

    private bool TrySendCtrlV()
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
        int err = Marshal.GetLastWin32Error();
        _log?.Invoke($"[paste] SendInput sent {sent}/{inputs.Length} (err={err})");
        return sent == inputs.Length;
    }

    private static INPUT KeyInput(ushort vk, uint flags) => new()
    {
        type = 1, // INPUT_KEYBOARD
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } },
    };

    /// <summary>Which of Ctrl/Alt/Shift/Win are currently physically down (diagnostic).</summary>
    private static string HeldModifiers()
    {
        var held = new List<string>();
        if (Down(0x11)) held.Add("Ctrl");
        if (Down(0x12)) held.Add("Alt");
        if (Down(0x10)) held.Add("Shift");
        if (Down(0x5B) || Down(0x5C)) held.Add("Win");
        return held.Count == 0 ? "none" : string.Join("+", held);
        static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    private static string Describe(nint hwnd)
    {
        if (hwnd == 0) return "0 (none)";
        var title = new StringBuilder(160);
        GetWindowText(hwnd, title, title.Capacity);
        var cls = new StringBuilder(96);
        GetClassName(hwnd, cls, cls.Capacity);
        GetWindowThreadProcessId(hwnd, out uint pid);
        string proc;
        try { proc = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; }
        catch { proc = "?"; }
        return $"hwnd={hwnd}, proc={proc}(pid {pid}), class='{cls}', title='{Trim(title.ToString())}'";
    }

    private static string Trim(string s) => s.Length <= 40 ? s : s[..40] + "…";

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll", SetLastError = true)] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(nint hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hWnd, int nCmdShow);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint param, out nint value, uint winIni);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint param, nint value, uint winIni);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hWnd, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hWnd, StringBuilder text, int count);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    /// <summary>
    /// Marshaled size of the INPUT struct, which MUST equal the OS's sizeof(INPUT)
    /// (40 on x64, 28 on x86) or SendInput fails with ERROR_INVALID_PARAMETER. Exposed for
    /// a regression test — the struct compiles fine at the wrong size, the bug is runtime-only.
    /// </summary>
    internal static int MarshaledInputSize => Marshal.SizeOf<INPUT>();

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion U; }

    // The union MUST be sized to its largest member (MOUSEINPUT), or Marshal.SizeOf<INPUT>
    // is too small and SendInput fails with ERROR_INVALID_PARAMETER (87) sending 0 events.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
}
