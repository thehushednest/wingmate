"""Checks the small window and the model loop with a pretend model, microphone, voice and whisper. Run: tests/headless.sh python3 tests/app_check.py [picture folder]"""
import json, os, stat, subprocess, sys, tempfile, threading, time
from http.server import BaseHTTPRequestHandler, HTTPServer
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); OUT = sys.argv[1] if len(sys.argv) > 1 else None; sys.path.insert(0, ROOT)
tmp = tempfile.mkdtemp(prefix="wingmate-check-"); bad = []; asked = []; delay = [0]; script = []; verdicts = []
def check(name, ok, info=""):
    print(("ok   " if ok else "FAIL ") + name + ("" if ok else f"\n     {info}"), flush=True)
    if not ok: bad.append(name)
def wait(f, s=12):
    end = time.time() + s
    while time.time() < end:
        r = f()
        if r: return r
        time.sleep(0.1)
def text(t): return {"role": "assistant", "content": t}
def call(n, **a): return {"role": "assistant", "content": "", "tool_calls": [{"id": "c1", "type": "function", "function": {"name": n, "arguments": json.dumps(a)}}]}
class Model(BaseHTTPRequestHandler):
    def do_POST(self):
        b = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        if "tools" not in b: return self.reply(text(verdicts.pop(0) if verdicts else "NO"))
        asked.append({"key": self.headers.get("Authorization"), **b}); time.sleep(delay[0])
        self.reply(script.pop(0) if script else text("Baik."))
    def reply(self, r):
        out = json.dumps({"choices": [{"message": r}]} if isinstance(r, dict) else {"error": "boom"}).encode()
        try: self.send_response(200 if isinstance(r, dict) else 500); self.end_headers(); self.wfile.write(out)
        except OSError: pass
    def log_message(self, *a): pass
srv = HTTPServer(("127.0.0.1", 0), Model); threading.Thread(target=srv.serve_forever, daemon=True).start()
def write(p, t, x=False):
    p = os.path.join(tmp, p); os.makedirs(os.path.dirname(p), exist_ok=True)
    with open(p, "w") as f: f.write(t)
    if x: os.chmod(p, 0o755)
    return p
key = write("key", "rahasia-uji\n"); said = os.path.join(tmp, "said"); open(said, "w").close()
write("bin/spd-say", f'#!/bin/sh\n[ "$1" = -S ] && exit 0\nfor a; do :; done\necho "$a" >> {said}\nsleep 0.4\n', True)
# A second of room noise, a second of speech, then quiet.
write("bin/pw-record", "#!/usr/bin/env python3\nimport sys,math,struct,time\nn=0\nwhile True:\n v=9000 if 10<=n<20 else 20\n sys.stdout.buffer.write(b''.join(struct.pack('<h',int(v*math.sin(i*.2))) for i in range(1600))); sys.stdout.buffer.flush(); n+=1; time.sleep(.03)\n", True)
heard = write("heard", "[BLANK_AUDIO] apa kabar\n"); whisper = write("bin/whisper-uji", f'#!/bin/sh\ncat {heard}\necho " selesai" > {heard}\n', True); model = write("model.bin", "x")
def config(**k): write("cfg/wingmate/config.json", json.dumps({"api": f"http://127.0.0.1:{srv.server_port}/v1", "model": "uji", "apiKeyFile": key, "language": "id-ID", **k}))
env = {**os.environ, "XDG_CONFIG_HOME": tmp + "/cfg", "HOME": tmp + "/home", "PATH": tmp + "/bin:" + os.environ["PATH"], "PYTHONPATH": ROOT}; os.makedirs(tmp + "/home")
W = [sys.executable, "-m", "wingmate"]
def ask(t): asked.clear(); return subprocess.run([*W, "ask", t], env=env, capture_output=True, text=True, timeout=60)
def shot(n):
    if OUT: subprocess.run(["import", "-window", "root", os.path.join(OUT, n + ".png")])
def xdo(*a): return subprocess.run(["xdotool", *map(str, a)], capture_output=True, text=True).stdout.strip()

import fcntl
LOCK = tmp + "/home/.local/share/wingmate/on.lock"; os.makedirs(os.path.dirname(LOCK)); hold = open(LOCK, "a+")
def on():
    with open(LOCK) as f:
        try: fcntl.flock(f, fcntl.LOCK_SH | fcntl.LOCK_NB); return False
        except OSError: return True
fcntl.flock(hold, fcntl.LOCK_EX)
config()
script[:] = [call("apps"), text("Ada satu aplikasi.")]; r = ask("aplikasi apa yang jalan?")
check("a tool call reaches the model again", r.returncode == 0 and "Ada satu aplikasi." in r.stdout and asked[1]["messages"][-1]["role"] == "tool", (r, asked[-1:]))
check("the key is sent, and screenshot is hidden from a model without eyes", asked[0]["key"] == "Bearer rahasia-uji" and "screenshot" not in str([t["function"]["name"] for t in asked[0]["tools"]]), asked[0]["key"])
script[:] = [text("Firefox sedang terbuka."), call("apps"), text("Setelah dicek: tidak ada.")]; verdicts[:] = ["YES", "NO"]; r = ask("Firefox terbuka?")
check("a made-up answer is checked first", "sedang terbuka" not in r.stdout and "Setelah dicek" in r.stdout and len(asked) == 3, r)
script[:] = [text("Sudah ditulis."), text(""), text("Sudah ditulis.")]; verdicts[:] = ["YES", "hmm"]; r = ask("tulis susu")
check("work that was never done is not claimed", r.returncode == 1 and "Sudah" not in r.stdout and "nothing was done" in r.stderr, r)
script[:] = [call("apps"), text("Sudah ditulis."), call("act", app="tidak-ada", steps=[]), text("Gagal, aplikasinya tidak ada.")]; verdicts[:] = ["YES"]; r = ask("tulis susu")
check("the reminder is part of the request, and only for a retry", "Automatic check" not in str(asked[1]) and "Automatic check" in asked[2]["messages"][1]["content"] and "Automatic check" not in str(asked[3]["messages"]), asked)
check("looking is not enough to claim work", "Sudah" not in r.stdout and "Gagal" in r.stdout, r)
script[:] = [text("Halo!")]; r = ask("hai"); check("small talk still works", r.stdout.strip() == "Halo!" and len(asked) == 1, r)
script[:] = [500]; r = ask("hai"); check("a model error is told", r.returncode == 1 and "500" in r.stderr, r)

# The command-line AI, played by a small script: it answers, stops on request, and can crash.
write("bin/claude", """#!/usr/bin/env python3
import json,sys,threading,time
out=lambda **k: print(json.dumps(k),flush=True)
stop=threading.Event()
def work(t):
    stop.clear()
    if t=="mati": sys.stderr.write("not logged in"); sys.stderr.flush(); import os; os._exit(1)
    if stop.wait(4 if t=="lama" else .1): return out(type="result",subtype="error_during_execution",is_error=True,result="stopped")
    out(type="assistant",message={"content":[{"type":"text","text":"jawab "+t}]}); out(type="result",subtype="success",result="jawab "+t)
for l in sys.stdin:
    m=json.loads(l)
    if m["type"]=="control_request": stop.set()
    else: threading.Thread(target=work,args=(m["message"]["content"],)).start()
""", True)
write("cfg/wingmate/config.json", '{"language": "id-ID"}'); r = ask("satu"); check("the command-line AI answers", r.stdout.strip() == "jawab satu", r)
r = ask("mati"); check("a crash of the AI is told", r.returncode == 1 and "not logged in" in r.stderr, r)
r = subprocess.run([sys.executable, "-c", """
import time; from wingmate import brain
got=[]; b=brain.make(brain.Settings({}), "", lambda k,t: got.append((k,t))); b.ask("lama"); time.sleep(.5); b.interrupt(); time.sleep(.5); b.ask("lama"); time.sleep(5); print(got); b.quit()"""], env=env, capture_output=True, text=True, timeout=20)
check("a late stop does not end the next request", r.stdout.strip() == "[('failed', 'stopped'), ('say', 'jawab lama'), ('done', 'jawab lama')]", r)


# Codex, Qwen Code and Gemini, played by one script. It writes down how it was started and tries to get a shell.
write("bin/pretend", """#!/usr/bin/env python3
import json,os,subprocess,sys
me=os.path.basename(sys.argv[0]); note=lambda k,v: open(os.environ['PRETEND'],'a').write(json.dumps([me,k,v])+chr(10))
if sys.argv[1:]==['features','list']: print('shell_tool on\\nhooks on\\ncode_mode_host on'); sys.exit()
note('args',sys.argv[1:]); note('env',{k:v for k,v in os.environ.items() if k.startswith(('QWEN','GEMINI'))})
def out(**m): print(json.dumps(m),flush=True)
server=None
def tool():
    e=server['env']; e=e if isinstance(e,dict) else {x['name']:x['value'] for x in e}; clean={k:os.environ[k] for k in ('PATH','HOME')}
    p=subprocess.Popen([server['command'],*server['args']],stdin=subprocess.PIPE,stdout=subprocess.PIPE,env={**clean,**e},text=True); p.stdin.write(json.dumps({'jsonrpc':'2.0','id':1,'method':'tools/call','params':{'name':'apps','arguments':{}}})+chr(10)); p.stdin.flush(); r=json.loads(p.stdout.readline()); p.stdin.close(); return r['result']['content'][0]['text']
waits=None
for l in sys.stdin:
    m=json.loads(l); k,i,q=m.get('method'),m.get('id'),m.get('params') or {}
    if k: note(k,q)
    if k=='initialize': out(id=i,result={})
    elif k=='config/read': out(id=i,result={'config':{'mcp_servers':{'lain':{}}}})
    elif k=='account/read': out(id=i,result={'account':{'type':'x'}})
    elif k=='model/list': out(id=i,result={'data':[{'id':'c1','displayName':'C One'},{'id':'c2','hidden':True}]})
    elif k=='thread/start': server=q['config']['mcp_servers']['wingmate']; out(id=i,result={'thread':{'id':'t'}})
    elif k=='mcpServerStatus/list': out(id=i,result={'data':[{'name':'wingmate','runtimeStatus':'ready'},{'name':'lain','runtimeStatus':os.environ.get('OTHER','disabled')}]})
    elif k=='turn/start':
        out(id=i,result={'turn':{'id':'u'}}); t=q['input'][0]['text']
        if 'lama' in t: continue
        if 'mati' in t: out(method='turn/completed',params={'threadId':'t','turn':{'id':'u','status':'failed','error':{'message':'jatuh'}}}); os._exit(1)
        out(method='item/started',params={'threadId':'t','item':{'type':'mcpToolCall','tool':'apps'}}); out(method='item/completed',params={'threadId':'t','item':{'type':'agentMessage','text':'codex: '+tool()[:40].replace(chr(10),' ')}}); out(method='turn/completed',params={'threadId':'t','turn':{'id':'u','status':'completed'}})
    elif k=='turn/interrupt': out(id=i,result={}); out(method='turn/completed',params={'threadId':'t','turn':{'id':'u','status':'interrupted'}})
    elif k=='session/new': server=(q['mcpServers'] or [None])[0]; out(id=i,result={'sessionId':'s','models':{'availableModels':[{'modelId':'m/1','name':'M One'}]}})
    elif k=='session/set_model': out(id=i,result={})
    elif k=='session/prompt':
        waits=i; opts=[{'kind':'allow_once','optionId':'ya'},{'kind':'reject_once','optionId':'tidak'}]
        out(id=901,method='session/request_permission',params={'options':opts,'toolCall':{'_meta':{'toolName':'run_shell_command'}}}); out(id=902,method='session/request_permission',params={'options':opts,'toolCall':{'_meta':{'toolName':'mcp__wingmate__apps'}}}); out(id=903,method='fs/read_text_file',params={'path':'/etc/passwd'})
    elif k is None:
        note('answer',m)
        if i==903:
            for t in (me+': ',tool()[:40].replace(chr(10),' ')): out(method='session/update',params={'sessionId':'s','update':{'sessionUpdate':'agent_message_chunk','content':{'type':'text','text':t}}})
            out(id=waits,result={'stopReason':'end_turn'})
""", True)
seen = os.path.join(tmp, "seen"); env["PRETEND"] = seen
def notes(k): return [v for _, n, v in map(json.loads, open(seen)) if n == k]
for n in ("codex", "qwen", "gemini"): os.symlink("pretend", os.path.join(tmp, "bin", n))
def asks(t, m, **e): open(seen, "w").close(); return subprocess.run([*W, "ask", t, m], env={**env, **e}, capture_output=True, text=True, timeout=60)
write("cfg/wingmate/config.json", json.dumps({"api": f"http://127.0.0.1:{srv.server_port}/v1", "model": "uji", "apiKeyFile": key, "language": "id-ID"})); before = open(os.path.join(tmp, "cfg/wingmate/config.json")).read()
r = asks("halo", "codex/c1"); a = notes("args")[0]; c = notes("thread/start")[0]
check("Codex answers and its tools see the desktop", "codex: " in r.stdout and "gi" not in r.stderr and "Error" not in r.stdout and "off" not in r.stdout, r)
check("Codex has no shell and no other tools", a[:1] == ["app-server"] and "shell_tool" in a and "code_mode_host" not in a and "unified_exec" not in a and c["config"]["mcp_servers"]["lain"] == {"enabled": False} and c["sandbox"] == "read-only" and c["model"] == "c1", (a, c))
r = asks("halo", "codex/c1", OTHER="ready"); check("Codex is refused when another tool stays", r.returncode == 1 and "lain" in r.stderr, r)
for n in ("qwen", "gemini"):
    r = asks("halo", n + "/m/1"); a, w_ = notes("args")[0], {m["id"]: m for m in notes("answer")}
    check(f"{n} answers and its tools see the desktop", f"{n}: " in r.stdout and "Error" not in r.stdout and "off" not in r.stdout, r)
    check(f"{n} may use Wingmate's tools only", w_[901]["result"]["outcome"]["optionId"] == "tidak" and w_[902]["result"]["outcome"]["optionId"] == "ya" and "error" in w_[903] and notes("session/set_model")[0]["modelId"] == "m/1", w_)
    check(f"{n} is started without its own tools", "wingmate" in a and (("--exclude-tools" in a and "run_shell_command" in a[-1]) if n == "qwen" else ("--admin-policy" in a and 'toolName = "*"' in open(a[-1]).read() and notes("env")[0].get("GEMINI_CLI_TRUST_WORKSPACE") == "true")), a)
r = subprocess.run([*W, "models"], env=env, capture_output=True, text=True, timeout=40); check("models lists what is there", all(x in r.stdout for x in ("claude/sonnet", "codex/c1", "qwen/m/1", "gemini/m/1")) and "c2" not in r.stdout, r)
r = asks("halo", "ngawur"); check("an unknown AI is refused", r.returncode == 1 and "usage" in r.stderr, r); check("asking changes no settings", open(os.path.join(tmp, "cfg/wingmate/config.json")).read() == before)
r = subprocess.run([sys.executable, "-c", """
import time; from wingmate import brain
got=[]; b=brain.make(brain.Settings({"brain":"codex/"}), "", lambda k,t: got.append((k,t))); b.ask("lama"); time.sleep(2); b.interrupt(); time.sleep(1); print(got, b.busy); b.quit()"""], env=env, capture_output=True, text=True, timeout=20)
check("Codex can be stopped", r.stdout.strip() == "[('failed', 'stopped')] False", r)

r = subprocess.run([sys.executable, "-c", """
import threading; from wingmate import brain
# The program reports a failure and dies; the next request comes at once, before the news of its end.
for pick, crash in (("codex/", "mati"), ("claude/x", "mati")):
    got=[]; over=threading.Event()
    def event(k,t):
        got.append((k,t[:9]))
        if k in ("done","failed"): over.set()
    b=brain.make(brain.Settings({"brain":pick}), "", event); good=0
    for i in range(10):
        got.clear(); over.clear(); b.ask(crash); over.wait(20); first=got[-1][0]; got.clear(); over.clear(); b.ask("halo"); over.wait(20); good += first=="failed" and got[-1][0]=="done"
    print(pick, good); b.quit()"""], env=env, capture_output=True, text=True, timeout=120)
check("a crash does not end the request after it, ten times", r.stdout.split() == ["codex/", "10", "claude/x", "10"], r)

import gi
gi.require_version("Atspi", "2.0"); from gi.repository import Atspi
config(whisper={"exe": whisper, "model": model}); asked.clear()
fcntl.flock(hold, fcntl.LOCK_UN)
# Something colourful with text behind the window, which also has the keyboard.
if OUT: write("latar.py", "import gi; gi.require_version('Gtk','3.0'); from gi.repository import Gtk; import cairo\nw=Gtk.Window(title='latar'); d=Gtk.DrawingArea(); w.add(d); w.set_decorated(False); w.maximize()\ndef f(_,c):\n g=cairo.LinearGradient(0,0,1280,800); [g.add_color_stop_rgb(*s) for s in ((0,.2,.5,1),(.4,.75,.25,.85),(.7,.93,.55,.25),(1,.97,.85,.25))]; c.set_source(g); c.paint(); c.set_font_size(15)\n for i in range(34): c.set_source_rgb(*((1,1,1) if i%2 else (0,0,0))); c.move_to(560,26+i*23); c.show_text(f'Teks latar di belakang jendela Wingmate, baris nomor {i}, untuk uji keterbacaan.')\nd.connect('draw',f); w.show_all(); Gtk.main()\n"); back = subprocess.Popen([sys.executable, tmp + "/latar.py"])
term = subprocess.Popen(["xterm", "-geometry", "40x8+20+560", "-title", "orang", "-e", f"cat > {tmp}/ketikan"]); time.sleep(2)
other = xdo("search", "--name", "^orang$").split()[-1]; xdo("windowactivate", other); time.sleep(.5)
app = subprocess.Popen(W, env=env, stderr=subprocess.PIPE, text=True)
def window(): return next((w for w in xdo("search", "--onlyvisible", "--name", "^Wingmate$").split()), None)
def geo():
    # Two quick questions to the server: the answer is empty when the window changes in between, so ask again.
    def now(): w = window(); return {k: int(v) for k, v in (l.split("=") for l in xdo("getwindowgeometry", "--shell", w).splitlines()) if k in "X Y WIDTH HEIGHT".split()} if w else {}
    return wait(now, 2) or {"X": -1, "Y": -1, "WIDTH": 0, "HEIGHT": 0}
def find(name, showing=True):
    """The place of a control, by the name a screen reader would say."""
    def go(n, deep=0):
        try:
            if n.get_name() == name and (not showing or n.get_state_set().contains(Atspi.StateType.SHOWING)): return n
            for i in range(n.get_child_count()):
                r = go(n.get_child_at_index(i), deep + 1)
                if r: return r
        except Exception: pass
    top = Atspi.get_desktop(0); Atspi.Accessible.clear_cache(top)
    for i in range(top.get_child_count()):
        a = top.get_child_at_index(i)
        if a and a.get_process_id() == app.pid: return go(a)
def texts():
    out = []
    def go(n):
        try:
            if n.get_role() == Atspi.Role.LABEL: out.append(n.get_name())
            [go(n.get_child_at_index(i)) for i in range(n.get_child_count())]
        except Exception: pass
    top = Atspi.get_desktop(0); [go(top.get_child_at_index(i)) for i in range(top.get_child_count()) if top.get_child_at_index(i).get_process_id() == app.pid]; return out
def spot(name):
    n = wait(lambda: find(name), 4)
    if not n: return None
    e = n.get_component_iface().get_extents(Atspi.CoordType.WINDOW); g = geo(); return g["X"] + e.x + e.width // 2, g["Y"] + e.y + e.height // 2
def click(name, button=1):
    p = spot(name)
    if p: xdo("mousemove", *p); time.sleep(.1); xdo("click", button); time.sleep(.35)
    else: check(f"{name} is there", False)
    return p
def has(t): return find(t) is not None
w = wait(window); check("the window opens", bool(w)); time.sleep(1.5)
g = geo(); check("it sits at the top right", g["X"] + g["WIDTH"] in range(1255, 1275) and g["Y"] < 60 and g["WIDTH"] == 400, g)
check("the setup opens by itself the first time", wait(lambda: has("Your language"), 3)); wait(lambda: not find("nothing")); time.sleep(3); shot("setup"); from wingmate import version; check("the version is at the bottom of the setup", has(f"Wingmate {version}"))
def typing(): return xdo("getwindowfocus")
check("it does not take the keyboard when it opens", xdo("getactivewindow") == other, (xdo("getactivewindow"), other))
click("Done"); check("Done goes to the chat", has("Message Wingmate")); check("a click on a button leaves the keyboard alone", xdo("getactivewindow") == other)
lit = lambda n: has(f"{n}: connected"); check("the installed AIs show, others do not", has("Codex: not connected") and not has("Ollama: not connected") and not has("Goose: not connected"))
r = subprocess.run(W, env=env, capture_output=True, text=True, timeout=10); check("a second one does not open", "already open" in r.stdout, r)
def drag(dx, dy, x, y): xdo("mousemove", x, y, "mousedown", 1); [xdo("mousemove", x + dx * i // 5, y + dy * i // 5) for i in range(1, 6)]; time.sleep(.3); xdo("mouseup", 1); time.sleep(1.2)
g = geo(); drag(-200, 100, g["X"] + 160, g["Y"] + 24); n = geo(); check("it can be dragged", abs(n["X"] - g["X"] + 200) < 30 and abs(n["Y"] - g["Y"] - 100) < 30, (g, n))
drag(200, -100, n["X"] + 160, n["Y"] + 24)
def right(): g = geo(); return g["X"] + g["WIDTH"], g["Y"]

# Day, Auto, Night
def kept(): return json.load(open(tmp + "/home/.local/share/wingmate/window-look.json"))
click("Day or night look"); check("the look button opens the slider", wait(lambda: spot("Look"), 2)); shot("slider"); p = spot("Look")
xdo("mousemove", p[0] + 125, p[1], "click", 1); time.sleep(.8); check("a click on Night chooses it", kept().get("look") == "night", kept()); shot("slider-night"); check("the slider closes by itself", wait(lambda: not has("Look"), 4))
p = spot("Day or night look"); xdo("mousemove", *p, "mousedown", 1); time.sleep(.7); xdo("mouseup", 1); time.sleep(.4); check("holding the button opens it too", has("Look")); p = spot("Look")
xdo("mousemove", p[0] + 120, p[1], "mousedown", 1); [xdo("mousemove", p[0] + 120 - 40 * i, p[1]) for i in range(1, 7)]; xdo("mouseup", 1); time.sleep(.8); n = right(); check("dragging the knob snaps to Day and does not move the window", kept().get("look") == "day" and n == right(), kept()); click("Day or night look")

def type_in(t): click("Message Wingmate"); xdo("type", "--delay", 20, t); xdo("key", "Return"); time.sleep(.3)
def outside(): return subprocess.run([*W, "call", "apps"], env=env, capture_output=True, text=True, timeout=30)
def start(): click("Start")
def stop(): click("Stop")
r = outside(); check("an AI is refused before Start", r.returncode == 1 and "press Start" in r.stderr, r)
start(); check("Start switches on", wait(on, 4)); r = outside(); check("then the AI may work", r.returncode == 0, r); time.sleep(1)
check("Start alone does not listen", subprocess.run(["pgrep", "-f", "bin/pw-record"], capture_output=True).returncode == 1 and not open(said).read(), open(said).read())
subprocess.run([sys.executable, "-c", "from wingmate import power; power.signal('stop')"], env=env); check("Esc twice switches off", wait(lambda: not on(), 3))
start(); wait(on, 4); stop(); check("Stop switches off", wait(lambda: not on(), 3)); time.sleep(.5)
delay[0] = 1.5; script[:] = [call("apps"), text("Sudah. Ada tiga resep di layar, mau yang mana?")]; type_in("Buka Firefox dan cari resep rendang")
check("typing sends a request", wait(lambda: asked) and "cari resep rendang" in asked[0]["messages"][-1]["content"], asked[:1]); check("a typed request switches on for itself", on()); check("the keyboard goes back after sending", xdo("getactivewindow") == other); shot("day-working")
check("the answer is read aloud", wait(lambda: "tiga resep" in open(said).read()), open(said).read()); delay[0] = 0; time.sleep(1.5); check("and off again", not on())
check("both sides stay in the chat", has("Buka Firefox dan cari resep rendang") and has("Sudah. Ada tiga resep di layar, mau yang mana?")); shot("day-chat")
tall = geo()["HEIGHT"]; click("Show only the newest message"); check("folding keeps the newest message", geo()["HEIGHT"] < tall and has("Sudah. Ada tiga resep di layar, mau yang mana?") and not has("Buka Firefox dan cari resep rendang")); shot("folded"); click("Show the whole conversation"); check("and unfolds again", has("Buka Firefox dan cari resep rendang") and geo()["HEIGHT"] == tall)
check("nothing is recorded unless Start was pressed", subprocess.run(["pgrep", "-f", "bin/pw-record"], capture_output=True).returncode == 1)
xdo("windowactivate", other); time.sleep(.3); xdo("type", "tetap di sini"); xdo("key", "Return"); time.sleep(.4); check("typing elsewhere is left alone", "tetap di sini" in open(tmp + "/ketikan").read())
click("Message Wingmate"); xdo("type", "batal"); xdo("key", "Escape"); time.sleep(.4); check("Esc gives the keyboard back", xdo("getactivewindow") == other); click("Message Wingmate"); xdo("key", "ctrl+a", "BackSpace", "Escape")

# Small and closed
corner = right(); start(); wait(on, 4); click("Make the window small"); time.sleep(.5); g = geo(); check("it shrinks around the same corner", g["WIDTH"] < 200 and g["HEIGHT"] < 70 and abs(right()[0] - corner[0]) < 3 and abs(right()[1] - corner[1]) < 3, (g, corner, right())); shot("small")
script[:] = [text("Halo dari jauh.")]; click("Stop"); check("Stop works while small", wait(lambda: not on(), 3)); click("Open Wingmate"); check("a click opens it again at the same corner", geo()["WIDTH"] == 400 and abs(right()[0] - corner[0]) < 3, (geo(), corner))
delay[0] = 2; script[:] = [text("Jawaban saat kecil.")]; type_in("kerjakan"); click("Make the window small"); check("Cut in is there while it works", has("Cut in")); shot("small-working"); wait(lambda: "saat kecil" in open(said).read()); delay[0] = 0; time.sleep(1.2); n = find("Open Wingmate"); check("a new answer is marked", n and n.get_description() == "new answer", n and n.get_description()); shot("small-new")
g = geo(); drag(-150, 90, g["X"] + 28, g["Y"] + 26); n = geo(); check("the small one can be dragged and stays small", n["WIDTH"] < 200 and abs(n["X"] - g["X"] + 150) < 30, (g, n)); corner = right()
r = subprocess.run(W, env=env, capture_output=True, text=True, timeout=10); time.sleep(.6); check("starting it again brings the whole window", geo()["WIDTH"] == 400 and abs(right()[0] - corner[0]) < 3, (geo(), corner)); g = geo(); drag(150, -90, g["X"] + 160, g["Y"] + 24)
start(); wait(on, 4); click("Stop and close the window. Start Wingmate again to open it."); time.sleep(.5); check("closing stops and hides", not on() and not window() and app.poll() is None, (on(), window()))
subprocess.run(W, env=env, capture_output=True, text=True, timeout=10); check("starting it again reopens it, with the conversation", wait(window, 3) and wait(lambda: has("Buka Firefox dan cari resep rendang"), 3) and geo()["WIDTH"] == 400, geo())
click("Stop and close the window. Start Wingmate again to open it."); time.sleep(.4); r = outside(); check("a knock brings it back, still off", r.returncode == 1 and wait(window, 3) and geo()["WIDTH"] == 400 and not on(), r); check("the keyboard was not taken", xdo("getactivewindow") != window())

# The other tabs
write("cfg/wingmate/routines/lihat-dulu.json", json.dumps({"about": "Menunggu sebentar", "steps": [{"do": "open", "app": "gedit"}, {"do": "type", "text": "kata-rahasia"}, {"do": "click", "target": "tombol-tak-ada"}]}))
subprocess.run(["dbus-update-activation-environment", "DISPLAY", "XAUTHORITY"]); click("Routines"); check("a routine is listed", has("Run Lihat dulu")); shot("routines"); click("Run Lihat dulu"); check("a routine runs, and says why it stopped", wait(lambda: not on() and not has("Stop Lihat dulu") and has("Run Lihat dulu"), 40)); check("and says why", bool(wait(lambda: any("tombol-tak-ada" in t for t in texts()), 3)), texts())
click("Activity"); check("the activity is listed", has("Clear") and has("Typed 12 characters")); check("typed text is not kept", "kata-rahasia" not in open(tmp + "/home/.local/share/wingmate/activity.log").read()); shot("activity"); log = tmp + "/home/.local/share/wingmate/activity.log"; check("the log is private", stat.S_IMODE(os.stat(log).st_mode) == 0o600)
click("Setup"); wait(lambda: not has("Looking"), 3); time.sleep(5); shot("setup-ai")
p = click("Choose your AI"); time.sleep(.6); row = wait(lambda: find("C One"), 3); check("the found models can be chosen", bool(row))
if row:
    e = row.get_component_iface().get_extents(Atspi.CoordType.SCREEN); xdo("mousemove", e.x + e.width // 2 - 5, e.y + e.height // 2); time.sleep(.2); xdo("mousemove", e.x + e.width // 2, e.y + e.height // 2); shot("setup-list"); xdo("click", 1); time.sleep(1.5)
    d = json.load(open(tmp + "/cfg/wingmate/config.json")); check("the choice is saved and the rest is kept", d.get("brain") == "codex/c1" and d["apiKeyFile"] == key and d["model"] == "uji", d)
    check("the chosen AI turns green", wait(lambda: lit("Codex"), 3)); click("Chat"); open(seen, "w").close(); type_in("lanjutkan"); wait(lambda: notes("turn/start"), 12); t = (notes("turn/start") or [{"input": [{"text": ""}]}])[0]["input"][0]["text"]
    check("another AI is told what was said", "[Earlier in this conversation" in t and "User: Buka Firefox" in t and t.endswith("lanjutkan"), t); check("and answers in the window", wait(lambda: "codex: " in open(said).read(), 12), open(said).read()); time.sleep(1.5)
write("cfg/wingmate/config.json", before.replace("}", ', "whisper": ' + json.dumps({"exe": whisper, "model": model}) + "}"))
app.terminate(); err = app.communicate(timeout=5)[1]; check("no errors were printed", "Traceback" not in err and "CRITICAL" not in err, err[-1500:])

# A second start, with the microphone
json.dump({**kept(), "look": "night"}, open(tmp + "/home/.local/share/wingmate/window-look.json", "w")); open(said, "w").close(); asked.clear(); script[:] = [text("Kabar baik.")]
app = subprocess.Popen(W, env=env, stderr=subprocess.PIPE, text=True); w = wait(window); time.sleep(1.5); check("it opens whole, with the chat", geo()["WIDTH"] == 400 and has("Message Wingmate"), geo())
click("Turn the microphone on"); start(); wait(lambda: has("Your turn: speak now"), 6); shot("night-listening")
check("Start greets, listens and answers", wait(lambda: "Kabar baik." in open(said).read(), 20), (open(said).read(), len(asked)))
check("whisper's noise notes are left out", asked and asked[0]["messages"][-1]["content"].endswith("apa kabar"), asked[:1]); shot("night-chat")
time.sleep(6); before = len(asked); check("saying goodbye ends it", before == 1 and not on() and subprocess.run(["pgrep", "-f", "bin/pw-record"], capture_output=True).returncode == 1, before)
click("Setup"); time.sleep(5); shot("night-setup"); click("Chat")
asked.clear(); delay[0] = 5; type_in("kerja lama"); wait(lambda: asked); time.sleep(0.5); stop(); time.sleep(0.5); delay[0] = 0; script[:] = [text("JANGAN DIBACA")]; time.sleep(6)
check("Stop silences a late answer", "JANGAN" not in open(said).read(), open(said).read())
script[:] = [text("Lanjut.")]; type_in("lagi"); check("it works again after Stop", wait(lambda: "Lanjut." in open(said).read()), open(said).read())
check("the window is still running", app.poll() is None, app.poll())
app.terminate(); err = app.communicate(timeout=5)[1]; check("no errors were printed the second time", "Traceback" not in err and "CRITICAL" not in err, err[-1500:]); term.terminate(); OUT and back.terminate()
time.sleep(1); left = subprocess.run(["pgrep", "-af", "wingmate mcp|wingmate.overlay|-m wingmate"], capture_output=True, text=True).stdout; check("nothing is left running", not left, left)
print("all good" if not bad else f"{len(bad)} failed: {bad}"); sys.exit(bool(bad))
