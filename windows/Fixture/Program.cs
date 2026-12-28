using System.Diagnostics;
using System.Globalization;

// The window that e2e.py operates. It closes by itself after two minutes.
static class Program
{
    // Without this, clicks sent by other programs arrive on a thread where timers never fire.
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var end = new System.Windows.Forms.Timer { Interval = 120_000, Enabled = true };
        end.Tick += (_, _) => Application.Exit();
        Application.Run(args.Contains("canvas") ? new Canvas() : new Fields());
    }
}

sealed class Fields : Form
{
    readonly TextBox name = new() { AccessibleName = "Name", Bounds = new(20, 40, 300, 24) };
    readonly Label label = new() { Text = "count 0", Bounds = new(20, 155, 300, 24) };
    int count;
    public Fields()
    {
        Text = "Wingmate Fixture"; ClientSize = new(340, 190); StartPosition = FormStartPosition.CenterScreen;
        var secret = new TextBox { AccessibleName = "Secret", Text = "hunter2", UseSystemPasswordChar = true, Bounds = new(20, 75, 300, 24) };
        var add = new Button { Text = "Add", Bounds = new(20, 110, 80, 30) };
        var later = new Button { Text = "Later", Bounds = new(110, 110, 80, 30) };
        add.Click += (_, _) => Add();
        later.Click += (_, _) => { var t = new System.Windows.Forms.Timer { Interval = 1000, Enabled = true }; t.Tick += (_, _) => { t.Dispose(); label.Text = "Ready"; }; };
        var bar = new MenuStrip();
        var view = new ToolStripMenuItem("&View");
        var deep = new ToolStripMenuItem("Developer");
        deep.DropDownItems.Add(new ToolStripMenuItem("Bump", null, (_, _) => Add()));
        view.DropDownItems.Add(deep); bar.Items.Add(view);
        MainMenuStrip = bar;
        Controls.AddRange([name, secret, add, later, label, bar]);
    }
    void Add() { count++; label.Text = $"count {count} {name.Text}"; }
}

/// Draws everything itself, like a game or a drawing app, so only its picture tells what is there.
sealed class Canvas : Form
{
    int dots, wheel, hits;
    double held;
    bool pressed;
    Stopwatch? down;
    Rectangle Spot => Zoom(new(100, 40, 140, 50));
    Rectangle Zoom(Rectangle r) { var z = DeviceDpi / 96.0; return new((int)(r.X * z), (int)(r.Y * z), (int)(r.Width * z), (int)(r.Height * z)); }
    public Canvas()
    {
        AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true; BackColor = Color.White; StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
        Load += (_, _) => ClientSize = Zoom(new(0, 0, 340, 180)).Size;
        Tell();
    }
    void Tell() => Text = string.Create(CultureInfo.InvariantCulture, $"dots {dots} wheel {wheel} hits {hits} held {held:0.0}");
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.FillRectangle(Brushes.Orange, Spot);
        using var font = new Font("Arial", 15, FontStyle.Bold);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        e.Graphics.DrawString("LEVEL UP", font, Brushes.Black, Spot, center);
    }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; if (Spot.Contains(e.Location)) { hits++; Tell(); } }
    protected override void OnMouseUp(MouseEventArgs e) => pressed = false;
    protected override void OnMouseMove(MouseEventArgs e) { if (pressed) { dots++; Tell(); } }
    protected override void OnMouseWheel(MouseEventArgs e) { wheel++; Tell(); }
    protected override void OnKeyDown(KeyEventArgs e) => down ??= Stopwatch.StartNew();
    protected override void OnKeyUp(KeyEventArgs e) { if (down is null) return; held = down.Elapsed.TotalSeconds; down = null; Tell(); }
}
