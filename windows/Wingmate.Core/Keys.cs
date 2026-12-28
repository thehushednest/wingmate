using System.Globalization;

namespace Wingmate.Core;

public sealed record KeyChord(ushort Code, bool Control, bool Shift, bool Alt)
{
    public bool IsReturn => Code == 0x0D;
    public bool IsDelete => Code == 0x2E;
    public bool IsSpace => Code == 0x20;
    /// Navigation keys share scan codes with the number pad and need the "extended" flag.
    public bool IsExtended => Code is >= 0x21 and <= 0x28 or 0x2D or 0x2E;

    static readonly Dictionary<string, ushort> Codes = Build();
    static Dictionary<string, ushort> Build()
    {
        var d = new Dictionary<string, ushort>
        {
            ["="] = 0xBB, ["-"] = 0xBD, ["["] = 0xDB, ["]"] = 0xDD, ["'"] = 0xDE, [";"] = 0xBA, ["\\"] = 0xDC, [","] = 0xBC, ["/"] = 0xBF, ["."] = 0xBE, ["`"] = 0xC0,
            ["return"] = 0x0D, ["enter"] = 0x0D, ["tab"] = 0x09, ["space"] = 0x20, ["backspace"] = 0x08, ["delete"] = 0x2E, ["forwarddelete"] = 0x2E,
            ["insert"] = 0x2D, ["escape"] = 0x1B, ["esc"] = 0x1B, ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22,
            ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
        };
        for (var c = 'a'; c <= 'z'; c++) d[c.ToString()] = char.ToUpperInvariant(c);
        for (var c = '0'; c <= '9'; c++) d[c.ToString()] = c;
        for (ushort i = 1; i <= 12; i++) d["f" + i] = (ushort)(0x6F + i);
        return d;
    }

    public static KeyChord Parse(string text)
    {
        var parts = text.ToLowerInvariant().Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || !Codes.TryGetValue(parts[^1], out var code)) throw new WingError($"unknown key: {text}");
        bool c = false, s = false, a = false;
        foreach (var p in parts[..^1])
            switch (p)
            {
                case "ctrl" or "control": c = true; break;
                case "cmd" or "command": c = true; break; // so that shortcuts written for macOS work
                case "shift": s = true; break;
                case "alt" or "opt" or "option": a = true; break;
                case "win" or "windows" or "super": throw new WingError("the Windows key is off limits; use open to start an app");
                default: throw new WingError($"unknown modifier: {p}");
            }
        return new KeyChord(code, c, s, a);
    }

    /// <summary>Some apps lose characters that arrive in a burst, so short texts go one at a time.</summary>
    public static List<string> Typing(string text) => TypingChunks(text, text.Length > 400 ? 16 : 1);
    /// <summary>Splits text into pieces that are typed as one, without cutting an emoji in half.</summary>
    public static List<string> TypingChunks(string text, int limit = 16)
    {
        var output = new List<string>();
        var cur = "";
        void Flush() { if (cur != "") output.Add(cur); cur = ""; }
        var e = StringInfo.GetTextElementEnumerator(text.Replace("\r\n", "\n").Replace('\r', '\n'));
        while (e.MoveNext())
        {
            var ch = (string)e.Current;
            if (ch is "\n" or "\t") { Flush(); output.Add(ch); continue; }
            if (cur != "" && cur.Length + ch.Length > limit) Flush();
            cur += ch;
        }
        Flush();
        return output;
    }
}
