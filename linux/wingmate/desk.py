"""Everything that touches the desktop: reading windows through AT-SPI, and mouse, keyboard and pictures through X11."""
import os, re, shutil, struct, subprocess, tempfile, threading, time
import gi
gi.require_version("Atspi", "2.0"); gi.require_version("GdkPixbuf", "2.0")
from gi.repository import Atspi, GdkPixbuf, Gio, GLib
from . import power
from .core import KError, one_line

X = None
if os.environ.get("DISPLAY") and os.environ.get("XDG_SESSION_TYPE") != "wayland":
    try: from Xlib import X, XK, display as xdisplay, error as xerror; from Xlib.ext import xinput, xtest
    except ImportError: pass

ROLES = {
    "push button": "Button", "button": "Button", "toggle button": "Button", "password text": "SecureField", "entry": "TextField", "text": "TextField", "label": "StaticText",
    "static": "StaticText", "frame": "Window", "dialog": "Window", "alert": "Window", "window": "Window", "check box": "CheckBox", "radio button": "RadioButton",
    "menu item": "MenuItem", "check menu item": "MenuItem", "radio menu item": "MenuItem", "menu": "MenuItem", "page tab": "Tab", "link": "Link", "combo box": "PopUpButton",
    "slider": "Slider", "spin button": "Incrementor", "terminal": "TextArea", "document web": "WebArea", "heading": "Heading", "image": "Image", "icon": "Image",
    "table cell": "Cell", "list item": "ListItem", "tree item": "TreeItem", "switch": "CheckBox",
}
INTERACTIVE = {"Button", "TextField", "TextArea", "SecureField", "CheckBox", "RadioButton", "MenuItem", "Tab", "Link", "PopUpButton", "Slider", "Incrementor", "ListItem", "TreeItem", "Cell"}
PRESS = ("click", "press", "activate", "toggle", "jump", "open", "select", "clicked", "check", "uncheck")


def quiet(f, other=None):
    """Elements disappear while they are being read; that is normal and not an error."""
    try: return f()
    except (GLib.Error, AttributeError, TypeError): return other


class Node:
    __slots__ = ("id", "acc", "role", "label", "value", "frame")
    def __init__(self, *a): self.id, self.acc, self.role, self.label, self.value, self.frame = a


class Snapshot:
    def __init__(self, app, window, frame, nodes, lines, cut): self.app, self.window, self.frame, self.nodes, self.lines, self.cut = app, window, frame, nodes, lines, cut


class App:
    def __init__(self, pid, name, ids, acc, wins, order): self.pid, self.name, self.ids, self.acc, self.wins, self.order = pid, name, ids, acc, wins, order


def proc_names(pid):
    out = set()
    try: out.add(os.path.basename(os.readlink(f"/proc/{pid}/exe")).replace(" (deleted)", "").lower())
    except OSError: pass
    try:
        with open(f"/proc/{pid}/comm") as f: out.add(f.read().strip().lower())
        with open(f"/proc/{pid}/cmdline", "rb") as f: argv = f.read().split(b"\0")
        # For interpreters the script is what counts, not python itself.
        if any(re.match(r"(python|perl|node|ruby|bash|sh|gjs)[\d.]*$", n) for n in out):
            out |= {os.path.splitext(os.path.basename(a.decode(errors="replace")))[0].lower() for a in argv[1:3] if a and not a.startswith(b"-")}
        with open(f"/proc/{pid}/cgroup") as f: out |= {m.lower() for m in re.findall(r"app-flatpak-([\w.\-]+?)-\d+\.scope", f.read())}
    except OSError: pass
    return {n for n in out if n}


class Screen:
    """The X11 side. Without X11 (on Wayland) reading and pressing still work, but not the mouse, typing or stopping with Esc."""
    def __init__(self):
        if X is None: raise KError("no X11 display")
        self.d = xdisplay.Display(); self.root = self.d.screen().root
        self.a = lambda n: self.d.intern_atom(n)
        self.sent, self.lock = [], threading.Lock()
        self.spare = None
        self.d.set_error_handler(lambda *_: None)

    def prop(self, w, name):
        try: r = w.get_full_property(self.a(name), X.AnyPropertyType)
        except (xerror.XError, xerror.ConnectionClosedError): return None
        return r.value if r else None

    def windows(self):
        """Normal windows, front to back: (window, pid, class names, title)."""
        out = []
        for i in reversed(list(self.prop(self.root, "_NET_CLIENT_LIST_STACKING") or self.prop(self.root, "_NET_CLIENT_LIST") or [])):
            w = self.d.create_resource_object("window", i)
            pid = self.prop(w, "_NET_WM_PID")
            if pid is None: continue
            try: cls = {c.lower() for c in w.get_wm_class() or ()}
            except xerror.XError: continue
            t = self.prop(w, "_NET_WM_NAME") or self.prop(w, "WM_NAME") or b""
            out.append((w, int(pid[0]), cls, t.decode(errors="replace") if isinstance(t, bytes) else str(t)))
        return out

    def frame(self, w):
        try: g, p = w.get_geometry(), w.translate_coords(self.root, 0, 0)
        except (xerror.XError, AttributeError): return None
        return (-p.x, -p.y, g.width, g.height)

    def active(self):
        v = self.prop(self.root, "_NET_ACTIVE_WINDOW")
        if not v or not v[0]: return None
        p = self.prop(self.d.create_resource_object("window", v[0]), "_NET_WM_PID")
        return int(p[0]) if p else None

    def activate(self, w):
        from Xlib.protocol import event
        e = event.ClientMessage(window=w, client_type=self.a("_NET_ACTIVE_WINDOW"), data=(32, [2, X.CurrentTime, 0, 0, 0]))
        self.root.send_event(e, event_mask=X.SubstructureRedirectMask | X.SubstructureNotifyMask); self.d.flush()

    def owner(self, x, y, skip=()):
        """The process whose window is really on top at this point."""
        for w in reversed(self.root.query_tree().children):
            try: a, g = w.get_attributes(), w.get_geometry()
            except xerror.XError: continue
            if a.map_state != X.IsViewable or getattr(a, "win_class", X.InputOutput) == X.InputOnly: continue
            if not (g.x <= x < g.x + g.width + 2 * g.border_width and g.y <= y < g.y + g.height + 2 * g.border_width): continue
            pid = self._pid_below(w)
            if pid in skip: continue
            return pid
        return None

    def _pid_below(self, w, depth=0):
        p = self.prop(w, "_NET_WM_PID")
        if p: return int(p[0])
        if depth < 4:
            try: kids = w.query_tree().children
            except xerror.XError: return None
            for k in reversed(kids):
                r = self._pid_below(k, depth + 1)
                if r: return r
        return None

    # -- input. Everything sent is noted, so that the watcher can tell it from the user's own input.
    def _send(self, kind, detail, x=0, y=0):
        with self.lock:
            self.sent.append((kind, detail, time.time())); del self.sent[:-400]
        xtest.fake_input(self.d, kind, detail, x=x, y=y); self.d.sync()

    def ours(self, kind, detail):
        with self.lock:
            for i, (k, d, t) in enumerate(self.sent):
                if k == kind and (d == detail or k == X.MotionNotify):
                    # Several movements may arrive as one, so motion only expires.
                    if k != X.MotionNotify: del self.sent[i]
                    elif time.time() - t > 1: continue
                    return True
        return False

    def move(self, x, y): self._send(X.MotionNotify, 0, int(x), int(y))
    def button(self, n, down): self._send(X.ButtonPress if down else X.ButtonRelease, n)
    def code(self, k, down): self._send(X.KeyPress if down else X.KeyRelease, k)

    def click(self, x, y, right=False, count=1):
        self.move(x, y); time.sleep(0.02)
        for _ in range(max(1, min(count, 3))):
            for down in (True, False): self.button(3 if right else 1, down); time.sleep(0.012)

    def stroke(self, pts, go):
        self.move(*pts[0]); time.sleep(0.02); self.button(1, True); time.sleep(0.05)
        last, whole = pts[0], True
        for p in pts[1:]:
            n = max(1, int(max(abs(p[0] - last[0]), abs(p[1] - last[1])) / 8))
            for i in range(1, n + 1):
                if not go(): whole = False; break
                self.move(last[0] + (p[0] - last[0]) * i / n, last[1] + (p[1] - last[1]) * i / n); time.sleep(0.006)
            if not whole: break
            last = p
        self.button(1, False)
        return whole

    def scroll(self, x, y, dy, dx):
        self.move(x, y); time.sleep(0.02)
        for n, b in ((abs(dy), 5 if dy > 0 else 4), (abs(dx), 7 if dx > 0 else 6)):
            for _ in range(min(n, 100)): self.button(b, True); self.button(b, False); time.sleep(0.008)

    def _keysym(self, c):
        s = XK.string_to_keysym(c)
        if s: return s
        o = ord(c)
        return o if 0x20 <= o <= 0x7e or 0xa0 <= o <= 0xff else 0x1000000 | o

    def _find(self, sym):
        """Keycode and whether Shift is needed. A character the layout lacks borrows an unused key for a moment."""
        best = None
        for code, level in self.d.keysym_to_keycodes(sym):
            if level in (0, 1) and (best is None or level < best[1]): best = (code, level)
        if best: return best[0], best[1] == 1, False
        if self.spare is None:
            lo, hi = self.d.display.info.min_keycode, self.d.display.info.max_keycode
            m = self.d.get_keyboard_mapping(lo, hi - lo + 1)
            free = [lo + i for i, r in enumerate(m) if not any(r)]
            if not free: raise KError("this keyboard layout has no room for special characters")
            self.spare = free[-1]
        self.d.change_keyboard_mapping(self.spare, [[sym] * 4]); self.d.sync(); time.sleep(0.05)
        return self.spare, False, True

    def _free(self):
        if self.spare: time.sleep(0.05); self.d.change_keyboard_mapping(self.spare, [[0] * 4]); self.d.sync()

    def key(self, chord, hold=0, go=lambda: True):
        code, shift, lent = self._find(self._keysym(chord.key))
        mods = [self.d.keysym_to_keycode(XK.string_to_keysym(n)) for n, on in
                (("Control_L", chord.ctrl), ("Shift_L", chord.shift or shift), ("Alt_L", chord.alt)) if on]
        for m in mods: self.code(m, True)
        self.code(code, True); end = time.time() + hold
        while time.time() < end and go(): time.sleep(0.02)
        self.code(code, False)
        for m in reversed(mods): self.code(m, False)
        if lent: self._free()

    def char(self, c):
        code, shift, lent = self._find(self._keysym({"\n": "Return", "\t": "Tab"}.get(c, c)))
        s = self.d.keysym_to_keycode(XK.string_to_keysym("Shift_L"))
        if shift: self.code(s, True)
        self.code(code, True); self.code(code, False)
        if shift: self.code(s, False)
        if lent: self._free()
        time.sleep(0.004)

    # -- pictures
    def picture(self, w=None):
        """One window's own contents, even when partly covered; or the whole screen."""
        t = w or self.root; f = self.frame(t)
        if not f: raise KError("the window is gone")
        try: raw = t.get_image(0, 0, f[2], f[3], X.ZPixmap, 0xffffffff)
        except xerror.XError: raise KError("the window is hidden or partly off screen")
        b = raw.data if isinstance(raw.data, bytes) else raw.data.encode("latin-1")
        if len(b) != f[2] * f[3] * 4: raise KError("this screen's colour depth is not supported")
        rgb = bytearray(f[2] * f[3] * 3); rgb[0::3], rgb[1::3], rgb[2::3] = b[2::4], b[1::4], b[0::4]
        return rgb, f


class Watcher(threading.Thread):
    """Sees the real keyboard and mouse, so the user always wins over the agent."""
    def __init__(self, screen):
        super().__init__(daemon=True)
        self.s, self.escaped, self.round, self.cancelled, self.hands, self.moved, self.esc = screen, False, "", False, 0, 0.0, 0.0
        self.d = xdisplay.Display(); self.op = self.d.query_extension("XInputExtension")
        if not self.op: raise KError("the X server has no XInput extension")
        self.d.xinput_query_version(); self.root = self.d.screen().root
        self.root.xinput_select_events([(xinput.AllMasterDevices, xinput.RawKeyPressMask | xinput.RawButtonPressMask | xinput.RawMotionMask)])
        self.d.sync(); self.escape = self.d.keysym_to_keycode(XK.XK_Escape)
        self.start()
    @property
    def stopped(self):
        """Esc twice, or the main switch was turned off."""
        return self.escaped or not power.on()
    def stop(self): self.escaped, self.round = True, power.round_(); power.signal("stop")  # the window switches off too, for every assistant
    @property
    def idle(self): return time.time() - self.moved
    def run(self):
        kinds = {xinput.RawKeyPress: X.KeyPress, xinput.RawButtonPress: X.ButtonPress, xinput.RawMotion: X.MotionNotify}
        while True:
            try: e = self.d.next_event()
            except Exception: self.stop(); return  # without eyes on the user, nothing may run
            kind = kinds.get(getattr(e, "evtype", None))
            if e.type != 35 or kind is None: continue
            raw = e.data if isinstance(e.data, (bytes, bytearray)) else b""
            detail = struct.unpack_from("=I", raw, 6)[0] if len(raw) >= 10 else 0
            if self.s.ours(kind, detail): continue
            self.moved = time.time()
            if kind != X.MotionNotify: self.hands += 1
            if kind == X.KeyPress and detail == self.escape:
                if time.time() - self.esc < 1: self.stop()
                self.esc = time.time()


class Desk:
    def __init__(self):
        self.screen = Screen() if X else None
        self.ids, self.els, self.next = {}, {}, 1
        self._wake(); Atspi.init(); Atspi.set_timeout(800, 3000)
        self.root = Atspi.get_desktop(0)

    def fresh(self):
        """No event loop keeps the library's cache up to date here, so it is emptied before each reading.
        (Switching the cache off instead makes libatspi hang.)"""
        c = GLib.MainContext.default()
        for _ in range(500):
            if not c.iteration(False): break
        quiet(self.root.clear_cache)

    @staticmethod
    def _wake():
        """Asks browsers and other apps to describe their windows; many only do so when a reader is present."""
        try:
            b = Gio.bus_get_sync(Gio.BusType.SESSION)
            b.call_sync("org.a11y.Bus", "/org/a11y/bus", "org.freedesktop.DBus.Properties", "Set",
                        GLib.Variant("(ssv)", ("org.a11y.Status", "IsEnabled", GLib.Variant("b", True))), None, 0, 2000)
        except GLib.Error: pass

    # -- apps
    def apps(self):
        self.fresh(); accs = {}
        for i in range(quiet(self.root.get_child_count, 0)):
            a = quiet(lambda: self.root.get_child_at_index(i)); p = quiet(lambda: a.get_process_id())
            if a and p and quiet(a.get_child_count, 0): accs.setdefault(p, a)
        out, seen = [], {}
        for n, (w, pid, cls, title) in enumerate(self.screen.windows() if self.screen else []):
            if pid not in seen: seen[pid] = App(pid, "", cls | proc_names(pid), accs.get(pid), [], n); out.append(seen[pid])
            seen[pid].wins.append(w); seen[pid].ids |= cls
        if not self.screen: out = [App(p, "", proc_names(p), a, [], 0 if self._active(a) else 1) for p, a in accs.items()]
        for a in out:
            n = quiet(a.acc.get_name) if a.acc else None
            a.name = one_line(n or sorted(a.ids or {f"pid {a.pid}"}, key=len)[-1]); a.ids = {i.lower() for i in a.ids | {a.name}}
        return [a for a in out if a.pid != os.getpid() and "wingmate-overlay" not in a.ids]

    @staticmethod
    def _has(acc, state): return bool(quiet(lambda: acc.get_state_set().contains(state), False))
    def _active(self, acc): return any(self._has(c, Atspi.StateType.ACTIVE) for c in self.kids(acc))
    def front(self):
        all_ = self.apps()
        if self.screen:
            p = self.screen.active()
            return next((a for a in all_ if a.pid == p), None)
        return next((a for a in all_ if a.order == 0), None)

    def find(self, q):
        if not q:
            f = self.front()
            if not f: raise KError("no app is in front; name the app")
            return f
        l, all_ = q.lower().strip(), sorted(self.apps(), key=lambda a: a.order)
        if l.startswith("pid:"):
            m = [a for a in all_ if str(a.pid) == l[4:]]
            if not m: raise KError(f"no app with {l}")
            return m[0]
        same = [a for a in all_ if l in a.ids]
        if same: return same[0]
        part = [a for a in all_ if any(l in i for i in a.ids)]
        if not part: raise KError(f'{q} is not running; use act with {{"do":"open","app":"{q}"}}')
        if len(part) > 1: raise KError(f"{q} matches several apps: " + ", ".join(a.name for a in part))
        return part[0]

    def entry(self, q):
        """The installed app for a name: (Gio app, all its names)."""
        l, hits = q.lower(), []
        for a in Gio.AppInfo.get_all():
            names = {(a.get_id() or "").lower().removesuffix(".desktop"), (a.get_name() or "").lower(), (a.get_display_name() or "").lower(), os.path.basename(a.get_executable() or "").lower()}
            names |= {n.rsplit(".", 1)[-1] for n in names}
            if l in names: hits.append((not a.should_show(), a, names))
        if not hits: raise KError(f"{q} is not installed")
        return min(hits, key=lambda h: h[0])[1:]

    def open(self, info):
        before = {a.pid for a in self.apps()}
        try: info.launch([], None)
        except GLib.Error as e: raise KError(f"could not open {info.get_name()}: {e.message}")
        names = {os.path.basename(info.get_executable() or "").lower(), (info.get_id() or "").lower().removesuffix(".desktop"), info.get_name().lower(), (info.get_string("StartupWMClass") or "").lower() if isinstance(info, Gio.DesktopAppInfo) else ""} - {""}
        end = time.time() + 20
        while time.time() < end:
            all_ = self.apps()
            hit = [a for a in all_ if a.ids & names] or [a for a in all_ if a.pid not in before]
            if hit and (hit[0].wins or not self.screen): return hit[0]
            time.sleep(0.15)
        raise KError(f"could not open {info.get_name()}")

    def raise_(self, a):
        if not self.screen:
            w = self.window(a)
            if w is None: raise KError(f"{a.name} has no window")
            quiet(w.grab_focus); return
        if self.screen.active() == a.pid: return
        if not a.wins: raise KError(f"{a.name} has no window")
        for _ in range(3):
            self.screen.activate(a.wins[0])
            for _ in range(10):
                if self.screen.active() == a.pid: time.sleep(0.08); return
                time.sleep(0.05)
        raise KError(f"could not bring {a.name} to the front")

    # -- reading
    def element(self, i):
        if i not in self.els: raise KError(f"no element [{i}]; call look again")
        return self.els[i]
    def _id(self, acc):
        k = hash(acc)
        for old, e in self.ids.get(k, ()):
            if e == acc: return old
        i = self.next; self.next += 1; self.ids.setdefault(k, []).append((i, acc)); self.els[i] = acc
        return i

    @staticmethod
    def kids(acc): return [c for c in (quiet(lambda: acc.get_child_at_index(i)) for i in range(min(quiet(acc.get_child_count, 0) or 0, 1500))) if c]
    @staticmethod
    def role(acc):
        r = quiet(acc.get_role_name, "") or ""
        if r == "text" and Desk._has(acc, Atspi.StateType.MULTI_LINE): return "TextArea"
        return ROLES.get(r) or "".join(w.capitalize() for w in re.split(r"[\s-]+", r))
    @staticmethod
    def text(acc, most=4000):
        quiet(acc.clear_cache_single if hasattr(acc, "clear_cache_single") else acc.clear_cache); t = quiet(acc.get_text_iface)
        if not t: return None
        n = quiet(lambda: Atspi.Text.get_character_count(t), 0) or 0
        return (quiet(lambda: Atspi.Text.get_text(t, 0, min(n, most) if most else n), "") or "").replace("\ufffc", "")
    def label(self, acc):
        n = quiet(acc.get_name) or quiet(acc.get_description) or ""
        if not n:
            for r in quiet(acc.get_relation_set, None) or []:
                if quiet(r.get_relation_type) == Atspi.RelationType.LABELLED_BY: n = quiet(lambda: r.get_target(0).get_name()) or ""
        return one_line(n)
    def value(self, acc, role):
        if role == "SecureField": return "(hidden)"
        if role in ("CheckBox", "RadioButton"): return "1" if self._has(acc, Atspi.StateType.CHECKED) else "0"
        if role in ("Slider", "Incrementor", "ProgressBar"):
            v = quiet(lambda: acc.get_value_iface().get_current_value())
            if v is not None: return f"{v:g}"
        return one_line(self.text(acc)) if role != "Window" else ""

    def window(self, a):
        if not a.acc: return None
        w = [c for c in self.kids(a.acc) if self._has(c, Atspi.StateType.SHOWING) or self._has(c, Atspi.StateType.VISIBLE)]
        active = [c for c in w if self._has(c, Atspi.StateType.ACTIVE)]
        if active: return active[-1]
        # Match the title of the front X11 window, else take the newest one.
        if self.screen and a.wins:
            t = self.screen.prop(a.wins[0], "_NET_WM_NAME") or b""; t = t.decode(errors="replace") if isinstance(t, bytes) else str(t)
            for c in w:
                if t and quiet(c.get_name) == t: return c
        return w[-1] if w else None

    def shift(self, a, win):
        """GTK 4 and some others only know positions inside their own window. This is what to add for real ones."""
        f = self.extents(win)
        if not f or not self.screen or not a.wins: return (0, 0)
        g = self.screen.frame(a.wins[0])
        if not g or (abs(f[0] - g[0]) < 120 and abs(f[1] - g[1]) < 120 and (f[0], f[1]) != (0, 0)): return (0, 0)
        e = self.screen.prop(a.wins[0], "_GTK_FRAME_EXTENTS")
        l, t = (int(e[0]), int(e[2])) if e is not None and len(e) == 4 else (0, 0)
        return (g[0] + l - f[0], g[1] + t - f[1])
    @staticmethod
    def extents(acc):
        r = quiet(lambda: acc.get_component_iface().get_extents(Atspi.CoordType.SCREEN))
        return (r.x, r.y, r.width, r.height) if r and r.width > 0 and r.height > 0 and r.x > -30000 else None
    def frame(self, a, acc):
        f = self.extents(acc)
        if not f: return None
        w = self.window(a); dx, dy = self.shift(a, w) if w else (0, 0)
        return (f[0] + dx, f[1] + dy, f[2], f[3])

    def read(self, a, limit=350, menus=False):
        if len(self.els) > 20000: self.ids.clear(); self.els.clear()  # ids are never reused
        self.fresh(); win, end = self.window(a), time.time() + 5
        young = quiet(lambda: time.time() - os.stat(f"/proc/{a.pid}").st_mtime < 10, False)
        while win is None and not a.wins and young and time.time() < end:
            time.sleep(0.15)
            b = next((x for x in self.apps() if x.pid == a.pid), None)
            if b: a.acc, a.wins = b.acc, b.wins; win = self.window(a)
        nodes, lines, cut, visited, stop = [], [], False, 0, time.time() + 4
        frame = self.screen.frame(a.wins[0]) if self.screen and a.wins else None
        dx, dy = self.shift(a, win) if win else (0, 0)
        if win and not frame: frame = self.extents(win)
        def walk(acc, depth, clip, said=""):
            nonlocal cut, visited
            if len(nodes) >= limit or visited > 5000 or time.time() > stop: cut = True; return
            if depth > 60: return
            visited += 1
            role = self.role(acc); menu = role in ("MenuItem", "MenuBar")
            if role == "MenuBar" and not menus: return
            st = quiet(acc.get_state_set)
            if st is None: return
            if not st.contains(Atspi.StateType.SHOWING) and not (menu and menus): return
            f = self.extents(acc)
            if f: f = (f[0] + dx, f[1] + dy, f[2], f[3])
            if f and clip and not menu and not (f[0] < clip[0] + clip[2] and clip[0] < f[0] + f[2] and f[1] < clip[1] + clip[3] and clip[1] < f[1] + f[3]): return
            label, value, inter = self.label(acc), "", role in INTERACTIVE
            if inter or role in ("StaticText", "Paragraph", "Heading", "ProgressBar"): value = self.value(acc, role)
            if role == "StaticText" and not label: label, value = value, ""
            # GTK 4 lists the words on a button once more inside it.
            if (f or (menu and menus)) and (inter or label or value) and not (role == "StaticText" and label == said):
                i = self._id(acc); t = f"[{i}] {role}" + (f' "{label}"' if label else "") + (f' = "{value}"' if value and value != label else "")
                if inter and not st.contains(Atspi.StateType.SENSITIVE): t += " (disabled)"
                if st.contains(Atspi.StateType.SELECTED) or (role == "Button" and st.contains(Atspi.StateType.PRESSED)): t += " (selected)"
                nodes.append(Node(i, acc, role, label, value, f)); lines.append((i, t))
            inner = f if f and role in ("ScrollPane", "Viewport", "WebArea") else clip
            for k in self.kids(acc): walk(k, depth + 1, inner, label or said)
        if win: walk(win, 0, frame)
        title = one_line(quiet(win.get_name, "")) if win else ""
        return Snapshot(a, title or ("" if a.wins else "(no window)"), frame, nodes, lines, cut)

    def focused(self, a):
        self.fresh()
        w = self.window(a)
        if not w: return None
        todo, n = [w], 0
        while todo and n < 4000:
            c = todo.pop(); n += 1
            if self._has(c, Atspi.StateType.FOCUSED) and c != w: return c
            if self._has(c, Atspi.StateType.SHOWING): todo += reversed(self.kids(c))
        return None
    def secure(self, acc): return self.role(acc) == "SecureField"
    def enabled(self, acc): return self._has(acc, Atspi.StateType.SENSITIVE)

    def press(self, acc):
        n = quiet(acc.get_n_actions, 0) or 0
        names = [(quiet(lambda: Atspi.Action.get_action_name(acc, i)) or "").lower() for i in range(n)]
        for want in PRESS:
            for i, x in enumerate(names):
                if x == want or x.endswith("." + want): return bool(quiet(lambda: acc.do_action(i), False))
        return bool(n and self.role(acc) in INTERACTIVE and self.role(acc) not in ("TextField", "TextArea") and quiet(lambda: acc.do_action(0), False))

    def menu(self, a, path):
        from .core import match_label
        w = self.window(a); bar, todo = None, [w] if w else []
        while todo and not bar:
            c = todo.pop(0)
            if self.role(c) == "MenuBar" and quiet(c.get_child_count, 0): bar = c
            elif len(todo) < 3000: todo += self.kids(c)
        if not bar: raise KError(f"{a.name} has no menu bar; look for a menu button instead")
        at = bar
        for want in path:
            kids = self.kids(at)
            # Some toolkits put a plain container between a menu and its items.
            if len(kids) == 1 and self.role(kids[0]) not in ("MenuItem",): kids = self.kids(kids[0])
            names = [self.label(k) for k in kids]; hit = match_label(want, None, [("", n) for n in names])
            if not hit: raise KError(f'no menu item "{want}"; there is: ' + ", ".join([n for n in names if n][:40]))
            if len(hit) > 1: raise KError(f'menu "{want}" matches several items: ' + ", ".join(names[i] for i in hit[:8]))
            at = kids[hit[0]]
        return at

    # -- pictures
    def shot(self, a, policy, most=1400):
        """a: the app, or None for the whole screen. Returns (pixbuf, area, scale)."""
        if self.screen:
            if a and not a.wins: raise KError(f"{a.name} has no window; use whole_display")
            rgb, f = self.screen.picture(a.wins[0] if a else None)
            if not a:
                for w, pid, cls, _ in self.screen.windows():
                    if policy.can_read(cls | proc_names(pid)): continue
                    g = self.screen.frame(w)
                    if not g: raise KError("a private window is open, so the screen was not captured")
                    x0, x1 = max(g[0], 0), min(g[0] + g[2], f[2])
                    for y in range(max(g[1], 0), min(g[1] + g[3], f[3])):
                        if x1 > x0: rgb[(y * f[2] + x0) * 3:(y * f[2] + x1) * 3] = bytes((x1 - x0) * 3)
            p = GdkPixbuf.Pixbuf.new_from_bytes(GLib.Bytes.new(bytes(rgb)), GdkPixbuf.Colorspace.RGB, False, 8, f[2], f[3], f[2] * 3)
        else:
            if any(not policy.can_read(x.ids) for x in self.apps()): raise KError("a private app is open, so the screen was not captured")
            t = tempfile.mktemp(suffix=".png", prefix="wingmate-")
            cmd = next((c for c in (["grim", t], ["gnome-screenshot", "-f", t], ["spectacle", "-b", "-n", "-o", t]) if shutil.which(c[0])), None)
            if not cmd: raise KError("no screenshot program found; install grim, gnome-screenshot or spectacle")
            try:
                subprocess.run(cmd, capture_output=True, timeout=10); p = GdkPixbuf.Pixbuf.new_from_file(t)
            except (GLib.Error, subprocess.TimeoutExpired): raise KError("the screenshot failed")
            finally:
                if os.path.exists(t): os.remove(t)
            f = (0, 0, p.get_width(), p.get_height())
        s = min(most / max(f[2], f[3]), 1)
        if s < 1: p = p.scale_simple(max(1, int(f[2] * s)), max(1, int(f[3] * s)), GdkPixbuf.InterpType.BILINEAR)
        return p, f, f[2] / p.get_width()


def jpeg(p): return p.save_to_bufferv("jpeg", ["quality"], ["75"])[1]


def read_text(p):
    """Text in a picture, read on this computer by Tesseract: [(text, (x, y, w, h))] in picture pixels."""
    if not shutil.which("tesseract"): raise KError("tesseract is not installed")
    global _langs
    if _langs is None:
        have = subprocess.run(["tesseract", "--list-langs"], capture_output=True, text=True).stdout.split()
        _langs = "+".join(l for l in ("eng", "ind") if l in have) or "eng"
    k = 2 if p.get_width() < 1600 else 1  # small screen text reads better enlarged
    q = p.scale_simple(p.get_width() * k, p.get_height() * k, GdkPixbuf.InterpType.BILINEAR) if k > 1 else p
    png = q.save_to_bufferv("png", [], [])[1]; out = []
    # The adaptive method finds text on coloured buttons, the plain one is better at light text on dark; use both.
    jobs = [subprocess.Popen(["tesseract", "stdin", "stdout", "-l", _langs, "--psm", "11", "-c", f"thresholding_method={m}", "tsv"], stdin=subprocess.PIPE,
                             stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, env={**os.environ, "OMP_THREAD_LIMIT": "2"}) for m in (2, 0)]
    results = [None, None]
    def feed(i):
        try: results[i] = jobs[i].communicate(png, timeout=20)[0]
        except subprocess.TimeoutExpired: jobs[i].kill()
    side = threading.Thread(target=feed, args=(1,)); side.start(); feed(0); side.join()
    for r in results:
        rows = {}
        for l in (r or b"").decode(errors="replace").splitlines()[1:]:
            c = l.split("\t")
            if len(c) == 12 and any(ch.isalnum() for ch in c[11]) and float(c[10]) > 40: rows.setdefault(tuple(c[1:5]), []).append((c[11].strip(), *map(int, c[6:10])))
        found = []
        for w in rows.values():
            x, y = min(i[1] for i in w), min(i[2] for i in w); x2, y2 = max(i[1] + i[3] for i in w), max(i[2] + i[4] for i in w)
            mx, my = (x + x2) / 2 / k, (y + y2) / 2 / k
            if any(b[0] <= mx <= b[0] + b[2] and b[1] <= my <= b[1] + b[3] for _, b in out): continue
            found.append((one_line(" ".join(i[0] for i in w)), (x / k, y / k, (x2 - x) / k, (y2 - y) / k)))
        out += found
    return out
_langs = None
