using System.Diagnostics;
using System.IO;
using Wingmate.Core;

namespace Wingmate;

/// <summary>The main switch as every wingmate process sees it, and the few signals that go to the app with the Start button.
/// Those can show the window or switch off, never on.</summary>
static class Power
{
    public const string ShowEvent = @"Local\wingmate-show", KnockEvent = @"Local\wingmate-knock", OffEvent = @"Local\wingmate-off";
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wingmate");
    /// What was done, and which AI apps have Wingmate open.
    public static readonly ActivityLog Diary = new(Path.Combine(Dir, "activity.log"));
    public static readonly Links Links = new(Path.Combine(Dir, "links"));
    static readonly PowerLock main = new(Dir);
    static long? started;

    public static bool Set(bool on) => main.Set(on);
    public static bool On => main.On;
    public static string Round => main.Round;
    /// Refuses while off, and shows the user where the button is.
    public static void Check()
    {
        if (On) return;
        Knock();
        throw new WingError(PowerLock.Off);
    }
    /// Esc twice: the app switches off as well, for every assistant.
    public static void Stop() => Signal(OffEvent);
    static bool Signal(string name)
    {
        try { if (!EventWaitHandle.TryOpenExisting(name, out var e)) return false; using (e) return e.Set(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return false; }
    }
    static void Knock()
    {
        if (Signal(KnockEvent)) return;
        // It takes a moment to open; a few refused calls in a row need only one.
        if (started is { } t && Environment.TickCount64 - t < 5000) return;
        started = Environment.TickCount64;
        // The app outlives us, so it must not keep the pipes to the AI app open.
        foreach (var n in (int[])[-10, -11, -12]) Native.SetHandleInformation(Native.GetStdHandle(n), 1, 0);
        var info = new ProcessStartInfo(Environment.ProcessPath!, "app --knock") { UseShellExecute = false, CreateNoWindow = true };
        try { using (Process.Start(info)) { } } catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { }
    }
}
