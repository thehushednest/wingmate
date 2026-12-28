using System.Text;
using System.Text.Json.Nodes;

namespace Wingmate.Core;

/// <summary>Command-line AIs that speak the Agent Client Protocol: Qwen Code and Gemini CLI.
/// They bring tools of their own, so those are left out and anything that still asks is refused.</summary>
public sealed class AcpBrain(Engine engine, string model, string me, string guide, string dir, Action<Event> on, string[]? given = null) : IMind
{
    readonly object gate = new();
    readonly Serial work = new();
    readonly StringBuilder said = new();
    string model = model, session = "";
    Rpc? rpc;
    DateTime ready;
    bool busy, gone, fresh = true;
    /// A request is at the program now. Unlike `busy`, which is set while the request still waits in line, only `work` touches it.
    bool running;
    int count;
    public bool Busy { get { lock (gate) return busy; } }

    static readonly string[] tools = ["apps", "look", "screenshot", "act", "routines", "save_routine", "run_routine", "show"];
    /// <summary>Leaves out everything but Wingmate's tools, for this conversation only. The user's own settings stay as they are.</summary>
    public static (string[] Args, Dictionary<string, string> Env) Setup(Engine e, string dir)
    {
        string[] common = ["--acp", "--allowed-mcp-server-names", "wingmate", "--extensions", "none"];
        if (e == Engine.Qwen)
        {
            // Otherwise the model first has to search for the tools.
            var d = Path.Combine(dir, "qwen-defaults.json");
            Put(d, """{"tools":{"toolSearch":{"enabled":false}}}""");
            return ([.. common, "--approval-mode", "default", "--allowed-tools", "mcp__wingmate", "--exclude-tools",
                "run_shell_command,edit,write_file,read_file,read_many_files,notebook_edit,glob,grep_search,list_directory,web_fetch,web_search,agent,task,skill,save_memory"],
                new() { ["QWEN_CODE_SYSTEM_DEFAULTS_PATH"] = d });
        }
        // Gemini does not even show a refused tool to the model. Naming only the server is not enough: the tools are then listed but refused.
        var f = Path.Combine(dir, "gemini-policy.toml");
        Put(f, $"""
            [[rule]]
            toolName = "*"
            decision = "deny"
            priority = 1
            [[rule]]
            toolName = [{string.Join(", ", tools.Select(t => $"\"mcp_wingmate_{t}\""))}]
            decision = "allow"
            priority = 900

            """);
        // It only starts tools in a trusted folder, and this one is Wingmate's own.
        return ([.. common, "--admin-policy", f], new() { ["GEMINI_CLI_TRUST_WORKSPACE"] = "true" });
    }
    static void Put(string file, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // Another conversation may be reading the same words right now.
            if (!File.Exists(file) || File.ReadAllText(file) != text) File.WriteAllText(file, text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new WingError($"cannot write {file}: {e.Message}"); }
    }
    /// <summary>Only Wingmate's own tools may run.</summary>
    static JsonObject? Permit(JsonObject m)
    {
        if (m.Str("method") != "session/request_permission" || m["params"] is not JsonObject p) return null;
        var name = ((p["toolCall"] as JsonObject)?["_meta"] as JsonObject)?.Str("toolName") ?? "";
        var want = name.StartsWith("mcp__wingmate__", StringComparison.Ordinal) || name.StartsWith("mcp_wingmate_", StringComparison.Ordinal) ? "allow_once" : "reject_once";
        var id = (p["options"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(o => o.Str("kind") == want)?.Str("optionId");
        return new() { ["outcome"] = id is null ? new JsonObject { ["outcome"] = "cancelled" } : new JsonObject { ["outcome"] = "selected", ["optionId"] = id } };
    }
    static (Rpc Rpc, string Session, List<(string Id, string Name)> Models) Open(Engine e, string? me, string dir, string[]? given)
    {
        var exe = given ?? Cli.Of(e) ?? throw new WingError($"{e.Title()} is not installed");
        var (args, env) = Setup(e, dir);
        var r = new Rpc([.. exe, .. args], dir, e.Title(), Permit, env);
        try
        {
            r.Ask("initialize", new JsonObject
            {
                ["protocolVersion"] = 1, ["clientInfo"] = new JsonObject { ["name"] = "wingmate", ["version"] = Mind.Version },
                ["clientCapabilities"] = new JsonObject { ["fs"] = new JsonObject { ["readTextFile"] = false, ["writeTextFile"] = false }, ["terminal"] = false },
            });
            var servers = new JsonArray();
            if (me is not null)
                servers.Add(new JsonObject { ["name"] = "wingmate", ["command"] = me, ["args"] = new JsonArray("mcp"), ["env"] = new JsonArray(new JsonObject { ["name"] = "WINGMATE_CHILD", ["value"] = "1" }) });
            var s = r.Ask("session/new", new JsonObject { ["cwd"] = dir, ["mcpServers"] = servers }, 30);
            var id = s.Str("sessionId") ?? throw new WingError($"{e.Title()} did not start a conversation");
            var l = ((s["models"] as JsonObject)?["availableModels"] as JsonArray ?? []).OfType<JsonObject>().Where(m => m.Str("modelId") is not null).Select(m => (m.Str("modelId")!, m.Str("name") ?? m.Str("modelId")!)).ToList();
            return (r, id, l);
        }
        catch { r.Quit(); throw; }
    }
    public static List<(string Id, string Name)> Models(Engine e, string dir, string[]? given = null)
    {
        var (r, _, l) = Open(e, null, dir, given);
        r.Quit();
        return l;
    }

    JsonObject Chosen() => new() { ["sessionId"] = session, ["modelId"] = model };
    void Start()
    {
        if (rpc is { Alive: true }) return;
        rpc?.Quit();
        lock (gate) rpc = null;
        (var r, session, _) = Open(engine, me, dir, given);
        try
        {
            fresh = true;
            // The tools join a moment after the conversation starts, and nothing tells when.
            ready = DateTime.UtcNow.AddSeconds(1.5);
            if (model != "") r.Ask("session/set_model", Chosen());
            r.Heard = m => work.Run(() => { if (rpc == r) Line(m); });
            r.Ended = why => work.Run(() =>
            {
                if (rpc != r) return;
                lock (gate) rpc = null;
                if (running) Finish(why == "" ? $"{engine.Title()} stopped unexpectedly" : why, true);
            });
            lock (gate) { if (gone) throw new WingError("stopped"); rpc = r; }
            if (!r.Alive) throw new WingError($"{engine.Title()} stopped");
        }
        catch { r.Quit(); throw; }
    }
    void Line(JsonObject m)
    {
        if (!running || m.Str("method") != "session/update" || m["params"] is not JsonObject p || p.Str("sessionId") != session || p["update"] is not JsonObject u) return;
        switch (u.Str("sessionUpdate"))
        {
            case "agent_message_chunk": said.Append((u["content"] as JsonObject)?.Str("text")); break;
            case "tool_call":
                Speak();
                on(new Event.Working(((u["_meta"] as JsonObject)?.Str("toolName") ?? u.Str("title") ?? "").Replace("mcp__wingmate__", "").Replace("mcp_wingmate_", "").Replace(" (wingmate MCP Server)", "")));
                break;
        }
    }
    /// The words come in pieces; they are read out once something else follows.
    void Speak()
    {
        var t = said.ToString().Trim();
        said.Clear();
        if (t != "") on(new Event.Say(t));
    }
    void Finish(string s, bool failed) { said.Clear(); running = false; lock (gate) busy = false; on(new Event.Done(s, failed)); }
    public void WarmUp() => work.Run(() => { try { Start(); } catch (WingError e) { on(new Event.Done(e.Message, true)); } });
    public void Ask(string text)
    {
        int c;
        lock (gate) { busy = true; c = ++count; }
        work.Run(() =>
        {
            said.Clear(); running = true;
            try
            {
                Start();
                if (ready - DateTime.UtcNow is { Ticks: > 0 } left) Thread.Sleep(left);
                // There is no place for instructions, so they come with the first request.
                var full = fresh ? $"[How to act in this conversation]\n{Mind.Persona}\n\n{guide}\n[The user's first request]\n{text}" : text;
                fresh = false;
                rpc!.Post("session/prompt", new JsonObject { ["sessionId"] = session, ["prompt"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = full }) }, m => work.Run(() =>
                {
                    if (!Busy || count != c) return;
                    var why = (m["result"] as JsonObject)?.Str("stopReason");
                    if (why == "end_turn") { Speak(); Finish("", false); }
                    else Finish(why == "cancelled" ? "stopped" : Lines.OneLine((m["error"] as JsonObject)?.Str("message") ?? why ?? $"{engine.Title()} stopped", 200), true);
                }));
            }
            catch (WingError e) { Finish(e.Message, true); }
        });
    }
    /// If it does not react, the program is ended.
    public void Interrupt() => work.Run(() =>
    {
        if (!Busy || rpc is not { } r) return;
        var c = count;
        try { r.Tell("session/cancel", new JsonObject { ["sessionId"] = session }); } catch (WingError) { }
        work.Later(3, () =>
        {
            if (!Busy || count != c || rpc != r) return;
            r.Quit();
            lock (gate) rpc = null;
            Finish("stopped", true);
        });
    });
    public void Use(string m) => work.Run(() =>
    {
        model = m;
        if (m != "" && rpc is { } r) try { r.Ask("session/set_model", Chosen()); } catch (WingError) { }
    });
    public void Dispose()
    {
        Rpc? r;
        lock (gate) { gone = true; busy = false; r = rpc; rpc = null; }
        r?.Quit();
    }
}
