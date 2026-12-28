using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Wingmate.Core;

/// <summary>Forgiving readers for values a model wrote.</summary>
public static class Json
{
    public static string? Str(this JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    public static double? Num(this JsonObject o, string k)
    {
        if (o[k] is not JsonValue v) return null;
        if (v.TryGetValue(out double d)) return d;
        if (v.TryGetValue(out int i)) return i;
        return v.TryGetValue(out long l) ? l : null;
    }
    public static int? Int(this JsonObject o, string k) => o.Num(k) is { } d && Math.Abs(d) <= int.MaxValue ? (int)d : null;
    public static bool Flag(this JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out bool b) && b;
    public static List<JsonObject> Steps(this JsonNode? n)
    {
        if (n is not JsonArray a || a.Any(x => x is not JsonObject)) throw new WingError("steps must be a list");
        return a.Select(x => (JsonObject)x!).ToList();
    }
}

/// <summary>Rules that run on this computer the moment something appears, without waiting for a model.</summary>
public sealed class Watch
{
    public sealed class Rule(string when, List<JsonObject> steps, int times)
    {
        public string When { get; } = when;
        public List<JsonObject> Steps { get; } = steps;
        public int Left { get; internal set; } = times;
    }
    public List<Rule> Rules { get; } = [];
    public string? Until { get; }
    public double Seconds { get; }
    HashSet<string> known = [];

    public Watch(JsonObject step)
    {
        if (step["rules"] is not JsonArray { Count: >= 1 and <= 8 } rules) throw new WingError("watch needs 1 to 8 rules");
        foreach (var r in rules)
        {
            var o = r as JsonObject ?? throw new WingError("each rule needs when and steps");
            if (string.IsNullOrWhiteSpace(o.Str("when"))) throw new WingError("each rule needs when");
            var steps = o["steps"].Steps();
            if (steps.Count is < 1 or > 10) throw new WingError("each rule needs 1 to 10 steps");
            if (steps.Any(s => s.Str("do") == "watch")) throw new WingError("a watch cannot contain another watch");
            Rules.Add(new Rule(o.Str("when")!, steps, Math.Clamp(o.Int("times") ?? 1, 1, 1000)));
        }
        Until = step.Str("until") is { Length: > 0 } u ? u : null;
        Seconds = Math.Clamp(step.Num("seconds") ?? 60, 0, 120);
    }

    /// <summary>Looks past the leading [id], which says nothing about the content.</summary>
    public static bool Has(string line, string text) => line[(line.IndexOf(']') + 1)..].Contains(text, StringComparison.OrdinalIgnoreCase);
    public void Begin(IEnumerable<Line> lines) => known = lines.Select(l => l.Text).ToHashSet();

    /// <summary>Done, or a rule to run now, or neither. `complete` is false for a read that was cut short, where a missing line proves nothing.</summary>
    public (bool Done, Rule? Run) Next(IReadOnlyList<Line> lines, bool complete = true)
    {
        if (Until is not null && lines.Any(l => Has(l.Text, Until))) return (true, null);
        if (Until is null && Rules.All(r => r.Left == 0)) return (true, null);
        // A line that went away counts as new when it comes back.
        if (complete) known.IntersectWith(lines.Select(l => l.Text));
        foreach (var l in lines)
        {
            if (!known.Add(l.Text)) continue;
            if (Rules.Find(r => r.Left > 0 && Has(l.Text, r.When)) is { } hit) { hit.Left--; return (false, hit); }
        }
        return (false, null);
    }
}

/// <summary>Saved steps that can be replayed without a model. {{name}} marks a value filled in at run time.</summary>
public sealed partial class Routine
{
    static readonly string[] Fragile = ["id", "x", "y", "to_x", "to_y", "points"];
    public string Name { get; }
    public string About { get; }
    public string? App { get; }
    public JsonArray Steps { get; }
    /// <summary>"weekly-report" as "Weekly report".</summary>
    public string Title { get { var t = Name.Replace('-', ' '); return char.ToUpperInvariant(t[0]) + t[1..]; } }

    [GeneratedRegex(@"\{\{([a-zA-Z0-9_]+)\}\}")] private static partial Regex Slot();
    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]{0,39}\z")] private static partial Regex ValidName();

    public Routine(string name, string about, string? app, JsonArray steps)
    {
        CheckName(name);
        if (steps.Count is < 1 or > 40) throw new WingError("give 1 to 40 steps");
        CheckSteps(steps.Steps());
        (Name, About, App, Steps) = (name, about, app, steps);
    }
    public static void CheckName(string name)
    {
        // CON, NUL and the like are devices on Windows, whatever their extension.
        if (!ValidName().IsMatch(name) || Regex.IsMatch(name, @"\A(con|prn|aux|nul|com\d|lpt\d)\z"))
            throw new WingError("routine names use a-z, 0-9 and dashes, up to 40 characters");
    }
    static void CheckSteps(List<JsonObject> steps)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            if (Fragile.Any(steps[i].ContainsKey))
                throw new WingError($"step {i + 1} uses an id or coordinates, which will not be valid later; use target with the element's label");
            if (steps[i].Str("do") == "watch") foreach (var r in new Watch(steps[i]).Rules) CheckSteps(r.Steps);
        }
    }

    static JsonNode? Map(JsonNode? n, Func<string, string> f) => n switch
    {
        JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, Map(p.Value, f)))),
        JsonArray a => new JsonArray(a.Select(x => Map(x, f)).ToArray()),
        JsonValue v when v.TryGetValue(out string? s) => JsonValue.Create(f(s!)),
        _ => n?.DeepClone(),
    };
    public List<string> Params
    {
        get
        {
            var output = new List<string>();
            string Note(string s) { foreach (Match m in Slot().Matches(s)) if (!output.Contains(m.Groups[1].Value)) output.Add(m.Groups[1].Value); return s; }
            if (App is not null) Note(App);
            Map(Steps, Note);
            return output;
        }
    }
    /// <summary>One pass, so a value that itself contains {{x}} stays plain text.</summary>
    public (string? App, List<JsonObject> Steps) Filled(IReadOnlyDictionary<string, string> values)
    {
        var need = Params;
        var missing = need.Where(p => !values.ContainsKey(p)).ToList();
        var extra = values.Keys.Where(k => !need.Contains(k)).Order().ToList();
        if (missing.Count > 0) throw new WingError("missing values: " + string.Join(", ", missing));
        if (extra.Count > 0) throw new WingError("unknown values: " + string.Join(", ", extra));
        string Fill(string s) => Slot().Replace(s, m => values[m.Groups[1].Value]);
        return (App is null ? null : Fill(App), Map(Steps, Fill).Steps());
    }
}

public sealed class RoutineStore(string dir)
{
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public string PathOf(string name) { Routine.CheckName(name); return Path.Combine(dir, name + ".json"); }

    public void Save(Routine r, bool replace)
    {
        var path = PathOf(r.Name);
        if (!replace && File.Exists(path)) throw new WingError($"{r.Name} already exists; pass replace to overwrite it");
        var d = new JsonObject { ["about"] = r.About, ["steps"] = r.Steps.DeepClone() };
        if (r.App is not null) d["app"] = r.App;
        Directory.CreateDirectory(dir);
        File.WriteAllText(path + ".tmp", d.ToJsonString(Pretty));
        File.Move(path + ".tmp", path, true);
    }
    public Routine Load(string name)
    {
        var path = PathOf(name);
        if (!File.Exists(path)) throw new WingError($"no routine named {name}");
        JsonNode? n;
        try { n = JsonNode.Parse(File.ReadAllText(path)); } catch (JsonException) { n = null; }
        if (n is not JsonObject d || d["steps"] is not JsonArray s) throw new WingError($"{name}.json is not a routine");
        return new Routine(name, d.Str("about") ?? "", d.Str("app"), s);
    }
    /// <summary>Every routine that can be read, for a list with buttons.</summary>
    public List<Routine> All()
    {
        var output = new List<Routine>();
        if (!Directory.Exists(dir)) return output;
        foreach (var f in Directory.GetFiles(dir, "*.json").Order())
            try { output.Add(Load(Path.GetFileNameWithoutExtension(f))); } catch (Exception e) when (e is WingError or IOException or UnauthorizedAccessException) { }
        return output;
    }
    public string List()
    {
        var names = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order().ToList() : [];
        return names.Count == 0 ? "no routines saved" : string.Join("\n", names.Select(n =>
        {
            try
            {
                var r = Load(n);
                return n + (r.Params.Count == 0 ? "" : $" ({string.Join(", ", r.Params)})") + (r.About == "" ? "" : ": " + r.About);
            }
            catch (WingError e) { return $"{n}: unreadable, {e.Message}"; }
        }));
    }
}
