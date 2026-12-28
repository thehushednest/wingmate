"""Rules and text handling without any desktop calls, so they can be tested anywhere. Mirrors WingmateCore on macOS."""
import json, os, re, time


class KError(Exception):
    pass


def one_line(s, most=160):
    t = " ".join(str(s or "").split())
    return t[:most] + "…" if len(t) > most else t


def diff_lines(old, new):
    """Lines are (id, text). Only what changed is reported."""
    before, ids, out = dict(reversed(old)), {i for i, _ in new}, []
    for i, t in new:
        if i not in before: out.append("+ " + t)
        elif before[i] != t: out.append("~ " + t)
    gone = [i for i, _ in old if i not in ids]
    if gone: out.append("- gone: " + " ".join(f"[{i}]" for i in gone))
    return "\n".join(out) or "(no visible change)"


# ---- keys

NAMED = {
    "return": "Return", "enter": "Return", "tab": "Tab", "space": "space", "delete": "BackSpace", "backspace": "BackSpace",
    "forwarddelete": "Delete", "escape": "Escape", "esc": "Escape", "home": "Home", "end": "End", "pageup": "Prior",
    "pagedown": "Next", "left": "Left", "right": "Right", "up": "Up", "down": "Down", **{f"f{i}": f"F{i}" for i in range(1, 13)},
}


class Chord:
    """cmd means Ctrl here, so that agents can use one habit on every system."""
    def __init__(self, text):
        parts = [p.strip() for p in text.lower().split("+") if p.strip()]
        if text.strip().endswith("+") and text.strip() != "+": parts.append("+")
        if not parts: raise KError(f"unknown key: {text}")
        last, self.ctrl, self.shift, self.alt = parts.pop(), False, False, False
        self.key = NAMED.get(last) or (last if len(last) == 1 and last.isprintable() else None)
        if not self.key: raise KError(f"unknown key: {text}")
        for p in parts:
            if p in ("cmd", "command", "ctrl", "control"): self.ctrl = True
            elif p == "shift": self.shift = True
            elif p in ("alt", "opt", "option"): self.alt = True
            elif p in ("super", "win", "meta"): raise KError("the Super key is blocked, because it can start programs; use an open step")
            else: raise KError(f"unknown modifier: {p}")
        # Alt+F2 opens a command prompt, and Ctrl+Alt combinations belong to the system.
        if self.alt and (self.ctrl or self.key == "F2"): raise KError(f"{text} is blocked, because it can run commands")

    @property
    def is_return(self): return self.key == "Return"
    @property
    def is_delete(self): return self.key in ("BackSpace", "Delete")
    @property
    def is_space(self): return self.key == "space"


# ---- policy

NO_READ = {"keepassxc", "keepass2", "bitwarden", "1password", "seahorse", "kwalletmanager5", "kwalletmanager", "enpass", "dashlane", "lastpass", "secrets", "org.gnome.world.secrets"}
# Shells and editors would sidestep the agent's own command permissions; settings, authorisation prompts and
# Wingmate's own windows would let it approve its own requests.
NO_ACT = {
    "gnome-terminal", "gnome-terminal-server", "konsole", "xterm", "uxterm", "urxvt", "rxvt", "kitty", "alacritty", "wezterm", "wezterm-gui",
    "foot", "footclient", "tilix", "terminator", "xfce4-terminal", "mate-terminal", "lxterminal", "qterminal", "ptyxis", "kgx",
    "gnome-console", "ghostty", "st", "guake", "yakuake", "tilda", "warp", "warp-terminal", "hyper", "cosmic-term",
    "code", "code-oss", "codium", "vscodium", "cursor", "windsurf", "zed", "zed-editor", "emacs", "gvim", "nvim-qt", "neovide", "kate", "sublime_text",
    "claude", "claude-desktop", "gnome-control-center", "systemsettings", "systemsettings5", "xfce4-settings-manager", "cinnamon-settings",
    "polkit-gnome-authentication-agent-1", "polkit-kde-authentication-agent-1", "gnome-shell", "plasmashell", "krunner", "rofi", "wofi", "dmenu", "ulauncher", "albert",
    "zenity", "kdialog", "gcr-prompter", "xdg-desktop-portal-gnome", "xdg-desktop-portal-gtk", "xdg-desktop-portal-kde", "wingmate",
}
MESSAGING = {"thunderbird", "evolution", "geary", "kmail", "telegram-desktop", "telegram", "org.telegram.desktop", "signal-desktop", "signal", "slack", "discord",
             "element", "element-desktop", "teams-for-linux", "whatsapp", "whatsapp-for-linux", "zapzap", "caprine", "fractal", "pidgin", "hexchat", "polari"}
RISKY = [
    "send", "reply", "post", "publish", "share", "submit", "tweet", "delete", "erase", "remove", "discard", "trash", "pay", "buy", "purchase",
    "order", "checkout", "transfer", "confirm", "subscribe", "unsubscribe", "install", "shut down", "power off", "restart", "force quit", "matikan",
    "mulai ulang", "sign out", "log out", "reset", "authorize", "allow", "accept", "don't save", "close without saving", "overwrite", "replace",
    "kirim", "balas", "posting", "terbitkan", "publikasikan", "bagikan", "hapus", "buang", "bayar", "beli", "pesan sekarang", "konfirmasi",
    "langganan", "pasang", "keluar", "izinkan", "setuju", "timpa", "ganti",
]
_risky = re.compile(r"(?<![^\W\d_])(" + "|".join(map(re.escape, RISKY)) + r")(?![^\W\d_])")


def risky_label(label):
    # GTK and Qt mark shortcut letters with an underscore or an ampersand.
    return bool(_risky.search(str(label).lower().replace("’", "'").replace("_", "").replace("&", "")))


def risky_key(k, ids, context):
    if k.is_return: return bool(MESSAGING & set(ids)) or k.ctrl or any(map(risky_label, context))
    if k.is_space and not k.ctrl: return any(map(risky_label, context))
    return k.is_delete and (k.ctrl or (k.shift and k.key == "Delete"))


class Policy:
    def __init__(self, no_read=(), no_act=(), allow=(), confirm_always=False):
        low = lambda x: {str(i).lower() for i in x}
        self.no_read, self.no_act = (NO_READ | low(no_read)) - low(allow), (NO_ACT | low(no_act)) - low(allow)
        self.no_act.add("wingmate")
        self.confirm_always = confirm_always

    @staticmethod
    def load(path):
        """A broken file is an error: silently ignoring it could drop a block the user set."""
        d = load_config(path)
        def names(k):
            v = d.get(k, [])
            if not isinstance(v, list) or not all(isinstance(x, str) for x in v): raise KError(f"config.json: {k} must be a list of app names")
            return v
        mode = d.get("confirm", "risky")
        if mode not in ("risky", "always"): raise KError("config.json: confirm must be risky or always")
        return Policy(names("blockReading"), names("blockActions"), names("allowApps"), mode == "always")

    def can_read(self, ids): return not (self.no_read & {i.lower() for i in ids})
    def can_act(self, ids): return self.can_read(ids) and not (self.no_act & {i.lower() for i in ids})


def load_config(path):
    if not os.path.exists(path): return {}
    try:
        with open(path, encoding="utf-8") as f: d = json.load(f)
    except ValueError as e: raise KError(f"config.json is not valid JSON: {e}")
    if not isinstance(d, dict): raise KError("config.json must be a JSON object")
    return d


# ---- labels, watching, routines

def match_label(target, kind, items):
    """Returns the matching indexes of (role, label): one, none or several. An exact match beats a partial one."""
    t, k = target.lower(), kind.lower() if kind else None
    pool = [i for i, (r, _) in enumerate(items) if k is None or r.lower() == k]
    for test in (lambda s: s == t, lambda s: t in s):
        hit = [i for i in pool if test(items[i][1].lower())]
        if hit: return hit
    return []


class Watch:
    """When this text appears, do these steps. Runs here, so a reaction does not wait for the model."""
    def __init__(self, s, baseline):
        raw = s.get("rules") or []
        if not 1 <= len(raw) <= 8: raise KError("watch needs 1 to 8 rules")
        self.rules = []
        for r in raw:
            when, steps = r.get("when"), r.get("steps")
            if not isinstance(when, str) or not when: raise KError('each rule needs "when"')
            if not isinstance(steps, list) or not 1 <= len(steps) <= 10: raise KError("each rule needs 1 to 10 steps")
            if any(x.get("do") == "watch" for x in steps): raise KError("a watch cannot contain another watch")
            self.rules.append({"when": when.lower(), "steps": steps, "left": min(max(int(r.get("times", 1)), 1), 100)})
        self.until = (s.get("until") or "").lower() or None
        self.seconds = min(max(float(s.get("seconds", 30)), 1), 120)
        self.known = set(baseline)

    def finished(self, lines):
        if self.until: return any(self.until in l.lower() for l in lines)
        return all(r["left"] == 0 for r in self.rules)

    def fire(self, lines, complete=True):
        fresh = [l.lower() for l in lines if l not in self.known]
        self.known = set(lines) if complete else self.known | set(lines)
        hit = [i for i, r in enumerate(self.rules) if r["left"] > 0 and any(r["when"] in l for l in fresh)]
        for i in hit: self.rules[i]["left"] -= 1
        return hit


_slot = re.compile(r"\{\{([a-zA-Z0-9_]+)\}\}")


class Routine:
    """Steps that can be replayed without a model. {{name}} marks a value filled in at run time."""
    def __init__(self, name, about, app, steps):
        if not re.fullmatch(r"[a-z0-9][a-z0-9-]{0,39}", name or ""): raise KError("routine names use a-z, 0-9 and dashes, up to 40 characters")
        if not isinstance(steps, list) or not 1 <= len(steps) <= 40: raise KError("give 1 to 40 steps")
        for i, s in enumerate(steps):
            for x in [s] + [y for r in s.get("rules") or [] for y in r.get("steps") or []]:
                if any(k in x for k in ("id", "x", "y", "to_x", "to_y", "points")):
                    raise KError(f"step {i + 1} uses an id or coordinates, which will not be valid later; use target with the element's label")
        self.name, self.about, self.app, self.steps = name, about, app, steps

    @property
    def params(self):
        out = []
        def go(v):
            if isinstance(v, str): out.extend(p for p in _slot.findall(v) if p not in out)
            elif isinstance(v, list): [go(x) for x in v]
            elif isinstance(v, dict): [go(v[k]) for k in sorted(v)]
        go(self.app); go(self.steps)
        return out

    def filled(self, values):
        need = self.params
        missing, extra = [n for n in need if n not in values], sorted(set(values) - set(need))
        if missing: raise KError("missing values: " + ", ".join(missing))
        if extra: raise KError("unknown values: " + ", ".join(extra))
        def go(v):
            if isinstance(v, str): return _slot.sub(lambda m: values[m[1]], v)
            if isinstance(v, list): return [go(x) for x in v]
            return {k: go(x) for k, x in v.items()} if isinstance(v, dict) else v
        return go(self.app), go(self.steps)


class RoutineStore:
    def __init__(self, folder): self.folder = folder
    def _path(self, name):
        Routine(name, "", None, [{"do": "wait"}])  # checks the name before it becomes part of a path
        return os.path.join(self.folder, name + ".json")
    def all(self):
        """Only the ones that can be read."""
        out = []
        for f in sorted(os.listdir(self.folder)) if os.path.isdir(self.folder) else []:
            try: out += [self.load(f[:-5])] if f.endswith(".json") else []
            except (KError, OSError): pass
        return out
    def save(self, r, replace):
        p = self._path(r.name)
        if os.path.exists(p) and not replace: raise KError(f"{r.name} already exists; pass replace to overwrite it")
        os.makedirs(self.folder, exist_ok=True)
        with open(p + ".new", "w", encoding="utf-8") as f:
            json.dump({"about": r.about, **({"app": r.app} if r.app else {}), "steps": r.steps}, f, indent=2, ensure_ascii=False, sort_keys=True)
        os.replace(p + ".new", p)
    def load(self, name):
        try:
            with open(self._path(name), encoding="utf-8") as f: d = json.load(f)
        except FileNotFoundError: raise KError(f"no routine named {name}")
        except ValueError: raise KError(f"{name}.json is not a routine")
        if not isinstance(d, dict) or not isinstance(d.get("steps"), list): raise KError(f"{name}.json is not a routine")
        return Routine(name, d.get("about", ""), d.get("app"), d["steps"])
    def list(self):
        out = []
        for f in sorted(os.listdir(self.folder)) if os.path.isdir(self.folder) else []:
            if not f.endswith(".json"): continue
            try:
                r = self.load(f[:-5])
                out.append(r.name + (f" ({', '.join(r.params)})" if r.params else "") + (f": {r.about}" if r.about else ""))
            except KError as e: out.append(f"{f[:-5]}: unreadable, {e}")
        return "\n".join(out) or "no routines saved"


# ---- talking to models

def spoken(s):
    """Thoughts of reasoning models should not be read out loud."""
    t = re.sub(r"(?s)<think>.*?</think>", "", s or "")
    if "</think>" in t: t = t.split("</think>", 1)[1]
    return t.split("<think>", 1)[0].strip()


def trimmed(all_, budget):
    """Keeps the system message and the latest turns; cuts only before a user message."""
    size = lambda m: sum(len(json.dumps(x)) for x in m)
    m = [dict(x) for x in all_]
    if size(m) <= budget: return m
    for i in [i for i, x in enumerate(m) if x["role"] == "tool"][:-2]:
        if len(m[i].get("content") or "") > 300: m[i]["content"] = m[i]["content"][:200] + " … (older result shortened)"
    while size(m) > budget:
        # Pictures belong to the request before them.
        users = [i for i, x in enumerate(m) if x["role"] == "user" and isinstance(x.get("content"), str)]
        if len(users) < 2: break
        del m[users[0]:users[1]]
    return m


def arguments(v):
    """Models write arguments as text, and small ones sometimes send an object, nothing, or a list as text."""
    if isinstance(v, dict): d = dict(v)
    elif not isinstance(v, str) or not v.strip(): return {}
    else:
        try: d = json.loads(v)
        except ValueError: raise KError("the arguments are not valid JSON")
        if not isinstance(d, dict): raise KError("the arguments must be an object")
    for k, x in d.items():
        if isinstance(x, str) and x.startswith("["):
            try: d[k] = json.loads(x)
            except ValueError: pass
    return d


def loudness(raw):
    """Volume of 16-bit mono audio, 0 to 1."""
    import array, math
    a = array.array("h"); a.frombytes(raw[:len(raw) // 2 * 2])
    if not a: return 0.0
    rms = math.sqrt(sum(x * x for x in a) / len(a)) / 32768
    return min(1.0, max(0.0, (20 * math.log10(max(rms, 1e-6)) + 50) / 40))


# ---- which AI answers, written as "claude/sonnet", "codex/gpt-6" or "ollama/qwen3:30b"

TITLES = {"claude": "Claude Code", "codex": "Codex", "qwen": "Qwen Code", "gemini": "Gemini", "ollama": "Ollama", "lmstudio": "LM Studio",
          "jan": "Jan", "llamacpp": "llama.cpp", "own": "Your own model"}  # own: the address and model the user wrote in config.json
# Where a program for local models listens, unless the user changed it.
ADDRESSES = {"ollama": "http://127.0.0.1:11434/v1", "lmstudio": "http://127.0.0.1:1234/v1", "jan": "http://127.0.0.1:1337/v1", "llamacpp": "http://127.0.0.1:8080/v1"}


def parse_pick(s):
    """Returns (engine, model) or None. Model names may contain a slash themselves, such as "qwen/qwen3-30b"."""
    e, slash, m = s.partition("/") if isinstance(s, str) else ("", "", "")
    return (e, m) if slash and e in TITLES else None


def pick_id(p): return p[0] + "/" + p[1]
def agent_of(engine): return {"claude": "Claude", "qwen": "Qwen"}.get(engine, TITLES[engine])


def chat_models(raw):
    """The names in an OpenAI-style model list, without the ones that cannot chat. None when it is something else."""
    try: l = json.loads(raw)["data"]; names = [x["id"] for x in l if isinstance(x, dict) and isinstance(x.get("id"), str)]
    except (ValueError, KeyError, TypeError): return None
    return sorted(n for n in names if not any(o in n.lower() for o in ("embed", "bge-", "rerank", "whisper", "tts")))


def save_config(path, **changes):
    """Changes only these keys; None removes one. A file that cannot be read is the user's to repair, not ours to overwrite."""
    d = load_config(path); path = os.path.realpath(path)
    for k, v in changes.items(): d.pop(k, None) if v is None else d.update({k: v})
    os.makedirs(os.path.dirname(path), exist_ok=True); mode = os.stat(path).st_mode & 0o777 if os.path.exists(path) else 0o600
    with open(os.open(path + ".new", os.O_CREAT | os.O_WRONLY | os.O_TRUNC, mode), "w", encoding="utf-8") as f: json.dump(d, f, indent=2, ensure_ascii=False, sort_keys=True)
    os.replace(path + ".new", path)


AGENTS = ["Claude", "Codex", "Hermes", "Qwen", "Gemini", "Cursor", "LM Studio", "Goose", "Copilot", "OpenCode", "Ollama", "Jan"]


def agent_name(client):
    """The name shown for the client that connected, which calls itself things like "codex-mcp-client"."""
    c = str(client or "").lower().replace("-", " ").replace("_", " ")
    for k in AGENTS:
        if k.lower() in c or k.lower().replace(" ", "") in c: return k
    return "".join(x for x in str(client or "") if x.isprintable()).strip()[:20] or "AI"


# ---- what an assistant did, one line per action

class ActivityLog:
    """A small file that several servers append to. Only this user can read it. Typed text is never part of it, only its length."""
    def __init__(self, path): self.path = path
    def add(self, who, app, what, ok=True, when=None):
        what = one_line(what); line = {"time": time.time() if when is None else when, "who": who, "app": app, "what": what[:1].upper() + what[1:], "ok": ok}
        try: f = os.open(self.path, os.O_CREAT | os.O_WRONLY | os.O_APPEND | getattr(os, "O_CLOEXEC", 0), 0o600)
        except OSError: return
        # One write per line, so lines of different servers do not mix.
        try: os.write(f, (json.dumps(line, ensure_ascii=False) + "\n").encode())
        except OSError: pass
        finally: os.close(f)
    def last(self, n):
        try:
            with open(self.path, encoding="utf-8", errors="replace") as f: rows = f.read().splitlines()[-n:]
        except OSError: return []
        out = []
        for r in rows:
            try: a = json.loads(r)
            except ValueError: continue
            if isinstance(a, dict) and isinstance(a.get("time"), (int, float)) and all(isinstance(a.get(k), str) for k in ("who", "app", "what")) and isinstance(a.get("ok"), bool): out.append(a)
        return out
    def changed(self):
        try: return os.stat(self.path).st_mtime_ns
        except OSError: return 0
    def clear(self):
        try: os.remove(self.path)
        except OSError: pass
    def trim(self, n):
        try:
            with open(self.path, "rb") as f: many = sum(1 for _ in f) > n
        except OSError: return
        if many:
            keep = self.last(n); self.clear()
            for a in keep: self.add(a["who"], a["app"], a["what"], a["ok"], a["time"])


def why_stopped(why, step):
    """The reason for the activity list. A declined typing step quotes the text, which must not be kept."""
    return "Stopped: " + (("the user declined the typing" if "declined" in why else "the typing did not finish") if quotes(step, why) else one_line(why))


def quotes(step, why):
    if isinstance(step.get("text"), str) and step["text"] and one_line(step["text"])[:20] in why: return True
    return any(quotes(x, why) for r in step.get("rules") or [] if isinstance(r, dict) for x in r.get("steps") or [] if isinstance(x, dict))
