using System.Windows.Forms;
using Wingmate.Core;

namespace Wingmate;

/// <summary>The wing near the clock. It brings the window back after it was closed, and it is the only way to quit.</summary>
sealed class Tray : IDisposable
{
    readonly NotifyIcon icon;
    public Tray(Action open, Action startStop, Action type, Action setup, Action quit, Func<bool> on)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Wingmate", null, (_, _) => open());
        var main = menu.Items.Add("Start", null, (_, _) => startStop());
        menu.Items.Add("Type a Request\u2026", null, (_, _) => type());
        menu.Items.Add("Setup", null, (_, _) => setup());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem($"Version {Mind.Version}") { Enabled = false });
        menu.Items.Add("Quit Wingmate", null, (_, _) => quit());
        menu.Opening += (_, _) => main.Text = on() ? "Stop" : "Start";
        icon = new NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!), Text = "Wingmate", ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) open(); };
    }
    public void Dispose() { icon.Visible = false; icon.ContextMenuStrip?.Dispose(); icon.Dispose(); }
}
