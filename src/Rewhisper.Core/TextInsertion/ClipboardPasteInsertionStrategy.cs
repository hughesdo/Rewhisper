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

    public ClipboardPasteInsertionStrategy(IClipboardStrategy clipboard)
    {
        _clipboard = clipboard;
    }

    public async Task<InsertionResult> InsertAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text)) return InsertionResult.Failed;

        _clipboard.SetText(text);

        // Give the foreground app a moment to observe the new clipboard content, then paste.
        await Task.Delay(40, cancellationToken).ConfigureAwait(false);

        bool pasted = TrySendCtrlV();
        // Either way the dictated text stays on the clipboard (no restore).
        return pasted ? InsertionResult.Inserted : InsertionResult.LeftOnClipboard;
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
