namespace Wingmate.Core;

/// <summary>One line per element, keyed by a stable id, so the agent only needs to read what changed.</summary>
public readonly record struct Line(int Id, string Text);

public static class Lines
{
    public static string Diff(IReadOnlyList<Line> old, IReadOnlyList<Line> now)
    {
        var before = new Dictionary<int, string>();
        foreach (var l in old) before.TryAdd(l.Id, l.Text);
        var ids = now.Select(l => l.Id).ToHashSet();
        var output = new List<string>();
        foreach (var l in now)
            if (!before.TryGetValue(l.Id, out var b)) output.Add("+ " + l.Text);
            else if (b != l.Text) output.Add("~ " + l.Text);
        var gone = old.Where(l => !ids.Contains(l.Id)).Select(l => $"[{l.Id}]").ToList();
        if (gone.Count > 0) output.Add("- gone: " + string.Join(" ", gone));
        return output.Count == 0 ? "(no visible change)" : string.Join("\n", output);
    }

    public static string OneLine(string? s, int max = 160)
    {
        // Documents can expose megabytes of text; only the start is ever shown.
        if (s is null) return "";
        if (s.Length > max * 20) s = s[..(max * 20)];
        var t = string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (t.Length <= max) return t;
        return t[..(char.IsHighSurrogate(t[max - 1]) ? max - 1 : max)] + "…";
    }

    /// <summary>A menu item as people write it: without the shortcut, the underline mark and the trailing dots.</summary>
    public static string MenuName(string s) => OneLine(s.Split('\t')[0].Replace("&&", "\u0001").Replace("&", "").Replace('\u0001', '&')).TrimEnd('.', '…', ' ');
    public static List<string> MenuPath(string? path)
    {
        var p = (path ?? "").Split('>').Select(MenuName).Where(s => s != "").ToList();
        return p.Count > 1 ? p : throw new WingError("menu needs a path such as \"File > Export\"");
    }

    /// <summary>Whether the selection covers everything. Editors disagree about the last line break.</summary>
    public static bool AllSelected(string all, string selected) => all.TrimEnd('\r', '\n') == selected.TrimEnd('\r', '\n');
    /// <summary>Whether a field shows the end of what was typed. Line breaks and tabs often come back as something else.</summary>
    public static bool Shows(string? value, string typed)
    {
        static string Plain(string s) => string.Concat(s.Where(c => c is not ('\r' or '\n' or '\t')));
        var want = Plain(typed);
        return value is not null && Plain(value).Contains(want.Length > 8 ? want[^8..] : want, StringComparison.Ordinal);
    }

    /// <summary>Finds what a label refers to. An exact match beats a partial one. Several hits mean a tie, which is never guessed.</summary>
    public static List<int> Match(string target, string? kind, IReadOnlyList<(string Role, string Label)> items)
    {
        // macOS names are accepted too, so routines can be shared.
        var k = kind?.ToLowerInvariant() switch
        {
            null => null, "textfield" or "textarea" or "searchfield" => "edit", "statictext" => "text", "link" => "hyperlink",
            "popupbutton" => "combobox", "tab" => "tabitem", var x => x,
        };
        var pool = Enumerable.Range(0, items.Count).Where(i => k is null || items[i].Role.Equals(k, StringComparison.OrdinalIgnoreCase)).ToList();
        var exact = pool.Where(i => items[i].Label.Equals(target, StringComparison.OrdinalIgnoreCase)).ToList();
        return exact.Count > 0 ? exact : pool.Where(i => items[i].Label.Contains(target, StringComparison.OrdinalIgnoreCase)).ToList();
    }
}
