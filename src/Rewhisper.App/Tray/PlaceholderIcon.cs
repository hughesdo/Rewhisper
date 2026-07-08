using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Rewhisper.App.Tray;

/// <summary>
/// Generates a simple tray icon at runtime so Stage 2 has a visible tray without shipping
/// a binary asset. THIS IS A PLACEHOLDER for the [DON] tray-icon deliverable (§10, tasks.md
/// Stage 2): a teal rounded square with a white "R". Swap for the real icon when delivered.
/// </summary>
public static class PlaceholderIcon
{
    public static Icon Create(int size = 32)
    {
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var back = new SolidBrush(Color.FromArgb(255, 20, 140, 130)); // teal
            int r = Math.Max(4, size / 6);
            using (var path = RoundedRect(new Rectangle(1, 1, size - 2, size - 2), r))
                g.FillPath(back, path);

            using var font = new Font("Segoe UI", size * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var white = new SolidBrush(Color.White);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("R", font, white, new RectangleF(0, 0, size, size), sf);
        }

        nint hIcon = bmp.GetHicon();
        try
        {
            // Clone so the Icon owns managed memory; then free the native HICON.
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint handle);
}
