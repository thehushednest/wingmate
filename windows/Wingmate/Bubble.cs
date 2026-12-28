using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Wingmate.Core;
using static Wingmate.Kit;

namespace Wingmate;

enum Phase { Off, On, Listening, Working, Speaking }
enum Panel { None, Chat, Routines, Activity, Setup }

/// <summary>The small window: starts at the top right, can be dragged anywhere and remembers where it was left.
/// It never takes the focus from the user's app, except while its text box is used. Lives on the Ui thread.
/// This part is the window itself, its header and the conversation; Panels.cs has the lists and the setup.</summary>
sealed partial class Bubble : Window
{
    const int WmMouseActivate = 0x21, WmHotKey = 0x312, WmNcActivate = 0x86;
    const double Inner = 376, Tallest = 340;
    static readonly string Memory = System.IO.Path.Combine(Power.Dir, "window.json");
    static readonly BitmapSource Wing = BitmapFrame.Create(typeof(Bubble).Assembly.GetManifestResourceStream("wing.png")!, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

    public Action Start = () => { }, Stop = () => { }, SwitchMic = () => { }, CutIn = () => { }, HotKey = () => { }, Shut = () => { };
    public Action<string> Send = _ => { }, Connect = _ => { };
    public Action<Panel> Open = _ => { };

    readonly Border edge = new() { BorderThickness = new Thickness(1) };
    readonly StackPanel full = new() { Width = Inner, Margin = new Thickness(12) }, pill = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8), Visibility = Visibility.Collapsed };
    readonly Badge badge = new(), little = new();
    readonly TextBlock status = Words("", 11, "soft"), state = Words("", 13, "ink", true), live = Words("", 14), newest = Words("", 14), hint = Words("Message Wingmate", 14, "soft");
    readonly Ellipse dot = new() { Width = 10, Height = 10, Fill = Brushes.Red, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    readonly Button cut, cut2, look, mic, start, stop, stop2, send, fold;
    readonly Border strip = new() { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 7, 10, 7), Visibility = Visibility.Collapsed };
    readonly TextBlock stripSign = Sign("", 13), stripText = Words("", 13, "ink", true);
    readonly Grid slider = new() { Height = 32, Width = Inner, Visibility = Visibility.Collapsed, Background = Brushes.Transparent, Cursor = Cursors.Hand };
    readonly TranslateTransform knob = new();
    readonly List<(System.Windows.Shapes.Path? Shape, TextBlock[] Texts)> stops = [];
    readonly DispatcherTimer closing = new();
    readonly WrapPanel chips = new();
    readonly Dictionary<Panel, Button> tabs = [];
    readonly StackPanel chat = new(), panel = new();
    readonly ScrollViewer talk;
    readonly TextBox input;
    readonly Border entry;
    IntPtr hwnd, previous;
    (int X, int Y)? corner;
    POINT grab;
    RECT from;
    bool typing, pressed, moved, onPill, pulling, micOn, wanted, folded, glass = Native.HasGlass, small, leaving;
    Look wish = Look.Auto;

    public Bubble()
    {
        Title = "Wingmate"; WindowStyle = WindowStyle.None; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = false;
        // A see-through window of WPF's own and the glass of Windows exclude each other.
        AllowsTransparency = !glass;
        ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); UseLayoutRounding = true;
        Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), ScrollBars);
        Recall();

        // Header
        cut = Round("\uE769", "Cut in", () => CutIn()); cut2 = Round("\uE769", "Cut in", () => CutIn());
        look = Round("", "Day or night look", () => Dressing(slider.Visibility != Visibility.Visible)); look.ClickMode = ClickMode.Press; // a click and a hold both open it
        mic = Round("", "", () => SwitchMic());
        start = Press(new TextBlock { Text = "Start", FontSize = 12, FontWeight = FontWeights.SemiBold }, "Start", () => Start());
        start.Background = Orange; start.Padding = new Thickness(14, 6, 14, 6); start.Margin = new Thickness(8, 0, 0, 0);
        stop = Round("\uE71A", "Stop", () => Stop()); stop2 = Round("\uE71A", "Stop", () => Stop()); stop.Background = stop2.Background = Orange;
        var shrink = Corner("\uE921", "Make the window small", () => Small = true);
        var close = Corner("\uE8BB", "Stop and close the window. The wing near the clock opens it again.", () => Shut());
        shrink.Margin = new Thickness(8, 0, 0, 0);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        names.Children.Add(Words("Wingmate", 15, "ink", true)); names.Children.Add(Words("by The Hushed Nest", 10, "soft")); names.Children.Add(status);
        var top = new DockPanel();
        foreach (var b in new UIElement[] { close, shrink, stop, start, mic, look, cut }) { DockPanel.SetDock(b, Dock.Right); top.Children.Add(b); }
        DockPanel.SetDock(badge.Root, Dock.Left); top.Children.Add(badge.Root); top.Children.Add(names);
        full.Children.Add(top);

        // The slider for day and night
        full.Children.Add(slider.Below());
        var groove = new Border { CornerRadius = new CornerRadius(16) }; groove.SetResourceReference(Border.BackgroundProperty, "fill"); slider.Children.Add(groove);
        slider.Children.Add(new Border { CornerRadius = new CornerRadius(13), Background = Orange, Width = Inner / 3 - 6, Height = 26, Margin = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = knob });
        var three = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, IsHitTestVisible = false }; slider.Children.Add(three);
        foreach (var (symbol, name) in new[] { ("\uE706", "Day"), ("", "Auto"), ("\uE708", "Night") })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var word = Words(name, 12, "soft", true); word.Margin = new Thickness(7, 0, 0, 0);
            if (symbol == "") { var h = Half(12); row.Children.Add(h); stops.Add((h, [word])); } else { var g = Sign(symbol, 13); row.Children.Add(g); stops.Add((null, [g, word])); }
            row.Children.Add(word); three.Children.Add(row);
        }
        slider.MouseLeftButtonDown += (_, e) => { e.Handled = true; pulling = slider.CaptureMouse(); closing.Stop(); Pull(e.GetPosition(slider).X); };
        slider.MouseMove += (_, e) => { if (pulling) Pull(e.GetPosition(slider).X); };
        slider.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (!pulling) return; pulling = false; slider.ReleaseMouseCapture(); Wear(Stops.At(e.GetPosition(slider).X, Inner)); CloseIn(2); };
        slider.LostMouseCapture += (_, _) => { if (!pulling) return; pulling = false; Snap(); CloseIn(2); };
        closing.Tick += (_, _) => Dressing(false);

        // Whose turn it is
        var turn = new StackPanel { Orientation = Orientation.Horizontal };
        stripSign.Foreground = stripText.Foreground = Brushes.White; stripText.Margin = new Thickness(7, 0, 0, 0);
        turn.Children.Add(stripSign); turn.Children.Add(stripText); strip.Child = turn;
        full.Children.Add(strip.Below());
        full.Children.Add(chips.Below());

        // Tabs
        fold = Press(Sign("", 10), "", () => { folded = !folded; Save(); ShowChat(); }); fold.Width = fold.Height = 22; fold.SetResourceReference(BackgroundProperty, "fill"); fold.SetResourceReference(ForegroundProperty, "soft");
        var bar = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(fold, Dock.Right); bar.Children.Add(fold);
        foreach (var (p, symbol) in new[] { (Panel.Chat, "\uE8BD"), (Panel.Routines, "\uE8EE"), (Panel.Activity, "\uE8FD"), (Panel.Setup, "\uE713") })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var word = new TextBlock { Text = p.ToString(), FontSize = 12, FontWeight = FontWeights.Medium, Margin = new Thickness(5, 0, 0, 0) };
            row.Children.Add(Sign(symbol, 12)); row.Children.Add(word);
            var b = Press(row, null, () => Open(Shown == p ? Panel.None : p));
            b.Padding = new Thickness(8, 5, 8, 5); b.Margin = new Thickness(0, 0, 6, 0);
            tabs[p] = b; bar.Children.Add(b);
        }
        full.Children.Add(bar.Below());

        // The conversation and the lists
        talk = Scroll(chat, Tallest);
        full.Children.Add(panel);
        full.Children.Add(talk.Below(3));
        newest.TextTrimming = live.TextTrimming = TextTrimming.CharacterEllipsis; newest.MaxHeight = 60; live.MaxHeight = 156;
        full.Children.Add(newest.Below()); full.Children.Add(live.Below());
        input = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 14, Padding = new Thickness(0, 2, 0, 2), MaxLength = 4000, VerticalContentAlignment = VerticalAlignment.Center };
        input.SetResourceReference(ForegroundProperty, "ink"); input.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "ink");
        AutomationProperties.SetName(input, "Message Wingmate");
        hint.IsHitTestVisible = false; hint.Margin = new Thickness(3, 0, 0, 0);
        send = Press(Sign("\uE74A", 11), "Send", Submit); send.Width = send.Height = 24; send.Background = Orange; send.Margin = new Thickness(6, 0, 0, 0); send.IsEnabled = false;
        var line = new Grid(); line.Children.Add(input); line.Children.Add(hint);
        var low = new DockPanel(); DockPanel.SetDock(send, Dock.Right); low.Children.Add(send); low.Children.Add(line);
        entry = new Border { CornerRadius = new CornerRadius(17), Padding = new Thickness(12, 5, 5, 5), Child = low }; entry.SetResourceReference(Border.BackgroundProperty, "fill");
        full.Children.Add(entry.Below());

        // The small form
        var face = new Grid(); face.Children.Add(little.Root); face.Children.Add(dot);
        state.Margin = new Thickness(8, 0, 8, 0);
        foreach (var x in new UIElement[] { face, state, cut2, stop2 }) pill.Children.Add(x);
        pill.Background = Brushes.Transparent; pill.ToolTip = "Open Wingmate";

        var both = new Grid(); both.Children.Add(full); both.Children.Add(pill);
        edge.Child = both; edge.SetResourceReference(Border.BackgroundProperty, "veil");
        // Windows rounds the corners of its own glass, by less than ours.
        edge.CornerRadius = new CornerRadius(glass ? 8 : 22);
        Content = edge;

        input.TextChanged += (_, _) => { hint.Visibility = input.Text == "" ? Visibility.Visible : Visibility.Collapsed; send.IsEnabled = input.Text.Trim() != ""; };
        input.PreviewMouseLeftButtonDown += (_, _) => BeginTyping();
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Release(); }
            else if (e.Key == Key.Enter) { e.Handled = true; Submit(); }
        };
        Deactivated += (_, _) => EndTyping(false);
        // Buttons and the text box keep their own clicks; only the space between them moves the window, and only after a real drag.
        MouseLeftButtonDown += (_, e) =>
        {
            if (Within(e.OriginalSource as DependencyObject, Handles) || !Native.GetCursorPos(out grab)) return;
            onPill = small;
            Native.GetWindowRect(hwnd, out from); moved = false; pressed = CaptureMouse();
        };
        MouseMove += (_, _) =>
        {
            if (!pressed || !Native.GetCursorPos(out var p)) return;
            if (!moved && Math.Abs(p.X - grab.X) < 4 && Math.Abs(p.Y - grab.Y) < 4) return;
            moved = true;
            Native.SetWindowPos(hwnd, IntPtr.Zero, from.Left + p.X - grab.X, from.Top + p.Y - grab.Y, 0, 0, 0x15); // no size, no order, no focus
        };
        MouseLeftButtonUp += (_, _) => { if (!pressed) return; var open = onPill && !moved; ReleaseMouseCapture(); if (open) Small = false; };
        LostMouseCapture += (_, _) => { if (!pressed) return; pressed = false; if (moved) Remember(); };
        // Alt+F4 is the same as the cross.
        Closing += (_, e) => { if (leaving) return; e.Cancel = true; Dispatcher.BeginInvoke(() => Shut()); };
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(hwnd, Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
            Native.KeepOutOfPictures(hwnd);
            var source = HwndSource.FromHwnd(hwnd)!;
            source.AddHook(Hook);
            if (glass)
            {
                source.CompositionTarget!.BackgroundColor = Colors.Transparent;
                glass = Native.Frost(hwnd);
                Dress();
                Native.DefWindowProcW(hwnd, WmNcActivate, new IntPtr(1), new IntPtr(-1));
            }
            // Ctrl+Alt+Space, without repeats. Another program may own it already; then the text box is still there.
            Native.RegisterHotKey(hwnd, 1, 0x4003, 0x20);
        };
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(Fit);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Fit);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(Dress);
        Dress(); Mic = micOn; Set(Phase.Off); Show(Panel.Chat);
    }
    static Button Corner(string symbol, string help, Action act)
    {
        var b = Press(Sign(symbol, 9), help, act, true);
        b.Width = 20; b.Height = 24; b.SetResourceReference(ForegroundProperty, "soft");
        return b;
    }

    /// The wing while nothing happens, and otherwise what is happening.
    sealed class Badge
    {
        public readonly Grid Root = new() { Width = 36, Height = 36, VerticalAlignment = VerticalAlignment.Center };
        readonly Ellipse halo = new() { Fill = Soft, RenderTransformOrigin = new Point(0.5, 0.5) }, disc = new() { Width = 30, Height = 30 };
        readonly Image wing = new() { Source = Wing, Width = 19, Height = 19 };
        readonly TextBlock sign = Sign("", 13);
        public Badge() { sign.Foreground = Brushes.White; foreach (var x in new UIElement[] { halo, disc, wing, sign }) Root.Children.Add(x); }
        public void Set(Phase p)
        {
            var calm = p is Phase.Off or Phase.On;
            disc.Fill = calm ? Kit.Badge : Orange;
            wing.Visibility = calm ? Visibility.Visible : Visibility.Collapsed;
            sign.Text = p switch { Phase.Listening => "\uE720", Phase.Working => "\uE7C9", Phase.Speaking => "\uE767", _ => "" };
        }
        public void Level(double v) => halo.RenderTransform = new ScaleTransform(1 + v * 0.45, 1 + v * 0.45);
    }

    // Day and night
    static bool WindowsIsDark => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
    void Dress()
    {
        var dark = wish == Look.Night || (wish == Look.Auto && WindowsIsDark);
        Kit.Dress(Resources, dark, glass);
        if (hwnd != IntPtr.Zero && Native.HasGlass) Native.DarkGlass(hwnd, dark);
        look.Content = wish == Look.Auto ? Half(12) : Sign(wish == Look.Day ? "\uE706" : "\uE708", 13);
        Snap();
    }
    public Look Wish => wish;
    public void Wear(Look l) { wish = l; Save(); Dress(); if (Shown == Panel.Setup) Redraw(); }
    public void Dressing(bool on)
    {
        closing.Stop();
        slider.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) { look.Background = Orange; Snap(); CloseIn(8); } else look.SetResourceReference(BackgroundProperty, "round");
    }
    void CloseIn(double seconds) { closing.Stop(); closing.Interval = TimeSpan.FromSeconds(seconds); closing.Start(); }
    void Pull(double x) { knob.BeginAnimation(TranslateTransform.XProperty, null); knob.X = Stops.Knob(x, Inner); Light(Stops.At(x, Inner)); }
    void Snap()
    {
        if (pulling) return;
        var to = Stops.Knob(Stops.Middle(wish, Inner), Inner);
        if (slider.Visibility == Visibility.Visible && SystemParameters.ClientAreaAnimation) knob.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(to, TimeSpan.FromSeconds(0.2)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        else { knob.BeginAnimation(TranslateTransform.XProperty, null); knob.X = to; }
        Light(wish);
    }
    void Light(Look on)
    {
        for (var i = 0; i < stops.Count; i++)
        {
            var color = i == (int)on ? Brushes.White : (Brush)Resources["soft"];
            if (stops[i].Shape is { } s) s.Fill = color;
            foreach (var t in stops[i].Texts) t.Foreground = color;
        }
    }

    // What is going on
    public Phase Now { get; private set; }
    /// Remembered only when the user chooses it (KeepMic), not when Wingmate gives up listening.
    public bool Mic
    {
        get => micOn;
        set
        {
            micOn = value;
            mic.Content = Sign(value ? "\uE720" : "\uEC54", 12);
            if (value) mic.Background = Orange; else mic.SetResourceReference(BackgroundProperty, "round");
            Help(mic, value ? "Turn the microphone off" : "Turn the microphone on");
        }
    }
    public void Set(Phase p, string? words = null)
    {
        // Keys would miss the app Wingmate works in.
        if (p == Phase.Working && Now != Phase.Working) Release();
        var worked = Now == Phase.Working;
        Now = p;
        status.Text = state.Text = p switch { Phase.Off => "Off", Phase.On => "On", Phase.Listening => "Listening", Phase.Working => "Working", _ => "Speaking" };
        badge.Set(p); little.Set(p);
        cut.Visibility = cut2.Visibility = p is Phase.Working or Phase.Speaking ? Visibility.Visible : Visibility.Collapsed;
        start.Visibility = p == Phase.Off ? Visibility.Visible : Visibility.Collapsed;
        stop.Visibility = stop2.Visibility = p == Phase.Off ? Visibility.Collapsed : Visibility.Visible;
        edge.BorderBrush = Paint(p == Phase.Off ? (byte)64 : (byte)179, Glow.Orange.R, Glow.Orange.G, Glow.Orange.B);
        (string Sign, string Text, Brush Back)? turn = p switch
        {
            Phase.Listening => ("\uE720", "Your turn: speak now", Yours), Phase.Speaking => ("\uE767", "Wingmate is speaking: listen", Speaking), Phase.Working => ("\uE916", "Working: one moment", Busy), _ => null,
        };
        strip.Visibility = turn is null ? Visibility.Collapsed : Visibility.Visible;
        // The strip already says it during a conversation.
        status.Visibility = turn is null ? Visibility.Visible : Visibility.Collapsed;
        if (turn is { } t) (stripSign.Text, stripText.Text, strip.Background) = t;
        if (p != Phase.Listening) Level(0);
        if (words is not null) Text = words;
        if (Shown == Panel.Setup && worked != (p == Phase.Working)) Redraw();
    }
    public void Level(double v) { badge.Level(v); little.Level(v); }
    /// Words that are not part of the conversation: what is being heard, and notes.
    public string Text { set { live.Text = value; live.Visibility = value == "" ? Visibility.Collapsed : Visibility.Visible; } }

    // The conversation. Kept only in memory until Wingmate quits, just like the AI's own memory of it.
    readonly List<(bool Mine, string Text)> lines = [];
    public IReadOnlyList<(bool Mine, string Text)> Lines => lines;
    public void Add(string words, bool mine)
    {
        words = words.Trim();
        if (words == "") return;
        lines.Add((mine, words));
        var t = Words(words, 14);
        var b = new Border { Child = t, CornerRadius = new CornerRadius(13), Padding = new Thickness(11, 7, 11, 7), Margin = new Thickness(mine ? 44 : 0, 7, mine ? 0 : 24, 0), HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        if (mine) b.Background = Soft; else b.SetResourceReference(Border.BackgroundProperty, "fill");
        AutomationProperties.SetName(t, (mine ? "You: " : "Wingmate: ") + words);
        chat.Children.Add(b);
        if (lines.Count > 60) { lines.RemoveAt(0); chat.Children.RemoveAt(0); }
        if (small && !mine) dot.Visibility = Visibility.Visible;
        ShowChat();
    }
    void ShowChat()
    {
        var here = Shown == Panel.Chat;
        fold.Visibility = here && lines.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        fold.Content = Sign(folded ? "\uE70D" : "\uE70E", 10);
        Help(fold, folded ? "Show the whole conversation" : "Show only the newest message");
        talk.Visibility = here && !folded && lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        newest.Visibility = here && folded && lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (lines.Count > 0) { newest.Text = lines[^1].Text; newest.SetResourceReference(TextBlock.ForegroundProperty, lines[^1].Mine ? "soft" : "ink"); }
        entry.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, talk.ScrollToEnd);
    }

    // Small, whole, closed
    /// Only the wing and what Wingmate is doing show. Not remembered: a new start always opens the whole window.
    public bool Small
    {
        get => small;
        set
        {
            Release(); Dressing(false);
            small = value;
            full.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            pill.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (!glass) edge.CornerRadius = new CornerRadius(value ? 26 : 22);
            if (!value) dot.Visibility = Visibility.Collapsed;
        }
    }
    public void Bring() { Show(); Fit(); }
    public void Whole() { if (small) Small = false; Bring(); }
    /// Only for a window that is off: nothing may listen or work without one that shows it.
    public void Vanish() { Small = false; Hide(); }
    public void Leave() { leaving = true; Close(); }

    // Typing
    void Submit()
    {
        if (input.Text.Trim() is not { Length: > 0 } t) return;
        input.Clear(); Release(); Send(t);
    }
    public void Type() { BeginTyping(); }
    void BeginTyping()
    {
        if (typing) return;
        typing = true;
        previous = Native.GetForegroundWindow();
        Native.DropExStyle(hwnd, Native.WS_EX_NOACTIVATE);
        Native.SetForegroundWindow(hwnd);
        Activate();
        input.Focus();
    }
    public void Release() => EndTyping(true);
    void EndTyping(bool giveBack)
    {
        if (!typing) return;
        typing = false;
        Keyboard.ClearFocus();
        Native.AddExStyle(hwnd, Native.WS_EX_NOACTIVATE);
        if (giveBack && previous != IntPtr.Zero && previous != hwnd && Native.IsWindow(previous)) Native.SetForegroundWindow(previous);
    }
    IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WmMouseActivate && !typing && !input.IsMouseOver) { handled = true; return new IntPtr(3); } // the click counts, the focus stays
        if (msg == WmHotKey) { handled = true; HotKey(); }
        // Windows turns its glass off behind a window that is not active, which this one hardly ever is.
        if (msg == WmNcActivate && glass) { handled = true; return Native.DefWindowProcW(h, msg, new IntPtr(1), new IntPtr(-1)); }
        return IntPtr.Zero;
    }

    // Place and memory
    /// Keeps the top right corner where it was, and comes back on screen if a display was unplugged.
    void Fit()
    {
        if (hwnd == IntPtr.Zero || pressed) return;
        Native.GetWindowRect(hwnd, out var r);
        static Box B(RECT x) => new(x.Left, x.Top, x.Right, x.Bottom);
        var b = Box.Fit(corner, r.Width, r.Height, Native.Screens().Select(s => (B(s.Area), B(s.Work), s.Primary)).ToList());
        Native.SetWindowPos(hwnd, new IntPtr(-1), b.Left, b.Top, 0, 0, 0x11);
    }
    void Remember()
    {
        Native.GetWindowRect(hwnd, out var r);
        corner = (r.Right, r.Top);
        Fit();
        Save();
    }
    public void KeepMic() { wanted = micOn; Save(); }
    /// The setup was seen once, so it does not open by itself any more.
    public bool Guided { get; private set; }
    void Recall()
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(Memory)) is not JsonObject o) return;
            micOn = wanted = o.Flag("mic"); folded = o.Flag("folded"); Guided = o.Flag("guided");
            if (Enum.TryParse<Look>(o.Str("look"), true, out var l) && Enum.IsDefined(l)) wish = l;
            if (o.Int("x") is { } x && o.Int("y") is { } y) corner = (x, y);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
    }
    void Save()
    {
        var o = new JsonObject { ["mic"] = wanted, ["folded"] = folded, ["guided"] = Guided, ["look"] = wish.ToString().ToLowerInvariant() };
        if (corner is { } c) (o["x"], o["y"]) = (c.X, c.Y);
        try { Directory.CreateDirectory(Power.Dir); File.WriteAllText(Memory, o.ToJsonString()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
