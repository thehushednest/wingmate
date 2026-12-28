using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wingmate.Core;

namespace Wingmate;

sealed record Shot(BitmapSource Image, byte[] Jpeg, int Width, int Height, RECT Area)
{
    /// Every visible window of an app that may not be read, including untitled ones.
    static List<RECT> Private(Policy policy)
    {
        var l = new List<RECT>();
        Native.EnumWindows((h, _) =>
        {
            if (Native.IsWindowVisible(h) && !Native.IsIconic(h) && !Native.Cloaked(h) && !policy.CanRead(Apps.Identity(h, Apps.PidOf(h)))) l.Add(Native.Frame(h));
            return true;
        }, IntPtr.Zero);
        return l;
    }

    static Shot From(IntPtr bmp, RECT area, int maxSide, double enlarge)
    {
        BitmapSource img = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var scale = Math.Min(enlarge, (double)maxSide / Math.Max(area.Width, area.Height));
        if (scale != 1) img = new TransformedBitmap(img, new ScaleTransform(scale, scale));
        // A copy of its own, because the original is thrown away right after this.
        img = new CachedBitmap(img, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        img.Freeze();
        var enc = new JpegBitmapEncoder { QualityLevel = 70 };
        enc.Frames.Add(BitmapFrame.Create(img));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return new Shot(img, ms.ToArray(), img.PixelWidth, img.PixelHeight, area);
    }
    /// One window by itself, even when others cover it, so nobody is disturbed. Enlarged, because small text is hard to recognise.
    public static Shot Window(IntPtr h, int maxSide)
    {
        Native.GetWindowRect(h, out var whole);
        var area = Native.Frame(h).Intersect(whole);
        if (area.Width < 2 || area.Height < 2 || Native.IsIconic(h)) throw new WingError("the window is minimized");
        IntPtr screen = Native.GetDC(IntPtr.Zero), dc = Native.CreateCompatibleDC(screen), cut = Native.CreateCompatibleDC(screen);
        IntPtr all = Native.CreateCompatibleBitmap(screen, whole.Width, whole.Height), part = Native.CreateCompatibleBitmap(screen, area.Width, area.Height);
        IntPtr old = Native.SelectObject(dc, all), old2 = Native.SelectObject(cut, part);
        try
        {
            // 2 also asks for what the graphics card draws.
            if (!Native.PrintWindow(h, dc, 2)) throw new WingError("the window gave no picture");
            Native.BitBlt(cut, 0, 0, area.Width, area.Height, dc, area.Left - whole.Left, area.Top - whole.Top, 0x00CC0020);
            Native.SelectObject(cut, old2); old2 = IntPtr.Zero;
            return From(part, area, maxSide, 2);
        }
        finally
        {
            if (old2 != IntPtr.Zero) Native.SelectObject(cut, old2);
            Native.SelectObject(dc, old);
            Native.DeleteObject(all); Native.DeleteObject(part); Native.DeleteDC(dc); Native.DeleteDC(cut); Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public static Shot Take(RECT area, Policy policy)
    {
        area = area.Intersect(Native.VirtualScreen);
        if (area.Width < 2 || area.Height < 2) throw new WingError("window is off screen");
        Ui.Hide();
        IntPtr screen = Native.GetDC(IntPtr.Zero), dc = Native.CreateCompatibleDC(screen), bmp = Native.CreateCompatibleBitmap(screen, area.Width, area.Height);
        var old = Native.SelectObject(dc, bmp);
        var selected = true;
        try
        {
            // Look before and after, so a window that opens or moves during the capture is covered too.
            var hide = Private(policy);
            if (!Native.BitBlt(dc, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, 0x00CC0020)) throw new WingError("Windows refused the screenshot");
            hide.AddRange(Private(policy));
            foreach (var r in hide)
            {
                var q = new RECT { Left = r.Left - area.Left, Top = r.Top - area.Top, Right = r.Right - area.Left, Bottom = r.Bottom - area.Top };
                Native.FillRect(dc, ref q, Native.GetStockObject(4));
            }
            Native.SelectObject(dc, old); selected = false;
            return From(bmp, area, 1400, 1);
        }
        finally
        {
            if (selected) Native.SelectObject(dc, old);
            Native.DeleteObject(bmp); Native.DeleteDC(dc); Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
