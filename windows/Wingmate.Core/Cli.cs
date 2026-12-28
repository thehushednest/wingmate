using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Wingmate.Core;

/// <summary>Where the command-line AIs live, as a program and the arguments that come before ours.</summary>
public static class Cli
{
    static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
    /// Where the installers of these programs put them, then the PATH. An app started from the Start menu may have an older PATH.
    static List<string> Places(string home, string roaming, string local, string? path) =>
    [
        Path.Combine(home, ".local", "bin"), Path.Combine(roaming, "npm"), Path.Combine(local, "Programs", "OpenAI", "Codex", "bin"), Path.Combine(home, ".bun", "bin"),
        .. (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
    ];
    public static string[]? Find(string name, string? package = null) => Find(name, package, Folder(Environment.SpecialFolder.UserProfile), Folder(Environment.SpecialFolder.ApplicationData),
        Folder(Environment.SpecialFolder.LocalApplicationData), Environment.GetEnvironmentVariable("PATH"));
    /// <summary>A .cmd file from npm would mangle quotes, so what it starts is used directly.</summary>
    public static string[]? Find(string name, string? package, string home, string roaming, string local, string? path)
    {
        var dirs = Places(home, roaming, local, path);
        string? Node(string near) => dirs.Prepend(near).Select(d => Path.Combine(d, "node.exe")).FirstOrDefault(File.Exists);
        foreach (var d in dirs)
        {
            if (Path.Combine(d, name + ".exe") is var exe && File.Exists(exe)) return [exe];
            if (package is null || !File.Exists(Path.Combine(d, name + ".cmd"))) continue;
            var pack = Path.Combine([d, "node_modules", .. package.Split('/')]);
            if (name == "codex" && Vendored(d, pack) is { } own) return [own];
            if (Script(pack, name) is not { } js) continue;
            if (js.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return [js];
            if (Node(d) is { } node) return [node, js];
        }
        // Qwen Code's own installer brings Node along.
        var kit = Path.Combine(local, "qwen-code", "qwen-code");
        if (name == "qwen" && Path.Combine(kit, "node", "node.exe") is var n && File.Exists(n))
            foreach (var js in new[] { "cli-entry.js", "cli.js" })
                if (Path.Combine(kit, "lib", js) is var f && File.Exists(f)) return [n, f];
        return null;
    }
    /// What package.json says the command starts.
    static string? Script(string pack, string name)
    {
        try
        {
            var bin = Mind.Parse(File.ReadAllText(Path.Combine(pack, "package.json")))?["bin"];
            var to = (bin as JsonObject)?.Str(name) ?? (bin is JsonValue v && v.TryGetValue(out string? s) ? s : null);
            if (to is null) return null;
            var f = Path.GetFullPath(Path.Combine(pack, to));
            return f.StartsWith(Path.GetFullPath(pack) + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(f) ? f : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    /// Codex from npm is a small script around this program.
    static string? Vendored(string dir, string pack)
    {
        foreach (var (cpu, triple) in new[] { ("x64", "x86_64-pc-windows-msvc"), ("arm64", "aarch64-pc-windows-msvc") })
            foreach (var root in new[] { Path.Combine(pack, "node_modules", "@openai", "codex-win32-" + cpu), Path.Combine(dir, "node_modules", "@openai", "codex-win32-" + cpu) })
                if (Path.Combine(root, "vendor", triple, "bin", "codex.exe") is var f && File.Exists(f)) return f;
        return null;
    }

    public static string[]? Claude() => CliBrain.Find(Folder(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("PATH")) ?? Find("claude", "@anthropic-ai/claude-code");
    public static string[]? Codex() => Find("codex", "@openai/codex");
    public static string[]? Qwen() => Find("qwen", "@qwen-code/qwen-code");
    public static string[]? Gemini() => Find("gemini", "@google/gemini-cli");
    /// <summary>The program behind an engine, or null when it is not installed or needs none.</summary>
    public static string[]? Of(Engine e) => e switch { Engine.Claude => Claude(), Engine.Codex => Codex(), Engine.Qwen => Qwen(), Engine.Gemini => Gemini(), _ => null };
    public static bool Has(string name) => Find(name, null) is not null || Places(Folder(Environment.SpecialFolder.UserProfile), Folder(Environment.SpecialFolder.ApplicationData),
        Folder(Environment.SpecialFolder.LocalApplicationData), Environment.GetEnvironmentVariable("PATH")).Any(d => File.Exists(Path.Combine(d, name + ".cmd")));

    /// <summary>What a program prints, for a short question.</summary>
    internal static string Output(IEnumerable<string> command, string dir)
    {
        var info = Mind.Quiet(command.First(), command.Skip(1));
        info.WorkingDirectory = dir;
        var p = Mind.Launch(info);
        try
        {
            p.StandardInput.Close();
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            var t = p.StandardOutput.ReadToEndAsync();
            return t.Wait(20_000) ? t.Result : "";
        }
        finally { Mind.End(p); }
    }
}
