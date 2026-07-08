using System.Runtime.InteropServices;
using Rewhisper.Core.Abstractions;

namespace Rewhisper.Core.TextInsertion;

/// <summary>
/// Win32 clipboard save/set/restore (§8). Preserves the user's existing clipboard TEXT
/// across a dictation. Stage 1 handles CF_UNICODETEXT only; non-text payloads (images,
/// file drops) are not round-tripped yet. Must be called from the app's UI thread, which
/// owns a message pump (the clipboard is a per-thread, windowed resource).
/// </summary>
public sealed class Win32ClipboardStrategy : IClipboardStrategy
{
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

    public object? Save()
    {
        if (!TryOpen()) return null;
        try
        {
            nint handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == 0) return null;

            nint ptr = GlobalLock(handle);
            if (ptr == 0) return null;
            try
            {
                return Marshal.PtrToStringUni(ptr);
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    public void SetText(string text)
    {
        if (!TryOpen()) return;
        try
        {
            EmptyClipboard();
            nint hGlobal = AllocString(text);
            if (hGlobal != 0 && SetClipboardData(CF_UNICODETEXT, hGlobal) == 0)
            {
                // Ownership not transferred on failure; free our copy.
                GlobalFree(hGlobal);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    public void Restore(object? saved)
    {
        if (saved is string text) SetText(text);
    }

    private static nint AllocString(string text)
    {
        int bytes = (text.Length + 1) * 2; // UTF-16 + null terminator
        nint hGlobal = GlobalAlloc(GMEM_MOVEABLE, bytes);
        if (hGlobal == 0) return 0;

        nint dest = GlobalLock(hGlobal);
        if (dest == 0) { GlobalFree(hGlobal); return 0; }
        try
        {
            byte[] src = System.Text.Encoding.Unicode.GetBytes(text + '\0');
            Marshal.Copy(src, 0, dest, src.Length);
        }
        finally
        {
            GlobalUnlock(hGlobal);
        }
        return hGlobal;
    }

    private static bool TryOpen()
    {
        // The clipboard may be briefly locked by another process; retry a few times.
        for (int i = 0; i < 10; i++)
        {
            if (OpenClipboard(0)) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(nint hWndNewOwner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern nint GetClipboardData(uint uFormat);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetClipboardData(uint uFormat, nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalAlloc(uint uFlags, nint dwBytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalFree(nint hMem);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalLock(nint hMem);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalUnlock(nint hMem);
}
