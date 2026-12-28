using System.Net;
using System.Text.Json.Nodes;
using Wingmate.Core;

// The tests start this same program as a stand-in for the tool server and for the command-line AI.
if (args.FirstOrDefault() == "mcp") return Fakes.Tools();
if (args.FirstOrDefault() == "-m") return Fakes.Whisper(args);
if (args.FirstOrDefault() == "-p") return Fakes.Cli(args);
if (args.FirstOrDefault() == "fake-codex") return Fakes.Codex(args[1], args[2..]);
if (args.FirstOrDefault() == "fake-acp") return Fakes.Acp(args[1], args[2..]);

int failed = 0, count = 0;
void Check(bool ok, string what) { count++; if (!ok) { failed++; Console.WriteLine("FAIL " + what); } }
void Throws(Action a, string what) { try { a(); } catch (WingError) { count++; return; } Check(false, what); }
static JsonArray Arr(string s) => (JsonArray)JsonNode.Parse(s)!;
static JsonObject Obj(string s) => (JsonObject)JsonNode.Parse(s)!;

foreach (var s in new[] { "Send", "Kirim pesan", "Delete…", "Don’t Save", "Bayar Rp50.000", "Restart now", "Mulai ulang" }) Check(Policy.IsRisky(s), s);
foreach (var s in new[] { "Sender name", "Postcode", "Cancel", "Batal", "Search" }) Check(!Policy.IsRisky(s), s);

var p = new Policy();
Check(!p.CanRead("1Password.exe") && !p.CanAct("1Password"), "password manager");
foreach (var a in new[] { "cmd", "PowerShell.exe", "WindowsTerminal", "Code", "regedit", "SystemSettings", "consent", "claude", "mmc", "explorer-dialog", "wingmate" })
    Check(p.CanRead(a) && !p.CanAct(a), a + " is read only");
Check(p.CanAct("notepad") && p.CanAct("explorer"), "normal apps");
Check(new Policy(allow: ["Code.exe"]).CanAct("code"), "allowApps");
Check(!p.CanOpen("Command Prompt") && !p.CanOpen("Run") && p.CanOpen("Notepad"), "blocked before start");
Check(new Policy(allow: ["code"]).CanOpen("Visual Studio Code"), "allowed before start");

var ret = KeyChord.Parse("return");
Check(Policy.IsRisky(ret, "WhatsApp", []) && Policy.IsRisky(ret, "explorer", []), "return sends or runs");
Check(!Policy.IsRisky(ret, "notepad", ["Body"]) && Policy.IsRisky(ret, "chrome", ["Pay now"]), "return by context");
Check(Policy.IsRisky(KeyChord.Parse("delete"), "explorer", []) && Policy.IsRisky(KeyChord.Parse("ctrl+d"), "explorer", []), "delete a file");
Check(!Policy.IsRisky(KeyChord.Parse("delete"), "notepad", []) && Policy.IsRisky(KeyChord.Parse("shift+delete"), "notepad", []), "delete text");

var k = KeyChord.Parse("Ctrl+Shift+T");
Check(k is { Code: 'T', Control: true, Shift: true, Alt: false }, "chord");
Check(KeyChord.Parse("cmd+s") == KeyChord.Parse("ctrl+s") && KeyChord.Parse("f12").Code == 0x7B, "aliases");
Throws(() => KeyChord.Parse("win+r"), "win key"); Throws(() => KeyChord.Parse("ctrl+nope"), "bad key"); Throws(() => KeyChord.Parse(""), "empty key");
var text = "Halo dunia 👩‍👩‍👧‍👦 apa kabar\nbaris dua";
var chunks = KeyChord.TypingChunks(text);
Check(string.Concat(chunks) == text && chunks.Contains("\n") && chunks.Any(c => c.Contains("👩‍👩‍👧‍👦")), "chunks");

Check(KeyChord.Typing("12+3👋") is ["1", "2", "+", "3", "👋"] && KeyChord.Typing(new string('x', 401)).Count < 30, "short texts go one by one");

Line[] l1 = [new(1, "a"), new(2, "b")];
Check(Lines.Diff(l1, l1) == "(no visible change)", "no diff");
Check(Lines.Diff(l1, [new(1, "A"), new(3, "c")]) == "~ A\n+ c\n- gone: [2]", "diff");
Check(Lines.OneLine(" a \n b ") == "a b" && Lines.OneLine(new string('x', 200)).Length == 161, "one line");

(string, string)[] items = [("Button", "Save"), ("Button", "Save As"), ("Hyperlink", "Save As"), ("Edit", "Name")];
Check(Lines.Match("save", null, items) is [0] && Lines.Match("save as", null, items) is [1, 2], "match");
Check(Lines.Match("save as", "Link", items) is [2] && Lines.Match("name", "TextField", items) is [3] && Lines.Match("open", null, items) is [], "match by kind");

var r = new Routine("greet", "", "notepad", Arr("""[{"do":"type","text":"Hi {{who}}, {{msg}}","count":2}]"""));
Check(r.Params is ["who", "msg"], "params");
var f = r.Filled(new Dictionary<string, string> { ["who"] = "{{msg}}", ["msg"] = "ok" });
Check(f.Steps[0].Str("text") == "Hi {{msg}}, ok" && f.Steps[0].Int("count") == 2, "fill once");
Throws(() => r.Filled(new Dictionary<string, string> { ["who"] = "a" }), "missing value");
Throws(() => r.Filled(new Dictionary<string, string> { ["who"] = "a", ["msg"] = "b", ["x"] = "c" }), "extra value");
Throws(() => new Routine("a", "", null, Arr("""[{"do":"click","id":3}]""")), "id in routine");
Throws(() => new Routine("a", "", null, Arr("""[{"do":"path","points":[[1,2],[3,4]]}]""")), "points in routine");
Throws(() => new Routine("a", "", null, Arr("""[{"do":"watch","rules":[{"when":"x","steps":[{"do":"click","x":1,"y":2}]}]}]""")), "coordinates inside a watch");
var nested = new Routine("a", "", "x", Arr("""[{"do":"watch","rules":[{"when":"{{w}}","steps":[{"do":"click","target":"{{t}}"}]}]}]"""));
Check(nested.Params is ["w", "t"], "params inside a watch");
foreach (var bad in new[] { "../x", "con", "A", "a\n", "" }) Throws(() => new Routine(bad, "", null, Arr("""[{"do":"wait"}]""")), "name " + bad);

var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
try
{
    var st = new RoutineStore(dir);
    Check(st.List() == "no routines saved", "empty store");
    var saved = new Routine("a-b", "x", "Notepad", Arr("""[{"do":"click","target":"New {{k}}"}]"""));
    st.Save(saved, false); Throws(() => st.Save(saved, false), "overwrite"); st.Save(saved, true);
    Check(st.Load("a-b").App == "Notepad" && st.List() == "a-b (k): x", "store");
    Throws(() => st.Load("../a-b"), "path in name");
    var cfg = Path.Combine(dir, "config.json");
    foreach (var bad in new[] { "{oops", "[]", """{"confirm":"never"}""", """{"confirm":1}""", """{"blockReading":"x"}""" }) { File.WriteAllText(cfg, bad); Throws(() => Policy.Load(cfg), "config " + bad); }
    File.WriteAllText(cfg, """{"confirm":"always","blockReading":["Bank.exe"]}""");
    Check(Policy.Load(cfg).ConfirmAlways && !Policy.Load(cfg).CanRead("bank"), "config");
}
finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }

Watch W(string s) => new(Obj(s));
var w = W("""{"rules":[{"when":"accept","steps":[{"do":"wait"}],"times":2}]}""");
w.Begin([new(1, "[1] Button \"Accept\"")]);
Check(w.Next([new(1, "[1] Button \"Accept\"")]) is (false, null), "present at the start");
Check(w.Next([new(1, "[1] Button \"Accept\""), new(2, "[2] Button \"ACCEPT\"")]).Run is not null, "new line fires");
Check(w.Next([new(2, "[2] Button \"ACCEPT\"")]) is (false, null), "fires once per line");
Check(w.Next([], complete: false) is (false, null) && w.Next([new(2, "[2] Button \"ACCEPT\"")]).Run is null, "cut-short read proves nothing");
Check(w.Next([]) is (false, null) && w.Next([new(2, "[2] Button \"ACCEPT\"")]).Run is not null, "a line that returns is new");
Check(w.Next([]).Done, "all rules used up");
var u = W("""{"rules":[{"when":"1","steps":[{"do":"wait"}]}],"until":"done","seconds":999}""");
u.Begin([]);
Check(u.Seconds == 120 && u.Next([new(1, "[1] Text \"x\"")]) is (false, null), "ids are not matched");
Check(u.Next([new(3, "[3] Text \"1\"")]).Run is not null && !u.Next([]).Done && u.Next([new(4, "[4] Text \"Done\"")]).Done, "until");
foreach (var bad in new[] { "{}", """{"rules":[]}""", """{"rules":[{"when":"","steps":[{"do":"wait"}]}]}""", """{"rules":[{"when":"a","steps":[]}]}""", """{"rules":[{"when":"a","steps":[{"do":"watch"}]}]}""" })
    Throws(() => W(bad), "watch " + bad);

// Menus and fields
Check(Lines.MenuPath(" File >Export… ") is ["File", "Export"] && Lines.MenuName("Save &As...\tCtrl+Shift+S") == "Save As" && Lines.MenuName("Fish && Chips") == "Fish & Chips", "menu names");
Throws(() => Lines.MenuPath("File"), "menu needs two parts"); Throws(() => Lines.MenuPath(null), "menu needs a path");
Check(Lines.AllSelected("abc\r", "abc") && !Lines.AllSelected("abc", "ab"), "whole text selected");
Check(Lines.Shows("one two\r\nthree", "two\nthree") && !Lines.Shows("one tw", "one two") && !Lines.Shows(null, "x"), "field shows the text");

// Talking to a model
Check(Chat.Spoken("<think>hmm</think>\nHalo") == "Halo" && Chat.Spoken("lost start</think>Halo") == "Halo" && Chat.Spoken("<think>never closed") == "", "thoughts are not spoken");
Check(Chat.Arguments("").Count == 0 && Chat.Arguments(null).Count == 0 && Chat.Arguments(Obj("""{"a":1}""")).Int("a") == 1, "arguments");
Check(Chat.Arguments("""{"steps":"[{\"do\":\"wait\"}]"}""")["steps"] is JsonArray { Count: 1 }, "a list sent as text");
foreach (var bad in new[] { "{oops", "[1]", """{"a":1,"a":2}""" }) Throws(() => Chat.Arguments(bad), "bad arguments " + bad);
var big = new string('x', 3000);
var talk = new List<JsonObject> { Obj("""{"role":"system","content":"s"}""") };
for (var i = 0; i < 4; i++)
    talk.AddRange([new() { ["role"] = "user", ["content"] = $"q{i}" }, Obj($$"""{"role":"assistant","content":"","tool_calls":[{"id":"{{i}}"}]}"""), new() { ["role"] = "tool", ["tool_call_id"] = $"{i}", ["content"] = big }]);
var cut = Chat.Trimmed(talk, 3600);
Check(cut[0]!["role"]!.ToString() == "system" && cut[1]!["role"]!.ToString() == "user" && cut[^1]!["content"]!.ToString() == big, "history is trimmed");
Check(Chat.Trimmed(talk, 1_000_000).Count == talk.Count && talk[3].Str("content") == big, "history is kept when it fits");
Check(Chat.Trimmed([.. talk, Obj($$$"""{"role":"user","content":[{"type":"image_url","image_url":{"url":"data:image/jpeg;base64,{{{new string('A', 200_000)}}}"}}]}""")], 30_000).Count == talk.Count + 1, "a picture does not push out the text");

// What the model is told
var tools = (JsonArray)JsonNode.Parse(Tools.List)!;
Check(tools.Select(t => t!["name"]!.ToString()).Order().SequenceEqual(["act", "apps", "look", "routines", "run_routine", "save_routine", "screenshot", "show"]), "tool names");
var stepFields = tools.First(t => t!["name"]!.ToString() == "act")!["inputSchema"]!["properties"]!["steps"]!["items"]!["properties"]!;
var innerFields = stepFields["rules"]!["items"]!["properties"]!["steps"]!["items"]!["properties"]!;
Check(stepFields["do"]!["enum"]!.AsArray().Select(x => x!.ToString()).Except(innerFields["do"]!["enum"]!.AsArray().Select(x => x!.ToString())).SequenceEqual(["watch"]), "a watch has every step but watch");
Check(new[] { "path", "points", "seconds", "rules", "until" }.All(f => stepFields[f] is not null) && tools.First(t => t!["name"]!.ToString() == "screenshot")!["inputSchema"]!["properties"]!["frames"] is not null, "new fields");

var nudged = Chat.Trimmed([.. talk, Obj("""{"role":"user","content":"now"}"""), new() { ["role"] = "user", ["content"] = new JsonArray("z") }], 500);
Check(nudged.Count == 3 && nudged[1]!["content"]!.ToString() == "now", "the request stays with its picture");

// Settings
var home = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
Directory.CreateDirectory(home);
try
{
    var cfg = Path.Combine(home, "config.json");
    Check(Settings.Load(cfg) is { Api: null, Speak: true, Context: 40000 } none && none.Deaf() is not null, "no config");
    File.WriteAllText(cfg, """{"api":"http://x/v1","model":"m","vision":true,"context":10,"language":"id-ID","speak":false,"apiKeyFile":"~/k","whisper":{"exe":"nope.exe","model":"nope.bin"}}""");
    var s = Settings.Load(cfg);
    Check(s is { Api: "http://x/v1", Model: "m", Vision: true, Context: 6000, Indonesian: true, Speak: false } && !s.KeyFile!.StartsWith('~') && s.Deaf()!.Contains("nope.exe"), "config is read");
    File.WriteAllText(cfg, "{oops"); Throws(() => Settings.Load(cfg), "broken config");

    // Where the command-line AI is
    var bin = Path.Combine(home, "npm");
    var pack = Path.Combine(bin, "node_modules", "@anthropic-ai", "claude-code");
    Directory.CreateDirectory(pack);
    Check(CliBrain.Find(home, bin) is null, "no command-line AI");
    foreach (var x in new[] { "claude.cmd", "node.exe" }) File.WriteAllText(Path.Combine(bin, x), "");
    File.WriteAllText(Path.Combine(pack, "cli.js"), "");
    Check(CliBrain.Find(home, bin) is [var node, var js] && node.EndsWith("node.exe") && js.EndsWith("cli.js"), "command-line AI from npm");
    Directory.CreateDirectory(Path.Combine(home, ".local", "bin")); File.WriteAllText(Path.Combine(home, ".local", "bin", "claude.exe"), "");
    Check(CliBrain.Find(home, bin) is [var native] && native.Contains(".local"), "the native one comes first");
}
finally { Directory.Delete(home, true); }

// Hearing
short[] Tone(int level) => Enumerable.Range(0, Ears.Frame).Select(i => (short)(i % 2 == 0 ? level : -level)).ToArray();
Ears Hear(params (int Level, int Frames)[] parts) { var e = new Ears(); foreach (var (l, n) in parts) for (var i = 0; i < n; i++) e.Feed(Tone(l)); return e; }
Check(Hear((60, 200)) is { Now: Ears.State.Silent, Speech.Length: 0 }, "silence gives up");
Check(Hear((60, 20), (4000, 30)).Now == Ears.State.Talking, "speech starts");
var said = Hear((60, 20), (4000, 30), (60, 10), (4000, 10), (60, 30));
Check(said.Now == Ears.State.Done && said.Speech.Length / Ears.Frame is > 70 and < 90, "a short pause is not the end");
Check(Hear((60, 20), (4000, 1), (60, 5), (4000, 1), (60, 5)).Now == Ears.State.Waiting, "a click is not speech");
Check(Hear((4000, 1300)).Now == Ears.State.Done, "never listens forever");
var wav = Ears.Wav([1, -2]);
Check(wav.Length == 48 && BitConverter.ToInt32(wav, 4) == 40 && BitConverter.ToInt32(wav, 24) == 16000 && BitConverter.ToInt16(wav, 46) == -2, "wav");
Check(Whisper.Clean(" [BLANK_AUDIO]\n") == "" && Whisper.Clean("(musik) Buka  Edge.\n") == "Buka Edge." && Whisper.Clean("Thanks for watching!") == "", "only the words");
Check(Whisper.Goodbye(" Selesai. ") && !Whisper.Goodbye("selesaikan ini") && Whisper.Arguments("m", "w", "id-ID") is ["-m", "m", "-f", "w", "-l", "id", ..], "goodbye and arguments");

var ears = new Settings { Language = "id-ID", WhisperExe = Environment.ProcessPath, WhisperModel = "good" };
Check(Whisper.Hear(ears, new short[1600], default) == "Buka Notepad 👋", "whisper is run");
Throws(() => Whisper.Hear(ears with { WhisperModel = "bad" }, new short[1600], default), "whisper fails");

// Where the small window goes
(Box, Box, bool)[] screens = [(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true), (new(-1280, 0, 0, 1024), new(-1280, 0, 0, 984), false)];
Check(Box.Fit(null, 300, 200, screens) == new Box(1604, 12, 1904, 212), "starts top right");
Check(Box.Fit((-100, 50), 300, 200, screens) == new Box(-400, 50, -100, 250), "stays on the second screen");
Check(Box.Fit((5000, 5000), 300, 200, screens) == new Box(1620, 840, 1920, 1040), "comes back from a lost screen");
Check(Box.Fit((40, 5), 300, 200, screens).Left == 0, "never cut off at the left");

// The tool loop, against a small web server that plays the model
var me = Environment.ProcessPath!;
var port = 0;
HttpListener Serve()
{
    // Windows keeps some ports for itself, so a taken one is not a failure.
    for (var left = 20; ; left--)
    {
        port = Random.Shared.Next(20000, 48000);
        var l = new HttpListener(); l.Prefixes.Add($"http://localhost:{port}/");
        try { l.Start(); return l; } catch (HttpListenerException) when (left > 0) { }
    }
}
using var web = Serve();
var asked = new List<JsonObject>();
var judged = new List<string>();
// Plays the separate judge: these replies claim something.
Func<string, string> verdict = q => q.Contains("Reply: Sudah") ? "YES" : "NO";
Func<int, JsonObject, string> model = (_, _) => "";
new Thread(() =>
{
    try
    {
        while (web.GetContext() is { } x)
        {
            var body = (JsonObject)JsonNode.Parse(new StreamReader(x.Request.InputStream).ReadToEnd())!;
            string reply;
            if (body["tools"] is null)
            {
                var q = ((JsonArray)body["messages"]!).Single()!["content"]!.ToString();
                judged.Add(q); reply = Answer(verdict(q));
            }
            else { asked.Add(body); reply = model(asked.Count, body); }
            var bytes = System.Text.Encoding.UTF8.GetBytes(reply);
            x.Response.StatusCode = bytes.Length == 0 ? 500 : 200;
            x.Response.OutputStream.Write(bytes); x.Response.Close();
        }
    }
    catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
}) { IsBackground = true }.Start();
string Answer(string? t, string? tool = null, string a = "{}")
{
    var m = new JsonObject { ["role"] = "assistant", ["content"] = t };
    if (tool is not null) m["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "c1", ["type"] = "function", ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = a } });
    return new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = m }) }.ToJsonString();
}
(List<Event> Events, Event.Done End) Turn(IMind b, string q, System.Collections.Concurrent.BlockingCollection<Event> feed, Action? after = null)
{
    var l = new List<Event>();
    b.Ask(q); after?.Invoke();
    while (feed.TryTake(out var e, 15000)) { l.Add(e); if (e is Event.Done d) return (l, d); }
    return (l, new("nothing happened", true));
}
var feed = new System.Collections.Concurrent.BlockingCollection<Event>();
using (var brain = Mind.Make(new Settings { Api = $"http://localhost:{port}/", Model = "m", Language = "id-ID" }, me, "guide", "", feed.Add))
{
    JsonArray Said(int i) => (JsonArray)asked[i]["messages"]!;
    model = (n, _) => n switch { 1 => Answer("Sudah saya buka."), 2 => Answer("<think>oh</think>Saya cek dulu.", "apps"), _ => Answer("Ada Notepad.") };
    var (ev, end) = Turn(brain, "apa yang terbuka?", feed);
    Check(end is { Failed: false, Text: "Ada Notepad." } && ev[0] is Event.Say { Text: "Saya cek dulu." } && ev[1] is Event.Working { Tool: "apps" }, "a made-up answer is checked, then the tool is used: " + string.Join(" ", ev));
    Check(Said(1)[^1]!["content"]!.ToString().EndsWith(Mind.Nudge) && !Said(2).Any(x => x!["content"]!.ToString() is var t && (t.EndsWith(Mind.Nudge) || t == "Sudah saya buka.")), "the check leaves no trace");
    Check(Said(2)[^1]!["content"]!.ToString() == "Notepad (notepad)" && Said(2)[^1]!["tool_call_id"]!.ToString() == "c1", "the result goes back");
    Check(asked[0]["tools"] is JsonArray { Count: 2 } && Said(0)[0]!["content"]!.ToString().Contains("guide"), "no screenshot tool without vision");
    asked.Clear(); model = (_, _) => Answer("Halo juga!");
    Check(Turn(brain, "halo", feed) is ({ Count: 2 }, { Failed: false, Text: "Halo juga!" }) && asked.Count == 1 && judged[^1].Contains(Mind.ClaimAny), "small talk is judged and said once");
    asked.Clear(); model = (n, _) => n == 1 ? Answer(null, "act", "{oops") : Answer("Gagal.");
    Check(Turn(brain, "x", feed).End.Text == "Gagal." && Said(1)[^1]!["content"]!.ToString().StartsWith("ERROR: the arguments"), "bad arguments go back to the model");

    asked.Clear(); judged.Clear(); model = (_, _) => Answer("Sudah saya ketik.");
    var lie = Turn(brain, "ketik halo", feed);
    Check(lie is ({ Count: 1 }, { Failed: true }) && lie.End.Text.Contains("belum ada yang dikerjakan") && asked.Count == 3 && judged.Count == 3, "false claims end in an honest failure: " + lie.End);
    Check(Said(2).Count(x => x!["content"]!.ToString().Contains(Mind.Nudge)) == 1 && Said(2)[^1]!["content"]!.ToString() == "ketik halo" + Mind.Nudge && !Said(2).Any(x => x!["content"]!.ToString() == "Sudah saya ketik."), "the claim is dropped, the nudge is there once");
    asked.Clear(); model = (n, _) => n switch { 1 => Answer("Sudah saya ketik."), 2 => Answer(""), 3 => Answer(null, "act", """{"steps":[]}"""), _ => Answer("Sudah, beres.") };
    var late = Turn(brain, "ketik halo", feed);
    Check(late is ([Event.Working { Tool: "act" }, Event.Say, _], { Failed: false, Text: "Sudah, beres." }) && asked.Count == 4 && !Said(3).Any(x => x!["content"]!.ToString() is var t && (t.EndsWith(Mind.Nudge) || t == "Sudah saya ketik.")), "false claims, then a real call: " + late.End);
    asked.Clear(); judged.Clear(); model = (n, _) => n == 1 ? Answer(null, "look") : Answer("Sudah saya ketik.");
    var idle = Turn(brain, "ketik halo", feed);
    Check(idle is ([Event.Working { Tool: "look" }, _], { Failed: true }) && asked.Count == 4 && judged.TrueForAll(q => q.Contains(Mind.ClaimWork)), "looking is not enough to claim work: " + idle.End);
    asked.Clear(); model = (n, _) => n == 1 ? Answer(null, "act", "{oops") : Answer("Sudah saya ketik.");
    Check(Turn(brain, "ketik halo", feed).End.Failed, "a call that never ran proves nothing");
    Check(Mind.Claims("") && Mind.Claims("Maybe") && Mind.Claims("Yes, no") && Mind.Claims("nothing") && !Mind.Claims("No.") && !Mind.Claims("**NO**"), "an unclear verdict is a claim");
    asked.Clear(); model = (_, _) => "";
    Check(Turn(brain, "x", feed).End is { Failed: true } broken && broken.Text.Contains("500"), "a broken model is reported");
    asked.Clear(); model = (n, _) => n == 1 ? Answer(null, "act", """{"slow":true}""") : Answer("Lanjut.");
    var clock = System.Diagnostics.Stopwatch.StartNew();
    Check(Turn(brain, "lama", feed, () => { Thread.Sleep(700); brain.Interrupt(); }).End is { Failed: true, Text: "stopped" } && clock.Elapsed.TotalSeconds < 5, "interrupting stops the tool");
    asked.Clear(); model = (_, _) => Answer("Oke.");
    Check(Turn(brain, "lagi", feed).End.Text == "Oke." && Said(0)[^2]!["content"]!.ToString() == "(stopped)", "the conversation goes on after an interruption");
}
web.Stop();
using (var brain = new CliBrain("sonnet", me, Path.GetTempPath(), feed.Add, [me]))
{
    var (ev, end) = Turn(brain, "halo \"dunia\" 👋", feed);
    Check(end is { Failed: false, Text: "halo \"dunia\" 👋" } && ev[0] is Event.Say && ev[1] is Event.Working { Tool: "look" } && !brain.Busy, "command-line AI: one turn " + end);
    Check(Turn(brain, "wait", feed, () => { Thread.Sleep(300); brain.Interrupt(); }).End is { Failed: true }, "command-line AI: interrupt");
    Check(Turn(brain, "crash", feed).End is { Failed: true, Text: "oh no" }, "command-line AI: a crash is reported");
    Check(Turn(brain, "back", feed).End.Text == "back", "command-line AI: starts again");
}

using (var brain = new CodexBrain("gpt-a", me, "guide", Path.Combine(Path.GetTempPath(), "wingmate-test"), feed.Add, [me, "fake-codex", "in"]))
{
    var (ev, end) = Turn(brain, "halo \"dunia\" 👋", feed);
    Check(end is { Failed: false } && ev is [Event.Working { Tool: "look" }, Event.Say { Text: "1 gpt-a halo \"dunia\" 👋" }, _] && !brain.Busy, "Codex: one turn, locked down " + string.Join(" ", ev));
    brain.Use("gpt-b");
    Check(Turn(brain, "lagi", feed).Events[1] is Event.Say { Text: "2 gpt-b lagi" }, "Codex: another model, same conversation");
    Check(Turn(brain, "wait", feed, () => { Thread.Sleep(200); brain.Interrupt(); }).End is { Failed: true, Text: "stopped" }, "Codex: interrupt");
    Check(Turn(brain, "crash", feed).End is { Failed: true } c && c.Text.Contains("stopped") | c.Text.Contains("oh no"), "Codex: a crash is reported");
    Check(Turn(brain, "back", feed).Events[1] is Event.Say { Text: "1 gpt-b back" }, "Codex: starts again");
    Check(Turn(brain, "deaf", feed, () => { Thread.Sleep(200); brain.Interrupt(); }).End is { Failed: true, Text: "stopped" } && !brain.Busy, "Codex: ended when it does not listen");
}
// The end of a crashed program is noticed a moment after the turn failed; the next request must not be blamed for it.
void AfterCrash(IMind brain, string name)
{
    var lost = 0;
    for (var i = 0; i < 12; i++) { Turn(brain, "crash", feed); if (Turn(brain, "back", feed).End.Failed) lost++; }
    Check(lost == 0, $"{name}: asking right after a crash works every time, {lost} of 12 lost");
}
var play = Path.Combine(Path.GetTempPath(), $"wingmate-{Guid.NewGuid():N}");
string[] Fake(string kind, string mode) => [me, "fake-" + kind, mode];
using (var brain = new CodexBrain("", me, "guide", play, feed.Add, Fake("codex", "leaky"))) Check(Turn(brain, "x", feed).End is { Failed: true } e && e.Text.EndsWith("other tools: mail"), "Codex: refuses when other tools stay");
using (var brain = new CodexBrain("", me, "guide", play, feed.Add, Fake("codex", "old"))) Check(Turn(brain, "x", feed).End is { Failed: true } e && e.Text.Contains("Update Codex"), "Codex: too old");
using (var brain = new CodexBrain("gpt-a", me, "guide", play, feed.Add, Fake("codex", "in"))) AfterCrash(brain, "Codex");
using (var brain = new AcpBrain(Engine.Qwen, "m1", me, "guide", play, feed.Add, Fake("acp", "qwen"))) AfterCrash(brain, "Qwen");
foreach (var (engine, mode) in new[] { (Engine.Qwen, "qwen"), (Engine.Gemini, "gemini") })
    using (var brain = new AcpBrain(engine, "m1", me, "guide", play, feed.Add, Fake("acp", mode)))
    {
        var (ev, end) = Turn(brain, "halo \"dunia\" 👋", feed);
        Check(end is { Failed: false } && ev is [Event.Say { Text: "Saya cek." }, Event.Working { Tool: "look" }, Event.Say { Text: "1 m1 yes no no first halo \"dunia\" 👋" }, _], mode + ": one turn, only our tools " + string.Join(" ", ev));
        brain.Use("m2");
        Check(Turn(brain, "lagi", feed).Events[2] is Event.Say { Text: "2 m2 yes no no lagi" }, mode + ": another model, same conversation");
        Check(Turn(brain, "wait", feed, () => { Thread.Sleep(200); brain.Interrupt(); }).End is { Failed: true, Text: "stopped" }, mode + ": interrupt");
        Check(Turn(brain, "crash", feed).End is { Failed: true }, mode + ": a crash is reported");
        Check(Turn(brain, "back", feed).Events[2] is Event.Say { Text: "1 m2 yes no no first back" }, mode + ": starts again");
    }

// Which AI answers
Check(Pick.Parse("claude/opus") == new Pick(Engine.Claude, "opus") && Pick.Parse("codex/") == new Pick(Engine.Codex) && Pick.Parse("lmstudio/qwen/qwen3-30b") is { Model: "qwen/qwen3-30b", Id: "lmstudio/qwen/qwen3-30b" }, "picks");
Check(Pick.Engines.All(e => Pick.Parse(new Pick(e, "m").Id) == new Pick(e, "m")) && new Pick(Engine.LlamaCpp, "x").Id == "llamacpp/x", "every engine reads its own name");
foreach (var bad in new[] { null, "", "sonnet", "else/x", "Claude/x", "0/x" }) Check(Pick.Parse(bad) is null, "no pick: " + bad);
Check(Pick.ChatModels("""{"data":[{"id":"qwen3:30b"},{"id":"nomic-embed-text"},{"id":"gemma3"}]}""") is ["gemma3", "qwen3:30b"] && Pick.ChatModels("404 page not found") is null && Pick.ChatModels("""{"ok":true}""") is null, "model lists");
Check(new[] { "claude-code", "claude-ai", "codex-mcp-client", "lmstudio", "LM_Studio", "my-bot", "", "a\nb" }.Select(EngineNames.OfClient).SequenceEqual(["Claude", "Claude", "Codex", "LM Studio", "LM Studio", "my-bot", "AI", "ab"]), "names of clients");
Check(new Settings().Pick(true, true) == new Pick(Engine.Claude, "sonnet") && new Settings().Pick(false, true) == new Pick(Engine.Codex) && new Settings { Brain = "nonsense" }.Pick(true, false).Engine == Engine.Claude, "the usual AI");
var own = new Settings { Api = "https://far/v1", Model = "big", KeyFile = "secret", Vision = true, Brain = "ollama/qwen3:30b" };
Check(own.Pick(true, true).Engine == Engine.Ollama && Mind.Local(own, own.Pick(true, true)) is { Api: "http://127.0.0.1:11434/v1", Model: "qwen3:30b", KeyFile: null, Vision: false }, "the key stays out of local programs");
Check((own with { Brain = null }).Pick(true, true) == new Pick(Engine.Own, "big") && (own with { Brain = "own/x" }).Pick(true, true) == new Pick(Engine.Own, "big"), "the user's own model");
Directory.CreateDirectory(play);
try
{
    var cfg = Path.Combine(play, "config.json");
    File.WriteAllText(cfg, """{"api":"https://far/v1","model":"big","apiKeyFile":"k","allowApps":["code"]}""");
    Settings.Load(cfg).With(new Pick(Engine.Codex, "gpt-6")).Speaking("id-ID");
    var kept = Obj(File.ReadAllText(cfg));
    Check(Settings.Load(cfg) is { Brain: "codex/gpt-6", Api: "https://far/v1", Model: "big", Language: "id-ID" } && kept["allowApps"] is JsonArray { Count: 1 } && kept.Str("apiKeyFile") == "k", "a choice changes one line only");
    Settings.Load(cfg).With(new Pick(Engine.Own)); Check(!Obj(File.ReadAllText(cfg)).ContainsKey("brain"), "own removes the choice");
    var set = Settings.Load(cfg); File.WriteAllText(cfg, "{oops"); set.With(new Pick(Engine.Codex)); Check(File.ReadAllText(cfg) == "{oops", "a broken file is not overwritten");

    // Programs from npm, by what their package.json says
    string npm = Path.Combine(play, "roaming", "npm"), local = Path.Combine(play, "local"), files = Path.Combine(play, "node");
    void Put(string f, string t = "") { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, t); }
    string[]? Where(string n, string pack) => Cli.Find(n, pack, play, Path.Combine(play, "roaming"), local, files);
    Put(Path.Combine(npm, "gemini.cmd")); Put(Path.Combine(npm, "node_modules", "@google", "gemini-cli", "package.json"), """{"bin":{"gemini":"bundle/gemini.js"}}""");
    Check(Where("gemini", "@google/gemini-cli") is null, "a package without its file is no program");
    Put(Path.Combine(npm, "node_modules", "@google", "gemini-cli", "bundle", "gemini.js"));
    Check(Where("gemini", "@google/gemini-cli") is null, "no Node, no program");
    Put(Path.Combine(files, "node.exe"));
    Check(Where("gemini", "@google/gemini-cli") is [var n1, var j1] && n1 == Path.Combine(files, "node.exe") && j1.EndsWith("gemini.js"), "node and the script instead of the .cmd");
    Put(Path.Combine(npm, "node_modules", "@google", "gemini-cli", "package.json"), """{"bin":"../../../../../node/node.exe"}"""); Check(Where("gemini", "@google/gemini-cli") is null, "nothing outside the package");
    Put(Path.Combine(npm, "codex.cmd")); Put(Path.Combine(npm, "node_modules", "@openai", "codex", "package.json"), """{"bin":{"codex":"bin/codex.js"}}"""); Put(Path.Combine(npm, "node_modules", "@openai", "codex", "bin", "codex.js"));
    Check(Where("codex", "@openai/codex") is [_, var j2] && j2.EndsWith("codex.js"), "Codex from npm");
    Put(Path.Combine(npm, "node_modules", "@openai", "codex", "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe"));
    Check(Where("codex", "@openai/codex") is [var v1] && v1.EndsWith("codex.exe"), "the program inside Codex's package");
    Put(Path.Combine(local, "Programs", "OpenAI", "Codex", "bin", "codex.exe"));
    Check(Where("codex", null!) is [var v2] && v2.Contains("Programs"), "Codex from its own installer");
    Put(Path.Combine(local, "qwen-code", "qwen-code", "node", "node.exe")); Put(Path.Combine(local, "qwen-code", "qwen-code", "lib", "cli.js"));
    Check(Where("qwen", "@qwen-code/qwen-code") is [_, var j3] && j3.EndsWith("cli.js"), "Qwen Code from its own installer");

    // What is there
    using var list = new HttpListener(); var door = Random.Shared.Next(20000, 60000);
    list.Prefixes.Add($"http://127.0.0.1:{door}/"); list.Start();
    var seen = "";
    _ = Task.Run(() => { var x = list.GetContext(); seen = x.Request.Url!.AbsolutePath; x.Response.OutputStream.Write("""{"data":[{"id":"qwen3:30b"}]}"""u8); x.Response.Close(); });
    var look = Finder.Look(play, e => e switch { Engine.Claude => [me], Engine.Codex => Fake("codex", "in"), Engine.Qwen => Fake("acp", "qwen"), Engine.Gemini => Fake("acp", "out"), _ => null },
        e => e.Address() is null ? null : $"http://127.0.0.1:{(e == Engine.Ollama ? door : 1)}/v1");
    Check(string.Join(" ", look.Choices.Select(c => c.Pick.Id)) == "claude/haiku claude/sonnet claude/opus codex/gpt-a codex/gpt-b qwen/m1 qwen/m2 ollama/qwen3:30b" && seen == "/v1/models", "every AI is found: " + string.Join(" ", look.Choices.Select(c => c.Pick.Id)));
    Check(look.Choices[3].Title == "GPT A" && look.Note.StartsWith("Gemini is installed but not ready"), "titles and notes: " + look.Note);
    Check(Finder.Look(play, e => e == Engine.Codex ? Fake("codex", "out") : null, _ => null) is ({ Count: 0 }, "Codex is installed but not signed in."), "signed out");

    // What was done, and who has Wingmate open
    var log = new ActivityLog(Path.Combine(play, "in", "activity.log"));
    Check(log.Last(5).Count == 0, "no log yet"); log.Clear(); log.Trim(3);
    Parallel.For(0, 40, i => log.Add("Codex", "Notepad", $"typed {i} characters", true));
    Check(log.Last(100) is { Count: 40 } rows && rows.TrueForAll(a => a is { Who: "Codex", App: "Notepad", Ok: true } && a.What.StartsWith("Typed ")) && Math.Abs((DateTime.Now - rows[0].Time).TotalMinutes) < 1, "lines do not mix");
    log.Trim(10); var mark = log.Mark; log.Add("AI", "", "Stopped: x", false);
    Check(log.Last(100).Count == 11 && log.Last(1)[0] is { Ok: false, What: "Stopped: x" } && log.Mark != mark, "only the newest stay"); log.Clear(); Check(log.Last(5).Count == 0, "cleared");
    using (Links server = new(Path.Combine(play, "links")), app = new(Path.Combine(play, "links")))
    {
        Check(app.Now().Count == 0, "nobody yet");
        server.Join("codex-mcp-client"); Check(app.Now().SetEquals(["Codex"]) && app.Now().Count == 1, "connected");
        Put(Path.Combine(play, "links", "Claude.1")); Check(app.Now().SetEquals(["Codex"]) && !File.Exists(Path.Combine(play, "links", "Claude.1")), "a left file means nothing");
        server.Dispose(); Check(app.Now().Count == 0, "gone again");
    }
    var shelf = new RoutineStore(Path.Combine(play, "routines")); Check(shelf.All().Count == 0, "no routines");
    shelf.Save(new Routine("weekly-report", "x", "Notepad", Arr("""[{"do":"wait"}]""")), false); Put(Path.Combine(play, "routines", "bad.json"), "{");
    Check(shelf.All() is [{ Title: "Weekly report" }], "routines with buttons");
}
finally { Directory.Delete(play, true); }
Check(Stops.At(-5, 300) == Look.Day && Stops.At(99, 300) == Look.Day && Stops.At(150, 300) == Look.Auto && Stops.At(999, 300) == Look.Night, "slider stops");
Check(Enum.GetValues<Look>().All(l => Stops.At(Stops.Middle(l, 376), 376) == l) && Stops.Knob(-50, 300) == 0 && Stops.Knob(150, 300) == 100 && Stops.Knob(900, 300) == 200, "the knob snaps and stays inside");

// The main switch. A second PowerLock on the same folder sees what another process would see.
var room = Path.Combine(Path.GetTempPath(), $"wingmate-power-{Guid.NewGuid():N}");
using (PowerLock app = new(room), agent = new(room))
{
    Check(!agent.On && agent.Round == "", "off before the first start");
    Check(app.Set(true) && app.On && agent.On, "Start is seen by others");
    var round = agent.Round;
    Check(round != "" && app.Set(true) && agent.Round == round, "being on already is not a new start");
    Check(!agent.Set(true) && agent.On, "only one can hold it");
    Check(app.Set(false) && !app.On && !agent.On && File.Exists(Path.Combine(room, "on.lock")), "off again, a left file means nothing");
    Check(app.Set(true) && agent.On && agent.Round != round, "a new start has a new id");
    app.Dispose();
    using var stop = new CancellationTokenSource();
    var peeking = Task.Run(() => { var seen = false; while (!stop.IsCancellationRequested) seen |= agent.On; return seen; });
    var all = true;
    for (var i = 0; i < 200; i++) all &= app.Set(true) && app.Set(false);
    stop.Cancel();
    Check(all && !agent.On && peeking.Wait(5000), "checking does not get in the way of switching");
}
Directory.Delete(room, true);
{
    var power = false; var works = true;
    var s = new Session(on => { if (on && !works) return false; power = on; return true; });
    Check(!s.On && !s.Live && !s.Mic && !power, "a session starts off, with the microphone off");
    Check(s.Start() && power && !s.Live && s.Finish() && s.On, "Start without the microphone stays on and does not listen");
    s.Mic = true; Check(s.Live, "the microphone can be switched on later");
    s.Deafen(); Check(s is { On: true, Mic: false, Live: false } && power, "a failure switches off only the microphone");
    Check(s.Single() && !s.Once && s.Finish() && power, "a typed request while on changes nothing");
    s.Mic = true; s.Stop(); Check(!s.On && !power && s.Mic, "Stop keeps the microphone choice");
    Check(s.Single() && power && s is { Once: true, Live: false } && !s.Finish() && !power && !s.On, "one request while off, then off again");
    s.Single(); s.Deafen(); Check(!power && s.Mic, "a failed single request switches off");
    works = false; Check(!s.Start() && !s.On && !s.Single() && !s.On, "not on when the lock cannot be taken");
}

Console.WriteLine($"{count - failed} of {count} checks passed");
return failed == 0 ? 0 : 1;
