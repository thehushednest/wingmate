using System.Runtime.InteropServices;
using Wingmate.Core;

namespace Wingmate;

/// <summary>Sends keyboard and mouse events, all tagged so Guard can tell them from the user's.</summary>
static class Input
{
    static void Send(params Native.INPUT[] i)
    {
        if (Native.SendInput((uint)i.Length, i, Marshal.SizeOf<Native.INPUT>()) != i.Length) throw new WingError("Windows refused the input");
    }
    static Native.INPUT Key(ushort vk, ushort scan, uint flags) =>
        new() { type = 1, u = new() { ki = new() { vk = vk, scan = scan, flags = flags, extra = Guard.Tag } } };
    static Native.INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0) =>
        new() { type = 0, u = new() { mi = new() { dx = dx, dy = dy, data = data, flags = flags, extra = Guard.Tag } } };

    public static void Raw(ushort vk, bool up) => Native.SendInput(1, [Key(vk, 0, up ? 2u : 0)], Marshal.SizeOf<Native.INPUT>());
    /// Windows only lets the process that sent the last input change the front window.
    public static void Nudge() => Native.SendInput(1, [Mouse(0)], Marshal.SizeOf<Native.INPUT>());

    static Native.INPUT One(ushort vk, bool up, bool ext) => Key(vk, (ushort)Native.MapVirtualKeyW(vk, 0), (up ? 2u : 0) | (ext ? 1u : 0));
    static List<ushort> Mods(KeyChord k)
    {
        var mods = new List<ushort>();
        if (k.Control) mods.Add(0x11);
        if (k.Alt) mods.Add(0x12);
        if (k.Shift) mods.Add(0x10);
        return mods;
    }
    public static void Chord(KeyChord k)
    {
        var mods = Mods(k);
        // One call, so nothing the user types can land between the modifiers and the key.
        Send([.. mods.Select(m => One(m, false, false)), One(k.Code, false, k.IsExtended), One(k.Code, true, k.IsExtended),
              .. Enumerable.Reverse(mods).Select(m => One(m, true, false))]);
    }
    /// Keeps a key down, as games and some editors need. `go` is asked along the way, so the user can stop it.
    public static bool Hold(KeyChord k, double seconds, Func<bool> go)
    {
        var mods = Mods(k);
        try
        {
            Send([.. mods.Select(m => One(m, false, false)), One(k.Code, false, k.IsExtended)]);
            for (var t = System.Diagnostics.Stopwatch.StartNew(); t.Elapsed.TotalSeconds < seconds; Thread.Sleep(15)) if (!go()) return false;
            return true;
        }
        finally { Send([One(k.Code, true, k.IsExtended), .. Enumerable.Reverse(mods).Select(m => One(m, true, false))]); }
    }
    public static void Chunk(string s)
    {
        if (s == "\n") { Chord(KeyChord.Parse("return")); return; }
        if (s == "\t") { Chord(KeyChord.Parse("tab")); return; }
        Send(s.SelectMany(c => new[] { Key(0, c, 4), Key(0, c, 4 | 2) }).ToArray());
        Thread.Sleep(6);
    }

    static void Move(POINT p)
    {
        var v = Native.VirtualScreen;
        static int Norm(int a, int lo, int size) => (int)Math.Round((a - lo) * 65535.0 / Math.Max(1, size - 1));
        Send(Mouse(0x1 | 0x8000 | 0x4000, Norm(p.X, v.Left, v.Width), Norm(p.Y, v.Top, v.Height)));
    }
    static (uint Down, uint Up) Button(bool right) => right ^ (Native.GetSystemMetrics(23) != 0) ? (0x8u, 0x10u) : (0x2u, 0x4u);
    public static void Click(POINT p, bool right, int count)
    {
        Move(p); Thread.Sleep(15);
        var (down, up) = Button(right);
        for (var i = 0; i < Math.Clamp(count, 1, 3); i++) { Send(Mouse(down)); Thread.Sleep(12); Send(Mouse(up)); Thread.Sleep(12); }
    }
    /// Freehand: one press that follows every point. False when `go` ended it early.
    public static bool Path(IReadOnlyList<POINT> pts, Func<bool> go)
    {
        var (down, up) = Button(false);
        Move(pts[0]); Thread.Sleep(15); Send(Mouse(down));
        try
        {
            Thread.Sleep(60);
            var last = pts[0];
            foreach (var p in pts.Skip(1))
            {
                int dx = p.X - last.X, dy = p.Y - last.Y, n = Math.Max(1, (int)(Math.Sqrt((double)dx * dx + (double)dy * dy) / 8));
                for (var i = 1; i <= n; i++)
                {
                    if (!go()) return false;
                    Move(new POINT { X = last.X + dx * i / n, Y = last.Y + dy * i / n }); Thread.Sleep(5);
                }
                last = p;
            }
            return true;
        }
        finally { Send(Mouse(up)); }
    }
    public static void Scroll(POINT p, int dy, int dx)
    {
        Move(p); Thread.Sleep(15);
        // One wheel notch is 120 units, which by default scrolls three lines.
        if (dy != 0) Send(Mouse(0x800, data: -Math.Clamp(dy, -1000, 1000) * 40));
        if (dx != 0) Send(Mouse(0x1000, data: Math.Clamp(dx, -1000, 1000) * 40));
    }
}
