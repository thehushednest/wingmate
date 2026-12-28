using System.Diagnostics;
using System.IO;
using Wingmate.Core;

namespace Wingmate;

/// <summary>A running app: one process, known by its process name. Its front window can change over time.</summary>
sealed record App(int Pid, string Process, string Name)
{
    /// <summary>The front window. An app that has just been opened needs a moment, more so when the computer is busy.</summary>
    public IntPtr WaitWindow()
    {
        var h = Window;
        while (h == IntPtr.Zero && Apps.Age(Pid) < 8) { Thread.Sleep(100); h = Window; }
        return h;
    }
    public bool Alive => Apps.Windows().Any(w => w.Pid == Pid);
    public IntPtr Window
    {
        get
        {
            var all = Apps.Windows().Where(w => w.Pid == Pid).Select(w => w.Handle).ToList();
            var front = Native.GetForegroundWindow();
            return all.Contains(front) ? front : all.FirstOrDefault();
        }
    }
}

static class Apps
{
    static readonly HashSet<string> Shell = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW"];
    const string FrameHost = "ApplicationFrameHost";

    /// Store apps live inside a frame owned by another process; what counts is the process inside.
    public static int PidOf(IntPtr h)
    {
        Native.GetWindowThreadProcessId(h, out var pid);
        if (Native.Class(h) != "ApplicationFrameWindow") return pid;
        var inner = pid;
        Native.EnumChildWindows(h, (c, _) =>
        {
            Native.GetWindowThreadProcessId(c, out var p);
            if (p == pid) return true;
            inner = p;
            return false;
        }, IntPtr.Zero);
        return inner;
    }
    static string ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; }
    }
    /// Seconds since the process started.
    public static double Age(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return (DateTime.Now - p.StartTime).TotalSeconds; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return double.MaxValue; }
    }
    static bool JustStarted(string name)
    {
        var all = Process.GetProcessesByName(name);
        try { return all.Any(p => Age(p.Id) < 8); } finally { foreach (var p in all) p.Dispose(); }
    }
    /// The Run box and other Explorer dialogs share a process with File Explorer, so they get their own name.
    public static string Identity(IntPtr h, int pid)
    {
        var n = ProcessName(pid);
        return n.Equals("explorer", StringComparison.OrdinalIgnoreCase) && Native.Class(h) == "#32770" ? Policy.RunDialog : n;
    }
    public static App? Of(IntPtr h)
    {
        h = Native.GetAncestor(h, 2);
        if (h == IntPtr.Zero) return null;
        var pid = PidOf(h);
        var proc = Identity(h, pid);
        if (proc == "") return null;
        var name = proc;
        try { if (Native.ImagePath(pid) is { Length: > 0 } path && FileVersionInfo.GetVersionInfo(path).FileDescription is { Length: > 0 } d) name = d.Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new App(pid, proc, name);
    }
    /// Visible top-level windows, front to back.
    public static List<(IntPtr Handle, int Pid)> Windows()
    {
        var l = new List<(IntPtr, int)>();
        Native.EnumWindows((h, _) =>
        {
            if (Native.IsWindowVisible(h) && !Native.Cloaked(h) && (Native.ExStyle(h) & Native.WS_EX_TOOLWINDOW) == 0
                && Native.Title(h) != "" && !Shell.Contains(Native.Class(h))) l.Add((h, PidOf(h)));
            return true;
        }, IntPtr.Zero);
        return l;
    }
    /// Menus and drop-downs are separate windows; they belong to the window that opened them.
    public static List<IntPtr> Popups(int pid, IntPtr main)
    {
        var l = new List<IntPtr>();
        Native.EnumWindows((h, _) =>
        {
            if (h != main && Native.IsWindowVisible(h) && !Native.Cloaked(h) && PidOf(h) == pid)
            {
                var c = Native.Class(h);
                // Menus of Windows Forms programs have no owner that would give them away.
                if (c == "#32768" || (c.StartsWith("WindowsForms", StringComparison.Ordinal) && Native.Title(h) == "") || c.Contains("Popup", StringComparison.OrdinalIgnoreCase) || Native.GetWindow(h, Native.GW_OWNER) == main) l.Add(h);
            }
            return true;
        }, IntPtr.Zero);
        return l;
    }
    /// Every visible window of a process, titled or not.
    public static List<IntPtr> All(int pid)
    {
        var l = new List<IntPtr>();
        Native.EnumWindows((h, _) => { if (Native.IsWindowVisible(h) && !Native.Cloaked(h) && PidOf(h) == pid) l.Add(h); return true; }, IntPtr.Zero);
        return l;
    }
    public static List<App> Running() =>
        Windows().Select(w => Of(w.Handle)).OfType<App>().Where(a => a.Pid != Environment.ProcessId).DistinctBy(a => a.Pid).ToList();
    public static App? Front() => Of(Native.GetForegroundWindow());

    public static App Find(string? q)
    {
        if (string.IsNullOrWhiteSpace(q)) return Known(Front() ?? throw new WingError("no front window"));
        var all = Running();
        if (q.StartsWith("pid:", StringComparison.OrdinalIgnoreCase))
            return Known(all.Find(a => int.TryParse(q.AsSpan(4), out var pid) && a.Pid == pid) ?? throw new WingError($"no app with {q}"));
        var n = Policy.Normalize(q);
        bool IsIt(App a) => Same(a.Process) || Same(a.Name);
        while (!all.Exists(IsIt) && JustStarted(n)) { Thread.Sleep(100); all = Running(); }
        bool Same(string s) => s.Equals(n, StringComparison.OrdinalIgnoreCase) || s.Equals(q, StringComparison.OrdinalIgnoreCase);
        // `all` runs front to back, so with several windows of one app the most recent one wins.
        if (all.Find(IsIt) is { } exact) return Known(exact);
        var part = all.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Process.Contains(n, StringComparison.OrdinalIgnoreCase)).ToList();
        if (part.Count == 0) part = all.Where(a => Native.Title(a.Window).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        return part.Count switch
        {
            1 => Known(part[0]),
            0 => throw new WingError($"{q} is not running; use act with {{\"do\":\"open\",\"app\":\"{q}\"}}"),
            _ => throw new WingError($"{q} matches several apps: " + string.Join(", ", part.Select(a => $"{a.Name} ({a.Process})"))),
        };
    }
    static App Known(App a) => a.Process.Equals(FrameHost, StringComparison.OrdinalIgnoreCase)
        ? throw new WingError("cannot tell which app owns that window; ask the user to restore it first") : a;

    /// Looks an app up in the Start menu's own list. Paths and command lines are never accepted.
    public static (string Name, string Id)? Installed(string q)
    {
        var t = Type.GetTypeFromProgID("Shell.Application") ?? throw new WingError("the Windows shell is not available");
        dynamic shell = Activator.CreateInstance(t)!;
        foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
        {
            string name = i.Name, id = i.Path;
            if (name.Equals(q, StringComparison.OrdinalIgnoreCase) || Policy.Normalize(ExeName(id)) == Policy.Normalize(q)) return (name, id);
        }
        return null;
    }
    /// Every name in the Start menu, which also has the apps from the Store.
    public static HashSet<string> Names()
    {
        var l = new HashSet<string>();
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } t) return l;
            dynamic shell = Activator.CreateInstance(t)!;
            foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items()) l.Add((string)i.Name);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException) { }
        return l;
    }
    public static string ExeName(string id) => id[(id.LastIndexOf('\\') + 1)..];
    public static App Launch(string id)
    {
        var before = Windows().Select(w => w.Handle).ToHashSet();
        var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        info.ArgumentList.Add(@"shell:AppsFolder\" + id);
        using (Process.Start(info)) { }
        for (var end = DateTime.UtcNow.AddSeconds(20); DateTime.UtcNow < end; Thread.Sleep(100))
            foreach (var w in Windows())
                if (!before.Contains(w.Handle)) { Thread.Sleep(300); if (Of(w.Handle) is { } a) return Known(a); }
        throw new WingError("the app started but showed no new window");
    }
}
