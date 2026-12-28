"""The model behind the small window: a command-line AI, or anything with an OpenAI-style API (Ollama, LM Studio, llama.cpp, vLLM, ...)."""
import copy, json, os, queue, re, subprocess, sys, threading, urllib.error, urllib.request
from . import minds
from .core import *

_PERSONA = """You are Wingmate, helping the user at their Linux computer by voice. Answer in the user's language, in one or two short spoken sentences, \
without markdown. When a request needs work on the computer, %s Requests may come from speech recognition: if one makes no sense, ask instead of guessing. \
Start acting at once when the request is clear. "This" and "here" mean the front app named in the message. \
People talk casually and mix languages, such as "tolong search-in" or "yang tadi aja": take it as meant, and answer in the same relaxed tone. \
A new message during your work changes or replaces the request; do not start over what is already done. \
When the user wants to keep or repeat what you just did, use save_routine; they can then start it from the Routines button."""
PERSONA = _PERSONA % 'first say in a few words what you will do ("Oke, saya buka Firefox"), then do it, then say briefly how it went.'
# Small models stop after announcing, so they have to start with the tool.
DIRECT = _PERSONA % "call the tool in your very first reply, without announcing it. After the result, say briefly how it went."
# Smaller models do much better with one worked example.
LESSON = """IMPORTANT: you know nothing about this computer until a tool tells you. Before you answer anything about it, call a tool in this turn: \
apps for what is running, look for what a window shows, act to do something. Never answer such a question from memory and never invent names. \
Never claim something was done unless a tool result shows it. Always name the app. Example, to write a note: \
call act with {"app":"gedit","steps":[{"do":"open","app":"gedit"},{"do":"type","text":"Beli susu"}]}. \
If a label is not found, call look with {"app":"gedit"} and use an id from the result. Keep answers short."""
# Added to the request itself: as a message of its own it made Qwen send broken tool calls.
NUDGE = "\n\n[Automatic check: nothing has been done yet, because no valid tool call arrived. Call the right tool in this very reply, without announcing it.]"
CLAIM_WORK = "Does the assistant say in this reply that it did, is doing or will now do something on the computer itself, such as opening, typing, clicking, saving, sending or playing? Describing what is on the screen, or what the user can do, does not count."
CLAIM_ANY = "Does the assistant say in this reply that it did, is doing or will now do something on the computer, or does it state anything about what is on or running on the computer?"


def child_env(): return {**os.environ, "WINGMATE_CHILD": "1", "PYTHONPATH": os.path.dirname(os.path.dirname(os.path.abspath(__file__)))}


class Settings:
    def __init__(self, d):
        self.api, self.model, self.key_file = d.get("api"), d.get("model"), d.get("apiKeyFile")
        self.vision, self.context, self.speak = bool(d.get("vision")), min(max(int(d.get("context", 40000)), 6000), 2_000_000), d.get("speak", True)
        self.language = d.get("language") or (os.environ.get("LC_ALL") or os.environ.get("LANG") or "en").split(".")[0].replace("_", "-"); self.whisper = d.get("whisper") or {}
        self.brain = d.get("brain")
    @property
    def id(self): return self.language.lower().startswith("id")
    def say(self, id_, en): return id_ if self.id else en
    @property
    def pick(self):
        p = parse_pick(self.brain)
        if p and p[0] != "own": return p
        if self.api: return "own", self.model or ""
        return ("codex", "") if not minds.find("claude") and minds.find("codex") else ("claude", self.model or "sonnet")
    def choose(self, p): self.brain = None if p[0] == "own" else pick_id(p); return self.brain


def make(settings, guide, event):
    """event(kind, text): working, say, done or failed."""
    e, m = settings.pick
    if e == "claude": return CliBrain(settings, m, event)
    if e == "codex": return minds.Codex(m, f"{PERSONA}\n\n{guide}", event)
    if e in ("qwen", "gemini"): return minds.Acp(e, m, f"{PERSONA}\n\n{guide}", event)
    s = copy.copy(settings)
    # A program on this computer needs no key, so the user's own is not sent to it.
    if e != "own": s.api, s.model, s.key_file, s.vision = ADDRESSES[e], m, None, False
    return ApiBrain(s, guide, event)


class CliBrain:
    """A command-line AI process that stays warm. It gets Wingmate's tools and nothing else: no shell, no files."""
    def __init__(self, s, model, event): self.s, self.model, self.event, self.p, self.busy, self.err, self.turn, self.lock, self.asked = s, model, event, None, False, "", 0, threading.RLock(), None
    def start(self):
        if self.p and self.p.poll() is None: return
        exe = minds.find("claude")
        if not exe: raise KError("Claude Code is not installed. Install it, or choose another AI under Setup")
        mcp = json.dumps({"mcpServers": {"wingmate": {"command": sys.executable, "args": minds.SERVER, "env": minds.server_env()}}})
        home = os.path.expanduser("~/.local/share/wingmate"); os.makedirs(home, exist_ok=True); self.err = ""
        self.p = subprocess.Popen([exe, "-p", "--restricted", "--tools", "", "--strict-mcp-config", "--mcp-config", mcp, "--allowedTools", "mcp__wingmate", "--model", self.model or "sonnet",
                                   "--append-system-prompt", PERSONA, "--no-session-persistence", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose"],
                                  stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, cwd=home, env=minds.env_for(exe), text=True)
        p = self.p; e = threading.Thread(target=self._errors, args=(p,), daemon=True); e.start(); threading.Thread(target=self._read, args=(p, e), daemon=True).start()
    def _errors(self, p):
        for l in p.stderr: self.err = (self.err + l)[-500:]
    def _finish(self, kind, t, p=None):
        """With a process, only a request that this very process was given can end."""
        with self.lock:
            if p and self.asked is not p: return
            was, self.busy, self.asked = self.busy, False, None
        if was: self.event(kind, t)
    def _read(self, p, errors):
        for l in p.stdout:
            try: m = json.loads(l)
            except ValueError: continue
            if m.get("type") == "assistant":
                for c in m["message"].get("content") or []:
                    if c.get("text"): self.event("say", c["text"])
                    if c.get("name"): self.event("working", c["name"].replace("mcp__wingmate__", ""))
            elif m.get("type") == "result":
                bad = m.get("is_error") or m.get("subtype") != "success"; self._finish("failed" if bad else "done", m.get("result") or "stopped", p)
        p.wait(); errors.join(2)  # the reason may arrive last
        self._finish("failed", self.err.strip() or "The AI stopped unexpectedly", p)
    def _write(self, m): self.p.stdin.write(json.dumps(m) + "\n"); self.p.stdin.flush()
    def warm(self):
        def go():
            try:
                with self.lock: self.start()
            except (KError, OSError): pass
        threading.Thread(target=go, daemon=True).start()
    def use(self, m):
        self.model = m
        if self.p and self.p.poll() is None:
            try: self._write({"type": "control_request", "request_id": os.urandom(8).hex(), "request": {"subtype": "set_model", "model": m}})
            except OSError: pass
    def ask(self, t):
        self.busy = True; self.turn += 1
        try:
            with self.lock: self.start(); self.asked = self.p; self._write({"type": "user", "message": {"role": "user", "content": t}})
        except (KError, OSError) as e: self._finish("failed", str(e))
    def interrupt(self):
        p, n = self.p, self.turn
        if not self.busy or not p: return
        try: self._write({"type": "control_request", "request_id": os.urandom(8).hex(), "request": {"subtype": "interrupt"}})
        except OSError: return
        t = threading.Timer(3, lambda: self.busy and self.turn == n and self.p is p and p.terminate()); t.daemon = True; t.start()
    def quit(self):
        if self.p: p, self.p = self.p, None; p.terminate()


class Tools:
    """Runs `wingmate mcp` and calls its tools, just as an outside agent would."""
    def __init__(self):
        self.p = subprocess.Popen([sys.executable, "-m", "wingmate", "mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, env=child_env(), text=True); self.n, self.q = 0, queue.Queue()
        threading.Thread(target=self._read, daemon=True).start()
    def _read(self):
        for l in self.p.stdout: self.q.put(json.loads(l))
        self.q.put(None)
    def request(self, method, params, timeout=240):
        self.n += 1; self._send({"id": self.n, "method": method, "params": params})
        while True:
            try: m = self.q.get(timeout=timeout)
            except queue.Empty: raise KError("the tool took too long")
            if m is None: raise KError("Wingmate's tools stopped")
            if m.get("id") == self.n:
                if "result" not in m: raise KError("tool error")
                return m["result"]
    def _send(self, m): self.p.stdin.write(json.dumps({"jsonrpc": "2.0", **m}) + "\n"); self.p.stdin.flush()
    def cancel(self): self._send({"method": "notifications/cancelled", "params": {"requestId": self.n}})
    def quit(self): self.p.stdin.close()


class ApiBrain:
    def __init__(self, s, guide, event): self.s, self.guide, self.event, self.tools, self.list, self.talk, self.busy, self.stop = s, guide, event, None, [], [], False, False
    def warm(self): pass
    def use(self, m): self.s.model = m
    def start(self):
        if self.tools and self.tools.p.poll() is None: return
        self.tools = Tools(); self.tools.request("initialize", {}, 15)
        self.list = [{"type": "function", "function": {"name": t["name"], "description": t.get("description", ""), "parameters": t["inputSchema"]}}
                     for t in self.tools.request("tools/list", {}, 15)["tools"] if self.s.vision or t["name"] != "screenshot"]
        if not self.talk: self.talk = [{"role": "system", "content": f"{DIRECT}\n\n{self.guide}\n\n{LESSON}"}]
    def ask(self, t): self.busy, self.stop = True, False; threading.Thread(target=self._ask, args=(t,), daemon=True).start()
    def _ask(self, t):
        kind = "done"
        try: self.start(); self.talk.append({"role": "user", "content": t}); out = self._turn()
        except Exception as e: kind, out = "failed", "stopped" if self.stop else str(e); self._repair()
        self.busy = False; self.event(kind, out)
    def _repair(self):
        """A stopped turn may leave a call without its result, which the next request would trip over."""
        while self.talk and self.talk[-1]["role"] not in ("user", "system"): self.talk.pop()
        if self.talk and self.talk[-1]["role"] == "user": self.talk.append({"role": "assistant", "content": "(stopped)"})
    def interrupt(self):
        if self.busy:
            self.stop = True
            if self.tools:
                try: self.tools.cancel()
                except OSError: pass
    def quit(self):
        self.stop = True
        if self.tools: self.tools.quit()
    def _unproven(self, request, reply, looked):
        """Small models like to announce or even claim work without doing it. A separate short question judges the reply, since the model defends its own."""
        q = f"Request: {request}\n\nReply: {reply}\n\n{CLAIM_WORK if looked else CLAIM_ANY} Asking the user a question is not a claim. Answer with only YES or NO."
        v = spoken(self._post([{"role": "user", "content": q}], False).get("content")).upper(); words = re.findall(r"[A-Z]+", v)
        return "YES" in words or "NO" not in words
    def _reminded(self):
        i = max(i for i, x in enumerate(self.talk) if x["role"] == "user" and isinstance(x["content"], str)); t = list(self.talk); t[i] = {**t[i], "content": t[i]["content"] + NUDGE}; return t
    def _turn(self):
        used, misses = set(), 0; request = self.talk[-1]["content"]
        for _ in range(30):
            if self.stop: raise KError("stopped")
            m = self._post(self._reminded() if misses else self.talk, True)
            if self.stop: raise KError("stopped")
            t, calls = spoken(m.get("content")), m.get("tool_calls") or []
            idle = not calls and not used & {"act", "run_routine"}
            if not calls and not t and not idle: raise KError("the model gave no answer")
            # An empty reply is usually a tool call that the server could not read.
            if idle and (not t or self._unproven(request, t, bool(used))):
                misses += 1
                if misses > 2: raise KError("nothing was done. The model answered without using its tools. Try saying it differently.")
                continue
            if calls: misses = 0
            self.talk.append({"role": "assistant", "content": t, **({"tool_calls": calls} if calls else {})})
            # Words next to a call announce it, so they can be said at once.
            if t: self.event("say", t)
            if not calls: return t
            pics = []
            for c in calls:
                f = c.get("function") or {}; name = f.get("name", ""); out = "stopped by the user"
                if not self.stop:
                    self.event("working", name)
                    try:
                        args = arguments(f.get("arguments")); used.add(name)  # unreadable arguments mean nothing ran
                        r = self.tools.request("tools/call", {"name": name, "arguments": args})
                        out = ("ERROR: " if r.get("isError") else "") + "".join(p.get("text", "") for p in r["content"])
                        pics += [{"type": "image_url", "image_url": {"url": "data:image/jpeg;base64," + p["data"]}} for p in r["content"] if "data" in p]
                    except KError as e: out = f"ERROR: {e}"
                self.talk.append({"role": "tool", "tool_call_id": c.get("id", ""), "name": name, "content": out[:self.s.context // 2]})
            if pics: self.talk.append({"role": "user", "content": [{"type": "text", "text": "The picture(s) from that tool:"}, *pics]})
        raise KError("too many steps for one request")
    def _post(self, talk, tools):
        if not self.s.model: raise KError("config.json: set model, such as qwen3:30b")
        h = {"Content-Type": "application/json"}
        if self.s.key_file:
            try:
                with open(os.path.expanduser(self.s.key_file)) as f: h["Authorization"] = "Bearer " + f.read().strip()
            except OSError: raise KError(f"cannot read the key file {self.s.key_file}")
        body = json.dumps({"model": self.s.model, "messages": trimmed(talk, self.s.context), **({"tools": self.list} if tools else {}), "stream": False}).encode()
        try:
            with urllib.request.urlopen(urllib.request.Request(self.s.api.rstrip("/") + "/chat/completions", body, h), timeout=180) as r: return json.load(r)["choices"][0]["message"]
        except urllib.error.HTTPError as e: raise KError(f"the model answered {e.code}: {one_line(e.read().decode(errors='replace'), 200)}")
        except (OSError, ValueError, KeyError, IndexError) as e: raise KError(f"cannot reach the model at {self.s.api}: {e}")
