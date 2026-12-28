using System.Text.Json.Nodes;
using System.IO;
using System.Windows.Threading;
using Wingmate.Core;

namespace Wingmate;

/// <summary>The app with the small window. Start is the main switch: before it, no assistant can see or do anything.
/// With the microphone on it is a conversation: it listens, works, answers out loud and listens again.
/// Everything here runs on the Ui thread.</summary>
sealed class Talk
{
    /// A forgotten conversation should not keep the microphone open forever.
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(3);
    readonly RoutineStore store;
    readonly Bubble bubble;
    readonly Tray tray;
    readonly Session session = new(Power.Set);
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Action closed;
    Settings set;
    Voice voice;
    IMind brain;
    Pick pick;
    CancellationTokenSource? ears;
    System.Diagnostics.Process? runner;
    bool enough, halted, cutting, stopping;
    int spoken, failures, brains;
    string? pending;
    /// What was said before the user chose another AI, for its first request.
    string earlier = "";
    DateTime heardAt;
    List<string> here = [];
    HashSet<string> apps = [];
    DateTime looked, named;
    (DateTime, long)? seen;

    Talk(Settings s, RoutineStore routines, Action closed)
    {
        set = s; store = routines; this.closed = closed;
        bubble = new Bubble();
        session.Mic = bubble.Mic;
        voice = new Voice(s.Language, () => ui.BeginInvoke(Quieter));
        pick = s.Pick();
        brain = NewBrain();
        bubble.Start = Begin; bubble.Stop = () => End(); bubble.CutIn = bubble.HotKey = Once; bubble.SwitchMic = SwitchMic;
        bubble.Shut = () => { End(); bubble.Vanish(); };
        bubble.Send = Typed; bubble.Open = Open; bubble.Connect = Connect;
        bubble.Play = Play; bubble.Remove = Remove; bubble.Clear = () => { Power.Diary.Clear(); Refresh(); };
        bubble.Think = Think; bubble.Speak = Speak; bubble.Aloud = on => { set = set.Aloud(on); if (!on) voice.Stop(); Tell(); };
        tray = new Tray(bubble.Whole, () => { if (session.On) End(); else { bubble.Whole(); Begin(); } }, () => { Open(Panel.Chat); bubble.Whole(); bubble.Type(); }, () => { Open(Panel.Setup); bubble.Whole(); }, Quit, () => session.On);
        bubble.Set(Phase.Off, "Press Start to let your AI work.");
        Tell();
        if (!bubble.Guided) Open(Panel.Setup);
        bubble.Bring();
        Task.Run(() => Power.Diary.Trim(300));
        brain.WarmUp();
        clock.Tick += (_, _) => Look(); clock.Start(); Look();
    }
    void Quit()
    {
        clock.Stop(); End(); ears?.Cancel(); voice.Dispose(); Glow.Set(Glow.Mood.Off); brain.Dispose(); tray.Dispose(); bubble.Leave(); closed();
    }
    IMind NewBrain()
    {
        var mine = ++brains;
        // The last words of an AI that was replaced are not for this conversation.
        return Mind.Make(set, Environment.ProcessPath!, Tools.Guide, Power.Dir, e => ui.BeginInvoke(() => { if (brains == mine) On(e); }));
    }

    /// <summary>One window at a time: starting a second one only brings the first one's window up.</summary>
    public static int Run(string config, RoutineStore store, bool knock)
    {
        // Set when a server that belongs to a window had to start us; this window draws its own frame.
        Environment.SetEnvironmentVariable("WINGMATE_CHILD", null);
        // The signals exist before the mutex, so a second window can always hand over.
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Power.ShowEvent);
        using var knocked = new EventWaitHandle(false, EventResetMode.AutoReset, Power.KnockEvent);
        using var off = new EventWaitHandle(false, EventResetMode.AutoReset, Power.OffEvent);
        using var one = new Mutex(true, @"Local\wingmate-app", out var first);
        if (!first) { (knock ? knocked : show).Set(); return 0; }
        var s = new Settings();
        string? broken = null;
        // There is no console to complain to, so the window says it.
        try { s = Settings.Load(config); Policy.Load(config); } catch (Exception e) when (e is WingError or IOException or UnauthorizedAccessException) { broken = e.Message; }
        if (broken is not null) { Ui.Tell("Wingmate", broken); return 1; }
        using var over = new ManualResetEvent(false);
        Talk t = null!;
        Ui.Loop.Value.Invoke(() => { t = new Talk(s, store, () => over.Set()); if (knock) t.Knock(); });
        for (var signals = new WaitHandle[] { over, off, knocked, show }; ;)
            switch (WaitHandle.WaitAny(signals))
            {
                case 0: return 0;
                case 1: Ui.Loop.Value.BeginInvoke(t.Escaped); break;
                case 2: Ui.Loop.Value.BeginInvoke(t.Knock); break;
                default: Ui.Loop.Value.BeginInvoke(t.bubble.Whole); break;
            }
    }

    /// An assistant tried to work while everything is off.
    void Knock()
    {
        if (session.On) { bubble.Bring(); return; }
        Set(Phase.Off, "An AI wants to work. Press Start to allow it."); bubble.Whole();
    }
    void Escaped() { if (session.On) End("Stopped. Press Start to go on."); }

    void Set(Phase p, string? text = null)
    {
        bubble.Set(p, text);
        Glow.Set(p == Phase.Working ? Glow.Mood.Busy : session.On ? Glow.Mood.Calm : Glow.Mood.Off);
    }
    Phase Rest => session.On ? Phase.On : Phase.Off;
    void Stuck() => Set(Phase.Off, "Could not switch on. The folder %LOCALAPPDATA%\\Wingmate cannot be written or is in use.");
    void Begin()
    {
        if (session.On) return;
        if (!session.Start()) { Stuck(); return; }
        halted = false; heardAt = DateTime.UtcNow; failures = 0;
        if (!session.Live) { Set(Phase.On, "On. Your AI may work now."); return; }
        if (set.Deaf() is { } why) { Deafen(why); return; }
        var hello = set.Say("Halo, saya siap. Mau dibantu apa?", "Hi, I'm ready. What can I do?");
        Set(Phase.On, ""); bubble.Add(hello, false); Say(hello); Next();
    }
    void End(string? bye = null)
    {
        // First of all, so that running work stops at once.
        session.Stop();
        StopListening(); pending = null; voice.Stop(); Cut(); halted = true;
        Set(Phase.Off, bye ?? "Off. No AI can see or do anything.");
    }
    /// One request without Start is the user's own wish, so it switches on just for that.
    bool Single() { if (session.Single()) return true; Stuck(); return false; }
    void SwitchMic()
    {
        if (!session.Mic && set.Deaf() is { } why) { bubble.Text = why; return; }
        session.Mic = bubble.Mic = !session.Mic;
        bubble.KeepMic();
        if (!session.On || session.Once) return;
        if (session.Mic) { heardAt = DateTime.UtcNow; failures = 0; Next(); }
        else if (ears is not null) { StopListening(); Set(Phase.On, "Microphone off. Your AI may still work."); }
    }
    /// A conversation cannot go on without ears, so the microphone goes off with the reason, instead of hanging. The main switch stays.
    void Deafen(string why)
    {
        StopListening();
        session.Deafen(); bubble.Mic = session.Mic;
        Set(Rest, why);
    }
    /// The stopped turn still reports back once, and that must not look like a failure.
    void Cut() { StopRoutine(); if (brain.Busy && !cutting) { cutting = true; brain.Interrupt(); } }
    /// Decides what comes next once the work is done and nothing is being read out.
    void Next()
    {
        if (spoken > 0 || brain.Busy || runner is not null || ears is not null) return;
        if (!session.Finish()) { Set(Phase.Off); return; }
        if (!session.Live) { Set(Phase.On); return; }
        if (DateTime.UtcNow - heardAt > Patience) { Deafen("Microphone off for now. Your AI may still work."); return; }
        // It never listens while it talks, so it cannot answer its own voice.
        Listen();
    }
    void Quieter()
    {
        spoken = Math.Max(0, spoken - 1);
        if (spoken > 0 || ears is not null || halted) return;
        if (brain.Busy || runner is not null) Set(Phase.Working); else Next();
    }
    void Say(string t)
    {
        if (!set.Speak || !voice.Ready) return;
        // The frame keeps pulsing while work goes on during the sentence.
        spoken++; Set(Phase.Speaking); if (brain.Busy) Glow.Set(Glow.Mood.Busy);
        voice.Say(t);
    }

    /// Ctrl+Alt+Space and the cut-in button start, finish and cut in: pressed during work, they stop that turn and listen.
    void Once()
    {
        if (ears is not null) { enough = true; return; }
        bubble.Bring();
        heardAt = DateTime.UtcNow; failures = 0;
        voice.Stop(); Cut();
        if (set.Deaf() is { } why) { bubble.Text = why; return; }
        if (Single()) { halted = false; Listen(); }
    }
    void Listen()
    {
        if (ears is not null) return;
        var mine = ears = new CancellationTokenSource();
        enough = false;
        Set(Phase.Listening, session.Live ? null : "");
        Task.Run(() =>
        {
            string heard = "", error = "";
            try
            {
                var sound = Mic.Record(l => ui.BeginInvoke(() => { if (ears == mine) bubble.Level(l); }), () => Volatile.Read(ref enough), mine.Token);
                if (sound.Length > 0) { ui.BeginInvoke(() => { if (ears == mine) { bubble.Level(0); bubble.Text = "…"; } }); heard = Whisper.Hear(set, sound, mine.Token); }
            }
            catch (WingError e) { error = e.Message; }
            catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException or AggregateException) { error = e is OperationCanceledException ? "" : e.Message; }
            ui.BeginInvoke(() => { if (ears == mine) { ears = null; Heard(heard, error); } });
        });
    }
    void StopListening() { ears?.Cancel(); ears = null; }
    void Heard(string text, string error)
    {
        if (error != "")
        {
            if (session.Live && ++failures < 3) Next(); else Deafen("Listening failed: " + error);
            return;
        }
        failures = 0;
        if (text != "")
        {
            heardAt = DateTime.UtcNow;
            if (session.Live && Whisper.Goodbye(text)) End(); else Send(text);
        }
        else if (session.Live) Next();
        else
        {
            session.Finish();
            Set(Rest, "I heard nothing.");
        }
    }

    void Send(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        StopListening(); voice.Stop();
        halted = false; heardAt = DateTime.UtcNow;
        // Talking on after a look at the setup brings the conversation back.
        if (bubble.Shown == Panel.Setup) Open(Panel.Chat);
        bubble.Add(text, true); Set(Phase.Working, "");
        var front = Apps.Running().FirstOrDefault(a => !a.Process.Equals("wingmate", StringComparison.OrdinalIgnoreCase))?.Name;
        var full = earlier + (front is null ? "" : $"[front app: {front}]\n") + text;
        earlier = "";
        // An interrupted turn has to finish first; its result must not be mistaken for this answer.
        if (brain.Busy) { pending = full; Cut(); } else brain.Ask(full);
    }
    void On(Event e)
    {
        if (e is Event.Done && pending is { } p) { pending = null; cutting = false; brain.Ask(p); return; }
        var stopped = false;
        if (e is Event.Done) { stopped = cutting; cutting = false; }
        if (ears is not null || pending is not null || halted || cutting) return;
        switch (e)
        {
            case Event.Working: if (spoken == 0) Set(Phase.Working); break;
            case Event.Say s: bubble.Text = ""; bubble.Add(s.Text, false); Say(s.Text); break;
            case Event.Done d:
                if (d.Failed && !stopped) Deafen("Stopped: " + Lines.OneLine(d.Text, 300)); else Next();
                break;
        }
    }

    /// A typed message works like a spoken one: it also cuts in on an answer or on work.
    void Typed(string t)
    {
        StopListening(); voice.Stop(); Cut();
        if (Single()) Send(t);
    }

    // The panels
    void Open(Panel p)
    {
        seen = null;
        bubble.Show(p);
        if (p == Panel.Setup) { Tell(); Find(); }
        if (p == Panel.Routines) bubble.SetRoutines(store.All(), Running);
        Refresh();
    }
    void Refresh()
    {
        if (bubble.Shown == Panel.Routines && store.All() is var all && !all.Select(r => r.Name).SequenceEqual(bubble.RoutineNames)) bubble.SetRoutines(all, Running);
        if (bubble.Shown != Panel.Activity || Power.Diary.Mark is var m && m == seen) return;
        seen = m;
        var l = Power.Diary.Last(300); l.Reverse();
        bubble.SetActivity(l);
    }
    /// What the setup says about the choices that were made.
    void Tell() => bubble.Facts = bubble.Facts with
    {
        Pick = pick, Ready = pick.Engine == Engine.Own || pick.Engine.Address() is not null || Cli.Of(pick.Engine) is not null,
        Indonesian = set.Indonesian, Aloud = set.Speak, Voice = voice.Name, Deaf = set.Deaf(),
    };
    void Find()
    {
        if (bubble.Facts.Looking) return;
        bubble.Facts = bubble.Facts with { Looking = true };
        Task.Run(() =>
        {
            var (l, note) = Finder.Look(Power.Dir);
            ui.BeginInvoke(() =>
            {
                if (set.Api is not null) l.Add(new Choice(new Pick(Engine.Own, set.Model ?? ""), set.Model ?? "Your model"));
                bubble.Facts = bubble.Facts with { Looking = false, Choices = l, Note = note };
            });
        });
    }
    /// Another model of the same AI keeps the conversation. Another AI starts fresh, so it is told what was said.
    void Think(Pick p)
    {
        var old = pick;
        if (p == old || brain.Busy || runner is not null) return;
        set = set.With(p); pick = set.Pick(); Tell(); Look();
        if (p.Engine == old.Engine && p.Engine != Engine.Own) { brain.Use(p.Model); return; }
        var gone = brain;
        brain = NewBrain(); Task.Run(gone.Dispose); brain.WarmUp();
        var said = string.Join("\n", bubble.Lines.TakeLast(12).Select(l => (l.Mine ? "User: " : "You: ") + Lines.OneLine(l.Text, 400)));
        earlier = said == "" ? "" : $"[Earlier in this conversation, for context only:\n{said}\n]\n";
    }
    void Speak(bool indonesian)
    {
        if (indonesian == set.Indonesian) return;
        set = set.Speaking(indonesian ? "id-ID" : "en-US");
        voice.Dispose(); voice = new Voice(set.Language, () => ui.BeginInvoke(Quieter));
        Tell();
    }
    /// The AIs on this PC: green for the one that answers and for each that has Wingmate open, red for the others. Once a second.
    void Look()
    {
        Refresh();
        if (DateTime.UtcNow - looked > TimeSpan.FromSeconds(10))
        {
            looked = DateTime.UtcNow;
            var names = DateTime.UtcNow - named > TimeSpan.FromMinutes(1) ? null : apps;
            if (names is null) named = DateTime.UtcNow;
            Task.Run(() => { var n = names ?? Apps.Names(); var l = Finder.Installed(n); ui.BeginInvoke(() => { (here, apps) = (l, n); Chips(); }); });
        }
        Chips();
    }
    void Chips()
    {
        var now = Power.Links.Now();
        if (pick.Engine != Engine.Own && (pick.Engine.Address() is not null || here.Contains(pick.Engine.Agent()))) now.Add(pick.Engine.Agent());
        bubble.SetLinks(here.Concat(now.Except(here).Order()).Select(n => (n, now.Contains(n))).ToList());
    }
    void Connect(string name)
    {
        if (name is "Ollama" or "LM Studio" or "Jan") { Open(Panel.Setup); bubble.Text = $"Start {name} and choose its model under Your AI."; return; }
        // Any AI that may edit its own settings can do the rest.
        try
        {
            System.Windows.Clipboard.SetText($"Connect yourself to Wingmate. Add an MCP server named \"wingmate\" to your own settings, with the command {Environment.ProcessPath} and the argument mcp. Change nothing else. Then tell me how to restart you.");
            bubble.Text = $"Copied. Paste it into {name}, then restart {name}.";
        }
        catch (System.Runtime.InteropServices.ExternalException) { bubble.Text = "Another program is using the clipboard. Try again."; }
    }

    // Routines
    string? Running { get; set; }
    void Remove(Routine r)
    {
        if (System.Windows.MessageBox.Show($"Delete \u201C{r.Title}\u201D? It goes to the Recycle Bin.", "Wingmate", System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.Cancel) != System.Windows.MessageBoxResult.OK) return;
        try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(store.PathOf(r.Name), Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { bubble.Text = e.Message; }
        bubble.SetRoutines(store.All(), Running);
    }
    /// Runs a saved routine as its own process, so that it can be stopped like everything else.
    void Play(Routine r)
    {
        if (Running == r.Name) { StopRoutine(); return; }
        if (runner is not null || brain.Busy) return;
        List<string> values = [];
        if (r.Params.Count > 0) { if (Bubble.Values(r) is not { } v || runner is not null || brain.Busy) return; values = v; }
        voice.Stop(); StopListening();
        if (!Single()) return;
        var info = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in new[] { "run", r.Name }.Concat(values)) info.ArgumentList.Add(a);
        info.Environment["WINGMATE_CHILD"] = info.Environment["WINGMATE_LEASH"] = "1";
        System.Diagnostics.Process p;
        try { p = System.Diagnostics.Process.Start(info)!; }
        catch (System.ComponentModel.Win32Exception e) { Next(); bubble.Text = e.Message; return; }
        runner = p; Running = r.Name; stopping = halted = false;
        bubble.SetRoutines(store.All(), Running);
        Set(Phase.Working, "Running " + r.Title);
        p.OutputDataReceived += (_, _) => { }; p.BeginOutputReadLine();
        Task.Run(() => { var why = p.StandardError.ReadToEnd(); p.WaitForExit(); ui.BeginInvoke(() => Played(r, p, why)); });
    }
    /// Closing its input asks it to stop, so that no key stays down. If that does not help, it is ended.
    void StopRoutine()
    {
        if (runner is not { } p || stopping) return;
        stopping = true;
        try { p.StandardInput.Close(); } catch (IOException) { }
        Task.Delay(2000).ContinueWith(_ => { try { p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { } });
    }
    void Played(Routine r, System.Diagnostics.Process p, string why)
    {
        var stop = why.Split('\n').LastOrDefault(l => l.Contains("STOPPED: ")) is { } l ? l[(l.IndexOf("STOPPED: ", StringComparison.Ordinal) + 9)..] : why;
        var end = p.ExitCode == 0 ? $"{r.Title}: done." : stopping ? $"{r.Title}: stopped." : $"{r.Title} stopped: {Lines.OneLine(stop)}";
        runner = null; Running = null; p.Dispose();
        bubble.SetRoutines(store.All(), null);
        if (!session.On) return;
        Next();
        // The user may have cut in and be talking already.
        if (ears is null) bubble.Text = end;
    }

    /// <summary>Shows the window and the frame in every state. Starts nothing.</summary>
    public static void Demo(Settings s, double seconds)
    {
        Native.InPictures = true;
        var ui = Ui.Loop.Value;
        var (b, look) = ui.Invoke(() => { var n = new Bubble(); n.SetLinks([("Claude", true), ("Codex", false)]); return (n, n.Wish); });
        void Scene(Phase phase, Glow.Mood mood, string text, Action? more = null)
        {
            ui.Invoke(() => { b.Set(phase, text); b.Mic = phase is Phase.Listening or Phase.Working or Phase.Speaking; b.Level(phase == Phase.Listening ? 0.6 : 0); more?.Invoke(); b.Bring(); });
            Glow.Set(mood);
            Thread.Sleep(TimeSpan.FromSeconds(Math.Clamp(seconds, 0.2, 60)));
        }
        var ask = s.Say("Buka Edge dan cari resep rendang", "Open Edge and find a pasta recipe");
        try
        {
            Scene(Phase.Off, Glow.Mood.Off, "", () => b.Wear(Wingmate.Core.Look.Day));
            Scene(Phase.Listening, Glow.Mood.Calm, $"“{ask}”", () => b.Dressing(true));
            Scene(Phase.Working, Glow.Mood.Busy, "", () => { b.Dressing(false); b.Add(ask, true); b.Add(s.Say("Oke, saya buka Edge dan cari resepnya.", "Okay, opening Edge to look for it."), false); });
            Scene(Phase.Working, Glow.Mood.Busy, "", () => b.Small = true);
            Scene(Phase.Speaking, Glow.Mood.Calm, "", () => { b.Whole(); b.Wear(Wingmate.Core.Look.Night); b.Add(s.Say("Sudah. Ada tiga resep di layar.", "Done. There are three recipes on screen."), false); });
            Scene(Phase.On, Glow.Mood.Calm, "", () => { b.SetRoutines([new("weekly-report", "Open Excel and export the report as PDF", "excel", new(new JsonObject { ["do"] = "wait" }))], null); b.Show(Panel.Routines); });
            Scene(Phase.On, Glow.Mood.Calm, "", () => { b.SetActivity([new(DateTime.Now, "Claude", "msedge", "Typed 12 characters", true), new(DateTime.Now, "Claude", "msedge", "Read the window", true)]); b.Show(Panel.Activity); });
            Scene(Phase.On, Glow.Mood.Calm, "", () => { b.Facts = new() { Indonesian = s.Say("id", "en") == "id", Choices = [new(new(Engine.Claude, "sonnet"), "Sonnet")] }; b.Show(Panel.Setup); });
        }
        finally { ui.Invoke(() => { b.Wear(look); b.Leave(); }); }
        Glow.Set(Glow.Mood.Off);
        Ui.Hide();
    }
}
