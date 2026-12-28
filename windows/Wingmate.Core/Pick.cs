using System.Text.Json.Nodes;

namespace Wingmate.Core;

public enum Engine { Claude, Codex, Qwen, Gemini, Ollama, LmStudio, Jan, LlamaCpp, Own }

/// <summary>Which AI answers, written as "claude/sonnet", "codex/gpt-6" or "ollama/qwen3:30b".</summary>
public sealed record Pick(Engine Engine, string Model = "")
{
    public static readonly Engine[] Engines = Enum.GetValues<Engine>();
    public string Id => Engine.ToString().ToLowerInvariant() + "/" + Model;
    /// <summary>Model names may contain a slash themselves, such as "qwen/qwen3-30b".</summary>
    public static Pick? Parse(string? id)
    {
        if (id?.Split('/', 2) is not [var e, var model]) return null;
        foreach (var x in Engines) if (x.ToString().ToLowerInvariant() == e) return new Pick(x, model);
        return null;
    }

    /// <summary>The names in an OpenAI-style model list, without the ones that cannot chat. Null when it is something else.</summary>
    public static List<string>? ChatModels(string json)
    {
        if (Mind.Parse(json)?["data"] is not JsonArray l) return null;
        string[] other = ["embed", "bge-", "rerank", "whisper", "tts"];
        return l.OfType<JsonObject>().Select(x => x.Str("id")).OfType<string>().Where(n => !other.Any(o => n.Contains(o, StringComparison.OrdinalIgnoreCase))).Order(StringComparer.Ordinal).ToList();
    }
}

public static class EngineNames
{
    public static string Title(this Engine e) => e switch
    {
        Engine.Claude => "Claude Code", Engine.Qwen => "Qwen Code", Engine.LmStudio => "LM Studio", Engine.LlamaCpp => "llama.cpp", Engine.Own => "Your own model", _ => e.ToString(),
    };
    /// <summary>The name in the list of AI apps.</summary>
    public static string Agent(this Engine e) => e switch { Engine.Claude => "Claude", Engine.Qwen => "Qwen", _ => e.Title() };
    /// <summary>Where a program for local models listens, unless the user changed it.</summary>
    public static string? Address(this Engine e) => e switch
    {
        Engine.Ollama => "http://127.0.0.1:11434/v1", Engine.LmStudio => "http://127.0.0.1:1234/v1",
        Engine.Jan => "http://127.0.0.1:1337/v1", Engine.LlamaCpp => "http://127.0.0.1:8080/v1", _ => null,
    };

    static readonly string[] known = ["Claude", "Codex", "Hermes", "Qwen", "Gemini", "Cursor", "LM Studio", "Goose", "Copilot", "OpenCode", "Ollama", "Jan"];
    /// <summary>The name shown for the client that connected, which calls itself things like "codex-mcp-client".</summary>
    public static string OfClient(string? client)
    {
        var c = (client ?? "").Replace('-', ' ').Replace('_', ' ');
        if (known.FirstOrDefault(k => c.Contains(k, StringComparison.OrdinalIgnoreCase) || c.Contains(k.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) is { } k) return k;
        var t = string.Concat((client ?? "").Where(x => !char.IsControl(x))).Trim();
        return t == "" ? "AI" : t.Length > 20 ? t[..20] : t;
    }
}
