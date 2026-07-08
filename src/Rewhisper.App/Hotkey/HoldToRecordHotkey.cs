using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Rewhisper.App.Hotkey;

/// <summary>
/// Global hold-to-record hotkey (§7): key-down of the chord starts recording, key-up
/// stops. Default chord is Ctrl+Win (alt: Win+Alt). Implemented with a WH_KEYBOARD_LL
/// low-level hook so it works no matter which app has focus, and is installed on the WPF
/// UI thread (which owns a message pump). Keys are observed, not swallowed, in Stage 1.
///
/// The hook callback must be cheap: it only raises <see cref="Pressed"/> / <see cref="Released"/>.
/// The (slow) transcribe+rewrite work is started by the handler off this thread.
/// </summary>
public sealed class HoldToRecordHotkey : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;

    private readonly LowLevelKeyboardProc _proc;
    private nint _hookId;
    private bool _ctrlDown;
    private bool _winDown;
    private bool _recording;

    public HoldToRecordHotkey()
    {
        _proc = HookCallback; // keep the delegate alive for the hook's lifetime
    }

    /// <summary>Chord fully pressed: begin recording.</summary>
    public event Action? Pressed;

    /// <summary>Chord released after being pressed: stop recording.</summary>
    public event Action? Released;

    public void Install()
    {
        if (_hookId != 0) return;
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        using var module = process.MainModule!;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module.ModuleName), 0);
        if (_hookId == 0)
            throw new InvalidOperationException("Failed to install the global keyboard hook.");
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            int msg = (int)wParam;
            int vk = Marshal.ReadInt32(lParam);
            bool isDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool isUp = msg is WM_KEYUP or WM_SYSKEYUP;

            if (isDown || isUp)
                UpdateChord(vk, isDown);
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private void UpdateChord(int vk, bool isDown)
    {
        var key = KeyInterop.KeyFromVirtualKey(vk);
        bool isCtrl = key is Key.LeftCtrl or Key.RightCtrl;
        bool isWin = vk is VK_LWIN or VK_RWIN;

        if (isCtrl) _ctrlDown = isDown;
        else if (isWin) _winDown = isDown;
        else return;

        bool chord = _ctrlDown && _winDown;
        if (chord && !_recording)
        {
            _recording = true;
            Pressed?.Invoke();
        }
        else if (!chord && _recording)
        {
            _recording = false;
            Released?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_hookId != 0)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = 0;
        }
    }

    private delegate nint LowLevelKeyboardProc(int nCode, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern nint SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, nint hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(nint hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern nint GetModuleHandle(string lpModuleName);
}
