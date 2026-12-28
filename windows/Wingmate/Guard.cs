using System.Runtime.InteropServices;

namespace Wingmate;

/// <summary>Watches the real keyboard and mouse so the user always wins over the agent.</summary>
sealed class Guard
{
    public static readonly IntPtr Tag = new(0x57494E47); // marks our own events
    const ushort Heartbeat = 0xE8; // a key code no keyboard or app uses
    const uint Reinstall = 0x8001;
    readonly object gate = new();
    readonly AutoResetEvent beat = new(false), installed = new(false);
    readonly Native.HookProc keyProc, mouseProc; // held here so they are not garbage collected
    IntPtr keyHook, mouseHook;
    uint thread;
    bool stopped, cancelled;
    string? round;
    int hands, ours;
    long moved = long.MinValue / 2, lastEsc = long.MinValue / 2;
    bool escDown;

    public Guard() { keyProc = OnKey; mouseProc = OnMouse; }
    T Sync<T>(Func<T> f) { lock (gate) return f(); }
    /// Esc twice, or the main switch is off.
    public bool Stopped => Escaped || !Power.On;
    /// Esc twice, and Start was not pressed since.
    public bool Escaped
    {
        get
        {
            var (s, r) = Sync(() => (stopped, round));
            return s && (r is null || r == Power.Round);
        }
    }
    public void Forget() { lock (gate) stopped = false; }
    public bool Cancelled { get => Sync(() => cancelled); set { lock (gate) cancelled = value; } }
    /// Counts the user's own key presses and clicks.
    public int Hands => Sync(() => hands);
    public double Idle => Sync(() => (Environment.TickCount64 - moved) / 1000.0);

    /// UI Automation sometimes presses a key or clicks on our behalf, without our mark. While such a call runs,
    /// simulated input is not the user's. Real keys and clicks still are.
    public void Ours(Action a)
    {
        lock (gate) ours++;
        try { a(); } finally { lock (gate) ours--; }
    }

    /// Without working hooks there is no emergency stop. Windows can drop a hook without notice, so test it each time.
    public bool Start()
    {
        if (thread == 0)
        {
            new Thread(Loop) { IsBackground = true, Name = "hooks", Priority = ThreadPriority.Highest }.Start();
            installed.WaitOne(3000);
        }
        if (Alive()) return true;
        installed.Reset();
        Native.PostThreadMessageW(thread, Reinstall, IntPtr.Zero, IntPtr.Zero);
        installed.WaitOne(3000);
        return Alive();
    }
    bool Alive()
    {
        if (!Sync(() => keyHook != IntPtr.Zero && mouseHook != IntPtr.Zero)) return false;
        beat.Reset();
        Input.Raw(Heartbeat, false); Input.Raw(Heartbeat, true);
        return beat.WaitOne(500);
    }
    void Loop()
    {
        thread = Native.GetCurrentThreadId();
        Install();
        while (Native.GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0)
            if (m.message == Reinstall) Install();
    }
    void Install()
    {
        lock (gate)
        {
            if (keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyHook);
            if (mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(mouseHook);
            var mod = Native.GetModuleHandleW(null);
            keyHook = Native.SetWindowsHookExW(13, keyProc, mod, 0);
            mouseHook = Native.SetWindowsHookExW(14, mouseProc, mod, 0);
        }
        installed.Set();
    }
    IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code == 0)
        {
            var k = Marshal.PtrToStructure<Native.KBDLL>(l);
            if (k.extra == Tag) { if (k.vk == Heartbeat) beat.Set(); }
            else lock (gate)
            {
                if (ours > 0 && (k.flags & 0x10) != 0) return Native.CallNextHookEx(IntPtr.Zero, code, w, l);
                var down = w.ToInt64() is 0x100 or 0x104;
                moved = Environment.TickCount64;
                if (down) hands++;
                if (k.vk == 0x1B)
                {
                    if (down && !escDown) // holding the key repeats it; only separate presses count
                    {
                        if (moved - lastEsc < 1000)
                        {
                            stopped = true; round = null;
                            // Windows drops a hook that takes long, so files and signals are left to another thread.
                            ThreadPool.QueueUserWorkItem(_ => { var r = Power.Round; lock (gate) round = r; Power.Stop(); });
                        }
                        lastEsc = moved;
                    }
                    escDown = down;
                }
            }
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, w, l);
    }
    IntPtr OnMouse(int code, IntPtr w, IntPtr l)
    {
        if (code == 0 && Marshal.PtrToStructure<Native.MSLL>(l) is var m && m.extra != Tag)
            lock (gate)
            {
                if (ours > 0 && (m.flags & 1) != 0) return Native.CallNextHookEx(IntPtr.Zero, code, w, l);
                moved = Environment.TickCount64;
                if (w.ToInt64() is 0x201 or 0x204 or 0x207 or 0x20B) hands++;
            }
        return Native.CallNextHookEx(IntPtr.Zero, code, w, l);
    }
}
