using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Wingmate.Core;

public abstract record Event
{
    public sealed record Working(string Tool) : Event;
    public sealed record Say(string Text) : Event;
    public sealed record Done(string Text, bool Failed) : Event;
}

/// <summary>What the voice window needs from a model. Events arrive on a background thread.</summary>
public interface IMind : IDisposable
{
    bool Busy { get; }
    void WarmUp();
    void Ask(string text);
    /// <summary>Stops the current turn but keeps the conversation.</summary>
    void Interrupt();
    /// <summary>Changes the model and keeps the conversation.</summary>
    void Use(string model);
}

public static class Mind
{
    /// <summary>`me` is the wingmate program, which serves the tools.</summary>
    public static IMind Make(Settings s, string me, string guide, string dir, Action<Event> on)
    {
        var p = s.Pick();
        return p.Engine switch
        {
            Engine.Claude => new CliBrain(p.Model, me, dir, on),
            Engine.Codex => new CodexBrain(p.Model, me, guide, dir, on),
            Engine.Qwen or Engine.Gemini => new AcpBrain(p.Engine, p.Model, me, guide, dir, on),
            Engine.Own => new AnyBrain(s, me, guide, on),
            _ => new AnyBrain(Local(s, p), me, guide, on),
        };
    }
    /// <summary>A program on this PC needs no key, so the user's own is not sent to it.</summary>
    public static Settings Local(Settings s, Pick p) => s with { Api = p.Engine.Address(), Model = p.Model, KeyFile = null, Vision = false };
    /// <summary>From Directory.Build.props, the one place where it is written.</summary>
    public static readonly string Version = typeof(Mind).Assembly.GetName().Version!.ToString(3);

    public const string Persona = """
        You are Wingmate, helping the user at their Windows PC by voice. Answer in the user's language, in one or two short spoken sentences, without markdown. When a request needs work on the PC, first say in a few words what you will do ("Oke, saya buka Edge"), then do it, then say briefly how it went. Requests may come from speech recognition: if one makes no sense, ask instead of guessing. "This" and "here" mean the front app named in the message.
        """;
    /// Small models stop after announcing, so they have to start with the tool.
    public static readonly string Direct = Persona.Replace("""first say in a few words what you will do ("Oke, saya buka Edge"), then do it, then say briefly how it went.""", "call the tool in your very first reply, without announcing it. After the result, say briefly how it went.");
    /// Smaller models do much better with one worked example.
    public const string Lesson = """
        IMPORTANT: you know nothing about this PC until a tool tells you. Before you answer anything about it, call a tool in this turn: apps for what is running, look for what a window shows, act to do something. Never answer such a question from memory and never invent names. Never claim something was done unless a tool result shows it. Always name the app. Example, to write a note in Notepad: call act with {"app":"Notepad","steps":[{"do":"open","app":"Notepad"},{"do":"key","key":"ctrl+n"},{"do":"type","text":"Beli susu"}]}. If a label is not found, call look with {"app":"Notepad"} and use an id from the result. Keep answers short.
        """;
    /// Added to the request itself: as a message of its own it made Qwen send broken tool calls.
    public const string Nudge = "\n\n[Automatic check: nothing has been done yet, because no valid tool call arrived. Call the right tool in this very reply, without announcing it.]";
    public const string ClaimWork = "Does the assistant say in this reply that it did, is doing or will now do something on the computer itself, such as opening, typing, clicking, saving, sending or playing? Describing what is on the screen, or what the user can do, does not count.";
    public static readonly string ClaimAny = "Does the assistant say in this reply that it did, is doing or will now do something on the computer, or does it state anything about what is on or running on the computer?";
    /// <summary>Anything but a clear NO counts as a claim.</summary>
    public static bool Claims(string verdict)
    {
        var words = verdict.ToUpperInvariant().Split(verdict.ToUpperInvariant().Where(c => c is < 'A' or > 'Z').Distinct().ToArray());
        return words.Contains("YES") || !words.Contains("NO");
    }

    internal static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    internal static readonly UTF8Encoding Utf8 = new(false);
    internal static JsonObject? Parse(string line)
    {
        try { var o = JsonNode.Parse(line) as JsonObject; _ = o?.Count; return o; } catch (Exception e) when (e is JsonException or ArgumentException) { return null; }
    }
    internal static ProcessStartInfo Quiet(string exe, IEnumerable<string> args)
    {
        var i = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = Utf8, StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8,
        };
        foreach (var a in args) i.ArgumentList.Add(a);
        // The window already draws the frame for the server it starts itself.
        i.Environment["WINGMATE_CHILD"] = "1";
        return i;
    }
    internal static Process Launch(ProcessStartInfo i)
    {
        try { return Process.Start(i) ?? throw new WingError($"could not start {i.FileName}"); }
        catch (System.ComponentModel.Win32Exception e) { throw new WingError($"could not start {i.FileName}: {e.Message}"); }
    }
    internal static void End(Process? p)
    {
        if (p is null) return;
        try { p.StandardInput.Close(); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
        try { if (!p.WaitForExit(300)) p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        p.Dispose();
    }
}

/// <summary>Runs `wingmate mcp` and calls its tools, just as an outside agent would.</summary>
public sealed class ToolClient : IDisposable
{
    readonly Process proc;
    readonly object gate = new();
    readonly Dictionary<int, TaskCompletionSource<JsonObject>> waiting = [];
    int n, last;
    bool ended;

    public ToolClient(string me)
    {
        proc = Mind.Launch(Mind.Quiet(me, ["mcp"]));
        proc.ErrorDataReceived += (_, _) => { };
        proc.BeginErrorReadLine();
        new Thread(Listen) { IsBackground = true, Name = "tools" }.Start();
    }
    void Listen()
    {
        try
        {
            while (proc.StandardOutput.ReadLine() is { } line)
            {
                if (Mind.Parse(line) is not { } m || m.Int("id") is not { } id) continue;
                TaskCompletionSource<JsonObject>? t;
                lock (gate) waiting.Remove(id, out t);
                if (m["result"] is JsonObject r) t?.TrySetResult(r); else t?.TrySetException(new WingError("tool error"));
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        lock (gate)
        {
            ended = true;
            foreach (var t in waiting.Values) t.TrySetException(new WingError("Wingmate's tools stopped"));
            waiting.Clear();
        }
    }
    public bool Alive { get { lock (gate) return !ended; } }
    void Write(JsonObject o)
    {
        try { lock (proc) { proc.StandardInput.WriteLine(o.ToJsonString(Mind.Plain)); proc.StandardInput.Flush(); } }
        catch (Exception e) when (e is IOException or InvalidOperationException) { throw new WingError("Wingmate's tools stopped"); }
    }
    public JsonObject Request(string method, JsonObject args, double timeout = 240)
    {
        var t = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id;
        lock (gate)
        {
            if (ended) throw new WingError("Wingmate's tools stopped");
            last = id = ++n;
            waiting[id] = t;
        }
        Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = args });
        try { if (t.Task.Wait(TimeSpan.FromSeconds(timeout))) return t.Task.Result; }
        catch (AggregateException e) when (e.InnerException is WingError w) { throw w; }
        lock (gate) waiting.Remove(id);
        throw new WingError("the tool took too long");
    }
    public void Cancel()
    {
        int id;
        lock (gate) id = last;
        try { Write(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/cancelled", ["params"] = new JsonObject { ["requestId"] = id } }); } catch (WingError) { }
    }
    public void Dispose() => Mind.End(proc);
}

/// <summary>Any model behind an OpenAI-style chat API: Ollama, LM Studio, llama.cpp, vLLM, or a hosted one.</summary>
public sealed class AnyBrain(Settings c, string me, string guide, Action<Event> on) : IMind
{
    Settings c = c;
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(180) };
    readonly object gate = new();
    readonly List<JsonObject> talk = [];
    ToolClient? tools;
    JsonArray list = [];
    Task chain = Task.CompletedTask;
    CancellationTokenSource stop = new();
    bool busy, gone;
    public bool Busy { get { lock (gate) return busy; } }

    void Queue(Action a) { lock (gate) chain = chain.ContinueWith(_ => a(), TaskScheduler.Default); }
    void Start()
    {
        if (tools is { Alive: true }) return;
        tools?.Dispose();
        var t = new ToolClient(me);
        lock (gate) { tools = t; if (gone) { t.Dispose(); throw new WingError("stopped"); } }
        t.Request("initialize", new JsonObject { ["protocolVersion"] = "2025-06-18" }, 15);
        list = new JsonArray((t.Request("tools/list", [], 15)["tools"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(x => c.Vision || x.Str("name") != "screenshot")
            .Select(x => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = x.Str("name"), ["description"] = x.Str("description") ?? "", ["parameters"] = x["inputSchema"]?.DeepClone() ?? new JsonObject() },
            }).ToArray());
        if (talk.Count == 0) talk.Add(new JsonObject { ["role"] = "system", ["content"] = Mind.Direct + "\n\n" + guide + "\n\n" + Mind.Lesson });
    }
    public void WarmUp() => Queue(() => { try { Start(); } catch (WingError e) { on(new Event.Done(e.Message, true)); } });
    public void Ask(string text)
    {
        CancellationToken go;
        lock (gate) { busy = true; stop = new(); go = stop.Token; }
        Queue(() =>
        {
            string answer;
            var bad = false;
            var mark = -1;
            try { Start(); mark = talk.Count; talk.Add(new JsonObject { ["role"] = "user", ["content"] = text }); answer = Turn(text, go); }
            catch (Exception e)
            {
                bad = true;
                answer = go.IsCancellationRequested ? "stopped" : e is WingError ? e.Message : $"{e.GetType().Name}: {e.Message}";
                // A stopped turn may leave a call without its result, which the next request would trip over.
                if (mark >= 0) { talk.RemoveRange(mark + 1, talk.Count - mark - 1); talk.Add(new JsonObject { ["role"] = "assistant", ["content"] = "(stopped)" }); }
            }
            lock (gate) busy = false;
            on(new Event.Done(answer, bad));
        });
    }
    public void Interrupt()
    {
        lock (gate) if (!busy) return;
        stop.Cancel(); tools?.Cancel();
    }
    public void Use(string model) => Queue(() => c = c with { Model = model });
    public void Dispose()
    {
        lock (gate) gone = true;
        stop.Cancel(); tools?.Dispose(); http.Dispose();
    }

    /// Small models like to announce or even claim work without doing it. A separate short question judges the reply, since the model defends its own.
    bool Unproven(string request, string reply, bool looked, CancellationToken go)
    {
        var q = $"Request: {request}\n\nReply: {reply}\n\n{(looked ? Mind.ClaimWork : Mind.ClaimAny)} Asking the user a question is not a claim. Answer with only YES or NO.";
        return Mind.Claims(Chat.Spoken(Post([new JsonObject { ["role"] = "user", ["content"] = q }], false, go).Str("content") ?? ""));
    }
    List<JsonObject> Reminded()
    {
        var t = talk.ToList();
        var i = t.FindLastIndex(x => x.Str("role") == "user" && x.Str("content") is not null);
        t[i] = (JsonObject)t[i].DeepClone();
        t[i]["content"] = t[i].Str("content") + Mind.Nudge;
        return t;
    }

    string Turn(string request, CancellationToken go)
    {
        bool looked = false, acted = false;
        var misses = 0;
        for (var round = 0; round < 30; round++)
        {
            go.ThrowIfCancellationRequested();
            var m = Post(misses > 0 ? Reminded() : talk, true, go);
            var text = Chat.Spoken(m.Str("content") ?? "");
            var calls = (m["tool_calls"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            if (calls.Count == 0 && text == "" && acted) throw new WingError("the model gave no answer");
            // An empty reply is usually a tool call that the server could not read.
            if (calls.Count == 0 && !acted && (text == "" || Unproven(request, text, looked, go)))
            {
                // The claim itself is dropped, so that the model does not start to believe it.
                if (++misses > 2)
                    throw new WingError(c.Say("belum ada yang dikerjakan. Modelnya menjawab tanpa memakai alat. Coba ulangi dengan kalimat lain.",
                        "nothing was done. The model answered without using its tools. Try saying it differently."));
                continue;
            }
            if (calls.Count > 0) misses = 0;
            var keep = new JsonObject { ["role"] = "assistant", ["content"] = text };
            if (calls.Count > 0) keep["tool_calls"] = m["tool_calls"]!.DeepClone();
            talk.Add(keep);
            // Words next to a call announce it, so they can be said at once.
            if (text != "") on(new Event.Say(text));
            if (calls.Count == 0) return text;
            var pictures = new JsonArray();
            foreach (var k in calls)
            {
                var f = k["function"] as JsonObject ?? [];
                var name = f.Str("name") ?? "";
                var output = new StringBuilder();
                if (go.IsCancellationRequested) output.Append("stopped by the user");
                else
                {
                    on(new Event.Working(name));
                    looked = true;
                    try
                    {
                        var input = Chat.Arguments(f["arguments"]);
                        // Even a failed act may have done part of the work. One with unreadable arguments never ran.
                        acted |= name is "act" or "run_routine";
                        var r = tools!.Request("tools/call", new JsonObject { ["name"] = name, ["arguments"] = input });
                        foreach (var p in (r["content"] as JsonArray ?? []).OfType<JsonObject>())
                        {
                            output.Append(p.Str("text"));
                            if (p.Str("data") is { } d) pictures.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64," + d } });
                        }
                        if (r.Flag("isError")) output.Insert(0, "ERROR: ");
                    }
                    catch (WingError e) { output.Clear().Append("ERROR: " + e.Message); }
                }
                talk.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = k.Str("id") ?? "", ["name"] = name, ["content"] = Chat.Cut(output.ToString(), c.Context / 2) });
            }
            if (pictures.Count > 0)
            {
                pictures.Insert(0, new JsonObject { ["type"] = "text", ["text"] = "The picture(s) from that tool:" });
                talk.Add(new JsonObject { ["role"] = "user", ["content"] = pictures });
            }
        }
        throw new WingError("too many steps for one request");
    }
    JsonObject Post(List<JsonObject> messages, bool withTools, CancellationToken go)
    {
        if (!Uri.TryCreate(c.Api!.TrimEnd('/') + "/chat/completions", UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) throw new WingError("config.json: api is not a valid address");
        var body = new JsonObject
        {
            ["model"] = c.Model ?? throw new WingError("config.json: set model, such as qwen3:30b"), ["messages"] = Chat.Trimmed(messages, c.Context), ["stream"] = false,
        };
        if (withTools) body["tools"] = list.DeepClone();
        using var r = new HttpRequestMessage(HttpMethod.Post, u) { Content = new StringContent(body.ToJsonString(Mind.Plain), Mind.Utf8, "application/json") };
        if (c.KeyFile is { } f)
        {
            try { r.Headers.TryAddWithoutValidation("Authorization", "Bearer " + File.ReadAllText(f).Trim()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new WingError($"cannot read the key file {f}"); }
        }
        int code;
        string text;
        try { using var a = http.Send(r, go); code = (int)a.StatusCode; using var s = new StreamReader(a.Content.ReadAsStream(go)); text = s.ReadToEnd(); }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new WingError($"cannot reach the model at {c.Api}: {e.Message}"); }
        catch (OperationCanceledException) when (!go.IsCancellationRequested) { throw new WingError($"the model at {c.Api} took too long"); }
        return code == 200 && ((Mind.Parse(text)?["choices"] as JsonArray)?.FirstOrDefault() as JsonObject)?["message"] is JsonObject m
            ? m : throw new WingError($"the model answered {code}: {Lines.OneLine(text, 200)}");
    }
}

/// <summary>A command-line AI process that stays warm between requests. It gets Wingmate's tools and nothing else: no shell, no files.</summary>
public sealed class CliBrain(string model, string me, string dir, Action<Event> on, string[]? given = null) : IMind
{
    readonly object gate = new();
    string model = model;
    Process? proc;
    string errors = "";
    bool busy;
    int turn;
    public bool Busy { get { lock (gate) return busy; } }

    /// <summary>The program and the arguments that come before ours. A .cmd file from npm would mangle quotes, so what it starts is used directly.</summary>
    public static string[]? Find(string home, string? path)
    {
        var dirs = new[] { Path.Combine(home, ".local", "bin"), Path.Combine(home, ".claude", "local") }
            .Concat((path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
        foreach (var d in dirs)
        {
            if (Path.Combine(d, "claude.exe") is var exe && File.Exists(exe)) return [exe];
            if (!File.Exists(Path.Combine(d, "claude.cmd"))) continue;
            var pack = Path.Combine(d, "node_modules", "@anthropic-ai", "claude-code");
            if (Path.Combine(pack, "bin", "claude.exe") is var inner && File.Exists(inner)) return [inner];
            var node = dirs.Select(x => Path.Combine(x, "node.exe")).FirstOrDefault(File.Exists);
            if (Path.Combine(pack, "cli.js") is var js && File.Exists(js) && node is not null) return [node, js];
        }
        return null;
    }
    public static string[] Arguments(string model, string me) =>
    [
        "-p", "--restricted", "--tools", "", "--strict-mcp-config", "--mcp-config",
        new JsonObject { ["mcpServers"] = new JsonObject { ["wingmate"] = new JsonObject { ["command"] = me, ["args"] = new JsonArray("mcp"), ["env"] = new JsonObject { ["WINGMATE_CHILD"] = "1" } } } }.ToJsonString(Mind.Plain),
        "--allowedTools", "mcp__wingmate", "--model", model, "--append-system-prompt", Mind.Persona, "--no-session-persistence",
        "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
    ];

    /// Called with the lock held.
    Process Start()
    {
        if (proc is not null) return proc;
        var exe = given ?? Cli.Claude() ?? throw new WingError("Claude Code is not installed");
        Directory.CreateDirectory(dir);
        var info = Mind.Quiet(exe[0], exe.Skip(1).Concat(Arguments(model, me)));
        info.WorkingDirectory = dir;
        errors = "";
        var p = Mind.Launch(info);
        p.ErrorDataReceived += (_, e) => { if (e.Data is { } d) lock (gate) { errors += d + "\n"; if (errors.Length > 500) errors = errors[^500..]; } };
        p.BeginErrorReadLine();
        new Thread(() => Listen(p)) { IsBackground = true, Name = "ai" }.Start();
        return proc = p;
    }
    void Listen(Process p)
    {
        try { while (p.StandardOutput.ReadLine() is { } line) if (Mind.Parse(line) is { } m) Line(m); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        Thread.Sleep(200); // for the last error lines
        string why;
        lock (gate)
        {
            if (proc != p) return;
            proc = null;
            if (!busy) return;
            why = errors.Trim() is { Length: > 0 } e ? e : "The AI stopped unexpectedly";
        }
        Finish(why, true);
    }
    void Finish(string s, bool failed) { lock (gate) busy = false; on(new Event.Done(s, failed)); }
    static void Write(Process p, JsonObject o) { p.StandardInput.WriteLine(o.ToJsonString(Mind.Plain)); p.StandardInput.Flush(); }

    public void WarmUp() => Task.Run(() => { try { lock (gate) Start(); } catch (WingError e) { on(new Event.Done(e.Message, true)); } });
    public void Ask(string text)
    {
        lock (gate) { busy = true; turn++; }
        Task.Run(() =>
        {
            try { lock (gate) Write(Start(), new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = text } }); }
            catch (Exception e) when (e is WingError or IOException or InvalidOperationException) { Finish(e.Message, true); }
        });
    }
    /// If it does not react, the process is ended.
    public void Interrupt()
    {
        Process p;
        int mine;
        lock (gate)
        {
            if (!busy || proc is null) return;
            (p, mine) = (proc, turn);
            try { Write(p, new JsonObject { ["type"] = "control_request", ["request_id"] = Guid.NewGuid().ToString(), ["request"] = new JsonObject { ["subtype"] = "interrupt" } }); }
            catch (Exception e) when (e is IOException or InvalidOperationException) { }
        }
        Task.Delay(3000).ContinueWith(_ =>
        {
            lock (gate) if (!busy || proc != p || turn != mine) return;
            try { p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        });
    }
    public void Use(string m) => Task.Run(() =>
    {
        lock (gate)
        {
            model = m;
            if (proc is null) return;
            try { Write(proc, new JsonObject { ["type"] = "control_request", ["request_id"] = Guid.NewGuid().ToString(), ["request"] = new JsonObject { ["subtype"] = "set_model", ["model"] = m } }); }
            catch (Exception e) when (e is IOException or InvalidOperationException) { }
        }
    });
    public void Dispose()
    {
        Process? p;
        lock (gate) { p = proc; proc = null; busy = false; }
        Mind.End(p);
    }
    void Line(JsonObject m)
    {
        switch (m.Str("type"))
        {
            case "assistant":
                foreach (var c in ((m["message"] as JsonObject)?["content"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    if (c.Str("text") is { Length: > 0 } t) on(new Event.Say(t));
                    if (c.Str("name") is { } n) on(new Event.Working(n.Replace("mcp__wingmate__", "")));
                }
                break;
            case "result":
                var bad = m.Flag("is_error") || m.Str("subtype") != "success";
                Finish(m.Str("result") ?? (bad ? "stopped" : ""), bad);
                break;
        }
    }
}
