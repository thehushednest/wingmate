using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Wingmate.Core;

/// <summary>The part of config.json that the voice window and `ask` use. Policy reads the safety part.</summary>
public sealed record Settings
{
    /// The AI that was chosen in the window, such as "codex/gpt-6". Without it, the lines below decide.
    public string? Brain { get; init; }
    public string? Model { get; init; }
    /// With an address, any model behind an OpenAI-style API answers instead of the command-line AI.
    public string? Api { get; init; }
    public string? KeyFile { get; init; }
    public bool Vision { get; init; }
    /// In characters.
    public int Context { get; init; } = 40000;
    public string Language { get; init; } = CultureInfo.CurrentUICulture.Name is { Length: > 0 } n ? n : "en-US";
    public bool Speak { get; init; } = true;
    public string? WhisperExe { get; init; }
    public string? WhisperModel { get; init; }
    /// Where changes from the window are kept.
    public string? File { get; init; }

    public bool Indonesian => Language.StartsWith("id", StringComparison.OrdinalIgnoreCase);
    public string Say(string id, string en) => Indonesian ? id : en;

    public static Settings Load(string path)
    {
        JsonObject d;
        try { d = System.IO.File.Exists(path) ? JsonNode.Parse(System.IO.File.ReadAllText(path)) as JsonObject ?? [] : []; }
        catch (JsonException e) { throw new WingError("config.json is not valid JSON: " + e.Message); }
        var s = new Settings();
        var w = d["whisper"] as JsonObject;
        return s with
        {
            File = path, Brain = d.Str("brain"), Model = d.Str("model"), Api = d.Str("api"), KeyFile = d.Str("apiKeyFile") is { } k ? Expand(k) : null, Vision = d.Flag("vision"),
            Context = Math.Clamp(d.Int("context") ?? s.Context, 6000, 2_000_000), Language = d.Str("language") is { Length: > 0 } l ? l : s.Language,
            Speak = d["speak"] is null || d.Flag("speak"),
            WhisperExe = w?.Str("exe") is { } e2 ? Expand(e2) : null, WhisperModel = w?.Str("model") is { } m ? Expand(m) : null,
        };
    }
    /// <summary>Which AI answers. A name that makes no sense counts as no choice.</summary>
    public Pick Pick(bool claude, bool codex)
    {
        if (Core.Pick.Parse(Brain) is { Engine: not Engine.Own } p) return p;
        if (Api is not null) return new(Engine.Own, Model ?? "");
        return !claude && codex ? new(Engine.Codex) : new(Engine.Claude, Model ?? "sonnet");
    }
    public Pick Pick() => Pick(Cli.Claude() is not null, Cli.Codex() is not null);
    public Settings With(Pick p) { var b = p.Engine == Engine.Own ? null : p.Id; Save("brain", b); return this with { Brain = b }; }
    public Settings Speaking(string language) { Save("language", language); return this with { Language = language }; }
    public Settings Aloud(bool on) { Save("speak", on); return this with { Speak = on }; }
    /// Changes one line and leaves the rest of the file as it is.
    void Save(string key, JsonNode? value)
    {
        if (File is null) return;
        try
        {
            JsonObject d = [];
            if (System.IO.File.Exists(File))
            {
                // A file that cannot be read is the user's to repair, not ours to overwrite.
                if (Mind.Parse(System.IO.File.ReadAllText(File)) is not { } old) return;
                d = old;
            }
            if (value is null) d.Remove(key); else d[key] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllText(File + ".tmp", d.ToJsonString(new() { WriteIndented = true, Encoder = Mind.Plain.Encoder }));
            System.IO.File.Move(File + ".tmp", File, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    public static string Expand(string path)
    {
        var p = Environment.ExpandEnvironmentVariables(path);
        return p == "~" || p.StartsWith("~/", StringComparison.Ordinal) || p.StartsWith("~\\", StringComparison.Ordinal)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + p[1..] : p;
    }

    /// <summary>Why speech input cannot work, or null when it can.</summary>
    public string? Deaf()
    {
        if (WhisperExe is null || WhisperModel is null)
            return "To talk, install whisper.cpp and fill in \"whisper\" in config.json (see the README). Until then, just type.";
        foreach (var f in new[] { WhisperExe, WhisperModel })
            if (!System.IO.File.Exists(f)) return $"Whisper file not found: {f}. Type for now.";
        return null;
    }
}
