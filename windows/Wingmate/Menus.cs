using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Wingmate.Core;

namespace Wingmate;

/// <summary>Walks "View > Developer > ...". Unlike on macOS, menus do show on the screen while this happens.</summary>
sealed class Menus(App app, Guard guard)
{
    static readonly HashSet<string> Skip = ["TitleBar", "Document", "Edit", "List", "Tree", "DataGrid", "Table", "ScrollBar"];
    readonly List<AutomationElement> opened = [];
    public string Label { get; private set; } = "";

    static List<AutomationElement> Kids(AutomationElement e)
    {
        try { return e.FindAll(TreeScope.Children, Automation.ControlViewCondition).Cast<AutomationElement>().ToList(); }
        catch (Exception x) when (x is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException) { return []; }
    }
    static string Role(AutomationElement e) { try { return Reader.Role(e.Current.ControlType); } catch (ElementNotAvailableException) { return ""; } }
    static string Name(AutomationElement e) { try { return Lines.MenuName(Reader.Label(e)); } catch (ElementNotAvailableException) { return ""; } }

    /// The nearest elements of some kind below another, nearest level first. Does not look inside the ones it finds.
    static List<AutomationElement> Below(AutomationElement root, Func<string, bool> want)
    {
        var output = new List<AutomationElement>();
        var level = new List<AutomationElement> { root };
        for (int depth = 0, visited = 0; depth < 12 && level.Count > 0 && visited < 1500; depth++)
        {
            var next = new List<AutomationElement>();
            foreach (var k in level.SelectMany(Kids))
            {
                visited++;
                var r = Role(k);
                if (want(r)) output.Add(k); else if (!Skip.Contains(r)) next.Add(k);
            }
            level = next;
        }
        return output;
    }
    static List<AutomationElement> Items(AutomationElement root) => Below(root, r => r == "MenuItem");
    static AutomationElement? From(IntPtr h)
    {
        try { return AutomationElement.FromHandle(h); } catch (Exception e) when (e is ElementNotAvailableException or COMException or ArgumentException) { return null; }
    }

    AutomationElement Pick(string want, List<AutomationElement> items)
    {
        var names = items.Select(Name).ToList();
        var hit = Lines.Match(want, null, names.Select(n => ("", n)).ToList());
        if (hit.Count == 1) return items[hit[0]];
        throw new WingError(hit.Count > 1 ? $"menu \"{want}\" matches several items: " + string.Join(", ", hit.Take(8).Select(i => names[i]))
            : $"no menu item \"{want}\"; there is: " + string.Join(", ", names.Where(n => n != "").Take(40)));
    }

    /// <summary>Opens every level but the last and returns the item itself, which is not pressed yet.</summary>
    public AutomationElement Find(IReadOnlyList<string> path)
    {
        var root = From(app.WaitWindow()) ?? throw new WingError($"{app.Name} has no window");
        // Windows Forms and WinUI call it a menu bar, WPF a menu.
        var items = Below(root, r => r is "MenuBar" or "Menu").Select(Items).FirstOrDefault(l => l.Count > 0) ?? throw new WingError($"{app.Name} has no menu bar");
        for (var i = 0; ; i++)
        {
            var item = Pick(path[i], items);
            if (i == path.Count - 1) { Label = Name(item); return item; }
            items = Open(item);
        }
    }
    List<AutomationElement> Open(AutomationElement item)
    {
        var name = Name(item);
        if (!item.Current.IsEnabled) throw new WingError($"menu {name} is disabled right now");
        var before = Apps.All(app.Pid).ToHashSet();
        Action act;
        if (item.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var x))
        {
            var p = (ExpandCollapsePattern)x;
            if (p.Current.ExpandCollapseState == ExpandCollapseState.LeafNode) throw new WingError($"menu {name} has nothing below it");
            act = () => { if (p.Current.ExpandCollapseState != ExpandCollapseState.Expanded) p.Expand(); };
        }
        else if (item.TryGetCurrentPattern(InvokePattern.Pattern, out var v)) act = ((InvokePattern)v).Invoke;
        else throw new WingError($"menu {name} cannot be opened");
        opened.Add(item);
        Exception? failed = null;
        // The call can block for as long as the menu is open.
        var run = Task.Run(() => guard.Ours(() => { try { act(); } catch (Exception e) when (Agent.Explain(e) is not null) { failed = e; } }));
        var count = 0;
        for (var t = Stopwatch.StartNew(); t.Elapsed.TotalSeconds < 2.5; Thread.Sleep(60))
        {
            if (guard.Stopped || guard.Cancelled) throw new WingError("stopped by the user");
            if (failed is not null) break;
            // The items hang below the parent, in a window of their own, or somewhere else in the main window.
            var kids = Items(item);
            if (kids.Count == 0) kids = Apps.All(app.Pid).Where(h => !before.Contains(h)).Select(From).OfType<AutomationElement>().SelectMany(Items).ToList();
            if (kids.Count == 0 && From(app.Window) is { } w)
                kids = Below(w, r => r == "Menu").Select(Items).Where(l => !l.Exists(k => Agent.Same(k, item))).SelectMany(l => l).ToList();
            // Twice the same number means that it has finished building.
            if (kids.Count > 0 && kids.Count == count) return kids;
            count = kids.Count;
        }
        throw new WingError($"menu {name} did not open" + (failed is null ? "" : ": " + failed.Message));
    }

    /// <summary>Leaves no menu open behind.</summary>
    public void Close()
    {
        foreach (var e in Enumerable.Reverse(opened))
            try
            {
                if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var x) && ((ExpandCollapsePattern)x).Current.ExpandCollapseState == ExpandCollapseState.Expanded)
                    Task.Run(() => guard.Ours(() => { try { ((ExpandCollapsePattern)x).Collapse(); } catch (Exception b) when (Agent.Explain(b) is not null) { } })).Wait(500);
            }
            catch (Exception b) when (Agent.Explain(b) is not null) { }
        // Some menus only listen to Escape.
        for (var i = 0; i < opened.Count && Apps.All(app.Pid).Any(h => Native.Class(h) == "#32768"); i++) { Input.Chord(KeyChord.Parse("esc")); Thread.Sleep(50); }
        opened.Clear();
        Thread.Sleep(60);
    }
}
