#!/usr/bin/env python3
"""Talks to the real server. --smoke checks the protocol only. The full run opens a small test window; keep your hands off."""
import json, os, re, select, subprocess, sys, tempfile, time
HERE = os.path.dirname(os.path.abspath(__file__)); fails = 0
env = {**os.environ, "PYTHONPATH": HERE, "XDG_CONFIG_HOME": tempfile.mkdtemp()}
# The window holds this lock after Start. The test plays the window.
import fcntl
HOLD = os.path.expanduser("~/.local/share/wingmate"); os.makedirs(HOLD, exist_ok=True); lock = open(os.path.join(HOLD, "on.lock"), "a+")
def start(): fcntl.flock(lock, fcntl.LOCK_EX); lock.truncate(0); lock.write(str(time.time())); lock.flush()
def stop(): fcntl.flock(lock, fcntl.LOCK_UN)
def server(): return subprocess.Popen([sys.executable, "-m", "wingmate", "mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, env=env)
srv, n = server(), 0

def rpc(method, params=None, s=None):
    global n
    s = s or srv; n += 1; s.stdin.write((json.dumps({"jsonrpc": "2.0", "id": n, "method": method, "params": params or {}}) + "\n").encode()); s.stdin.flush()
    if not select.select([s.stdout], [], [], 40)[0]: raise SystemExit(f"FAIL: no answer to {method} {params}")
    r = json.loads(s.stdout.readline()); assert r["id"] == n, r
    return r
def tool(name, /, **a):
    t = time.time(); r = rpc("tools/call", {"name": name, "arguments": a})["result"]
    return r.get("isError", False), "\n".join(c.get("text", "<image>") for c in r["content"]), (time.time() - t) * 1000
def check(ok, what, detail=""):
    global fails
    print(("ok   " if ok else "FAIL ") + what, flush=True)
    if not ok: fails += 1; print("    " + str(detail)[:900].replace("\n", "\n    "), flush=True)
def fixture(*a):
    p = subprocess.Popen([sys.executable, os.path.join(HERE, "fixture.py"), *a])
    for _ in range(60):
        time.sleep(0.2)
        if "fixture" in tool("apps")[1]: break
    return p
def act(*steps): return tool("act", app="fixture", steps=list(steps))

fix = None
try:
    check(rpc("initialize")["result"]["serverInfo"]["name"] == "wingmate", "initialize")
    check({t["name"] for t in rpc("tools/list")["result"]["tools"]} == {"apps", "look", "screenshot", "act", "show", "routines", "save_routine", "run_routine"}, "tools/list")
    check("error" in rpc("nope"), "unknown method is an error")
    for t, a in [("apps", {}), ("look", {}), ("screenshot", {"whole_display": True}), ("act", {"steps": [{"do": "key", "key": "escape"}]}), ("show", {"marks": []}), ("run_routine", {"name": "x"})]:
        err, text, _ = tool(t, **a); check(err and "press Start" in text, f"{t} is refused before Start", text)
    for c in (["call", "apps"], ["look"], ["ask", "halo"]):
        q = subprocess.run([sys.executable, "-m", "wingmate", *c], env=env, capture_output=True, text=True, timeout=20); check(q.returncode and "press Start" in q.stderr and not q.stdout, f"wingmate {c[0]} is refused before Start", q)
    subprocess.run(["pkill", "-f", "wingmate app --knock"]); start()
    err, text, _ = tool("save_routine", name="x", about="", app="Notes", steps=[{"do": "click", "id": 1}]); check(err, "routine with an id is refused", text)
    err, text, _ = tool("run_routine", name="../x"); check(err, "bad routine name is refused", text)
    if "--smoke" in sys.argv: raise SystemExit(fails)
    err, text, _ = tool("nope"); check(err, "unknown tool is an error", text)
    fix = fixture()
    err, text, ms = tool("look", app="fixture"); check(not err, f"look ({ms:.0f} ms)", text); check("hunter2" not in text and "hidden" in text, "password is not readable", text)
    def eid(l):
        m = re.search(r'\[(\d+)\] \w+ "' + l + '"', text); check(bool(m), f"found {l}", text); return int(m[1]) if m else 0
    name, secret, add = eid("Name"), eid("Secret"), eid("Add")
    err, out, ms = act({"do": "type", "id": name, "text": "halo é 👋"}, {"do": "click", "id": add}, {"do": "wait", "for": "count 1 halo é 👋"}, {"do": "click", "id": add, "mouse": True}, {"do": "wait", "for": "count 2"})
    check(not err, f"act: 5 steps in one call ({ms:.0f} ms)", out)
    err, out, ms = act({"do": "type", "target": "Name", "text": "Ulang, 100% (OK)!", "replace": True}, {"do": "click", "target": "Add"}, {"do": "wait", "for": "count 3 Ulang, 100% (OK)!"}); check(not err, f"replace by label ({ms:.0f} ms)", out)
    err, out, ms = act({"do": "click", "target": "Later"}, {"do": "watch", "rules": [{"when": "ready", "steps": [{"do": "click", "target": "Add"}]}], "until": "count 4", "seconds": 6}); check(not err, f"watch reacts on its own ({ms:.0f} ms)", out)
    err, out, _ = act({"do": "type", "id": secret, "text": "x"}); check(err and "password" in out, "typing into a password field is refused", out)
    err, out, ms = act({"do": "menu", "path": "View > Developer > Bump"}, {"do": "wait", "for": "count 5"}); check(not err, f"menu path ({ms:.0f} ms)", out)
    err, out, _ = act({"do": "menu", "path": "View > Nope"}); check(err and "Developer" in out, "a wrong menu lists what exists", out)
    err, out, _ = tool("save_routine", name="e2e-test", about="t", app="fixture", steps=[{"do": "type", "target": "Name", "text": "{{who}}", "replace": True}, {"do": "click", "target": "Add"}]); check(not err, "save_routine", out)
    err, out, ms = tool("run_routine", name="e2e-test", values={"who": "Budi"}); check(not err and "Budi" in out, f"run_routine ({ms:.0f} ms)", out)
    # The dialog defaults to no: Return, sent by someone else, must not approve it.
    if "--headless" in sys.argv:
        subprocess.Popen("timeout 25 xdotool search --sync --onlyvisible --name '^Wingmate$' windowactivate --sync; sleep 0.5; xdotool key Return", shell=True)
        err, out, _ = act({"do": "click", "target": "Delete"}); check(err and "declined" in out, "a risky button asks, and Return means no", out)
        err, out, _ = tool("look", app="fixture"); check("DELETED" not in out, "nothing was deleted", out)
        subprocess.Popen("sleep 1.5; xdotool mousemove 5 5 click 1", shell=True)
        err, out, _ = act({"do": "wait", "seconds": 3}, {"do": "click", "target": "Add"}); check(err and "user started" in out, "the user's click takes over", out)
        subprocess.Popen("sleep 1.5; xdotool key Escape; sleep 0.2; xdotool key Escape", shell=True)
        err, out, _ = act({"do": "wait", "seconds": 4}, {"do": "click", "target": "Add"}); check(err and "stopped by the user" in out, "Esc twice stops", out)
        subprocess.Popen("timeout 25 xdotool search --sync --onlyvisible --name '^Wingmate$' windowactivate --sync; sleep 0.5; xdotool key Return", shell=True)
        err, out, _ = act({"do": "click", "target": "Add"}); check(err and "still stopped" in out, "after that it asks before going on", out)
        stop(); start(); err, out, _ = act({"do": "click", "target": "Add"}); check(not err, "a new Start needs no second question", out)
        __import__("threading").Timer(1.2, stop).start()
        err, out, ms = act({"do": "wait", "seconds": 6}, {"do": "click", "target": "Add"}); check(err and "stopped by the user" in out and ms < 4000, f"switching off halts running work ({ms:.0f} ms)", out)
        err, out, _ = act({"do": "click", "target": "Add"}); check(err and "press Start" in out, "and nothing more happens", out); subprocess.run(["pkill", "-f", "wingmate app --knock"]); start()
        srv.stdin.close(); srv.wait(10); srv = server()
    two = server(); a = two.stdin; rpc("initialize", s=two)
    a.write((json.dumps({"jsonrpc": "2.0", "id": 999, "method": "tools/call", "params": {"name": "act", "arguments": {"app": "fixture", "steps": [{"do": "wait", "seconds": 3}]}}}) + "\n").encode()); a.flush(); time.sleep(1.5)
    err, out, ms = act({"do": "wait", "seconds": 0.1}); check(not err and ms > 900, f"two assistants take turns (waited {ms:.0f} ms)", out)
    two.stdin.close(); two.wait(10)
    fix.kill(); fix.wait(); time.sleep(0.5); fix = fixture("canvas"); time.sleep(0.8)
    err, out, ms = tool("look", app="fixture"); m = re.search(r'"LEVEL UP" at (\d+),(\d+)', out); check(bool(m), f"text read from a picture ({ms:.0f} ms)", out)
    if m:
        x, y = map(int, m.groups()); low = y + 90
        err, out, ms = act({"do": "click", "target": "LEVEL UP"}); check(not err and "hits 1" in out, f"click on text in a picture ({ms:.0f} ms)", out)
        tool("look", app="fixture"); err, out, _ = act({"do": "drag", "x": x, "y": low, "to_x": x + 120, "to_y": low}); g = re.search(r"dots (\d+)", out); check(not err and g and int(g[1]) > 0, "drag", out)
        err, out, _ = act({"do": "path", "points": [[x, low], [x + 50, low + 30], [x + 100, low]]}); h = re.search(r"dots (\d+)", out); check(not err and h and g and int(h[1]) > int(g[1]), "freehand path", out)
        err, out, _ = act({"do": "scroll", "dy": 3}); check(not err and re.search(r"wheel [1-9]", out), "scroll", out)
        err, out, _ = act({"do": "key", "key": "a", "seconds": 0.5}); check(not err and re.search(r"held 0\.[4-7]", out), "hold a key", out)
    err, out, ms = tool("screenshot", app="fixture", frames=3, every=0.2); check(not err and out.count("<image>") == 3, f"3 frames ({ms:.0f} ms)", out)
    err, out, ms = tool("screenshot", whole_display=True); check(not err, f"whole screen ({ms:.0f} ms)", out)
    err, out, _ = tool("show", marks=[{"x": 10, "y": 10, "w": 50, "h": 20, "label": "Klik di sini"}], seconds=1); check(not err, "show", out)
    print("all good" if not fails else f"{fails} failed")
finally:
    if fix: fix.kill()
    if not srv.stdin.closed: srv.stdin.close()
    try: srv.wait(10)
    except subprocess.TimeoutExpired: srv.kill()
sys.exit(1 if fails else 0)
