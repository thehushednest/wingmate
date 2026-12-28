"""The main switch. Nothing is seen or done until the user presses Start in the small window.
The window holds a file lock while it is on, so it is off again even if the window crashes."""
import fcntl, json, os, subprocess, sys, time
from .core import ActivityLog, KError

HOME = os.path.expanduser("~/.local/share/wingmate")
OFF = "Wingmate is off, so nothing was seen or done. Ask the user to press Start (Mulai) in Wingmate's small window, then try again. Do not try another way."
_held = None

def path(n): os.makedirs(HOME, exist_ok=True); return os.path.join(HOME, n)

def switch(on_):
    """Only for the window with the Start button."""
    global _held
    if not on_:
        if _held: _held.close(); _held = None
    elif not _held:
        f = open(path("on.lock"), "a+"); fcntl.flock(f, fcntl.LOCK_EX)  # someone who is just checking holds it for a moment
        f.truncate(0); f.write(os.urandom(8).hex()); f.flush(); _held = f

def taken(n):
    try:
        with open(path(n)) as f:
            try: fcntl.flock(f, fcntl.LOCK_SH | fcntl.LOCK_NB)
            except OSError: return True
    except OSError: pass
    return False

def on(): return bool(_held) or taken("on.lock")

def round_():
    """Changes with every Start."""
    try:
        with open(path("on.lock")) as f: return f.read()
    except OSError: return ""

def signal(n):
    """knock or stop, for the window. Both are harmless: neither can switch anything on."""
    with open(path(n), "w") as f: f.write(str(time.time()))

def mark(n):
    try: return os.stat(path(n)).st_mtime_ns
    except OSError: return 0

# ---- which AI apps have Wingmate open right now

who = "Wingmate" if "WINGMATE_CHILD" in os.environ else "AI"  # who is asking, for the activity list
_link = None

def diary(): return ActivityLog(path("activity.log"))

def join(name):
    """Called by the server once the AI has said who it is. The server holds a lock on its own small file, so an AI that quits or crashes disappears by itself."""
    global _link, who
    # The AI that the window starts for itself is not one the user connected.
    if _link or "WINGMATE_CHILD" in os.environ: return
    who = name; d = path("links"); os.makedirs(d, exist_ok=True)
    try:
        # Locked under a hidden name first, so nobody finds it unlocked and takes it for a leftover.
        hidden = os.path.join(d, f".{os.getpid()}"); f = open(hidden, "w"); fcntl.flock(f, fcntl.LOCK_EX | fcntl.LOCK_NB); f.write(name); f.flush(); os.replace(hidden, os.path.join(d, str(os.getpid()))); _link = f
    except OSError: pass

def links():
    out, d = set(), path("links")
    for n in os.listdir(d) if os.path.isdir(d) else []:
        if n.startswith("."): continue
        try:
            with open(os.path.join(d, n), encoding="utf-8") as f:
                try: fcntl.flock(f, fcntl.LOCK_SH | fcntl.LOCK_NB); os.unlink(os.path.join(d, n))
                except BlockingIOError: out.add(f.read() or "AI")
        except OSError: pass
    return out

# ---- the desktop session

SESSION = ("DISPLAY", "WAYLAND_DISPLAY", "XAUTHORITY", "DBUS_SESSION_BUS_ADDRESS", "XDG_RUNTIME_DIR", "XDG_CONFIG_HOME", "XDG_SESSION_TYPE", "XDG_CURRENT_DESKTOP", "AT_SPI_BUS_ADDRESS", "GTK_A11Y", "NO_AT_BRIDGE", "LANG")

def session(): return {k: os.environ[k] for k in SESSION if k in os.environ}

def remember():
    """Some AIs start their tools without the desktop's variables. The window leaves them here, for this user only."""
    with open(os.open(path("session.json"), os.O_CREAT | os.O_WRONLY | os.O_TRUNC, 0o600), "w") as f: json.dump(session(), f)

def recall():
    if "DISPLAY" in os.environ or "WAYLAND_DISPLAY" in os.environ: return
    try:
        with open(path("session.json")) as f: d = json.load(f)
        for k in SESSION:
            if isinstance(d.get(k), str): os.environ.setdefault(k, d[k])
    except (OSError, ValueError, AttributeError): pass

def check():
    """Refuses while off, and shows the user where the button is."""
    if on(): return
    signal("knock")
    if not taken("app.lock") and (os.environ.get("DISPLAY") or os.environ.get("WAYLAND_DISPLAY")):
        subprocess.Popen([sys.executable, "-m", "wingmate", "app", "--knock"], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)
    raise KError(OFF)
