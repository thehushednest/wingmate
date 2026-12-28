using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Wingmate.Core;

/// <summary>Work that has to happen one after another, off the caller's thread.</summary>
sealed class Serial
{
    readonly object gate = new();
    Task chain = Task.CompletedTask;
    public void Run(Action a) { lock (gate) chain = chain.ContinueWith(_ => a(), TaskScheduler.Default); }
    public void Later(double seconds, Action a) => Task.Delay(TimeSpan.FromSeconds(seconds)).ContinueWith(_ => Run(a));
}

/// <summary>A program that speaks JSON-RPC, one message per line. Requests wait for their answer; everything else goes to Heard.</summary>
sealed class Rpc
{
    readonly Process proc;
    readonly string name;
    readonly object gate = new();
    readonly Dictionary<int, Action<JsonObject>> waiting = [];
    string errors = "";
    int n;
    bool over;
    volatile Action<JsonObject> heard = _ => { };
    volatile Action<string> ended = _ => { };
    public Action<JsonObject> Heard { set => heard = value; }
    public Action<string> Ended { set => ended = value; }
    /// Answers what the program asks. Without an answer it is told no.
    readonly Func<JsonObject, JsonObject?> asked;

    public Rpc(IEnumerable<string> command, string dir, string name, Func<JsonObject, JsonObject?>? asked = null, IReadOnlyDictionary<string, string>? env = null)
    {
        this.name = name;
        this.asked = asked ?? (_ => null);
        Directory.CreateDirectory(dir);
        var info = Mind.Quiet(command.First(), command.Skip(1));
        info.WorkingDirectory = dir;
        foreach (var (k, v) in env ?? new Dictionary<string, string>()) info.Environment[k] = v;
        proc = Mind.Launch(info);
        proc.ErrorDataReceived += (_, e) => { if (e.Data is { } d) lock (gate) { errors += d + "\n"; if (errors.Length > 500) errors = errors[^500..]; } };
        proc.BeginErrorReadLine();
        new Thread(Listen) { IsBackground = true, Name = name }.Start();
    }
    void Listen()
    {
        try
        {
            while (proc.StandardOutput.ReadLine() is { } line)
            {
                if (Mind.Parse(line) is not { } m) continue;
                if (m.Str("method") is null)
                {
                    Action<JsonObject>? f = null;
                    if (m.Int("id") is { } id) lock (gate) waiting.Remove(id, out f);
                    f?.Invoke(m);
                }
                else if (m["id"] is { } id)
                {
                    // It asks for something, such as an approval. Wingmate has its own dialogs for risky steps, so nothing is granted here.
                    var o = new JsonObject { ["id"] = id.DeepClone() };
                    if (asked(m) is { } yes) o["result"] = yes; else o["error"] = new JsonObject { ["code"] = -32601, ["message"] = "not available" };
                    try { Write(o); } catch (WingError) { }
                }
                else heard(m);
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        Thread.Sleep(100); // for the last error lines
        List<Action<JsonObject>> left;
        string why;
        lock (gate) { over = true; left = [.. waiting.Values]; waiting.Clear(); why = errors.Trim(); }
        foreach (var f in left) f([]);
        ended(why);
    }
    public bool Alive { get { lock (gate) return !over; } }
    void Write(JsonObject o)
    {
        o["jsonrpc"] = "2.0";
        try { lock (proc) { proc.StandardInput.WriteLine(o.ToJsonString(Mind.Plain)); proc.StandardInput.Flush(); } }
        catch (Exception e) when (e is IOException or InvalidOperationException) { throw new WingError($"{name} stopped"); }
    }
    public void Tell(string method, JsonObject args) => Write(new JsonObject { ["method"] = method, ["params"] = args });
    /// <summary>`reply` gets the whole answer, or an empty one when the program ends first.</summary>
    public int Post(string method, JsonObject args, Action<JsonObject> reply)
    {
        int id;
        lock (gate)
        {
            if (over) throw new WingError($"{name} stopped");
            waiting[id = ++n] = reply;
        }
        Write(new JsonObject { ["id"] = id, ["method"] = method, ["params"] = args });
        return id;
    }
    public JsonObject Ask(string method, JsonObject args, double timeout = 20)
    {
        var got = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        var id = Post(method, args, m => got.TrySetResult(m));
        if (!got.Task.Wait(TimeSpan.FromSeconds(timeout))) { lock (gate) waiting.Remove(id); throw new WingError($"{name} did not answer in time"); }
        var a = got.Task.Result;
        return a["result"] as JsonObject ?? throw new WingError($"{name}: " + Lines.OneLine((a["error"] as JsonObject)?.Str("message") ?? "stopped", 200));
    }
    public void Quit() { ended = _ => { }; heard = _ => { }; Mind.End(proc); }
}
