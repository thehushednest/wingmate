#!/usr/bin/env python3
"""Talks to the real server on Windows.
--smoke     protocol and commands only: touches nothing, but the small window comes up for a moment
--no-voice  skips what needs voices and the small window
--no-screen skips pictures
Quit Wingmate first (right-click the wing near the clock): this holds the main switch itself, in place of the Start button.
The full run opens a small test window for about a minute; keep your hands off the mouse and keyboard.
Build first: dotnet build windows\\Wingmate and dotnet build windows\\Fixture"""
import ctypes, json, os, queue, re, subprocess, sys, threading, time, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
EXE = os.environ.get("WINGMATE_EXE", os.path.join(HERE, "Wingmate", "bin", "Debug", "net8.0-windows10.0.19041.0", "wingmate.exe"))
FIXTURE = os.environ.get("WINGMATE_FIXTURE", os.path.join(HERE, "Fixture", "bin", "Debug", "net8.0-windows", "fixture.exe"))
sys.stdout.reconfigure(encoding="utf-8")
for f in [EXE] + ([] if "--smoke" in sys.argv else [FIXTURE]):
    if not os.path.exists(f):
        raise SystemExit(f"not built: {f}")
kernel = ctypes.WinDLL("kernel32", use_last_error=True)
kernel.CreateFileW.restype = kernel.OpenMutexW.restype = ctypes.c_void_p
kernel.CreateFileW.argtypes = [ctypes.c_wchar_p, ctypes.c_uint32, ctypes.c_uint32, ctypes.c_void_p, ctypes.c_uint32, ctypes.c_uint32, ctypes.c_void_p]
kernel.OpenMutexW.argtypes = [ctypes.c_uint32, ctypes.c_int, ctypes.c_wchar_p]
kernel.CloseHandle.argtypes = [ctypes.c_void_p]
def app_open():
    h = kernel.OpenMutexW(0x100000, 0, "Local\\wingmate-app")
    if h: kernel.CloseHandle(h)
    return bool(h)
if app_open():
    raise SystemExit("quit Wingmate first: right-click the wing near the clock")
held = None
def power(on):
    """What the Start button does: a file that nobody else can open while it is on."""
    global held
    if held:
        kernel.CloseHandle(held); held = None
    if not on: return
    folder = os.path.join(os.environ["LOCALAPPDATA"], "Wingmate")
    os.makedirs(folder, exist_ok=True)
    with open(os.path.join(folder, "on.id"), "w") as f: f.write(str(uuid.uuid4()))
    for _ in range(100):
        h = kernel.CreateFileW(os.path.join(folder, "on.lock"), 0xC0000000, 0, None, 4, 0x80, None)
        if h != ctypes.c_void_p(-1).value:
            held = h; return
        time.sleep(0.02)
    raise SystemExit(f"FAIL: cannot hold the main switch: {ctypes.get_last_error()}")
def close_app():
    """Closes the small window that a refused call opened. None was open before, so it is ours."""
    find = "Get-CimInstance Win32_Process -Filter \"Name='wingmate.exe'\" | Where-Object { $_.CommandLine -like '*app --knock*' } | ForEach-Object { $_.ProcessId }"
    for pid in subprocess.run(["powershell", "-NoProfile", "-Command", find], capture_output=True, text=True).stdout.split():
        subprocess.run(["taskkill", "/PID", pid, "/T", "/F"], capture_output=True)
srv = subprocess.Popen([EXE, "mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE)
lines = queue.Queue()
threading.Thread(target=lambda: [lines.put(l) for l in srv.stdout], daemon=True).start()
n = 0

def rpc(method, params=None):
    global n
    n += 1
    srv.stdin.write((json.dumps({"jsonrpc": "2.0", "id": n, "method": method, "params": params or {}}) + "\n").encode())
    srv.stdin.flush()
    try:
        r = json.loads(lines.get(timeout=40))
    except queue.Empty:
        raise SystemExit(f"FAIL: no answer to {method}")
    assert r["id"] == n, r
    return r

def tool(tool_name, /, **args):
    t = time.time()
    r = rpc("tools/call", {"name": tool_name, "arguments": args})["result"]
    text = "\n".join(c.get("text", "<image>") for c in r["content"])
    return r.get("isError", False), text, (time.time() - t) * 1000

def check(ok, what, detail=""):
    print(("ok   " if ok else "FAIL ") + what, flush=True)
    if not ok:
        raise SystemExit(detail)

def cli(*args, timeout=60):
    p = subprocess.run([EXE, *args], stdin=subprocess.DEVNULL, capture_output=True, timeout=timeout)
    return p.returncode, p.stdout.decode("utf-8", "replace"), p.stderr.decode("utf-8", "replace")

fixtures = []
def fixture(*args):
    fixtures.append(subprocess.Popen([FIXTURE, *args]))
    return fixtures[-1]
def close(f):
    f.kill(); f.wait()

try:
    check(rpc("initialize", {"protocolVersion": "2025-06-18"})["result"]["serverInfo"]["name"] == "wingmate", "initialize")
    check({t["name"] for t in rpc("tools/list")["result"]["tools"]} == {"apps", "look", "screenshot", "act", "show", "routines", "save_routine", "run_routine"}, "tools/list")
    check("error" in rpc("nope"), "unknown method is an error")
    err, text, _ = tool("nope"); check(err, "unknown tool is an error", text)
    for name, args in [("apps", {}), ("look", {"app": "explorer"}), ("screenshot", {}), ("act", {"app": "Notepad", "steps": []}), ("show", {"marks": []}), ("run_routine", {"name": "../x"})]:
        err, text, _ = tool(name, **args)
        check(err and text.startswith("Wingmate is off"), f"refused while off: {name}", text)
    err, text, _ = tool("routines"); check(not err, "routines work while off", text)
    for args in [("call", "apps"), ("look",), ("run", "x"), ("ask", "x")]:
        code, out, bad = cli(*args); check(code == 1 and "Wingmate is off" in bad and not out, f"refused while off: wingmate {args[0]}", out + bad)
    for _ in range(100):
        if app_open(): break
        time.sleep(0.1)
    check(app_open(), "a refused call brings the small window up")
    close_app()
    for _ in range(50):
        if not app_open(): break
        time.sleep(0.1)
    check(not app_open(), "the small window is closed again")
    power(True)
    err, text, _ = tool("apps"); check(not err, "apps", text)
    err, text, _ = tool("save_routine", name="x", about="", app="Notepad", steps=[{"do": "click", "id": 1}]); check(err, "routine with an id is refused", text)
    err, text, _ = tool("run_routine", name="../x"); check(err, "bad routine name is refused", text)
    err, text, _ = tool("act", app="Notepad", steps=[]); check(err, "no steps is an error", text)
    code, out, _ = cli("--version"); check(code == 0 and re.fullmatch(r"\d+\.\d+\.\d+\s*", out), "--version", out)
    code, out, _ = cli("guide"); check(code == 0 and "# Using Wingmate" in out and "## On Windows" in out, "guide", out)
    code, out, _ = cli("tools"); check(code == 0 and len(json.loads(out)) == 8, "tools", out)
    code, out, bad = cli("call", "routines"); check(code == 0, "call", out + bad)
    code, out, bad = cli("call", "nope"); check(code == 1 and "unknown tool" in bad, "call with a wrong tool", out + bad)
    code, out, bad = cli("doctor"); print("     " + out.strip().replace("\n", "\n     ")); check("Emergency stop" in out, "doctor", bad)
    if "--smoke" in sys.argv:
        raise SystemExit(0)

    fix = fixture()
    # No waiting here: finding a window that is still opening is part of the test.
    err, text, ms = tool("look", app="fixture"); check(not err, f"look right after the start ({ms:.0f} ms)", text)
    time.sleep(1)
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
    check(not err, f"menu path ({ms:.0f} ms)", out)
    err, out, _ = tool("act", app="fixture", steps=[{"do": "menu", "path": "View > Nope"}]); check(err and "Developer" in out, "a wrong menu lists what exists", out)
    long = "".join(chr(97 + i % 26) for i in range(500))
    err, out, ms = tool("act", app="fixture", steps=[{"do": "type", "target": "Name", "text": long, "replace": True}, {"do": "click", "target": "Add"}, {"do": "wait", "for": "count 6 " + long[:60]}])
    check(not err, f"500 characters ({ms:.0f} ms)", out)
    err, out, _ = tool("save_routine", name="e2e-test", about="test", app="fixture", steps=[{"do": "type", "target": "Name", "text": "{{who}}", "replace": True}, {"do": "click", "target": "Add"}], replace=True)
    check(not err, "save_routine", out)
    err, out, ms = tool("run_routine", name="e2e-test", values={"who": "Budi"}); check(not err and "Budi" in out, f"run_routine ({ms:.0f} ms)", out)
    os.remove(os.path.join(os.environ["APPDATA"], "wingmate", "routines", "e2e-test.json"))
    err, out, _ = tool("act", app="fixture", steps=[{"do": "handover", "text": "e2e: do nothing", "seconds": 5}]); check(err and "in time" in out, "handover gives up when nobody comes", out)

    # Another assistant that is waiting for something keeps the turn.
    other = subprocess.Popen([EXE, "call", "act", json.dumps({"app": "fixture", "steps": [{"do": "wait", "seconds": 4}]})], stdout=subprocess.DEVNULL)
    time.sleep(2)
    err, out, ms = tool("act", app="fixture", steps=[{"do": "wait", "seconds": 0.1}]); check(not err and ms > 800, f"two assistants take turns ({ms:.0f} ms)", out)
    other.wait()

    twin = fixture(); time.sleep(2)
    err, out, _ = tool("apps"); check(out.count("several copies") >= 2 and f"pid:{fix.pid}" in out, "two copies are marked", out)
    err, out, _ = tool("look", app=f"pid:{fix.pid}"); check(not err and "Budi" in out, "a copy by its pid", out)
    err, out, _ = tool("look", app="fixture"); check(not err and "Budi" not in out, "the copy in front is the default", out)
    close(twin)

    if "--no-screen" not in sys.argv:
        err, out, ms = tool("screenshot", app="fixture"); check(not err and "<image>" in out, f"screenshot ({ms:.0f} ms)", out)
        err, out, _ = tool("show", marks=[{"id": add, "label": "Klik di sini"}], seconds=1); check(not err, "show", out)
        close(fix)
        fix = fixture("canvas"); time.sleep(2)
        err, out, ms = tool("look", app="fixture"); check(not err and "LEVEL UP" in out, f"text read from a picture ({ms:.0f} ms)", out)
        def spot():
            _, o, _ = tool("look", app="fixture")
            return tuple(map(int, re.search(r'"LEVEL UP" at (\d+),(\d+)', o).groups()))
        err, out, ms = tool("act", app="fixture", steps=[{"do": "click", "target": "LEVEL UP"}]); check(not err and "hits 1" in out, f"click on text in a picture ({ms:.0f} ms)", out)
        x, y = spot(); low = y + 90
        err, out, _ = tool("act", app="fixture", steps=[{"do": "drag", "x": x, "y": low, "to_x": x + 150, "to_y": low}]); check(not err and re.search(r"dots [1-9]", out), "drag", out)
        dots = int(re.search(r"dots (\d+)", out).group(1)); spot()
        err, out, _ = tool("act", app="fixture", steps=[{"do": "path", "points": [[x, low], [x + 60, low + 40], [x + 120, low], [x + 180, low + 40]]}])
        check(not err and int(re.search(r"dots (\d+)", out).group(1)) > dots, "freehand path", out)
        err, out, _ = tool("act", app="fixture", steps=[{"do": "scroll", "dy": 3}]); check(not err and re.search(r"wheel [1-9]", out), "scroll", out)
        err, out, _ = tool("act", app="fixture", steps=[{"do": "key", "key": "a", "seconds": 0.5}]); check(not err and re.search(r"held 0\.[4-7]", out), "hold a key", out)
        err, out, ms = tool("screenshot", app="fixture", frames=3, every=0.2); check(not err and out.count("<image>") == 3, f"3 frames ({ms:.0f} ms)", out)

    # Switching off stops work that is already running, and a new start is enough to go on.
    threading.Timer(1.5, power, [False]).start()
    err, out, ms = tool("act", app="fixture", steps=[{"do": "wait", "seconds": 8}]); check(err and "switched Wingmate off" in out and ms < 5000, f"switching off stops running work ({ms:.0f} ms)", out)
    power(True)
    err, out, _ = tool("act", app="fixture", steps=[{"do": "wait", "seconds": 0.1}]); check(not err, "on again", out)

    power(False)
    if "--no-voice" not in sys.argv:
        code, out, bad = cli("doctor"); check("ok      Spoken replies" in out, "a voice speaks", out + bad)
        code, out, bad = cli("demo", "1"); check(code == 0, "the small window and the frame", out + bad)
        # Opened twice: the second one only wakes the first.
        app = subprocess.Popen([EXE, "app"], stdin=subprocess.DEVNULL); time.sleep(4)
        try:
            check(app.poll() is None, "the app stays open")
            code, out, bad = cli("app", timeout=15); check(code == 0 and app.poll() is None, "only one app at a time", out + bad)
        finally:
            subprocess.run(["taskkill", "/PID", str(app.pid), "/T", "/F"], capture_output=True)
    print("all good")
finally:
    power(False)
    close_app()
    for f in fixtures: f.kill()
    srv.stdin.close()
    try: srv.wait(timeout=10)
    except subprocess.TimeoutExpired: srv.kill()
