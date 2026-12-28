using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Wingmate.Core;

/// <summary>Small helpers for talking to any model behind an OpenAI-style chat API.</summary>
public static partial class Chat
{
    [GeneratedRegex("<think>.*?</think>", RegexOptions.Singleline)] private static partial Regex Thought();
    /// <summary>Reasoning models may put their thoughts in the answer; those should not be read out loud.</summary>
    public static string Spoken(string s)
    {
        var t = Thought().Replace(s, "");
        if (t.IndexOf("</think>", StringComparison.Ordinal) is >= 0 and var end) t = t[(end + 8)..];
        if (t.IndexOf("<think>", StringComparison.Ordinal) is >= 0 and var start) t = t[..start];
        return t.Trim();
    }

    /// A picture is not text: its size in characters says nothing about how much room it takes.
    const int Picture = 4000;
    static int Size(JsonNode? n) => n switch
    {
        JsonObject o => o.Sum(p => p.Key.Length + 4 + Size(p.Value)) + 2,
        JsonArray a => a.Sum(Size) + a.Count + 1,
        JsonValue v when v.TryGetValue(out string? s) => s!.StartsWith("data:image/", StringComparison.Ordinal) ? Picture : s.Length + 2,
        _ => 5,
    };

    /// <summary>Keeps the system message and the latest turns. It only cuts before a user message, because a tool result
    /// without the call it belongs to is an error. Older tool results shrink first: they are large and outdated.</summary>
    public static JsonArray Trimmed(IEnumerable<JsonObject> all, int budget)
    {
        var m = all.Select(x => (JsonObject)x.DeepClone()).ToList();
        int Total() => m.Sum(Size);
        if (Total() > budget)
        {
            foreach (var t in m.Where(x => x.Str("role") == "tool").SkipLast(2))
                if (t.Str("content") is { Length: > 300 } c) t["content"] = Cut(c, 200) + " … (older result shortened)";
            while (Total() > budget)
            {
                // Pictures belong to the request before them.
                var users = Enumerable.Range(0, m.Count).Where(i => m[i].Str("role") == "user" && m[i].Str("content") is not null).Take(2).ToList();
                if (users.Count < 2) break;
                m.RemoveRange(users[0], users[1] - users[0]);
            }
        }
        return new JsonArray(m.ToArray<JsonNode>());
    }
    /// <summary>The start of a text, never half an emoji.</summary>
    public static string Cut(string s, int max) => s.Length <= max ? s : s[..(max > 0 && char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];

    /// <summary>Models write arguments as text, and small ones sometimes send an object or nothing.</summary>
    public static JsonObject Arguments(JsonNode? v)
    {
        if (v is JsonObject o) return (JsonObject)o.DeepClone();
        if (v is not JsonValue j || !j.TryGetValue(out string? s) || string.IsNullOrWhiteSpace(s)) return [];
        // Reading Count makes repeated names show up here instead of later.
        static JsonNode? Parse(string t) { try { var n = JsonNode.Parse(t); if (n is JsonObject x) _ = x.Count; return n; } catch (Exception e) when (e is JsonException or ArgumentException) { return null; } }
        var d = Parse(s) as JsonObject ?? throw new WingError("the arguments are not valid JSON");
        // A list sent as text is a common slip of small models.
        foreach (var k in d.Select(p => p.Key).ToList())
            if (d.Str(k) is { } t && t.StartsWith('[') && Parse(t) is JsonArray l) d[k] = l;
        return d;
    }
}
