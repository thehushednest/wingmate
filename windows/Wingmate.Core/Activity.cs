using System.Globalization;
using System.Text.Json.Nodes;

namespace Wingmate.Core;

/// <summary>What an assistant did on this PC, one line per action. Typed text is never part of it, only its length.</summary>
public sealed record Activity(DateTime Time, string Who, string App, string What, bool Ok);

/// <summary>A small file that several servers append to.</summary>
public sealed class ActivityLog(string file)
{
    /// One at a time, so lines of different servers do not mix.
    void Use(FileMode mode, Action<FileStream> act)
    {
        for (var end = Environment.TickCount64 + 500; ; Thread.Sleep(Random.Shared.Next(1, 8)))
            try
            {
                if (mode != FileMode.Open) Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using var f = new FileStream(file, mode, FileAccess.ReadWrite, FileShare.None);
                act(f);
                return;
            }
            catch (IOException e) when (PowerLock.Taken(e) && Environment.TickCount64 < end) { }
            // The list is a help, not a reason to fail the work itself.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
    }
    public void Add(string who, string app, string what, bool ok)
    {
        what = Lines.OneLine(what);
        if (what != "") what = char.ToUpperInvariant(what[0]) + what[1..];
        var line = new JsonObject { ["time"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture), ["who"] = who, ["app"] = app, ["what"] = what, ["ok"] = ok };
        var bytes = Mind.Utf8.GetBytes(line.ToJsonString(Mind.Plain) + "\n");
        Use(FileMode.OpenOrCreate, f => { f.Seek(0, SeekOrigin.End); f.Write(bytes); });
    }
    static List<string> Rows(Stream f) { using var r = new StreamReader(f, Mind.Utf8, false, 4096, true); return [.. r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)]; }
    public List<Activity> Last(int n)
    {
        List<string> all = [];
        Use(FileMode.Open, f => all = Rows(f));
        var output = new List<Activity>();
        foreach (var l in all.TakeLast(n))
            if (Mind.Parse(l) is { } o && DateTime.TryParse(o.Str("time"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t))
                output.Add(new Activity(t.ToLocalTime(), o.Str("who") ?? "", o.Str("app") ?? "", o.Str("what") ?? "", o.Flag("ok")));
        return output;
    }
    /// <summary>Changes whenever something was added or removed.</summary>
    public (DateTime, long) Mark { get { var i = new FileInfo(file); return i.Exists ? (i.LastWriteTimeUtc, i.Length) : default; } }
    public void Clear() => Use(FileMode.Open, f => f.SetLength(0));
    /// <summary>Old actions are forgotten.</summary>
    public void Trim(int n) => Use(FileMode.Open, f =>
        {
            var all = Rows(f);
            if (all.Count <= n) return;
            var keep = Mind.Utf8.GetBytes(string.Concat(all.TakeLast(n).Select(l => l + "\n")));
            f.SetLength(0); f.Write(keep);
        });
}

/// <summary>Which AI apps have Wingmate open right now. Each server keeps a small file open for itself alone,
/// so an AI that quits or crashes disappears by itself.</summary>
public sealed class Links(string dir) : IDisposable
{
    FileStream? held;
    /// <summary>Called by the server once the AI has said who it is.</summary>
    public void Join(string? client)
    {
        if (held is not null) return;
        var name = string.Concat(EngineNames.OfClient(client).Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' ? c : '_'));
        try
        {
            Directory.CreateDirectory(dir);
            held = new FileStream(Path.Combine(dir, $"{name}.{Environment.ProcessId}"), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    public HashSet<string> Now()
    {
        var output = new HashSet<string>();
        if (!Directory.Exists(dir)) return output;
        try
        {
            foreach (var f in Directory.GetFiles(dir))
                try
                {
                    // Nobody holds it, so it was left behind when the PC lost power.
                    using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read)) { }
                    File.Delete(f);
                }
                catch (FileNotFoundException) { }
                catch (IOException e) when (PowerLock.Taken(e)) { output.Add(Path.GetFileNameWithoutExtension(f)); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return output;
    }
    public void Dispose() { held?.Dispose(); held = null; }
}
