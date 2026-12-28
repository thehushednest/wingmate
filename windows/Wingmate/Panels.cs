using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Wingmate.Core;
using static Wingmate.Kit;

namespace Wingmate;

/// <summary>What the setup shows. Filled in by Talk.</summary>
sealed record Facts
{
    public Pick Pick { get; init; } = new(Engine.Claude, "sonnet");
    public bool Ready { get; init; } = true;
    public List<Choice> Choices { get; init; } = [];
    public bool Looking { get; init; }
    public string Note { get; init; } = "";
    public bool Indonesian { get; init; }
    public bool Aloud { get; init; } = true;
    /// The Windows voice for the language, if there is one.
    public string? Voice { get; init; }
    /// Why speech input does not work, or nothing when it does.
    public string? Deaf { get; init; }
}

/// <summary>The AI apps, and what is below the tabs: saved routines, what was done, and the setup.</summary>
sealed partial class Bubble
{
    public Action<Routine> Play = _ => { }, Remove = _ => { };
    public Action Clear = () => { };
    public Action<Pick> Think = _ => { };
    public Action<bool> Speak = _ => { }, Aloud = _ => { };
    public Panel Shown { get; private set; }
    IReadOnlyList<(string Name, bool On)> links = [];
    List<Routine> routines = [];
    List<Activity> done = [];
    string? running;
    Facts facts = new();
    bool choosing;
    ScrollViewer? list;

    public void Show(Panel p)
    {
        if (Shown == Panel.Setup && p != Panel.Setup) { choosing = false; if (!Guided) { Guided = true; Save(); } }
        if (p != Panel.Chat) Release();
        if (p != Shown) list = null;
        Shown = p;
        foreach (var (k, b) in tabs)
        {
            if (k == p) b.Background = Faint; else b.SetResourceReference(BackgroundProperty, "fill");
            b.SetResourceReference(ForegroundProperty, k == p ? "accent" : "soft");
            AutomationProperties.SetName(b, k + (k == p ? ", open" : ""));
        }
        Redraw(); ShowChat();
    }
    public void SetLinks(IReadOnlyList<(string Name, bool On)> l)
    {
        if (l.SequenceEqual(links)) return;
        links = l;
        chips.Children.Clear();
        foreach (var (name, on) in l)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, MinWidth = 84, Margin = new Thickness(0, 2, 10, 3) };
            var light = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
            light.SetResourceReference(Shape.FillProperty, on ? "good" : "bad");
            var word = Words(name, 12, on ? "ink" : "soft"); word.Margin = new Thickness(5, 0, 0, 0);
            row.Children.Add(light); row.Children.Add(word);
            chips.Children.Add(Press(row, $"{name}: {(on ? "connected" : "not connected")}", () => { if (!on) Connect(name); }, true));
        }
    }
    public void SetRoutines(List<Routine> l, string? run) { routines = l; running = run; if (Shown == Panel.Routines) Redraw(); }
    public IEnumerable<string> RoutineNames => routines.Select(r => r.Name);
    public void SetActivity(List<Activity> l) { done = l; if (Shown == Panel.Activity) Redraw(); }
    public Facts Facts { get => facts; set { facts = value; if (Shown == Panel.Setup) Redraw(); } }

    void Redraw()
    {
        var at = list?.VerticalOffset ?? 0;
        list = null;
        panel.Children.Clear();
        switch (Shown) { case Panel.Routines: Routines(); break; case Panel.Activity: Done(); break; case Panel.Setup: Setup(); break; }
        // A list that is being read stays where it is.
        list?.ScrollToVerticalOffset(at);
    }
    void Put(FrameworkElement e) => panel.Children.Add(e.Below());
    static TextBlock Hint(string t) => Words(t, 12, "soft");
    static StackPanel Two(string first, string second, string color = "ink")
    {
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var a = Words(first, 13, color, true); a.TextWrapping = TextWrapping.NoWrap; a.TextTrimming = TextTrimming.CharacterEllipsis; s.Children.Add(a);
        if (second != "") { var b = Words(second, 11, "soft"); b.TextWrapping = TextWrapping.NoWrap; b.TextTrimming = TextTrimming.CharacterEllipsis; s.Children.Add(b); }
        return s;
    }

    /// Saved work, started with one click and without an AI.
    void Routines()
    {
        if (routines.Count == 0) { Put(Hint("Nothing saved yet. Ask your AI to do something once, then say \u201Csave that as a routine\u201D. It appears here and runs with one click.")); return; }
        var all = new StackPanel();
        foreach (var r in routines)
        {
            var on = running == r.Name;
            var go = Round(on ? "\uE71A" : "\uE768", (on ? "Stop " : "Run ") + r.Title, () => Play(r)); go.Background = Orange; go.Margin = new Thickness(0, 0, 10, 0); go.IsEnabled = running is null || on;
            var bin = Press(Sign("\uE74D", 13), "Delete " + r.Title, () => Remove(r), true); bin.Width = 28; bin.Height = 28; bin.IsEnabled = !on; bin.SetResourceReference(ForegroundProperty, "soft");
            var row = new DockPanel { Height = 44 };
            DockPanel.SetDock(go, Dock.Left); DockPanel.SetDock(bin, Dock.Right);
            foreach (var x in new UIElement[] { go, bin, Two(r.Title, r.About) }) row.Children.Add(x);
            all.Children.Add(row);
        }
        Put(list = Scroll(all, 300));
    }
    /// What was read, clicked and typed, newest first.
    void Done()
    {
        if (done.Count == 0) { Put(Hint("Nothing yet. Everything an AI reads, clicks or types through Wingmate is listed here.")); return; }
        var all = new StackPanel();
        foreach (var a in done)
        {
            var time = Words(a.Time.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), 11, "soft"); time.Width = 56; time.VerticalAlignment = VerticalAlignment.Top; time.Margin = new Thickness(0, 2, 0, 0);
            var row = new DockPanel { Height = 38 };
            DockPanel.SetDock(time, Dock.Left); row.Children.Add(time);
            var what = Two(a.What, a.App == "" ? a.Who : $"{a.App} \u00B7 {a.Who}", a.Ok ? "ink" : "bad"); what.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(what); all.Children.Add(row);
        }
        Put(list = Scroll(all, 300));
        Put(Side(Hint("The last 300 actions, only on this PC. Typed text is not kept."), Small("Clear", () => Clear())));
    }
    static DockPanel Side(UIElement left, FrameworkElement? right)
    {
        var d = new DockPanel();
        if (right is not null) { right.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(right, Dock.Right); d.Children.Add(right); }
        d.Children.Add(left);
        return d;
    }

    /// Everything that has to be set up, in order. Opens by itself the first time.
    void Setup()
    {
        var n = 0;
        void Row(bool ok, string title, string note, UIElement? side = null)
        {
            n++;
            var mark = new Grid { Width = 20, Height = 20, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Top };
            var ring = new Ellipse { StrokeThickness = 1.5 };
            ring.SetResourceReference(ok ? Shape.FillProperty : Shape.StrokeProperty, ok ? "good" : "soft"); mark.Children.Add(ring);
            if (ok) { var tick = Sign("\uE73E", 10); tick.Foreground = Brushes.White; mark.Children.Add(tick); }
            else { var number = Words(n.ToString(System.Globalization.CultureInfo.InvariantCulture), 11, "soft"); number.HorizontalAlignment = HorizontalAlignment.Center; mark.Children.Add(number); }
            var text = new StackPanel(); text.Children.Add(Words(title, 13, "ink", true)); text.Children.Add(Words(note, 11, "soft"));
            var row = Side(text, side as FrameworkElement);
            DockPanel.SetDock(mark, Dock.Left); row.Children.Insert(0, mark);
            Put(row);
        }
        var f = facts;
        var name = f.Pick.Engine == Engine.Own ? f.Pick.Model is { Length: > 0 } m ? m : "Your model" : f.Pick.Engine.Title();
        Row(true, "Permission", "Windows needs none. Apps that run as administrator stay off limits.");

        Button? choose = null;
        if (f.Choices.Count > 0 || f.Ready)
        {
            var now = f.Choices.Find(c => c.Pick == f.Pick)?.Title ?? (f.Pick.Model == "" ? f.Pick.Engine.Title() : f.Pick.Model);
            choose = Small(Core.Lines.OneLine(now, 22) + (choosing ? "  \u25B4" : "  \u25BE"), () => { choosing = !choosing; Redraw(); }, "Your AI: " + now);
            choose.VerticalAlignment = VerticalAlignment.Top; choose.IsEnabled = Now != Phase.Working;
        }
        Row(f.Ready, "Your AI", (f.Ready ? $"{name} answers when you talk. Other AI apps can connect too." : f.Choices.Count == 0 ? "Talking needs Claude Code, Codex, or a model in Ollama or LM Studio." : $"{name} is not on this PC. Choose another one.")
            + (f.Looking ? " Looking for others\u2026" : f.Note == "" ? "" : " " + f.Note), choose);
        // Opens inside the window: a separate list would need the keyboard focus to close again.
        if (choosing && Now != Phase.Working)
        {
            var all = new StackPanel();
            foreach (var g in f.Choices.GroupBy(c => c.Pick.Engine))
            {
                all.Children.Add(Words(g.Key.Title(), 11, "soft", true).Below(6));
                foreach (var c in g)
                {
                    var on = c.Pick == f.Pick;
                    var b = Press(Words((on ? "\u2713  " : "     ") + c.Title, 12), $"{c.Title}{(on ? " (chosen)" : "")}", () => { choosing = false; Think(c.Pick); Redraw(); }, true);
                    b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new Thickness(6, 4, 6, 4); b.ToolTip = null;
                    if (on) b.Background = Faint;
                    all.Children.Add(b);
                }
            }
            if (f.Choices.Count == 0) all.Children.Add(Hint(f.Looking ? "Looking\u2026" : "Nothing else was found."));
            var box = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 0, 2, 6), Child = list = Scroll(all, 170), Margin = new Thickness(29, 0, 0, 0) };
            box.SetResourceReference(Border.BackgroundProperty, "fill");
            Put(box);
        }
        Row(true, "Your language", "What you speak, and what Wingmate answers in.", Segments("Your language", ["Indonesia", "English"], f.Indonesian ? 0 : 1, i => Speak(i == 0)));
        Row(f.Voice is not null || !f.Aloud, "Voice", !f.Aloud ? "Answers are only shown." : f.Voice is { } v ? $"Answers are read out by {v}." : "Windows has no voice for this language, so answers are only shown. Add one in Settings > Time & language > Speech.",
            Segments("Voice", ["On", "Off"], f.Aloud ? 0 : 1, i => Aloud(i == 0)));
        Row(f.Deaf is null, "Hearing", f.Deaf ?? "What you say is turned into text on this PC.");
        Row(true, "Look", "Day, night, or the same as Windows.", Segments("Look", ["Day", "Auto", "Night"], (int)wish, i => Wear((Look)i)));
        Put(Side(Hint("Then press Start, and turn the microphone on to talk."), Small("Done", () => Open(Panel.Chat))));
        var version = Words($"Wingmate {Mind.Version}", 11, "soft"); version.HorizontalAlignment = HorizontalAlignment.Center;
        Put(version);
    }

    /// <summary>Asks for the values of a routine. Nothing when the user changed their mind.</summary>
    public static List<string>? Values(Routine r)
    {
        var ok = false;
        var box = new StackPanel { Margin = new Thickness(20) };
        if (r.About != "") box.Children.Add(new TextBlock { Text = r.About, TextWrapping = TextWrapping.Wrap });
        var fields = r.Params.Select(p =>
        {
            var label = p.Replace('_', ' ');
            box.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 3) });
            var t = new TextBox { Padding = new Thickness(4) };
            AutomationProperties.SetName(t, label);
            box.Children.Add(t);
            return t;
        }).ToList();
        var run = new Button { Content = "Run", IsDefault = true, MinWidth = 90, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 10, 0) };
        var no = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Padding = new Thickness(10, 5, 10, 5) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        row.Children.Add(run); row.Children.Add(no); box.Children.Add(row);
        var w = new Window { Title = r.Title, Content = box, Width = 380, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        run.Click += (_, _) => { ok = true; w.Close(); };
        w.ContentRendered += (_, _) => { w.Activate(); fields[0].Focus(); };
        w.ShowDialog();
        return ok ? r.Params.Zip(fields, (p, t) => $"{p}={t.Text}").ToList() : null;
    }
}
