"""Command-line AIs that speak JSON-RPC: Codex through its app server, Qwen Code and Gemini through the Agent Client Protocol. Also finds what is installed.
Each of them brings a shell and file tools of its own. Those are left out, so that Wingmate's tools are the only way to touch this computer."""
import json, os, queue, re, signal, subprocess, sys, threading, time, urllib.request
from concurrent.futures import ThreadPoolExecutor
from . import power, version
from .core import *

SERVER = [os.path.join(os.path.dirname(os.path.abspath(__file__)), "run.py"), "mcp"]


# ---- where commands live

def places():
    """A menu starts programs with a short PATH, so the usual places are added."""
    h = os.path.expanduser("~"); node = os.path.join(h, ".nvm/versions/node")
    nvm = sorted(os.listdir(node), key=lambda v: [int(n) for n in re.findall(r"\d+", v)], reverse=True) if os.path.isdir(node) else []
    return [f"{h}/.local/bin", "/usr/local/bin", f"{h}/.claude/local", f"{h}/.bun/bin", f"{h}/.volta/bin", f"{h}/.npm-global/bin", *(f"{node}/{v}/bin" for v in nvm), *os.environ.get("PATH", "").split(os.pathsep), "/snap/bin"]
def find(name): return next((p for p in (os.path.join(d, name) for d in places() if d) if os.path.isfile(p) and os.access(p, os.X_OK)), None)
def env_for(exe): return {**os.environ, "PATH": os.pathsep.join([os.path.dirname(exe), os.environ.get("PATH", "/usr/bin:/bin"), "/usr/local/bin"])}
def server_env(): return {**power.session(), "WINGMATE_CHILD": "1"}  # some AIs start their tools without the desktop's variables


def app(*names):
    """Looks for a menu entry or an AppImage, by file name only."""
    h = os.path.expanduser("~"); data = [os.environ.get("XDG_DATA_HOME") or h + "/.local/share", "/usr/local/share", "/usr/share", h + "/.local/share/flatpak/exports/share", "/var/lib/flatpak/exports/share", "/var/lib/snapd/desktop"]
    for d in data:
        d = os.path.join(d, "applications")
        for f in os.listdir(d) if os.path.isdir(d) else []:
            if f.endswith(".desktop") and re.split(r"[._]", f[:-8].lower())[-1] in names: return True
    for d in (h + "/Applications", h + "/.local/bin", "/opt"):
        for f in os.listdir(d) if os.path.isdir(d) else []:
            if f.lower().endswith(".appimage") and any(re.match(re.escape(n) + r"[-_. ]", f.lower()) for n in names): return True
    return False


def installed():
    """AI apps on this computer, by the names the window uses. Only looks at files, so it may run often."""
    every = [("Claude", find("claude") or app("claude", "claude-desktop")), ("Codex", find("codex")), ("Qwen", find("qwen")), ("Gemini", find("gemini")), ("Hermes", find("hermes")),
             ("Cursor", find("cursor-agent") or find("cursor") or app("cursor")), ("Copilot", find("copilot")), ("Goose", find("goose") or app("goose")), ("OpenCode", find("opencode") or app("opencode")),
             ("Ollama", find("ollama")), ("LM Studio", app("lm-studio", "lmstudio", "lm studio") or os.access(os.path.expanduser("~/.lmstudio/bin/lms"), os.X_OK)), ("Jan", app("jan"))]
    return [n for n, ok in every if ok]


def ready(engine):
    """Whether the program behind this choice is there at all. Local servers come and go, so they are not checked."""
    return bool(find(engine)) if engine in ("claude", "codex", "qwen", "gemini") else True


# ---- JSON-RPC, one message per line

class Rpc:
    """Requests wait for their answer; everything else goes to `heard`. `asked` answers what the program asks; without an answer it is told no."""
    def __init__(self, exe, args, name, env=None, asked=lambda m: None):
        self.name, self.waiting, self.n, self.errs, self.over, self.lock = name, {}, 0, "", False, threading.RLock()
        self.heard, self.ended, self.asked = lambda m: None, lambda e: None, asked
        # Its own process group, because some of these start a second copy of themselves.
        self.p = subprocess.Popen([exe, *args], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, cwd=power.HOME, env={**env_for(exe), **(env or {})}, text=True, encoding="utf-8", errors="replace", start_new_session=True)
        self.e = threading.Thread(target=self._errors, daemon=True); self.e.start(); threading.Thread(target=self._read, daemon=True).start()
    @property
    def alive(self): return self.p.poll() is None and not self.over
    def _errors(self):
        for l in self.p.stderr: self.errs = (self.errs + l)[-500:]
    def _read(self):
        for l in self.p.stdout:
            try: m = json.loads(l)
            except ValueError: continue
            if not isinstance(m, dict): continue
            if "method" not in m:
                with self.lock: f = self.waiting.pop(m.get("id"), None)
                if f: f(m)
            elif "id" in m:
                # It asks for something, such as an approval. Wingmate has its own dialogs for risky steps, so nothing is granted here.
                r = self.asked(m)
                try: self._write({"id": m["id"], "result": r} if r is not None else {"id": m["id"], "error": {"code": -32601, "message": "not available"}})
                except OSError: pass
            else: self.heard(m)
        self.e.join(2)  # the reason may arrive last
        with self.lock: w, self.waiting, self.over = self.waiting, {}, True
        for f in w.values(): f({})
        self.ended(self.errs.strip())
    def _write(self, m):
        with self.lock: self.p.stdin.write(json.dumps({"jsonrpc": "2.0", **m}) + "\n"); self.p.stdin.flush()
    def tell(self, method, params=None): self._write({"method": method, "params": params or {}})
    def post(self, method, params, reply):
        """reply gets the whole answer, or an empty one when the program ends first."""
        with self.lock:
            if self.over: raise KError(f"{self.name} stopped" + (f": {one_line(self.errs, 200)}" if self.errs.strip() else ""))
            self.n += 1; i = self.n; self.waiting[i] = reply
        self._write({"id": i, "method": method, "params": params}); return i
    def ask(self, method, params=None, timeout=20):
        q = queue.Queue(); i = self.post(method, params or {}, q.put)
        try: m = q.get(timeout=timeout)
        except queue.Empty:
            with self.lock: self.waiting.pop(i, None)
            raise KError(f"{self.name} did not answer in time")
        if isinstance(m.get("result"), dict): return m["result"]
        e = m.get("error"); raise KError(f"{self.name}: " + one_line((e.get("message") if isinstance(e, dict) else None) or self.errs.strip() or "stopped", 200))
    def quit(self):
        self.ended = lambda e: None
        try: self.p.stdin.close()
        except OSError: pass
        try: os.killpg(self.p.pid, signal.SIGTERM)
        except OSError: pass


# ---- the two kinds of conversation

class Mind:
    """What both share: one worker, so that starting, asking and stopping never overtake each other."""
    title = ""
    def __init__(self, model, guide, event):
        self.model, self.guide, self.event, self.rpc, self.busy, self.count, self.gone, self.jobs = model, guide, event, None, False, 0, False, queue.Queue()
        # busy is set at once by the asker; running belongs to the worker, so that news about an older request cannot end a newer one.
        self.running = False
        threading.Thread(target=self._work, daemon=True).start()
    def _work(self):
        while True:
            f = self.jobs.get()
            if f is None: return
            try: f()
            except Exception as e: self._finish("failed", str(e) or type(e).__name__)
    def _finish(self, kind, t):
        if not self.running: return
        self.running = self.busy = False
        if not self.gone: self.event(kind, t)
    def _live(self):
        if self.rpc and self.rpc.alive: return
        if self.rpc: self.rpc.quit(); self.rpc = None
        os.makedirs(power.HOME, exist_ok=True); r = self._open()
        if self.gone: r.quit(); raise KError("stopped")
        r.heard = lambda m: self.jobs.put(lambda: self.rpc is r and self._on(m))
        def ended(e):
            if self.rpc is r: self.rpc = None; self._finish("failed", e or f"{self.title} stopped unexpectedly")
        r.ended = lambda e: self.jobs.put(lambda: ended(e)); self.rpc = r
    def warm(self):
        """Gets ready early. A problem is told when the user really asks something."""
        def go():
            try: self._live()
            except (KError, OSError): pass
        self.jobs.put(go)
    def ask(self, t):
        self.busy = True; self.count += 1; self.jobs.put(lambda: self._begin(t))
    def _begin(self, t):
        self.running = True
        try: self._ask(t)
        except (KError, OSError) as e:
            # It was already on its way out and never took the request, so a fresh one gets it, once.
            if not self.rpc or self.rpc.alive and not isinstance(e, OSError): raise
            self.rpc.quit(); self.rpc = None; self._ask(t)
    def interrupt(self):
        n = self.count
        def late():
            if self.running and self.count == n:
                if self.rpc: self.rpc.quit(); self.rpc = None
                self._finish("failed", "stopped")
        def go():
            if not self.running or self.count != n or not self.rpc: return
            try: self._stop()
            except (KError, OSError): pass
            t = threading.Timer(3, lambda: self.jobs.put(late)); t.daemon = True; t.start()
        self.jobs.put(go)
    def use(self, m): self.jobs.put(lambda: self._use(m))
    def _use(self, m): self.model = m
    def quit(self):
        self.gone = True; r = self.rpc
        if r: r.quit()
        self.jobs.put(None)


# Everything that is not talking: a shell, files, the web, other apps and helpers.
UNWANTED = {"shell_tool", "unified_exec", "apps", "plugins", "remote_plugin", "hooks", "multi_agent", "multi_agent_v2", "goals", "image_generation", "browser_use", "browser_use_external", "computer_use",
            "in_app_browser", "view_image", "sleep_tool", "tool_suggest", "skill_mcp_dependency_install", "workspace_dependencies", "shell_snapshot"}


class Codex(Mind):
    title = "Codex"
    @staticmethod
    def connect():
        exe = find("codex")
        if not exe: raise KError("Codex is not installed")
        os.makedirs(power.HOME, exist_ok=True)
        # It refuses to start when told to turn off something it does not know, so ask first.
        try: r = subprocess.run([exe, "features", "list"], stdin=subprocess.DEVNULL, capture_output=True, text=True, cwd=power.HOME, env=env_for(exe), timeout=20)
        except subprocess.TimeoutExpired: raise KError("Codex did not answer in time")
        known = {l.split()[0] for l in r.stdout.splitlines() if l.strip()}
        if "shell_tool" not in known: raise KError("this version of Codex does not work with Wingmate. Update Codex and try again")
        r = Rpc(exe, ["app-server"] + [x for f in sorted(UNWANTED & known) for x in ("--disable", f)], "Codex")
        try: r.ask("initialize", {"clientInfo": {"name": "wingmate", "title": "Wingmate", "version": version}}); r.tell("initialized")
        except BaseException: r.quit(); raise
        return r
    @staticmethod
    def models():
        """The models of this account as (id, name), or None when nobody is signed in."""
        r = Codex.connect()
        try:
            a = r.ask("account/read")
            if not a.get("account") and a.get("requiresOpenaiAuth", True): return None
            return [(m["id"], m.get("displayName") or m["id"]) for m in r.ask("model/list").get("data") or [] if isinstance(m.get("id"), str) and m.get("hidden") is not True]
        finally: r.quit()
    def _open(self):
        r = self.connect(); self.turn = ""
        try:
            servers = {n: {"enabled": False} for n in (r.ask("config/read").get("config") or {}).get("mcp_servers") or {}}
            servers["wingmate"] = {"enabled": True, "command": sys.executable, "args": SERVER, "env": server_env(), "default_tools_approval_mode": "approve"}
            o = {"ephemeral": True, "sandbox": "read-only", "approvalPolicy": "never", "cwd": power.HOME, "developerInstructions": self.guide,
                 "config": {"mcp_servers": servers, "web_search": "disabled", "project_doc_max_bytes": 0}, **({"model": self.model} if self.model else {})}
            self.thread = (r.ask("thread/start", o, 30).get("thread") or {}).get("id")
            if not self.thread: raise KError("Codex did not start a conversation")
            # The user's other tools must stay out of this conversation.
            others = [s.get("name") or "?" for s in r.ask("mcpServerStatus/list", {"threadId": self.thread}, 30).get("data") or [] if s.get("name") != "wingmate" and s.get("runtimeStatus") != "disabled"]
            if others: raise KError("Codex would not leave out its other tools: " + ", ".join(others))
        except BaseException: r.quit(); raise
        return r
    def _on(self, m):
        p = m.get("params") or {}; i, k = p.get("item") or {}, m.get("method")
        if p.get("threadId") != self.thread or not self.running: return
        if k == "item/started" and i.get("type") == "mcpToolCall": self.event("working", i.get("tool") or "")
        elif k == "item/completed" and i.get("type") == "agentMessage" and i.get("text"): self.event("say", i["text"])
        elif k == "turn/completed":
            t = p.get("turn") or {}
            if self.turn and t.get("id") != self.turn: return
            ok = t.get("status") == "completed"; self.turn = ""; self._finish("done" if ok else "failed", "" if ok else (t.get("error") or {}).get("message") or "stopped")
    def _ask(self, t):
        self._live(); self.turn = ""
        # Low effort keeps a spoken conversation quick.
        o = {"threadId": self.thread, "input": [{"type": "text", "text": t}], "effort": "low", **({"model": self.model} if self.model else {})}
        self.turn = (self.rpc.ask("turn/start", o).get("turn") or {}).get("id") or ""
    def _stop(self): self.rpc.ask("turn/interrupt", {"threadId": self.thread, "turnId": self.turn}, 3)


TOOLS = ["apps", "look", "screenshot", "act", "routines", "save_routine", "run_routine", "show"]
OTHER_TOOLS = "run_shell_command,edit,write_file,read_file,read_many_files,notebook_edit,glob,grep_search,list_directory,web_fetch,web_search,agent,task,skill,save_memory"


def _permission(m):
    """Yes to Wingmate's own tools, no to everything else."""
    if m.get("method") != "session/request_permission": return None
    p = m.get("params") or {}; name = ((p.get("toolCall") or {}).get("_meta") or {}).get("toolName") or ""
    want = "allow_once" if name.startswith(("mcp__wingmate__", "mcp_wingmate_")) else "reject_once"
    o = next((o.get("optionId") for o in p.get("options") or [] if o.get("kind") == want), None)
    return {"outcome": {"outcome": "selected", "optionId": o} if o else {"outcome": "cancelled"}}


class Acp(Mind):
    def __init__(self, engine, *a): self.engine, self.title, self.session, self.said, self.fresh, self.at = engine, TITLES[engine], "", "", True, 0; super().__init__(*a)
    @staticmethod
    def setup(engine):
        """Leaves out everything but Wingmate's tools, for this conversation only. The user's own settings stay as they are."""
        common = ["--acp", "--allowed-mcp-server-names", "wingmate", "--extensions", "none"]
        def write(name, t):
            p = power.path(name)
            with open(p + ".new", "w") as f: f.write(t)
            os.replace(p + ".new", p); return p
        if engine == "qwen":
            # Otherwise the model first has to search for the tools.
            return common + ["--approval-mode", "default", "--allowed-tools", "mcp__wingmate", "--exclude-tools", OTHER_TOOLS], {"QWEN_CODE_SYSTEM_DEFAULTS_PATH": write("qwen-defaults.json", '{"tools":{"toolSearch":{"enabled":false}}}')}
        # Gemini does not even show a refused tool to the model. Naming only the server is not enough: the tools are then listed but refused.
        names = ", ".join(f'"mcp_wingmate_{t}"' for t in TOOLS)
        p = write("gemini-policy.toml", f'[[rule]]\ntoolName = "*"\ndecision = "deny"\npriority = 1\n[[rule]]\ntoolName = [{names}]\ndecision = "allow"\npriority = 900\n')
        # It only starts tools in a trusted folder, and this one is Wingmate's own.
        return common + ["--admin-policy", p], {"GEMINI_CLI_TRUST_WORKSPACE": "true"}
    @staticmethod
    def connect(engine, tools):
        title, exe = TITLES[engine], find(engine)
        if not exe: raise KError(f"{title} is not installed")
        args, env = Acp.setup(engine); r = Rpc(exe, args, title, env, _permission)
        try:
            r.ask("initialize", {"protocolVersion": 1, "clientInfo": {"name": "wingmate", "version": version}, "clientCapabilities": {"fs": {"readTextFile": False, "writeTextFile": False}, "terminal": False}}, 30)
            server = {"name": "wingmate", "command": sys.executable, "args": SERVER, "env": [{"name": k, "value": v} for k, v in server_env().items()]}
            s = r.ask("session/new", {"cwd": power.HOME, "mcpServers": [server] if tools else []}, 30)
            if not s.get("sessionId"): raise KError(f"{title} did not start a conversation")
            return r, s["sessionId"], [(m["modelId"], m.get("name") or m["modelId"]) for m in (s.get("models") or {}).get("availableModels") or [] if isinstance(m.get("modelId"), str)]
        except BaseException: r.quit(); raise
    @staticmethod
    def models(engine): r, _, l = Acp.connect(engine, False); r.quit(); return l
    def _open(self):
        r, self.session, _ = self.connect(self.engine, True); self.fresh = True
        self.at = time.time() + 1.5  # the tools join a moment after the conversation starts, and nothing tells when
        try:
            if self.model: r.ask("session/set_model", {"sessionId": self.session, "modelId": self.model})
        except BaseException: r.quit(); raise
        return r
    def _speak(self):
        """The words come in pieces; they are read out once something else follows."""
        t, self.said = self.said.strip(), ""
        if t: self.event("say", t)
    def _on(self, m):
        p = m.get("params") or {}; u = p.get("update") or {}
        if not self.running or m.get("method") != "session/update" or p.get("sessionId") != self.session: return
        if u.get("sessionUpdate") == "agent_message_chunk": self.said += (u.get("content") or {}).get("text") or ""
        elif u.get("sessionUpdate") == "tool_call":
            self._speak(); n = (u.get("_meta") or {}).get("toolName") or u.get("title") or ""
            self.event("working", n.replace("mcp__wingmate__", "").replace("mcp_wingmate_", "").replace(" (wingmate MCP Server)", ""))
    def _ask(self, t):
        self.said = ""; self._live(); n = self.count; time.sleep(max(0, self.at - time.time()))
        # There is no place for instructions, so they come with the first request.
        full = f"[How to act in this conversation]\n{self.guide}\n[The user's first request]\n{t}" if self.fresh else t; self.fresh = False
        def over(m):
            if not self.running or self.count != n: return
            why, e = (m.get("result") or {}).get("stopReason"), m.get("error")
            if why == "end_turn": self._speak(); self._finish("done", "")
            else: self._finish("failed", "stopped" if why == "cancelled" else one_line((e.get("message") if isinstance(e, dict) else None) or why or f"{self.title} stopped", 200))
        self.rpc.post("session/prompt", {"sessionId": self.session, "prompt": [{"type": "text", "text": full}]}, lambda m: self.jobs.put(lambda: over(m)))
    def _stop(self): self.rpc.tell("session/cancel", {"sessionId": self.session})
    def _use(self, m):
        self.model = m
        if m and self.rpc: self.rpc.ask("session/set_model", {"sessionId": self.session, "modelId": m})


# ---- what can answer on this computer

def look():
    """Returns ([(pick, title)], note). Asks the programs themselves, so it takes a few seconds."""
    def claude(): return [("haiku", "Haiku: fastest"), ("sonnet", "Sonnet: balanced"), ("opus", "Opus: most capable")] if find("claude") else [], ""
    def codex():
        if not find("codex"): return [], ""
        m = Codex.models()
        return (m, "") if m is not None else ([], "Codex is installed but not signed in.")
    def acp(e): return ((Acp.models(e) or [("", TITLES[e])]) if find(e) else [], "")
    def local(e):
        try:
            with urllib.request.urlopen(ADDRESSES[e] + "/models", timeout=2) as r: return [(n, n) for n in chat_models(r.read()) or []], ""
        except (OSError, ValueError): return [], ""
    def run(e):
        try: return {"claude": claude, "codex": codex}[e]() if e in ("claude", "codex") else acp(e) if e in ("qwen", "gemini") else local(e)
        except Exception as x: return [], f"{TITLES[e]} is installed but not ready: {one_line(str(x).replace(TITLES[e] + ': ', ''), 90)}"
    order = [e for e in TITLES if e != "own"]
    with ThreadPoolExecutor(len(order)) as pool: got = list(pool.map(run, order))
    return [((e, m), t) for e, (l, _) in zip(order, got) for m, t in l], " ".join(n for _, n in got if n)
