using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Wingmate;

/// <summary>A neon frame around every screen, so it is always obvious that Wingmate is on or using the computer.</summary>
static class Glow
{
    public enum Mood { Off, Calm, Busy }
    /// The voice window already draws the frame for the server it starts itself.
    public static readonly bool Quiet = Environment.GetEnvironmentVariable("WINGMATE_CHILD") is not null;
    public static readonly Color Orange = Color.FromRgb(255, 107, 33);
    static readonly List<Window> strips = [];
    static Mood mood;
    static DispatcherTimer? timer;
    static bool watching;

    public static void Set(Mood m) => Ui.Loop.Value.BeginInvoke(() => { timer?.Stop(); Apply(m); });
    /// Lights up for a while and goes out by itself unless it is called again.
    public static void Hold(double seconds)
    {
        if (Quiet) return;
        Ui.Loop.Value.BeginInvoke(() =>
        {
            if (timer is null) { timer = new DispatcherTimer(); timer.Tick += (_, _) => { timer.Stop(); Apply(Mood.Off); }; }
            timer.Stop(); timer.Interval = TimeSpan.FromSeconds(seconds); timer.Start();
            Apply(Mood.Busy);
        });
    }
    static void Apply(Mood m)
    {
        if (!watching)
        {
            watching = true;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Ui.Loop.Value.BeginInvoke(() => { if (mood != Mood.Off) { Build(); Animate(); } });
        }
        if (m == mood) return;
        var before = mood;
        mood = m;
        if (m == Mood.Off) { Clear(); return; }
        if (before == Mood.Off) Build();
        Animate();
    }
    static void Clear() { strips.ForEach(w => w.Close()); strips.Clear(); }
    /// Four thin windows per screen instead of one large one: Windows copies the whole picture of such a window at every change.
    static void Build()
    {
        Clear();
        foreach (var (a, _, _) in Native.Screens())
        {
            var t = Math.Max(36, a.Height / 30);
            foreach (var r in new[]
            {
                new RECT { Left = a.Left, Top = a.Top, Right = a.Right, Bottom = a.Top + t }, new RECT { Left = a.Left, Top = a.Bottom - t, Right = a.Right, Bottom = a.Bottom },
                new RECT { Left = a.Left, Top = a.Top + t, Right = a.Left + t, Bottom = a.Bottom - t }, new RECT { Left = a.Right - t, Top = a.Top + t, Right = a.Right, Bottom = a.Bottom - t },
            })
                strips.Add(Ui.Glass(new Neon(a, r), new POINT { X = r.Left, Y = r.Top }, r.Width, r.Height));
        }
    }
    static void Animate()
    {
        var (low, high, time) = mood == Mood.Busy ? (0.3, 1.0, 0.9) : (0.12, 0.5, 2.4);
        foreach (var w in strips)
        {
            w.BeginAnimation(UIElement.OpacityProperty, null);
            w.Opacity = high;
            // Windows' own switch for people who do not want movement.
            if (!SystemParameters.ClientAreaAnimation) continue;
            var a = new DoubleAnimation(low, high, TimeSpan.FromSeconds(time)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(a, 20);
            w.BeginAnimation(UIElement.OpacityProperty, a);
        }
    }

    /// The part of one screen's frame that falls in one strip: a wide soft halo, a coloured tube and a hot, nearly white core.
    sealed class Neon(RECT screen, RECT strip) : FrameworkElement
    {
        static readonly Pen[] Pens =
        [
            Line(64, Orange, 0.05), Line(48, Orange, 0.06), Line(34, Orange, 0.08), Line(22, Orange, 0.12), Line(13, Orange, 0.25), Line(5, Orange, 1), Line(1.6, Color.FromRgb(255, 230, 204), 0.95),
        ];
        static Pen Line(double width, Color c, double strength)
        {
            var p = new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * strength), c.R, c.G, c.B)), width);
            p.Freeze();
            return p;
        }
        protected override void OnRender(DrawingContext dc)
        {
            // Everything here is in real pixels.
            var s = VisualTreeHelper.GetDpi(this).DpiScaleX;
            dc.PushTransform(new ScaleTransform(1 / s, 1 / s));
            dc.PushTransform(new TranslateTransform(screen.Left - strip.Left, screen.Top - strip.Top));
            foreach (var p in Pens) dc.DrawRoundedRectangle(null, p, new Rect(4, 4, screen.Width - 8, screen.Height - 8), 14, 14);
            dc.Pop(); dc.Pop();
        }
    }
}
