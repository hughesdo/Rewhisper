using System.Runtime.InteropServices;
using Rewhisper.Core.Abstractions;

namespace Rewhisper.Core.TextInsertion;

/// <summary>
/// PRIMARY text-injection strategy (§7.1): save clipboard, set generated text, synthesize
/// Ctrl+V to the foreground window, restore the original clipboard a beat later. Every
/// target app (Word, Outlook, Teams, Chrome/Edge, Notepad) honors Ctrl+V, so this is the
/// uniform path, not a fallback. If the clipboard cannot be set, the floor is to leave the
/// text on the clipboard and let the caller toast "paste manually."
/// </summary>
public sealed class ClipboardPasteInsertionStrategy : ITextInsertionStrategy
{
    private readonly IClipboardStrategy _clipboard;
    private readonly int _restoreDelayMs;

    public ClipboardPasteInsertionStrategy(IClipboardStrategy clipboard, int restoreDelayMs = 250)
    {
        _clipboard = clipboard;
        _restoreDelayMs = restoreDelayMs;
    }

    public async Task<InsertionResult> InsertAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text)) return InsertionResult.Failed;

        object? saved = _clipboard.Save();
        _clipboard.SetText(text);

        // Give the foreground app a moment to observe the new clipboard content.
        await Task.Delay(40, cancellationToken).ConfigureAwait(false);

        bool pasted = TrySendCtrlV();
        if (!pasted)
        {
            // Floor (§7.1): leave text on the clipboard; do NOT restore over it.
            return InsertionResult.LeftOnClipboard;
        }

        // Restore the user's original clipboard after the paste has been consumed.
        await Task.Delay(_restoreDelayMs, cancellationToken).ConfigureAwait(false);
        _clipboard.Restore(saved);
        return InsertionResult.Inserted;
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
