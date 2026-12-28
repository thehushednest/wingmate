using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Wingmate.Core;

namespace Wingmate;

/// <summary>Text found in a picture, in pixels of that picture.</summary>
sealed record Seen(string Text, double Left, double Top, double Right, double Bottom)
{
    public int X => (int)((Left + Right) / 2);
    public int Y => (int)((Top + Bottom) / 2);
}

/// <summary>Reads text from pictures, for apps that do not describe their contents. Part of Windows; nothing leaves this computer.</summary>
static class Eyes
{
    static readonly Lazy<OcrEngine?> Engine = new(() =>
        OcrEngine.TryCreateFromUserProfileLanguages() ?? (OcrEngine.AvailableRecognizerLanguages is { Count: > 0 } l ? OcrEngine.TryCreateFromLanguage(l[0]) : null));
    public static string? Language => Engine.Value?.RecognizerLanguage.LanguageTag;
    public static int MaxSide => (int)Math.Min(2400, OcrEngine.MaxImageDimension);

    public static List<Seen> Read(Shot s)
    {
        var engine = Engine.Value ?? throw new WingError("Windows has no text recognition for the installed languages");
        var img = s.Image.Format == PixelFormats.Bgra32 ? s.Image : new FormatConvertedBitmap(s.Image, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[s.Width * s.Height * 4];
        img.CopyPixels(bytes, s.Width * 4, 0);
        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, s.Width, s.Height, BitmapAlphaMode.Ignore);
        var r = engine.RecognizeAsync(bmp).AsTask().GetAwaiter().GetResult();
        return r.Lines.Where(l => l.Words.Count > 0 && l.Text.Any(char.IsLetterOrDigit)).Select(l => new Seen(Lines.OneLine(l.Text),
            l.Words.Min(w => w.BoundingRect.Left), l.Words.Min(w => w.BoundingRect.Top), l.Words.Max(w => w.BoundingRect.Right), l.Words.Max(w => w.BoundingRect.Bottom))).ToList();
    }
}
