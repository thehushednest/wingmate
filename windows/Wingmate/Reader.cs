using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Wingmate.Core;

namespace Wingmate;

sealed record Node(int Id, AutomationElement El, string Role, string Label, string Value);
sealed record Snapshot(App App, string Window, IntPtr Handle, List<Line> Lines, List<Node> Nodes, bool Truncated)
{
    /// <summary>How many elements the app itself shows. The title bar and its buttons say nothing about the content.</summary>
    public int Content { get; init; }
    public bool Sparse => Content < 8;
}

/// <summary>Reads an app's front window through UI Automation into compact lines with ids that stay the same between reads.</summary>
sealed class Reader
{
    readonly Dictionary<string, int> ids = [];
    readonly Dictionary<int, (AutomationElement El, int Pid)> els = [];
    int next = 1;
    static readonly AutomationProperty[] Props =
    [
        AutomationElement.RuntimeIdProperty, AutomationElement.ControlTypeProperty, AutomationElement.NameProperty, AutomationElement.HelpTextProperty,
        AutomationElement.AutomationIdProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsOffscreenProperty,
        AutomationElement.IsEnabledProperty, AutomationElement.IsPasswordProperty, ValuePattern.ValueProperty, TogglePattern.ToggleStateProperty,
        SelectionItemPattern.IsSelectedProperty, RangeValuePattern.ValueProperty,
    ];
    static readonly HashSet<string> InteractiveRoles =
    [
        "Button", "Edit", "Document", "CheckBox", "RadioButton", "ComboBox", "Hyperlink", "Slider", "MenuItem", "TabItem", "ListItem", "TreeItem", "DataItem", "SplitButton", "Spinner",
    ];
    public static bool Interactive(string role) => InteractiveRoles.Contains(role);
    public static string Role(ControlType? t) => t?.ProgrammaticName is { } n ? n[(n.IndexOf('.') + 1)..] : "Custom";

    static object? Get(AutomationElement e, AutomationProperty p)
    {
        var v = e.GetCachedPropertyValue(p, true);
        return v == AutomationElement.NotSupported ? null : v;
    }

    public (AutomationElement El, int Pid) Element(int id) => els.TryGetValue(id, out var e) ? e : throw new WingError($"no element [{id}]; call look again");

    int IdFor(AutomationElement e, int pid, string role)
    {
        // Runtime ids can be reused once an element is gone, so the role is part of the key.
        var rt = Get(e, AutomationElement.RuntimeIdProperty) as int[] ?? e.GetRuntimeId();
        var key = $"{pid}/{role}/{string.Join(".", rt)}";
        if (!ids.TryGetValue(key, out var i)) ids[key] = i = next++;
        els[i] = (e, pid);
        return i;
    }

    public Snapshot Read(App app, int limit = 350)
    {
        // Our ids are never reused, so dropping old ones can only cause a clear "look again" error.
        if (ids.Count > 20_000) { ids.Clear(); els.Clear(); }
        var h = app.WaitWindow();
        if (h == IntPtr.Zero) return new Snapshot(app, "(no window)", h, [], [], false);
        if (Native.IsHungAppWindow(h)) throw new WingError($"{app.Name} is not responding");
        var nodes = new List<Node>();
        var lines = new List<Line>();
        var truncated = false;
        var visited = 0;
        var content = 0;
        var clock = Stopwatch.StartNew();
        var cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full, TreeFilter = Automation.ControlViewCondition };
        foreach (var p in Props) cache.Add(p);

        void Walk(AutomationElement e, int depth, bool frame)
        {
            if (nodes.Count >= limit || visited > 6000 || clock.ElapsedMilliseconds > 2500) { truncated = true; return; }
            if (depth > 60) return;
            visited++;
            string role;
            bool secret;
            try
            {
                role = Role(Get(e, AutomationElement.ControlTypeProperty) as ControlType);
                secret = Get(e, AutomationElement.IsPasswordProperty) is true;
                var box = Get(e, AutomationElement.BoundingRectangleProperty) is System.Windows.Rect r ? r : System.Windows.Rect.Empty;
                var visible = !box.IsEmpty && box.Width > 0 && box.Height > 0;
                if (Get(e, AutomationElement.IsOffscreenProperty) is true && visible) return;
                var label = "";
                foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.HelpTextProperty, AutomationElement.AutomationIdProperty })
                    if (label == "") label = Lines.OneLine(Get(e, p) as string);
                var value = secret ? "(hidden)" : Lines.OneLine(Get(e, ValuePattern.ValueProperty) as string);
                if (!secret && value == "" && Get(e, TogglePattern.ToggleStateProperty) is ToggleState t) value = t.ToString().ToLowerInvariant();
                if (!secret && value == "" && role is "Slider" or "ProgressBar" or "Spinner" && Get(e, RangeValuePattern.ValueProperty) is double d) value = d.ToString("0.##");
                var inter = Interactive(role);
                // Plain layout containers only add noise when all they have is an automation id.
                var named = Get(e, AutomationElement.NameProperty) is string { Length: > 0 };
                if (visible && role is not ("ScrollBar" or "Thumb") && (inter || named || value != ""))
                {
                    var i = IdFor(e, app.Pid, role);
                    var text = $"[{i}] " + (secret ? "SecureField" : role);
                    if (label != "") text += $" \"{label}\"";
                    if (value != "" && value != label) text += $" = \"{value}\"";
                    if (inter && Get(e, AutomationElement.IsEnabledProperty) is false) text += " (disabled)";
                    if (Get(e, SelectionItemPattern.IsSelectedProperty) is true) text += " (selected)";
                    nodes.Add(new Node(i, e, role, label, value));
                    lines.Add(new Line(i, text));
                    if (!frame && depth > 0) content++;
                }
            }
            catch (ElementNotAvailableException) { return; }
            if (secret || role is "ScrollBar") return;
            AutomationElementCollection kids;
            try { using (cache.Activate()) kids = e.FindAll(TreeScope.Children, Condition.TrueCondition); }
            catch (Exception x) when (x is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException) { return; }
            foreach (AutomationElement k in kids) Walk(k, depth + 1, frame || role == "TitleBar");
        }

        // Open menus first: they are what the user, and the next step, is looking at.
        foreach (var w in Apps.Popups(app.Pid, h).Append(h))
        {
            AutomationElement root;
            try { using (cache.Activate()) root = AutomationElement.FromHandle(w); }
            catch (Exception x) when (x is ElementNotAvailableException or COMException or ArgumentException) { continue; }
            Walk(root, 0, false);
        }
        return new Snapshot(app, Lines.OneLine(Native.Title(h)), h, lines, nodes, truncated) { Content = content };
    }

    // Live questions about one element
    public static RECT? Frame(AutomationElement e)
    {
        try
        {
            var r = e.Current.BoundingRectangle;
            if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) return null;
            return new RECT { Left = (int)r.Left, Top = (int)r.Top, Right = (int)r.Right, Bottom = (int)r.Bottom };
        }
        catch (ElementNotAvailableException) { return null; }
    }
    public static AutomationElement? At(POINT p)
    {
        try { return AutomationElement.FromPoint(new System.Windows.Point(p.X, p.Y)); }
        catch (Exception e) when (e is ElementNotAvailableException or COMException) { return null; }
    }
    public static AutomationElement? Focused()
    {
        try { return AutomationElement.FocusedElement; } catch (Exception e) when (e is ElementNotAvailableException or COMException) { return null; }
    }
    /// What a field contains, or null when it does not say. Never asked about password fields.
    public static string? Text(AutomationElement e, int max = -1)
    {
        try
        {
            if (e.TryGetCurrentPattern(TextPattern.Pattern, out var t)) return ((TextPattern)t).DocumentRange.GetText(max);
            return e.TryGetCurrentPattern(ValuePattern.Pattern, out var v) ? ((ValuePattern)v).Current.Value : null;
        }
        catch (Exception x) when (x is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException) { return null; }
    }
    public static string Label(AutomationElement e)
    {
        var c = e.Current;
        return new[] { c.Name, c.HelpText, c.AutomationId }.Select(s => Lines.OneLine(s)).FirstOrDefault(s => s != "") ?? "";
    }
    /// An icon button often keeps its label on a child or parent, so check the neighbours too.
    public static List<string> Labels(AutomationElement e)
    {
        var output = new List<string>();
        try
        {
            output.Add(Label(e));
            var w = TreeWalker.ControlViewWalker;
            var k = w.GetFirstChild(e);
            for (var i = 0; i < 4 && k is not null; i++, k = w.GetNextSibling(k)) output.Add(Label(k));
            var up = w.GetParent(e);
            for (var i = 0; i < 3 && up is not null; i++, up = w.GetParent(up))
                if (Role(up.Current.ControlType) is "Button" or "Hyperlink" or "MenuItem" or "SplitButton") output.Add(Label(up));
        }
        catch (ElementNotAvailableException) { }
        return output.Where(s => s != "").ToList();
    }
}
