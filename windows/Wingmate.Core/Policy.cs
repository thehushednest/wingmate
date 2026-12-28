using System.Text.Json;
using System.Text.RegularExpressions;

namespace Wingmate.Core;

public sealed class WingError(string message) : Exception(message);

/// <summary>Decides what may run freely, what needs the user's OK, and what is refused. Apps are process names, without .exe.</summary>
public sealed class Policy
{
    static readonly string[] DefaultNoRead =
    [
        "1password", "bitwarden", "dashlane", "lastpass", "lastpassapp", "keepass", "keepassxc", "nordpass", "protonpass",
        "proton pass", "enpass", "roboform", "identities", "keeperpasswordmanager",
    ];
    /// Shells and editors would sidestep the agent's own command permissions; AI desktop apps and the
    /// system prompts would let it approve its own requests. The Start menu and the Run dialog can start any command.
    static readonly string[] DefaultNoAct =
    [
        "cmd", "powershell", "pwsh", "powershell_ise", "windowsterminal", "wt", "conhost", "openconsole", "wsl", "bash", "mintty",
        "wezterm-gui", "alacritty", "hyper", "tabby", "warp", "putty", "kitty",
        "code", "code - insiders", "vscodium", "cursor", "windsurf", "zed", "devenv", "rider64", "idea64", "pycharm64", "webstorm64",
        "regedit", "systemsettings", "control", "mmc", "taskmgr", "consent", "credentialuibroker", "securityhealthui", "securityhealthsystray",
        "logonui", "lockapp", "searchhost", "searchapp", "startmenuexperiencehost", "shellexperiencehost", RunDialog, "claude", "wingmate",
    ];
    /// <summary>What dialogs of Windows Explorer, such as Run, are called here.</summary>
    public const string RunDialog = "explorer-dialog";
    static readonly HashSet<string> Messaging =
    [
        "whatsapp", "whatsapp.root", "telegram", "slack", "discord", "teams", "ms-teams", "outlook", "olk", "hxoutlook", "signal", "line", "thunderbird", "skype", "zoom",
    ];
    /// Start menu names of blocked apps, so that they are refused before they are even started.
    static readonly Dictionary<string, string> Titles = new()
    {
        ["command prompt"] = "cmd", ["windows powershell"] = "powershell", ["windows powershell ise"] = "powershell_ise", ["terminal"] = "windowsterminal",
        ["windows terminal"] = "windowsterminal", ["registry editor"] = "regedit", ["settings"] = "systemsettings", ["control panel"] = "control",
        ["task scheduler"] = "mmc", ["computer management"] = "mmc", ["services"] = "mmc", ["task manager"] = "taskmgr", ["run"] = RunDialog,
        ["visual studio code"] = "code", ["windows security"] = "securityhealthui", ["git bash"] = "mintty",
    };
    static readonly string[] RiskyWords =
    [
        "send", "reply", "post", "publish", "share", "submit", "tweet", "delete", "erase", "remove", "discard",
        "trash", "pay", "buy", "purchase", "order", "checkout", "transfer", "confirm", "subscribe", "unsubscribe",
        "install", "shut down", "restart", "force quit", "matikan", "mulai ulang", "sign out", "log out", "reset", "authorize", "allow", "accept", "don't save", "overwrite", "replace",
        "kirim", "balas", "posting", "terbitkan", "publikasikan", "bagikan", "hapus", "buang", "bayar", "beli",
        "pesan sekarang", "konfirmasi", "langganan", "pasang", "keluar", "izinkan", "setuju", "timpa", "ganti",
    ];
    static readonly Regex Risky = new(@"(?<!\p{L})(?:" + string.Join("|", RiskyWords.Select(Regex.Escape)) + @")(?!\p{L})", RegexOptions.CultureInvariant);

    readonly HashSet<string> noRead, noAct;
    public bool ConfirmAlways { get; }

    public Policy(IEnumerable<string>? noRead = null, IEnumerable<string>? noAct = null, IEnumerable<string>? allow = null, bool confirmAlways = false)
    {
        var allowed = (allow ?? []).Select(Normalize).ToHashSet();
        this.noRead = DefaultNoRead.Concat((noRead ?? []).Select(Normalize)).Except(allowed).ToHashSet();
        this.noAct = DefaultNoAct.Concat((noAct ?? []).Select(Normalize)).Except(allowed).ToHashSet();
        ConfirmAlways = confirmAlways;
    }

    public static string Normalize(string app)
    {
        var s = app.Trim().ToLowerInvariant();
        return s.EndsWith(".exe", StringComparison.Ordinal) ? s[..^4] : s;
    }

    /// <summary>A broken file is an error: silently ignoring it could drop a block the user set.</summary>
    public static Policy Load(string path)
    {
        if (!File.Exists(path)) return new Policy();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(File.ReadAllText(path)); }
        catch (JsonException e) { throw new WingError("config.json is not valid JSON: " + e.Message); }
        using (doc)
        {
            var d = doc.RootElement;
            if (d.ValueKind != JsonValueKind.Object) throw new WingError("config.json must be a JSON object");
            string[] List(string k)
            {
                if (!d.TryGetProperty(k, out var v)) return [];
                if (v.ValueKind != JsonValueKind.Array || v.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String))
                    throw new WingError($"config.json: {k} must be a list of process names");
                return v.EnumerateArray().Select(x => x.GetString()!).ToArray();
            }
            var mode = !d.TryGetProperty("confirm", out var c) ? "risky" : c.ValueKind == JsonValueKind.String ? c.GetString() : "";
            if (mode is not ("risky" or "always")) throw new WingError("config.json: confirm must be risky or always");
            return new Policy(List("blockReading"), List("blockActions"), List("allowApps"), mode == "always");
        }
    }

    public bool CanRead(string app) => !noRead.Contains(Normalize(app));
    public bool CanAct(string app) => CanRead(app) && !noAct.Contains(Normalize(app));
    /// <summary>For an app that is not running yet, known only by its Start menu name.</summary>
    public bool CanOpen(string title) => CanAct(title) && (!Titles.TryGetValue(title.Trim().ToLowerInvariant(), out var p) || CanAct(p));

    public static bool IsRisky(string label) => Risky.IsMatch(label.ToLowerInvariant().Replace('’', '\''));

    /// <summary>Whether this chord may send, delete or start something. Context holds the labels that Return or Space would trigger.</summary>
    public static bool IsRisky(KeyChord key, string app, IEnumerable<string> context)
    {
        var a = Normalize(app);
        // In File Explorer, Return can run a command typed in the address bar.
        if (key.IsReturn) return a == "explorer" || Messaging.Contains(a) || key.Control || key.Alt || context.Any(IsRisky);
        if (key.IsSpace && !key.Control) return context.Any(IsRisky);
        if (key.IsDelete) return key.Shift || a == "explorer" || Messaging.Contains(a);
        return a == "explorer" && key.Control && key.Code == 'D';
    }
}
