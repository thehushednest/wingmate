using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Wingmate;

/// <summary>Highlights, the status pill and the permission dialog. Owns one thread for all windows.</summary>
static class Ui
{
    /// <summary>The thread that owns every window of this program.</summary>
    public static readonly Lazy<Dispatcher> Loop = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var t = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true, Name = "ui" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return ready.Task.Result;
    });
    static readonly Brush Accent = Frozen(Color.FromRgb(217, 107, 69)), Dark = Frozen(Color.FromArgb(215, 0, 0, 0));
    static readonly List<Window> shown = [];
    static int generation;
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// A window that is only a picture: clicks pass through and it never takes the focus.
    public static Window Glass(UIElement content, POINT at, int w = 0, int h = 0)
    {
        var win = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false,
            ShowActivated = false, IsHitTestVisible = false, ResizeMode = ResizeMode.NoResize, Content = content, Title = "",
            SizeToContent = w == 0 ? SizeToContent.WidthAndHeight : SizeToContent.Manual,
        };
        win.SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(win).Handle,
            Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
        win.Show();
        var hwnd = new WindowInteropHelper(win).Handle;
        // In real pixels. The second call undoes the resize that crossing to a monitor with another scale can cause.
        for (var i = 0; i < 2; i++) Native.SetWindowPos(hwnd, new IntPtr(-1), at.X, at.Y, w, h, 0x10u | (w == 0 ? 1u : 0));
        // Marks and frames should not get into the pictures the model sees.
        Native.KeepOutOfPictures(hwnd);
        return win;
    }
    static Border Pill(string text, Brush back) => new()
    {
        Background = back, CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 4, 9, 4),
        Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.Medium },
    };
    static void Add(Window w) => shown.Add(w);
    static void Clear() { shown.ForEach(w => w.Close()); shown.Clear(); }

    public static void Show(List<(RECT Rect, string Label)> marks, string status, double seconds) => Loop.Value.BeginInvoke(() =>
    {
        var g = ++generation;
        Clear();
        foreach (var (r, label) in marks)
        {
            Add(Glass(new Border { BorderBrush = Accent, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(7) },
                  new POINT { X = r.Left - 5, Y = r.Top - 5 }, r.Width + 10, r.Height + 10));
            if (label != "") Add(Glass(Pill(label, Accent), new POINT { X = r.Left - 5, Y = r.Top > 45 ? r.Top - 40 : r.Bottom + 8 }));
        }
        if (status != "") Add(Glass(Pill(status, Dark), new POINT { X = Native.GetSystemMetrics(0) / 2 - 150, Y = 16 }));
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, _) => { t.Stop(); if (g == generation) Clear(); };
        t.Start();
    });
    static long kept = long.MinValue / 2;
    /// Keeps a status pill up during long waits without redrawing it on every check.
    public static void Keep(string status)
    {
        if (Environment.TickCount64 - kept < 1500) return;
        kept = Environment.TickCount64;
        Show([], status, 2.5);
    }
    public static void Hide() { if (Loop.IsValueCreated) Loop.Value.Invoke(() => { generation++; Clear(); }); }

    public static void Tell(string title, string body) => Loop.Value.Invoke(() => MessageBox.Show(body, title, MessageBoxButton.OK, MessageBoxImage.Warning));

    /// The agent is blocked while this is open. "No" is the default, there are no letter shortcuts that stray typing
    /// could hit, Allow is off for a moment so a click already on its way cannot land on it, and silence means no.
    public static bool Ask(string title, string body) => Loop.Value.Invoke(() =>
    {
        var yes = false;
        var no = new Button { Content = "Tidak / No", IsDefault = true, IsCancel = true, MinWidth = 110, Padding = new Thickness(10, 5, 10, 5) };
        var allow = new Button { Content = "Izinkan / Allow", MinWidth = 110, Margin = new Thickness(0, 0, 10, 0), Padding = new Thickness(10, 5, 10, 5), IsEnabled = false };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        row.Children.Add(allow); row.Children.Add(no);
        var box = new StackPanel { Margin = new Thickness(20) };
        box.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        box.Children.Add(row);
        var win = new Window
        {
            Title = title, Content = box, Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };
        no.Click += (_, _) => win.Close();
        allow.Click += (_, _) => { yes = true; win.Close(); };
        var arm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.8) };
        arm.Tick += (_, _) => { arm.Stop(); allow.IsEnabled = true; };
        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        end.Tick += (_, _) => win.Close();
        // Pressing Stop answers every open question with no.
        var off = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.25) };
        off.Tick += (_, _) => { if (!Power.On) win.Close(); };
        win.ContentRendered += (_, _) => { Input.Nudge(); Native.SetForegroundWindow(new WindowInteropHelper(win).Handle); no.Focus(); arm.Start(); end.Start(); off.Start(); };
        win.ShowDialog();
        arm.Stop(); end.Stop(); off.Stop();
        return yes && Power.On;
    });
}
