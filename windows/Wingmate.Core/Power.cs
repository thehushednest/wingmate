namespace Wingmate.Core;

/// <summary>The main switch. Nothing is seen or done until the user presses Start in the small window.
/// The app keeps a file open for itself alone while it is on, so it is off again even if the app crashes.</summary>
public sealed class PowerLock(string dir) : IDisposable
{
    public const string Off = "Wingmate is off, so nothing was seen or done. Ask the user to press Start (Mulai) in Wingmate's small window, then try again. Do not try another way.";
    readonly string file = Path.Combine(dir, "on.lock"), id = Path.Combine(dir, "on.id");
    readonly object gate = new();
    FileStream? held;

    /// Only the lock itself counts. A missing file, or one that cannot be read for another reason, means off.
    internal static bool Taken(IOException e) => (e.HResult & 0xFFFF) is var n && (OperatingSystem.IsWindows() ? n is 32 or 33 : n is 11 or 35);

    /// <summary>Only for the app with the Start button. False when it could not be switched on.</summary>
    public bool Set(bool on)
    {
        lock (gate)
        {
            if (!on) { held?.Dispose(); held = null; return true; }
            if (held is not null) return true;
            // Someone who is just checking has it open for a moment, so this tries for a while.
            for (var end = Environment.TickCount64 + 2000; ; Thread.Sleep(10))
                try
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(id, Guid.NewGuid().ToString());
                    held = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    return true;
                }
                catch (IOException) when (Environment.TickCount64 < end) { }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }
    public bool On
    {
        get
        {
            lock (gate) if (held is not null) return true;
            try { using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read); return false; }
            catch (IOException e) { return Taken(e); }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
    /// <summary>Changes with every Start.</summary>
    public string Round
    {
        get { try { return File.ReadAllText(id); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; } }
    }
    public void Dispose() => Set(false);
}

/// <summary>What the small window keeps track of: the main switch, whether it is only on for one request, and the microphone.</summary>
public sealed class Session(Func<bool, bool> power)
{
    public bool On { get; private set; }
    /// The user asked for one thing without pressing Start.
    public bool Once { get; private set; }
    public bool Mic { get; set; }
    /// A spoken conversation is going on.
    public bool Live => On && !Once && Mic;

    public bool Start() { if (!On && !power(true)) return false; (On, Once) = (true, false); return true; }
    public bool Single() { if (On) return true; if (!power(true)) return false; return On = Once = true; }
    public void Stop() { (On, Once) = (false, false); power(false); }
    /// <summary>Called when a request is done and nothing is being said. False when that ends it all.</summary>
    public bool Finish() { if (On && !Once) return true; Stop(); return false; }
    /// <summary>Listening or the model failed. That is no reason to switch everything off, only the microphone.</summary>
    public void Deafen() { if (Once) Stop(); else Mic = false; }
}
