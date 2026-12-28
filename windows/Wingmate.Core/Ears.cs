using System.Text.RegularExpressions;

namespace Wingmate.Core;

/// <summary>Decides from the sound alone when someone starts and stops speaking. Fed with 16 kHz mono in short frames.</summary>
public sealed class Ears
{
    public const int Rate = 16000, Frame = 800; // 50 ms
    public enum State { Waiting, Talking, Done, Silent }
    const int Start = 3, Pause = 26, Patience = 160, Longest = 1200, Lead = 8; // in frames
    readonly List<short[]> frames = [];
    double floor = 0.02;
    int loud, quiet, began = -1;
    public State Now { get; private set; }

    public State Feed(short[] f)
    {
        if (Now is State.Done or State.Silent) return Now;
        frames.Add(f);
        var v = Volume(f);
        // Follows the room: drops at once, rises slowly, so speech itself hardly lifts it.
        floor = Math.Clamp(v < floor ? v : floor * 1.005, 0.0015, 0.02);
        var speech = v > Math.Max(0.008, floor * 3);
        if (began < 0)
        {
            loud = speech ? loud + 1 : 0;
            if (loud >= Start) { began = Math.Max(0, frames.Count - Start - Lead); Now = State.Talking; }
            else if (frames.Count >= Patience) Now = State.Silent;
        }
        else
        {
            quiet = speech ? 0 : quiet + 1;
            if (quiet >= Pause || frames.Count - began >= Longest) Now = State.Done;
        }
        return Now;
    }
    public short[] Speech => began < 0 ? [] : frames.Skip(began).SelectMany(f => f).ToArray();

    public static double Volume(ReadOnlySpan<short> f)
    {
        if (f.Length == 0) return 0;
        double sum = 0;
        foreach (var s in f) sum += (double)s * s;
        return Math.Sqrt(sum / f.Length) / 32768;
    }
    /// <summary>0 to 1, for the picture.</summary>
    public static double Level(double volume) => Math.Clamp((20 * Math.Log10(Math.Max(volume, 1e-6)) + 50) / 40, 0, 1);

    public static byte[] Wav(short[] samples)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(samples.Length * 2);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return ms.ToArray();
    }
}

public static partial class Whisper
{
    public static string[] Arguments(string model, string wav, string language) => ["-m", model, "-f", wav, "-l", language.Split('-', '_')[0].ToLowerInvariant(), "-nt", "-np"];

    /// <summary>Runs whisper.cpp on this computer. The recording is deleted right after.</summary>
    public static string Hear(Settings s, short[] samples, CancellationToken stop)
    {
        var wav = Path.Combine(Path.GetTempPath(), $"wingmate-{Guid.NewGuid():N}.wav");
        try
        {
            File.WriteAllBytes(wav, Ears.Wav(samples));
            using var p = Mind.Launch(Mind.Quiet(s.WhisperExe!, Arguments(s.WhisperModel!, wav, s.Language)));
            p.StandardInput.Close();
            var error = p.StandardError.ReadToEndAsync(stop);
            var text = p.StandardOutput.ReadToEndAsync(stop);
            try { p.WaitForExitAsync(stop).Wait(TimeSpan.FromSeconds(120), stop); }
            finally { if (!p.HasExited) p.Kill(true); }
            if (p.ExitCode != 0) throw new WingError("whisper failed: " + Lines.OneLine(error.Result, 300));
            return Clean(text.Result);
        }
        finally { File.Delete(wav); }
    }

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*|♪")] private static partial Regex Noise();
    /// What the model tends to make up when it hears only noise.
    static readonly HashSet<string> Invented = ["terima kasih telah menonton", "terima kasih sudah menonton", "thanks for watching", "thank you for watching", "you"];
    /// <summary>Only the words: without remarks such as [BLANK_AUDIO] or (music).</summary>
    public static string Clean(string s)
    {
        var t = Lines.OneLine(Noise().Replace(s, " "), 4000);
        return Invented.Contains(Bare(t)) || !t.Any(char.IsLetterOrDigit) ? "" : t;
    }
    static string Bare(string s) => s.Trim().Trim('.', ',', '!', '?', ' ').ToLowerInvariant();
    static readonly HashSet<string> Goodbyes = ["selesai", "berhenti", "sudah cukup", "stop", "goodbye", "that's all"];
    public static bool Goodbye(string s) => Goodbyes.Contains(Bare(s));
}

/// <summary>A rectangle in screen pixels.</summary>
public readonly record struct Box(int Left, int Top, int Right, int Bottom)
{
    /// <summary>Where a window goes, given its top right corner. Stays on a screen that still exists.</summary>
    public static Box Fit((int X, int Y)? corner, int width, int height, IReadOnlyList<(Box Bounds, Box Work, bool Primary)> screens)
    {
        if (screens.Count == 0) return new Box(0, 0, width, height);
        var home = screens.FirstOrDefault(s => s.Primary, screens[0]).Work;
        var (x, y) = corner ?? (home.Right - 16, home.Top + 12);
        var area = home;
        foreach (var s in screens)
            if (x - 20 >= s.Bounds.Left && x - 20 < s.Bounds.Right && y + 20 >= s.Bounds.Top && y + 20 < s.Bounds.Bottom) { area = s.Work; break; }
        x = Math.Max(Math.Min(x, area.Right), Math.Min(area.Left + width, area.Right));
        y = Math.Max(area.Top, Math.Min(y, area.Bottom - height));
        return new Box(x - width, y, x, y + height);
    }
}
