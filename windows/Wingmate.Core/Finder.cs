namespace Wingmate.Core;

public sealed record Choice(Pick Pick, string Title);

/// <summary>Looks for the AIs on this PC.</summary>
public static class Finder
{
    /// <summary>AI apps on this PC, by the names the window uses. Only looks at files, so it may run often. `apps` are the names in the Start menu.</summary>
    public static List<string> Installed(IReadOnlyCollection<string> apps)
    {
        bool App(string n) => apps.Contains(n, StringComparer.OrdinalIgnoreCase);
        return new (string Name, Func<bool> Here)[]
        {
            ("Claude", () => Cli.Claude() is not null || App("Claude")), ("Codex", () => Cli.Codex() is not null || App("Codex")), ("Qwen", () => Cli.Qwen() is not null), ("Gemini", () => Cli.Gemini() is not null),
            ("Hermes", () => Cli.Has("hermes")), ("Cursor", () => App("Cursor") || Cli.Has("cursor-agent")), ("Copilot", () => Cli.Has("copilot")), ("Goose", () => App("Goose") || Cli.Has("goose")),
            ("OpenCode", () => App("OpenCode") || Cli.Has("opencode")), ("Ollama", () => App("Ollama") || Cli.Has("ollama")), ("LM Studio", () => App("LM Studio")), ("Jan", () => App("Jan")),
        }.Where(x => x.Here()).Select(x => x.Name).ToList();
    }

    /// <summary>Everything that can answer right now, and a note about what cannot. `program` and `address` say where to look.</summary>
    public static (List<Choice> Choices, string Note) Look(string dir, Func<Engine, string[]?>? program = null, Func<Engine, string?>? address = null)
    {
        program ??= Cli.Of; address ??= EngineNames.Address;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        (List<Choice> Found, string Note) One(Engine e)
        {
            List<Choice> All(IEnumerable<(string Id, string Name)> l) => l.Select(m => new Choice(new Pick(e, m.Id), m.Name)).ToList();
            if (address(e) is { } at)
            {
                try
                {
                    using var r = http.Send(new HttpRequestMessage(HttpMethod.Get, at + "/models"));
                    using var s = new StreamReader(r.Content.ReadAsStream());
                    return (All((r.IsSuccessStatusCode ? Pick.ChatModels(s.ReadToEnd()) : null)?.Select(n => (n, n)) ?? []), "");
                }
                catch (Exception x) when (x is HttpRequestException or OperationCanceledException or IOException) { return ([], ""); }
            }
            if (program(e) is not { } exe) return ([], "");
            try
            {
                switch (e)
                {
                    case Engine.Claude: return (All([("haiku", "Haiku: fastest"), ("sonnet", "Sonnet: balanced"), ("opus", "Opus: most capable")]), "");
                    case Engine.Codex: return CodexBrain.Models(dir, exe) is { } l ? (All(l), "") : ([], "Codex is installed but not signed in.");
                    default:
                        var m = AcpBrain.Models(e, dir, exe);
                        return (m.Count > 0 ? All(m) : [new Choice(new Pick(e), e.Title())], "");
                }
            }
            catch (WingError x)
            {
                return ([], e == Engine.Codex ? Lines.OneLine(x.Message, 120) : $"{e.Title()} is installed but not ready: {Lines.OneLine(x.Message.Replace(e.Title() + ": ", ""), 90)}");
            }
        }
        // Each on a thread of its own, since most of the time is waiting.
        var all = Pick.Engines.Where(e => e != Engine.Own).Select(e => Task.Factory.StartNew(() => One(e), TaskCreationOptions.LongRunning)).ToArray();
        Task.WaitAll(all);
        return (all.SelectMany(t => t.Result.Found).ToList(), string.Join(" ", all.Select(t => t.Result.Note).Where(n => n != "")));
    }
}

/// <summary>The three stops of the look slider: Day, Auto, Night.</summary>
public enum Look { Day, Auto, Night }
public static class Stops
{
    /// <summary>The stop under a point.</summary>
    public static Look At(double x, double width) => (Look)Math.Clamp((int)Math.Floor(x / Math.Max(1, width / 3)), 0, 2);
    /// <summary>Left edge of the knob, which stays inside while it is dragged.</summary>
    public static double Knob(double middle, double width) => Math.Clamp(middle, width / 6, width * 5 / 6) - width / 6;
    public static double Middle(Look l, double width) => ((int)l + 0.5) * width / 3;
}
