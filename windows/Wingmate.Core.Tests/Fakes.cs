using System.Text;
using System.Text.Json.Nodes;
using Wingmate.Core;

static class Fakes
{
    static StreamReader Input() => new(Console.OpenStandardInput(), new UTF8Encoding(false));
    static void Say(JsonObject o)
    {
        var bytes = Encoding.UTF8.GetBytes(o.ToJsonString() + "\n");
        using var s = Console.OpenStandardOutput();
        s.Write(bytes); s.Flush();
    }

    public static int Whisper(string[] args)
    {
        if (args[1] != "good" || new FileInfo(args[3]).Length != 3244) { Console.Error.WriteLine("no such model"); return 1; }
        using var s = Console.OpenStandardOutput();
        s.Write(Encoding.UTF8.GetBytes(" [music] Buka Notepad 👋\n"));
        return 0;
    }

    public static int Tools()
    {
        using var input = Input();
        JsonNode? slow = null;
        void Reply(JsonNode? id, JsonObject r) => Say(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id!.DeepClone(), ["result"] = r });
        static JsonObject Text(string t, bool bad = false) => new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = t }), ["isError"] = bad };
        while (input.ReadLine() is { } line)
        {
            var m = (JsonObject)JsonNode.Parse(line)!;
            switch (m.Str("method"))
            {
                case "initialize": Reply(m["id"], (JsonObject)JsonNode.Parse("""{"protocolVersion":"2025-06-18","capabilities":{"tools":{}},"serverInfo":{"name":"wingmate","version":"1"}}""")!); break;
                case "tools/list": Reply(m["id"], (JsonObject)JsonNode.Parse("""{"tools":[{"name":"apps","inputSchema":{"type":"object"}},{"name":"act","inputSchema":{"type":"object"}},{"name":"screenshot","inputSchema":{"type":"object"}}]}""")!); break;
                case "tools/call" when m["params"]!["arguments"]!["slow"] is not null: slow = m["id"]!.DeepClone(); break;
                case "tools/call": Reply(m["id"], Text("Notepad (notepad)")); break;
                case "notifications/cancelled" when slow is not null: Reply(slow, Text("cancelled", true)); slow = null; break;
                default:
                    if (m["id"] is { } other) Say(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = other.DeepClone(), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "unknown method" } });
                    break;
            }
        }
        return 0;
    }

    public static int Cli(string[] args)
    {
        // Quotes and the empty argument have to survive the trip.
        if (!args.SequenceEqual(CliBrain.Arguments("sonnet", Environment.ProcessPath!))) { Console.Error.WriteLine("wrong arguments"); return 1; }
        using var input = Input();
        static JsonObject Result(string t, bool ok) => new() { ["type"] = "result", ["subtype"] = ok ? "success" : "error_during_execution", ["is_error"] = !ok, ["result"] = t };
        while (input.ReadLine() is { } line)
        {
            var m = (JsonObject)JsonNode.Parse(line)!;
            if (m.Str("type") == "control_request") { Say(Result("stopped", false)); continue; }
            var text = m["message"]!["content"]!.ToString();
            if (text == "crash") { Console.Error.WriteLine("oh no"); return 1; }
            if (text == "wait") continue;
            Say(new JsonObject { ["type"] = "assistant", ["message"] = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "Oke" }, new JsonObject { ["type"] = "tool_use", ["name"] = "mcp__wingmate__look" }) } });
            Say(Result(text, true));
        }
        return 0;
    }

    static JsonObject Obj(string s) => (JsonObject)JsonNode.Parse(s)!;
    static void Answer(JsonObject m, JsonObject r) => Say(new JsonObject { ["id"] = m["id"]!.DeepClone(), ["result"] = r });
    static void Tell(string method, JsonObject p) => Say(new JsonObject { ["method"] = method, ["params"] = p });

    /// Codex as an app server. Refuses to start in the same cases as the real one, and answers with what it was given.
    public static int Codex(string mode, string[] args)
    {
        string[] known = ["shell_tool", "unified_exec", "code_mode_host", "hooks"];
        if (args is ["features", "list"]) { Console.WriteLine(mode == "old" ? "other  stable  true" : string.Join("\n", known.Select(k => k + "   stable   true"))); return 0; }
        if (args is not ["app-server", ..]) return 2;
        var off = args.Skip(1).Where(a => a != "--disable").ToList();
        if (off.Except(known).Any()) { Console.Error.WriteLine("unknown feature"); return 1; }
        using var input = Input();
        var ready = false; var turns = 0; string model = "";
        while (input.ReadLine() is { } line)
        {
            var m = (JsonObject)JsonNode.Parse(line)!;
            var p = m["params"] as JsonObject ?? [];
            switch (m.Str("method"))
            {
                case "initialize": Answer(m, []); break;
                case "initialized": ready = true; break;
                case "account/read": Answer(m, mode == "out" ? Obj("""{"account":null,"requiresOpenaiAuth":true}""") : Obj("""{"account":{"type":"chatgpt"},"requiresOpenaiAuth":true}""")); break;
                case "model/list": Answer(m, Obj("""{"data":[{"id":"gpt-a","displayName":"GPT A"},{"id":"secret","hidden":true},{"id":"gpt-b"}]}""")); break;
                case "config/read": Answer(m, Obj("""{"config":{"mcp_servers":{"mail":{"command":"x"}}}}""")); break;
                case "thread/start":
                    var c = p["config"]!["mcp_servers"]!;
                    var good = ready && off.Contains("shell_tool") && !off.Contains("code_mode_host") && p.Str("sandbox") == "read-only" && p.Str("approvalPolicy") == "never" && p.Flag("ephemeral")
                        && !((JsonObject)c["mail"]!).Flag("enabled") && ((JsonObject)c["wingmate"]!).Str("command") == Environment.ProcessPath && p.Str("developerInstructions")!.Contains("guide");
                    if (good) Answer(m, Obj("""{"thread":{"id":"t1"}}""")); else Say(new JsonObject { ["id"] = m["id"]!.DeepClone(), ["error"] = new JsonObject { ["message"] = "not locked down" } });
                    break;
                case "mcpServerStatus/list": Answer(m, Obj($$$"""{"data":[{"name":"wingmate","runtimeStatus":"ready"},{"name":"mail","runtimeStatus":"{{{(mode == "leaky" ? "ready" : "disabled")}}}"}]}""")); break;
                case "turn/start":
                    turns++; model = p.Str("model") ?? "";
                    var text = p["input"]![0]!["text"]!.ToString();
                    if (text == "crash") { Console.Error.WriteLine("oh no"); return 1; }
                    Answer(m, Obj($$$"""{"turn":{"id":"u{{{turns}}}"}}"""));
                    if (text is "wait" or "deaf") { if (text == "deaf") mode = "deaf"; break; }
                    Say(Obj("""{"id":77,"method":"item/commandExecution/requestApproval","params":{}}"""));
                    if (((JsonObject)JsonNode.Parse(input.ReadLine()!)!)["error"] is null) return 3;
                    Tell("item/completed", Obj("""{"threadId":"other","item":{"type":"agentMessage","text":"not for us"}}"""));
                    Tell("item/started", Obj("""{"threadId":"t1","item":{"type":"mcpToolCall","tool":"look"}}"""));
                    Tell("item/completed", new JsonObject { ["threadId"] = "t1", ["item"] = new JsonObject { ["type"] = "agentMessage", ["text"] = $"{turns} {model} {text}" } });
                    Tell("turn/completed", Obj($$$"""{"threadId":"t1","turn":{"id":"u{{{turns}}}","status":"completed"}}"""));
                    break;
                case "turn/interrupt" when mode != "deaf": Answer(m, []); Tell("turn/completed", Obj($$$"""{"threadId":"t1","turn":{"id":"u{{{turns}}}","status":"interrupted"}}""")); break;
            }
        }
        return 0;
    }

    /// Qwen Code or Gemini CLI over the Agent Client Protocol.
    public static int Acp(string mode, string[] args)
    {
        bool Pair(string a, string b) => Array.IndexOf(args, a) is >= 0 and var i && args.ElementAtOrDefault(i + 1) == b;
        var policy = Array.IndexOf(args, "--admin-policy") is >= 0 and var at ? File.ReadAllText(args[at + 1]) : "";
        var locked = args[0] == "--acp" && Pair("--allowed-mcp-server-names", "wingmate") && Pair("--extensions", "none") && (mode == "qwen"
            ? Pair("--approval-mode", "default") && args[^1].Contains("run_shell_command") && File.ReadAllText(Environment.GetEnvironmentVariable("QWEN_CODE_SYSTEM_DEFAULTS_PATH")!).Contains("toolSearch")
            : policy.Contains("toolName = \"*\"\ndecision = \"deny\"") && policy.Contains("\"mcp_wingmate_act\"") && Environment.GetEnvironmentVariable("GEMINI_CLI_TRUST_WORKSPACE") == "true");
        if (!locked) { Console.Error.WriteLine("not locked down"); return 1; }
        using var input = Input();
        JsonNode? open = null; var turns = 0; var model = "";
        void Update(JsonObject u) => Tell("session/update", new JsonObject { ["sessionId"] = "s1", ["update"] = u });
        void Piece(string t) => Update(new JsonObject { ["sessionUpdate"] = "agent_message_chunk", ["content"] = new JsonObject { ["type"] = "text", ["text"] = t } });
        string Permission(string tool)
        {
            Say(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = "p1", ["method"] = "session/request_permission", ["params"] = new JsonObject {
                ["toolCall"] = new JsonObject { ["_meta"] = new JsonObject { ["toolName"] = tool } }, ["options"] = new JsonArray(Obj("""{"kind":"allow_always","optionId":"always"}"""), Obj("""{"kind":"allow_once","optionId":"yes"}"""), Obj("""{"kind":"reject_once","optionId":"no"}""")) } });
            return ((JsonObject)JsonNode.Parse(input.ReadLine()!)!)["result"]!["outcome"]!["optionId"]!.ToString();
        }
        while (input.ReadLine() is { } line)
        {
            var m = (JsonObject)JsonNode.Parse(line)!;
            var p = m["params"] as JsonObject ?? [];
            switch (m.Str("method"))
            {
                case "initialize": Answer(m, Obj("""{"protocolVersion":1}""")); break;
                case "session/new":
                    if (mode == "out") { Say(new JsonObject { ["id"] = m["id"]!.DeepClone(), ["error"] = new JsonObject { ["message"] = "Authentication required" } }); break; }
                    Answer(m, Obj("""{"sessionId":"s1","models":{"availableModels":[{"modelId":"m1","name":"Model 1"},{"modelId":"m2"}]}}""")); break;
                case "session/set_model": model = p.Str("modelId")!; Answer(m, []); break;
                case "session/cancel" when open is not null: Say(new JsonObject { ["id"] = open, ["result"] = Obj("""{"stopReason":"cancelled"}""") }); open = null; break;
                case "session/prompt":
                    turns++;
                    var text = p["prompt"]![0]!["text"]!.ToString();
                    if (text == "wait") { open = m["id"]!.DeepClone(); break; }
                    if (text == "crash") { Console.Error.WriteLine("oh no"); return 1; }
                    Piece("Saya "); Piece("cek. ");
                    Update(Obj("""{"sessionUpdate":"tool_call","title":"look (wingmate MCP Server)"}"""));
                    Piece($"{turns} {model} {Permission("mcp__wingmate__look")} {Permission("run_shell_command")} {Permission("mcp__other__x")} " + (text.Contains("[How to act") ? "first " : "") + text.Split('\n')[^1]);
                    Answer(m, Obj("""{"stopReason":"end_turn"}"""));
                    break;
            }
        }
        return 0;
    }
}
