#!/usr/bin/env python3
"""Talks to the real server. --smoke checks the protocol only (no permissions needed).
The full run opens a small test window for a few seconds; keep your hands off the mouse and keyboard."""
import fcntl, json, os, re, select, subprocess, sys, time

BIN = os.environ.get("WINGMATE_BIN_DIR", os.path.join(os.path.dirname(__file__), "..", ".build", "debug"))
srv = subprocess.Popen([os.path.join(BIN, "wingmate"), "mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE)
n = 0

def rpc(method, params=None):
    global n
    n += 1
    srv.stdin.write((json.dumps({"jsonrpc": "2.0", "id": n, "method": method, "params": params or {}}) + "\n").encode())
    srv.stdin.flush()
    if not select.select([srv.stdout], [], [], 25)[0]:
        raise SystemExit(f"FAIL: no answer to {method}")
    r = json.loads(srv.stdout.readline())
    assert r["id"] == n, r
    return r

def tool(tool_name, /, **args):
    t = time.time()
    r = rpc("tools/call", {"name": tool_name, "arguments": args})["result"]
    text = "\n".join(c.get("text", "<image>") for c in r["content"])
    return r.get("isError", False), text, (time.time() - t) * 1000

def check(ok, what, detail=""):
    print(("ok   " if ok else "FAIL ") + what)
    if not ok:
        raise SystemExit(detail)

fix = None
try:
    check(rpc("initialize", {"protocolVersion": "2025-06-18"})["result"]["serverInfo"]["name"] == "wingmate", "initialize")
    check({t["name"] for t in rpc("tools/list")["result"]["tools"]} == {"apps", "look", "screenshot", "act", "show", "routines", "save_routine", "run_routine"}, "tools/list")
    check("error" in rpc("nope"), "unknown method is an error")
    err, text, _ = tool("nope"); check(err, "unknown tool is an error", text)
    # The app holds this lock after Start. The test plays the app.
    home = os.path.expanduser("~/Library/Application Support/Wingmate"); os.makedirs(home, exist_ok=True)
    power = open(os.path.join(home, "on.lock"), "a+")
    try: fcntl.flock(power, fcntl.LOCK_EX | fcntl.LOCK_NB); fcntl.flock(power, fcntl.LOCK_UN); off = True
    except OSError: off = False
    if off:
        for t, a in [("apps", {}), ("look", {"app": "Finder"}), ("screenshot", {"whole_display": True}), ("act", {"app": "Finder", "steps": [{"do": "key", "key": "escape"}]}), ("show", {"marks": []}), ("run_routine", {"name": "x"})]:
            err, text, _ = tool(t, **a); check(err and "press Start" in text, f"{t} is refused before Start", text)
        for c in (["call", "apps"], ["look", "Finder"], ["ask", "halo"]):
            r = subprocess.run([os.path.join(BIN, "wingmate"), *c], capture_output=True, text=True, timeout=20); check(r.returncode and "press Start" in r.stderr and not r.stdout, f"wingmate {c[0]} is refused before Start", str(r))
        fcntl.flock(power, fcntl.LOCK_EX)
    err, text, _ = tool("apps"); check(not err and "Finder" in text, "apps", text)
    err, text, _ = tool("save_routine", name="x", about="", app="Notes", steps=[{"do": "click", "id": 1}]); check(err, "routine with an id is refused", text)
    err, text, _ = tool("run_routine", name="../x"); check(err, "bad routine name is refused", text)
    if "--smoke" in sys.argv:
        raise SystemExit(0)

    fix = subprocess.Popen([os.path.join(BIN, "fixture")])
    time.sleep(0.7)
    err, text, ms = tool("look", app="fixture"); check(not err, f"look ({ms:.0f} ms)", text)
    check("hunter2" not in text, "password is not readable", text)
    def eid(label):
        m = re.search(r"\[(\d+)\] \w+ \"" + label + '"', text)
        check(bool(m), f"found {label}", text)
        return int(m.group(1))
    name, secret, add = eid("Name"), eid("Secret"), eid("Add")
    err, out, ms = tool("act", app="fixture", steps=[
        {"do": "type", "id": name, "text": "halo 👋"}, {"do": "click", "id": add},
        {"do": "wait", "for": "count 1 halo 👋"}, {"do": "click", "id": add, "mouse": True}, {"do": "wait", "for": "count 2"}])
    check(not err and "count 2 halo 👋" in out, f"act: 5 steps in one call ({ms:.0f} ms)", out)
    err, out, ms = tool("act", app="fixture", steps=[
        {"do": "type", "target": "Name", "text": "ulang", "replace": True}, {"do": "click", "target": "Add"}, {"do": "wait", "for": "count 3 ulang"}])
    check(not err, f"act by label, no look needed ({ms:.0f} ms)", out)
    err, out, ms = tool("act", app="fixture", steps=[{"do": "click", "target": "Later"},
        {"do": "watch", "rules": [{"when": "ready", "steps": [{"do": "click", "target": "Add"}]}], "until": "count 4", "seconds": 5}])
    check(not err, f"watch reacts on its own ({ms:.0f} ms, 1000 of it the fixture's delay)", out)
    err, out, _ = tool("act", app="fixture", steps=[{"do": "type", "id": secret, "text": "x"}])
    check(err and "password" in out, "typing into a password field is refused", out)
    err, out, ms = tool("act", app="fixture", steps=[{"do": "menu", "path": "View > Developer > Bump"}, {"do": "wait", "for": "count 5"}])
    check(not err, f"menu path without opening menus ({ms:.0f} ms)", out)
    err, out, _ = tool("act", app="fixture", steps=[{"do": "menu", "path": "View > Nope"}]); check(err and "Developer" in out, "a wrong menu lists what exists", out)
    err, out, _ = tool("save_routine", name="e2e-test", about="test", app="fixture", steps=[{"do": "type", "target": "Name", "text": "{{who}}", "replace": True}, {"do": "click", "target": "Add"}], replace=True)
    check(not err, "save_routine", out)
    err, out, ms = tool("run_routine", name="e2e-test", values={"who": "Budi"}); check(not err and "Budi" in out, f"run_routine ({ms:.0f} ms)", out)
    os.remove(os.path.expanduser("~/.config/wingmate/routines/e2e-test.json"))
    if "--no-screen" in sys.argv:
        print("all good, without pictures"); raise SystemExit(0)
    err, out, ms = tool("screenshot", app="fixture"); check(not err and "<image>" in out, f"screenshot ({ms:.0f} ms)", out)
    err, out, _ = tool("show", marks=[{"id": add, "label": "Klik di sini"}], seconds=1); check(not err, "show", out)
    fix.kill(); fix.wait()
    fix = subprocess.Popen([os.path.join(BIN, "fixture"), "canvas"])
    time.sleep(1.5)
    err, out, ms = tool("look", app="fixture"); check(not err and "LEVEL UP" in out, f"text read from a picture ({ms:.0f} ms)", out)
    x, y = map(int, re.search(r'"LEVEL UP" at (\d+),(\d+)', out).groups())
    err, out, ms = tool("act", app="fixture", steps=[{"do": "click", "target": "LEVEL UP"}]); check(not err and "hits 1" in out, f"click on text in a picture ({ms:.0f} ms)", out)
    err, out, _ = tool("look", app="fixture")
    low = y + 90
    err, out, _ = tool("act", app="fixture", steps=[{"do": "drag", "x": x, "y": low, "to_x": x + 150, "to_y": low}]); check(not err and re.search(r"dots [1-9]", out), "drag", out)
    n = int(re.search(r"dots (\d+)", out).group(1)); tool("look", app="fixture")
    err, out, _ = tool("act", app="fixture", steps=[{"do": "path", "points": [[x, low], [x + 60, low + 40], [x + 120, low], [x + 180, low + 40]]}])
    check(not err and int(re.search(r"dots (\d+)", out).group(1)) > n, "freehand path", out)
    err, out, _ = tool("act", app="fixture", steps=[{"do": "scroll", "dy": 3}]); check(not err and re.search(r"wheel [1-9]", out), "scroll", out)
    err, out, _ = tool("act", app="fixture", steps=[{"do": "key", "key": "a", "seconds": 0.5}]); check(not err and re.search(r"held 0\.[4-7]", out), "hold a key", out)
    err, out, ms = tool("screenshot", app="fixture", frames=3, every=0.2); check(not err and out.count("<image>") == 3, f"3 frames ({ms:.0f} ms)", out)
    print("all good")
finally:
    if fix: fix.kill()
    srv.stdin.close()
    srv.wait(timeout=10)
