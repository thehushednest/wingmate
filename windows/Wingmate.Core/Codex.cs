using System.Text.Json.Nodes;

namespace Wingmate.Core;

/// <summary>OpenAI's Codex, through the interface it offers other apps. Like the other command-line AI it gets Wingmate's tools and nothing else.</summary>
public sealed class CodexBrain(string model, string me, string guide, string dir, Action<Event> on, string[]? given = null) : IMind
{
    readonly object gate = new();
    readonly Serial work = new();
    string model = model, thread = "", turn = "";
    Rpc? rpc;
    bool busy, gone;
    /// A request is at the program now. Unlike `busy`, which is set while the request still waits in line, only `work` touches it.
    bool running;
    int count;
    public bool Busy { get { lock (gate) return busy; } }

    /// Everything that is not talking: a shell, files, the web, other apps and helpers.
    static readonly HashSet<string> unwanted =
    [
        "shell_tool", "unified_exec", "apps", "plugins", "remote_plugin", "hooks", "multi_agent", "multi_agent_v2", "goals", "image_generation", "browser_use", "browser_use_external",
        "computer_use", "in_app_browser", "view_image", "sleep_tool", "tool_suggest", "skill_mcp_dependency_install", "workspace_dependencies", "shell_snapshot",
    ];
    static Rpc Open(string dir, string[]? given)
    {
        var exe = given ?? Cli.Codex() ?? throw new WingError("Codex is not installed");
        Directory.CreateDirectory(dir);
        // It refuses to start when told to turn off something it does not know, so ask first.
        var known = Cli.Output([.. exe, "features", "list"], dir).Split('\n').Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()).OfType<string>().ToHashSet();
        if (!known.Contains("shell_tool")) throw new WingError("this version of Codex does not work with Wingmate. Update Codex and try again");
        var r = new Rpc([.. exe, "app-server", .. unwanted.Intersect(known).Order(StringComparer.Ordinal).SelectMany(f => new[] { "--disable", f })], dir, "Codex");
        try
        {
            r.Ask("initialize", new JsonObject { ["clientInfo"] = new JsonObject { ["name"] = "wingmate", ["title"] = "Wingmate", ["version"] = Mind.Version } });
            r.Tell("initialized", []);
            return r;
        }
        catch { r.Quit(); throw; }
    }
    /// <summary>The models of this account, or null when nobody is signed in.</summary>
    public static List<(string Id, string Name)>? Models(string dir, string[]? given = null)
    {
        var r = Open(dir, given);
        try
        {
            var a = r.Ask("account/read", []);
            if (a["account"] is not JsonObject && (a["requiresOpenaiAuth"] is null || a.Flag("requiresOpenaiAuth"))) return null;
            return (r.Ask("model/list", [])["data"] as JsonArray ?? []).OfType<JsonObject>().Where(m => !m.Flag("hidden") && m.Str("id") is not null).Select(m => (m.Str("id")!, m.Str("displayName") ?? m.Str("id")!)).ToList();
        }
        finally { r.Quit(); }
    }

    void Start()
    {
        if (rpc is { Alive: true } && thread != "") return;
        rpc?.Quit();
        lock (gate) rpc = null;
        thread = "";
        var r = Open(dir, given);
        try
        {
            var servers = new JsonObject();
            foreach (var s in (r.Ask("config/read", [])["config"] as JsonObject)?["mcp_servers"] as JsonObject ?? []) servers[s.Key] = new JsonObject { ["enabled"] = false };
            servers["wingmate"] = new JsonObject
            {
                ["enabled"] = true, ["command"] = me, ["args"] = new JsonArray("mcp"), ["env"] = new JsonObject { ["WINGMATE_CHILD"] = "1" }, ["default_tools_approval_mode"] = "approve",
            };
            var o = new JsonObject
            {
                ["ephemeral"] = true, ["sandbox"] = "read-only", ["approvalPolicy"] = "never", ["cwd"] = dir, ["developerInstructions"] = Mind.Persona + "\n\n" + guide,
                ["config"] = new JsonObject { ["mcp_servers"] = servers, ["web_search"] = "disabled", ["project_doc_max_bytes"] = 0 },
            };
            if (model != "") o["model"] = model;
            var id = (r.Ask("thread/start", o)["thread"] as JsonObject)?.Str("id") ?? throw new WingError("Codex did not start a conversation");
            // The user's other tools must stay out of this conversation.
            var others = (r.Ask("mcpServerStatus/list", new JsonObject { ["threadId"] = id })["data"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(s => s.Str("name") != "wingmate" && s.Str("runtimeStatus") != "disabled").Select(s => s.Str("name")).ToList();
            if (others.Count > 0) throw new WingError("Codex would not leave out its other tools: " + string.Join(", ", others));
            r.Heard = m => work.Run(() => { if (rpc == r) Line(m); });
            r.Ended = why => work.Run(() =>
            {
                if (rpc != r) return;
                lock (gate) rpc = null;
                thread = "";
                if (running) Finish(why == "" ? "Codex stopped unexpectedly" : why, true);
            });
            lock (gate) { if (gone) throw new WingError("stopped"); rpc = r; }
            thread = id;
            if (!r.Alive) throw new WingError("Codex stopped");
        }
        catch { r.Quit(); throw; }
    }
    void Line(JsonObject m)
    {
        if (m["params"] is not JsonObject p || p.Str("threadId") != thread) return;
        var i = p["item"] as JsonObject ?? [];
        switch (m.Str("method"))
        {
            case "item/started" when i.Str("type") == "mcpToolCall": on(new Event.Working(i.Str("tool") ?? "")); break;
            case "item/completed" when i.Str("type") == "agentMessage" && i.Str("text") is { Length: > 0 } t: on(new Event.Say(t)); break;
            case "turn/completed":
                var end = p["turn"] as JsonObject ?? [];
                if (!running || (turn != "" && end.Str("id") != turn)) return;
                var ok = end.Str("status") == "completed";
                Finish(ok ? "" : (end["error"] as JsonObject)?.Str("message") ?? "stopped", !ok);
                break;
        }
    }
    void Finish(string s, bool failed) { turn = ""; running = false; lock (gate) busy = false; on(new Event.Done(s, failed)); }
    public void WarmUp() => work.Run(() => { try { Start(); } catch (WingError e) { on(new Event.Done(e.Message, true)); } });
    public void Ask(string text)
    {
        lock (gate) { busy = true; count++; }
        work.Run(() =>
        {
            turn = ""; running = true;
            try
            {
                Start();
                // Low effort keeps a spoken conversation quick.
                var o = new JsonObject { ["threadId"] = thread, ["input"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["effort"] = "low" };
                if (model != "") o["model"] = model;
                turn = (rpc!.Ask("turn/start", o)["turn"] as JsonObject)?.Str("id") ?? "";
            }
            catch (WingError e) { Finish(e.Message, true); }
        });
    }
    /// If it does not react, the program is ended.
    public void Interrupt() => work.Run(() =>
    {
        if (!Busy || rpc is not { } r) return;
        var c = count;
        try { r.Ask("turn/interrupt", new JsonObject { ["threadId"] = thread, ["turnId"] = turn }, 3); } catch (WingError) { }
        work.Later(3, () =>
        {
            if (!Busy || count != c || rpc != r) return;
            r.Quit();
            lock (gate) rpc = null;
            thread = "";
            Finish("stopped", true);
        });
    });
    public void Use(string m) => work.Run(() => model = m);
    public void Dispose()
    {
        Rpc? r;
        lock (gate) { gone = true; busy = false; r = rpc; rpc = null; }
        r?.Quit();
    }
}
