using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wingmate;
using Wingmate.Core;

var version = Mind.Version;
Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); // per monitor; also set in the manifest
try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { } // a client may start us without a console
var config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "wingmate");
var configFile = Path.Combine(config, "config.json");
var store = new RoutineStore(Path.Combine(config, "routines"));

// Says what is wrong in a window of its own, so it does not need the checks below.
if (args.FirstOrDefault() == "app") return Talk.Run(configFile, store, args.Contains("--knock"));
int Fail(string s, int code = 1) { Console.Error.WriteLine(s); return code; }
Policy policy;
try { policy = Policy.Load(configFile); }
catch (Exception e) when (e is WingError or IOException or UnauthorizedAccessException) { return Fail("wingmate: " + e.Message); }

try
{
    switch (args.FirstOrDefault())
    {
        case "mcp": Serve(new Agent(policy)); return 0;
        case "guide":
        {
            // The same file agents can install as a skill.
            using var s = new StreamReader(typeof(Agent).Assembly.GetManifestResourceStream("SKILL.md")!);
            Console.WriteLine(s.ReadToEnd().TrimEnd() + "\n\n" + Tools.Notes);
            return 0;
        }
        case "tools": Console.WriteLine(JsonNode.Parse(Tools.List)!.ToJsonString(new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })); return 0;
        case "call":
        {
            // For agents that have a shell but no MCP.
            if (args.Length < 2) return Fail("usage: wingmate call <tool> ['{\"app\": ...}']", 2);
            var input = Chat.Arguments(args.ElementAtOrDefault(2));
            foreach (var p in Call(new Agent(policy), args[1], input).OfType<JsonObject>())
            {
                if (p.Str("text") is { } t) Console.WriteLine(t);
                if (p.Str("data") is not { } d) continue;
                var file = Path.Combine(Path.GetTempPath(), $"wingmate-{Guid.NewGuid():N}.jpg");
                File.WriteAllBytes(file, Convert.FromBase64String(d));
                Console.WriteLine(file);
            }
            // The marks disappear together with this program.
            if (args[1] == "show")
                for (var end = Environment.TickCount64 + 1000 * Math.Clamp(input.Num("seconds") ?? 6, 1, 60); Environment.TickCount64 < end && Power.On;) Thread.Sleep(100);
            return 0;
        }
        case "ask":
        {
            // The second one is for this request only, such as codex/gpt-6.
            var once = args.Length == 3 ? Pick.Parse(args[2]) : null;
            if (args.Length != 2 && once is null) return Fail("usage: wingmate ask \"what to do\" [one of `wingmate models`]", 2);
            Power.Check();
            var done = new TaskCompletionSource<Event.Done>();
            var chosen = Settings.Load(configFile);
            if (once is not null) chosen = chosen with { Brain = once.Id };
            using var brain = Mind.Make(chosen, Environment.ProcessPath!, Tools.Guide, Power.Dir, e =>
            {
                switch (e)
                {
                    case Event.Working w: Console.Error.WriteLine("… " + w.Tool); break;
                    case Event.Say s: Console.WriteLine(s.Text); break;
                    case Event.Done d: done.TrySetResult(d); break;
                }
            });
            brain.Ask(args[1]);
            return done.Task.Result is { Failed: true } bad ? Fail(bad.Text) : 0;
        }
        case "models":
        {
            var (found, note) = Finder.Look(Power.Dir);
            foreach (var c in found) Console.WriteLine($"{c.Pick.Id}  ({c.Pick.Engine.Title()}: {c.Title})");
            if (note != "") Console.Error.WriteLine(note);
            return 0;
        }
        case "demo": Talk.Demo(Settings.Load(configFile), double.TryParse(args.ElementAtOrDefault(1), System.Globalization.CultureInfo.InvariantCulture, out var secs) ? secs : 3); return 0;
        case "doctor": return Doctor();
        case "look": Console.WriteLine(new Agent(policy).Look(args.ElementAtOrDefault(1), 350)); return 0;
        case "routines": Console.WriteLine(store.List()); return 0;
        case "run":
        {
            Power.Check();
            var values = new Dictionary<string, string>();
            foreach (var a in args.Skip(2))
            {
                var i = a.IndexOf('=');
                if (i < 0) return Fail("values look like name=text", 2);
                values[a[..i]] = a[(i + 1)..];
            }
            var agent = new Agent(policy);
            Agent.Who = "Routine";
            // The window stops a routine by closing our input, so that no key or mouse button stays down.
            if (Environment.GetEnvironmentVariable("WINGMATE_LEASH") is not null)
                new Thread(() => { while (Console.In.Read() >= 0) { } agent.Guard.Cancelled = true; }) { IsBackground = true }.Start();
            Console.WriteLine(agent.Run(store.Load(args.ElementAtOrDefault(1) ?? ""), values));
            return 0;
        }
        case "--version": Console.WriteLine(version); return 0;
        default:
            Console.WriteLine("usage: wingmate app | mcp | guide | tools | call <tool> [json] | ask <text> [model] | models | demo [seconds] | doctor | look [app] | routines | run <routine> [name=value ...] | --version");
            return args.Length == 0 ? 0 : 2;
    }
}
catch (Exception e) when (Agent.Explain(e) is { } why) { return Fail(why); }

int Doctor()
{
    var hooks = new Guard().Start();
    var front = Apps.Front();
    Console.WriteLine($"wingmate {version}");
    Console.WriteLine($"{(hooks ? "ok     " : "MISSING")} Emergency stop (keyboard and mouse hooks)");
    Console.WriteLine($"{(front is not null ? "ok     " : "MISSING")} Interactive desktop");
    Console.WriteLine($"{(Power.On ? "on     " : "off    ")} Main switch (Start in the small window)");
    // The rest is optional: Wingmate works without it, only with fewer senses.
    var s = Settings.Load(configFile);
    Console.WriteLine(Eyes.Language is { } l ? $"ok      Reading text from pictures ({l})" : "MISSING Reading text from pictures (optional): add a language with text recognition in Settings > Time & language");
    string spoken;
    try { spoken = Voice.Best(s.Language) is { } v ? $"ok      Spoken replies ({v.DisplayName}, {Voice.Test(v)} bytes)" : $"MISSING Spoken replies (optional): no voice for {s.Language}, see Settings > Time & language > Speech"; }
    catch (System.Runtime.InteropServices.COMException e) { spoken = "MISSING Spoken replies (optional): " + e.Message; }
    Console.WriteLine(spoken);
    Console.WriteLine(s.Deaf() is { } deaf ? "MISSING Speech input (optional): " + deaf : $"ok      Speech input ({Mic.waveInGetNumDevs()} microphones)");
    var pick = s.Pick();
    Console.WriteLine(pick.Engine == Engine.Own ? $"ok      AI for the window: {s.Model ?? "(set model in config.json)"} at {s.Api}"
        : pick.Engine.Address() is { } at ? $"ok      AI for the window: {pick.Model} in {pick.Engine.Title()} at {at}"
        : Cli.Of(pick.Engine) is { } c ? $"ok      AI for the window: {pick.Engine.Title()} {pick.Model} ({c[^1]})"
        : $"MISSING AI for the window (optional): {pick.Engine.Title()} is not installed; see `wingmate models`");
    if (!hooks) Console.WriteLine("\nThe stop key cannot be watched, so actions stay off. Security software, or an administrator window in front, can cause this.");
    if (Native.Elevated(Environment.ProcessId)) Console.WriteLine("\nRunning as administrator. That is not needed, and it lets the AI operate administrator apps.");
    return hooks && front is not null ? 0 : 1;
}

void Serve(Agent agent)
{
    var plain = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    var output = Console.OpenStandardOutput();
    var state = new object();
    string? running = null;
    var dropped = new HashSet<string>();
    using var work = new BlockingCollection<Action>();
    void Send(JsonNode? id, string key, JsonNode body)
    {
        var bytes = Encoding.UTF8.GetBytes(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), [key] = body }.ToJsonString(plain) + "\n");
        lock (output) { output.Write(bytes); output.Flush(); }
    }
    static JsonObject Error(int code, string m) => new() { ["code"] = code, ["message"] = m };
    static JsonObject Failure(string m) => new() { ["content"] = Text(m), ["isError"] = true };
    var worker = new Thread(() => { foreach (var a in work.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "work" };
    worker.Start();

    using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
    while (input.ReadLine() is { } line)
    {
        if (string.IsNullOrWhiteSpace(line)) continue;
        JsonObject m;
        try { m = JsonNode.Parse(line) as JsonObject ?? throw new JsonException(); _ = m.Count; }
        catch (Exception e) when (e is JsonException or ArgumentException) { Send(null, "error", Error(-32700, "parse error")); continue; }
        var p = m["params"] as JsonObject ?? [];
        var method = m.Str("method") ?? "";
        if (m["id"] is not { } id)
        {
            if (method == "notifications/cancelled" && p["requestId"]?.ToJsonString() is { } r)
                lock (state) { if (running == r) agent.Guard.Cancelled = true; else dropped.Add(r); }
            continue;
        }
        switch (method)
        {
            case "initialize":
                // The AI that the window starts for itself is not an app the user connected.
                if (!Glow.Quiet) { var client = (p["clientInfo"] as JsonObject)?.Str("name"); Agent.Who = EngineNames.OfClient(client); Power.Links.Join(client); }
                Send(id, "result", new JsonObject
                {
                    ["protocolVersion"] = p.Str("protocolVersion") ?? "2025-06-18", ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "wingmate", ["version"] = version }, ["instructions"] = Tools.Guide,
                });
                break;
            case "ping": Send(id, "result", new JsonObject()); break;
            case "tools/list": Send(id, "result", new JsonObject { ["tools"] = JsonNode.Parse(Tools.List) }); break;
            case "tools/call":
                work.Add(() =>
                {
                    var key = id.ToJsonString();
                    lock (state) { if (dropped.Remove(key)) return; running = key; agent.Guard.Cancelled = false; }
                    JsonObject result;
                    try { result = new JsonObject { ["content"] = Call(agent, p.Str("name") ?? "", p["arguments"] as JsonObject ?? []) }; }
                    // One bad call must not take the server down.
                    catch (Exception e) { result = Failure(Agent.Explain(e) ?? $"internal error: {e.GetType().Name}: {e.Message}"); }
                    lock (state) running = null;
                    Send(id, "result", result);
                });
                break;
            default: Send(id, "error", Error(-32601, "unknown method")); break;
        }
    }
    // Input ended. Finish queued calls so piping requests in works, but do not outlive the client for long.
    agent.Guard.Cancelled = true;
    work.CompleteAdding();
    worker.Join(5000);
}

static JsonArray Text(string s) => [new JsonObject { ["type"] = "text", ["text"] = s }];

JsonArray Call(Agent agent, string name, JsonObject a)
{
    // Before anything else is looked at. Listing and saving routines touches nothing on the screen.
    if (name is "apps" or "look" or "screenshot" or "act" or "show" or "run_routine") Power.Check();
    var app = a.Str("app");
    switch (name)
    {
        case "apps": return Text(agent.List());
        case "look": return Text(agent.Look(app, Math.Clamp(a.Int("limit") ?? 350, 1, 3000)));
        case "screenshot":
        {
            var all = agent.Frames(app, a.Flag("whole_display"), Math.Clamp(a.Int("frames") ?? 1, 1, 8), Math.Clamp(a.Num("every") ?? 0.5, 0.1, 10));
            var s = all[^1];
            return [.. all.Select(x => new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(x.Jpeg), ["mimeType"] = "image/jpeg" }),
                    new JsonObject { ["type"] = "text", ["text"] = $"{Agent.Note} {(all.Count > 1 ? $"{all.Count} frames, oldest first. " : "")}Size {s.Width}x{s.Height}; use these pixels for x and y." }];
        }
        case "act": return Text(agent.Act(app, a["steps"].Steps()));
        case "routines": return Text(store.List());
        case "save_routine":
        {
            var steps = a["steps"] as JsonArray ?? throw new WingError("steps must be a list");
            var r = new Routine(a.Str("name") ?? "", a.Str("about") ?? "", app, steps);
            if (app is null && r.Steps.Steps()[0].Str("do") != "open") throw new WingError("give app, or start with an open step");
            store.Save(r, a.Flag("replace"));
            return Text($"saved. The user can also run it without an AI: wingmate run {r.Name}" + string.Concat(r.Params.Select(x => $" {x}=...")));
        }
        case "run_routine":
        {
            var values = new Dictionary<string, string>();
            if (a["values"] is { } v)
                foreach (var kv in v as JsonObject ?? throw new WingError("values must be text"))
                    values[kv.Key] = kv.Value is JsonValue x && x.TryGetValue(out string? s) ? s! : throw new WingError("values must be text");
            return Text(agent.Run(store.Load(a.Str("name") ?? ""), values));
        }
        case "show": return Text(agent.Show(a["marks"].Steps(), a.Num("seconds") ?? 6));
        default: throw new WingError($"unknown tool: {name}");
    }
}
