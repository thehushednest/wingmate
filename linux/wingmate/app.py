"""The small window: press Start, talk or type, and hear the answer."""
import json, os, re, shutil, subprocess, sys, tempfile, threading, time, wave
from . import brain, minds, power, version
from .core import *
from .icons import icon, rounded
from .overlay import Overlay

BYE = {"selesai", "berhenti", "sudah cukup", "stop", "goodbye", "that's all"}
PATIENCE = 180  # after this much silence the microphone goes off


def ask(config, guide, args):
    p = parse_pick(args[1]) if len(args) == 2 else None
    if len(args) != 1 and not p: raise KError('usage: wingmate ask "what to do" [one of `wingmate models`]')
    s = brain.Settings(load_config(os.path.join(config, "config.json")))
    if p: s.choose(p)  # for this one request only
    done, code = threading.Event(), [0]
    def event(kind, t):
        if kind == "say": print(t, flush=True)
        elif kind == "working": print("… " + t, file=sys.stderr)
        else:
            if kind == "failed": print(t, file=sys.stderr); code[0] = 1
            done.set()
    b = brain.make(s, guide, event); b.ask(args[0]); done.wait(); b.quit(); sys.stdout.flush(); os._exit(code[0])


class Voice:
    """Speaks with what is installed, and listens with whisper.cpp, all on this computer."""
    def __init__(self, s): self.s, self.p, self.rec, self.off = s, None, None, False
    def why_deaf(self):
        w = self.s.whisper
        if not shutil.which(w.get("exe", "") or "-") or not os.path.exists(os.path.expanduser(w.get("model", ""))): return "To talk, install whisper.cpp and set whisper in config.json. Typing works."
        if not self.recorder(): return "No recorder found. Install alsa-utils or pipewire."
    @staticmethod
    def mouth(): return shutil.which("spd-say") or shutil.which("espeak-ng")
    @staticmethod
    def recorder(): return next((c for c in (["pw-record", "--rate", "16000", "--channels", "1", "--format", "s16", "-"], ["parecord", "--raw", "--rate=16000", "--channels=1", "--format=s16le"],
                                             ["arecord", "-q", "-t", "raw", "-f", "S16_LE", "-r", "16000", "-c", "1"]) if shutil.which(c[0])), None)
    def say(self, t, then):
        lang = self.s.language.split("-")[0]
        cmd = next((c for c in (["spd-say", "-w", "-l", lang, "--", t], ["espeak-ng", "-v", lang, "--", t]) if shutil.which(c[0])), None)
        if self.off or not self.s.speak or not cmd: return then()
        def go():
            try: self.p = subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL); self.p.wait()
            except OSError: pass
            then()
        threading.Thread(target=go, daemon=True).start()
    def hush(self):
        if self.p and self.p.poll() is None:
            self.p.terminate()
            if shutil.which("spd-say"): subprocess.Popen(["spd-say", "-S"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    def stop_listening(self):
        r, self.rec = self.rec, None
        if r: r.terminate()
    def listen(self, level, heard):
        """heard(text) gets "" after silence, or None when recording failed. Runs in the background."""
        def go():
            try: r = self.rec = subprocess.Popen(self.recorder(), stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
            except OSError: return heard(None)
            audio, last, began, spoke = [], 0, time.time(), False; floor = 0.15
            while True:
                b = r.stdout.read(3200)  # 0.1 s
                if self.rec is not r: return
                if len(b) < 3200: self.rec = None; r.terminate(); return heard(None if time.time() - began < 1 else "")
                v = loudness(b); level(v); audio.append(b); now = time.time()
                if v > floor + 0.18: spoke, last = True, now
                elif not spoke: floor = 0.9 * floor + 0.1 * v; audio = audio[-8:]
                if (spoke and now - last > 1.3) or (not spoke and now - began > 8) or now - began > 60: break
            self.rec = None; r.terminate()
            heard(self.transcribe(b"".join(audio)) if spoke else "")
        threading.Thread(target=go, daemon=True).start()
    def transcribe(self, raw):
        w = self.s.whisper
        with tempfile.TemporaryDirectory(prefix="wingmate-") as d:
            p = os.path.join(d, "a.wav")
            with wave.open(p, "wb") as f: f.setnchannels(1); f.setsampwidth(2); f.setframerate(16000); f.writeframes(raw)
            try: r = subprocess.run([w["exe"], "-m", os.path.expanduser(w["model"]), "-l", self.s.language.split("-")[0], "-nt", "-np", "-f", p], capture_output=True, text=True, timeout=60)
            except (OSError, subprocess.TimeoutExpired): return None
        # Whisper describes noise in brackets, such as [Music]; that is not a request.
        return None if r.returncode else re.sub(r"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*", "", r.stdout).strip()


WIDTH, TALLEST, ORANGE = 400, 340, (1.0, 0.51, 0.22)
LOOKS = [("day", "sun", "Day"), ("auto", "half", "Auto"), ("night", "moon", "Night")]
# text colour as r,g,b; then the panel from top to bottom
DAY = {"ink": "20,18,24", "dim": .58, "top": (.99, .985, .98), "low": (.955, .945, .945), "grey": "rgba(20,18,24,.30)", "good": "#1fa647", "bad": "#e8242f", "field": "rgba(20,18,24,.07)", "menu": "#f7f4f3"}
NIGHT = {"ink": "255,255,255", "dim": .62, "top": (.175, .16, .185), "low": (.115, .105, .125), "grey": "rgba(255,255,255,.24)", "good": "#4be37a", "bad": "#ff5a60", "field": "rgba(255,255,255,.09)", "menu": "#262329"}
CSS = """
.wm, .wm * {{ background: none; background-color: transparent; border: none; box-shadow: none; text-shadow: none; outline-style: none; -gtk-icon-shadow: none; }}
.wm label {{ color: rgb({ink}); font-size: 14px; }} .wm label.name {{ font-size: 15px; font-weight: 600; }} .wm label.dim {{ color: rgba({ink},{dim}); }} .wm label.by {{ font-size: 10px; }} .wm label.small {{ font-size: 11px; }}
.wm label.note {{ font-size: 12px; }} .wm label.head {{ font-size: 13px; font-weight: 600; }} .wm label.bad {{ color: {bad}; }}
.wm button {{ padding: 0; margin: 0; min-width: 0; min-height: 0; }}
.wm button.round {{ min-width: 28px; min-height: 28px; border-radius: 14px; background-color: {grey}; }} .wm button.hot {{ background-color: #ff8238; }} .wm button.round:hover {{ opacity: .85; }}
.wm button.tiny {{ min-width: 22px; min-height: 22px; border-radius: 11px; background-color: {field}; }} .wm button.plain {{ min-width: 20px; min-height: 28px; }} .wm button.plain:hover {{ background-color: {field}; border-radius: 7px; }}
.wm button.start {{ min-height: 28px; min-width: 62px; border-radius: 14px; background-color: #ff8238; }} .wm button.start label {{ color: #fff; font-size: 12px; font-weight: 600; }}
.wm button.tab {{ padding: 5px 8px; border-radius: 13px; background-color: {field}; }} .wm button.tab label {{ font-size: 12px; font-weight: 500; color: rgba({ink},{dim}); }}
.wm button.tab.on {{ background-color: rgba(255,130,56,.18); }} .wm button.tab.on label {{ color: #ff8238; }}
.wm button.push {{ padding: 4px 10px; border-radius: 6px; background-color: {field}; }} .wm button.push label {{ font-size: 12px; }} .wm button.push:hover {{ background-color: rgba({ink},.15); }}
.wm .strip {{ border-radius: 9px; padding: 7px 10px; }} .wm .strip label {{ color: #fff; font-size: 13px; font-weight: 600; }}
.wm .strip.listening {{ background-color: #218c45; }} .wm .strip.speaking {{ background-color: #cc4d0d; }} .wm .strip.working {{ background-color: #616161; }}
.wm .bubble {{ border-radius: 13px; padding: 6px 11px; background-color: rgba({ink},.08); }} .wm .bubble.mine {{ background-color: rgba(255,130,56,.26); }}
.wm .field {{ border-radius: 17px; padding: 5px 5px 5px 12px; background-color: {field}; }}
.wm entry {{ color: rgb({ink}); font-size: 14px; caret-color: rgb({ink}); min-height: 20px; padding: 0; }} .wm entry selection {{ background-color: rgba(255,130,56,.45); }}
.wmmenu, .wmmenu menuitem {{ background-image: none; background-color: {menu}; color: rgb({ink}); font-size: 12px; text-shadow: none; }} .wmmenu {{ padding: 5px 0; border: 1px solid rgba(255,130,56,.6); }}
.wmmenu menuitem {{ padding: 5px 14px; }} .wmmenu menuitem.pick:hover {{ background-color: #ff8238; color: #fff; }} .wmmenu menuitem.head, .wmmenu menuitem.head label {{ color: rgba({ink},{dim}); font-size: 11px; font-weight: 600; }} .wmmenu menuitem.pick label {{ margin-left: 8px; }}
.wm scrollbar slider {{ background-color: rgba({ink},.3); border-radius: 4px; min-width: 4px; min-height: 24px; }}
"""


def main(config, guide, args, demo_seconds=0):
    import cairo, gi
    gi.require_version("Gtk", "3.0"); gi.require_version("Gdk", "3.0"); gi.require_version("PangoCairo", "1.0")
    from gi.repository import Gdk, GdkPixbuf, Gio, GLib, Gtk, Pango, PangoCairo
    import fcntl
    file = os.path.join(config, "config.json"); s = brain.Settings(load_config(file)); home = power.HOME; os.makedirs(home, exist_ok=True)
    lock = open(os.path.join(home, "app.lock"), "w")
    try: fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except OSError:
        if not demo_seconds: power.signal("knock" if "--knock" in args else "show"); return print("Wingmate is already open.")
    ui = lambda f: (lambda *a: GLib.idle_add(lambda: f(*a) and False))
    over, voice, store, diary = Overlay(), Voice(s), RoutineStore(os.path.join(config, "routines")), power.diary()
    if not demo_seconds: power.remember(); diary.trim(300)

    # -- what is remembered between two starts
    own = os.path.join(home, "window-look.json"); mic_file = os.path.join(home, "mic")
    try: kept = {k: v for k, v in load_config(own).items() if k in ("look", "folded", "guided", "corner")}
    except (KError, OSError): kept = {}
    if kept.get("look") not in ("day", "auto", "night"): kept["look"] = "auto"
    def keep(**k):
        kept.update(k)
        if demo_seconds: return
        try: save_config(own, **k)
        except (KError, OSError): pass
    st = {"phase": "off", "on": False, "mic": os.path.exists(mic_file), "once": False, "level": 0.0, "speaking": 0, "heard_at": 0, "fails": 0, "cutting": False, "halted": False, "pending": None, "front": "", "brains": 0,
          "earlier": "", "panel": "chat", "small": False, "unseen": False, "slider": False, "touched": 0, "links": [], "installed": [], "choices": [], "found": "", "looking": False, "seen": None, "running": None, "runner": None, "night": False, "blur": False}
    chat = []; live = lambda: st["on"] and st["mic"] and not st["once"]

    # -- small building blocks
    css = Gtk.CssProvider(); Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), css, 800)
    theme = lambda: NIGHT if st["night"] else DAY
    def ink(cr, a=1.0): cr.set_source_rgba(*(int(c) / 255 for c in theme()["ink"].split(",")), a)
    def cls(x, *names): [x.get_style_context().add_class(n) for n in names]; return x
    def mark(x, name, on): c = x.get_style_context(); (c.add_class if on else c.remove_class)(name)
    def text(t, *names, **k): return cls(Gtk.Label(label=t, xalign=0, **k), *names)
    def named(x, t): x.get_accessible().set_name(t); x.set_tooltip_text(t); return x
    def picture(name, size, color):
        """name and color are asked again at every drawing, so that they can change."""
        a = Gtk.DrawingArea(halign=Gtk.Align.CENTER, valign=Gtk.Align.CENTER); a.set_size_request(size, size)
        def draw(_, cr): color(cr); icon(cr, name() if callable(name) else name, 0, 0, size)
        a.connect("draw", draw); return a
    white = lambda cr: cr.set_source_rgb(1, 1, 1); dim = lambda cr: ink(cr, theme()["dim"])
    def button(name, say, act, *names, size=14, color=white):
        b = cls(Gtk.Button(can_focus=False, valign=Gtk.Align.CENTER), *names); b.add(picture(name, size, color)); b.connect("clicked", lambda *_: act()); return named(b, say)
    def push(t, act): b = cls(Gtk.Button(label=t, can_focus=False, valign=Gtk.Align.START), "push"); b.connect("clicked", lambda *_: act()); return b
    def column(gap=0, **k): return Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=gap, **k)
    def wrapped(t, *names): return text(t, *names, wrap=True, wrap_mode=Pango.WrapMode.WORD_CHAR, max_width_chars=1, hexpand=True)
    def empty(b): [c.destroy() for c in b.get_children()]
    def show_if(x, on): x.set_no_show_all(True); x.set_visible(bool(on))

    # -- the window: a glass panel when the desktop can blend windows, a solid one otherwise
    w = Gtk.Window(title="Wingmate", decorated=False, resizable=False, skip_taskbar_hint=True, type_hint=Gdk.WindowTypeHint.UTILITY); w.set_wmclass("wingmate", "wingmate"); w.set_keep_above(True); w.stick()
    w.set_focus_on_map(False); w.set_accept_focus(False); w.set_app_paintable(True)
    v = w.get_screen().get_rgba_visual()
    if v: w.set_visual(v)
    glass = lambda: bool(v and w.get_screen().is_composited()); radius = lambda: 26 if st["small"] else 22
    def region(W, H):
        m = cairo.ImageSurface(cairo.Format.A1, W, H); c = cairo.Context(m); rounded(c, 0, 0, W, H, radius()); c.fill(); return Gdk.cairo_region_create_from_surface(m)
    def paint(_, cr):
        W, H = w.get_allocated_width(), w.get_allocated_height(); t = theme(); cr.save()
        if v: cr.set_operator(cairo.Operator.SOURCE); cr.set_source_rgba(0, 0, 0, 0); cr.paint(); cr.set_operator(cairo.Operator.OVER)
        # Without a blurred background it has to be nearly solid, or the text behind it gets in the way.
        a = 1 if not glass() else .74 if st["blur"] else .96
        g = cairo.LinearGradient(0, 0, 0, H); g.add_color_stop_rgba(0, *t["top"], a); g.add_color_stop_rgba(1, *t["low"], a)
        rounded(cr, .5, .5, W - 1, H - 1, radius()); cr.set_source(g); cr.fill()
        shine = cairo.LinearGradient(0, 0, 0, H); shine.add_color_stop_rgba(0, 1, 1, 1, .20 if st["night"] else .95); shine.add_color_stop_rgba(.5, 1, 1, 1, .05 if st["night"] else .4); shine.add_color_stop_rgba(1, 1, 1, 1, .02)
        rounded(cr, 1.9, 1.9, W - 3.8, H - 3.8, radius() - 1.5); cr.set_line_width(1.2); cr.set_source(shine); cr.stroke()
        rounded(cr, .6, .6, W - 1.2, H - 1.2, radius() - .5); cr.set_line_width(1.2); cr.set_source_rgba(*ORANGE, .4 if st["phase"] == "off" else .85); cr.stroke(); cr.restore(); return False
    w.connect("draw", paint)
    def display():
        """A second connection to X11, for what GTK does not offer. None on Wayland."""
        if "d" not in display.__dict__:
            display.d = None
            try:
                from .desk import X
                if X: from Xlib import display as x; display.d = x.Display()
            except Exception: pass
        return display.d
    def shape(*_):
        W, H = w.get_allocated_width(), w.get_allocated_height()
        if W < 9 or not w.get_window(): return
        r = region(W, H); w.shape_combine_region(None if glass() else r)
        # KDE blurs what is behind a window that asks for it.
        try:
            d = display(); k = d.intern_atom("_KDE_NET_WM_BLUR_BEHIND_REGION")
            st["blur"] = bool(glass() and k in d.screen().root.list_properties())
            if st["blur"]:
                from Xlib import Xatom
                n = w.get_scale_factor(); q = [r.get_rectangle(i) for i in range(r.num_rectangles())]
                d.create_resource_object("window", w.get_window().get_xid()).change_property(k, Xatom.CARDINAL, 32, [x * n for o in q for x in (o.x, o.y, o.width, o.height)]); d.flush()
        except Exception: pass
    w.get_screen().connect("composited-changed", lambda *_: (shape(), w.queue_draw()))

    frame = Gtk.EventBox(visible_window=False); cls(frame, "wm"); w.add(frame); both = column(); frame.add(both)
    box = column(10, margin=12); box.set_size_request(WIDTH - 24, -1); pill = Gtk.Box(spacing=8, margin=8); pill.set_margin_end(10); both.add(box); both.add(pill)

    # -- the badge
    here = os.path.dirname(os.path.abspath(__file__)); wing = next((p for p in (os.path.join(here, "wing.png"), os.path.join(here, "..", "..", "assets", "wing.png")) if os.path.exists(p)), None)
    wing = GdkPixbuf.Pixbuf.new_from_file(wing).scale_simple(38, 38, GdkPixbuf.InterpType.BILINEAR) if wing else None
    def draw_badge(_, cr):
        p = st["phase"]; cr.set_source_rgba(*ORANGE, .28); cr.arc(19, 19, 15.5 + (st["level"] * 3.5 if p == "listening" else 1.5), 0, 7); cr.fill()
        if p in ("off", "ready"):
            cr.set_source_rgb(.137, .122, .118); cr.arc(19, 19, 14.5, 0, 7); cr.fill()
            if wing: cr.save(); cr.translate(9.5, 9.5); cr.scale(.5, .5); Gdk.cairo_set_source_pixbuf(cr, wing, 0, 0); cr.paint(); cr.restore()
            else: cr.set_source_rgb(*ORANGE); icon(cr, "pointer", 11, 11)
        else: cr.set_source_rgb(*ORANGE); cr.arc(19, 19, 14, 0, 7); cr.fill(); white(cr); icon(cr, {"listening": "mic", "working": "pointer", "speaking": "speaker"}[p], 11.5, 11.5, 15)
        if st["small"] and st["unseen"]: cr.set_source_rgb(.93, .13, .17); cr.arc(32, 6, 5, 0, 7); cr.fill()
    def badge(): a = Gtk.DrawingArea(valign=Gtk.Align.CENTER); a.set_size_request(38, 38); a.connect("draw", draw_badge); return a
    big, little = badge(), badge()

    # -- the header
    top = Gtk.Box(spacing=8); names = column(1, valign=Gtk.Align.CENTER); status = text("", "dim", "small")
    for x in (text("Wingmate", "name"), text("by The Hushed Nest", "dim", "by"), status): names.add(x)
    top.pack_start(big, False, False, 0); top.pack_start(names, True, True, 0)
    look_b = button(lambda: next(i for l, i, _ in LOOKS if l == kept["look"]), "Day or night look", lambda: slide(), "round")
    mic_b = button(lambda: "mic" if st["mic"] else "muted", "Turn the microphone on", lambda: switch_mic(), "round")
    start_b = cls(Gtk.Button(label="Start", can_focus=False, valign=Gtk.Align.CENTER), "start"); start_b.connect("clicked", lambda *_: begin()); start_b.get_accessible().set_name("Start")
    cuts, stops = [button("hand", "Cut in", lambda: cut_in(), "round") for _ in "12"], [button("stop", "Stop", lambda: end(), "round", "hot") for _ in "12"]
    corner = Gtk.Box(spacing=2, valign=Gtk.Align.CENTER); corner.add(button("minus", "Make the window small", lambda: shrink(), "plain", size=13, color=dim)); corner.add(button("close", "Stop and close the window. Start Wingmate again to open it.", lambda: close(), "plain", size=13, color=dim))
    for x in (cuts[0], look_b, mic_b, start_b, stops[0], corner): top.pack_start(x, False, False, 0)
    word = text("", "head"); tap = Gtk.EventBox(visible_window=False, above_child=True); t = Gtk.Box(spacing=8); t.add(little); t.add(word); tap.add(t); named(tap, "Open Wingmate"); pill.add(tap); pill.add(cuts[1]); pill.add(stops[1])

    # -- Day, Auto, Night: the knob follows the pointer and snaps to the nearest one
    slider = Gtk.DrawingArea(); slider.set_size_request(-1, 32); slider.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.POINTER_MOTION_MASK); slider.get_accessible().set_name("Look")
    knob = {"x": None, "at": None, "pull": False}
    look_at = lambda: next(i for i, (l, *_) in enumerate(LOOKS) if l == kept["look"])
    def draw_slider(a, cr):
        W, H = a.get_allocated_width(), a.get_allocated_height(); step = W / 3; x = knob["x"] if knob["x"] is not None else (look_at() + .5) * step; x = min(max(x, step / 2), W - step / 2)
        ink(cr, .08); rounded(cr, 0, 0, W, H, H / 2); cr.fill(); cr.set_source_rgba(0, 0, 0, .15); rounded(cr, x - step / 2 + 3, 4, step - 6, H - 6, H / 2); cr.fill(); cr.set_source_rgb(*ORANGE); rounded(cr, x - step / 2 + 3, 3, step - 6, H - 6, H / 2); cr.fill()
        for i, (_, pic, name) in enumerate(LOOKS):
            l = a.create_pango_layout(name); l.set_font_description(Pango.FontDescription.from_string("sans bold 12px")); tw, th = l.get_pixel_size(); left = i * step + (step - tw - 22) / 2
            white(cr) if i == min(int(x / step), 2) else dim(cr)
            icon(cr, pic, left, H / 2 - 7, 14); cr.move_to(left + 22, (H - th) / 2); PangoCairo.show_layout(cr, l)
    def glide(to):
        def go():
            if knob["pull"] or knob["x"] is None: return False
            knob["x"] += (to - knob["x"]) * .35; slider.queue_draw()
            if abs(to - knob["x"]) < .6: knob["x"] = None; return False
            return True
        GLib.timeout_add(16, go)
    def pull(a, e):
        if e.type == Gdk.EventType.BUTTON_PRESS and e.button == 1:
            step = a.get_allocated_width() / 3; knob.update(pull=True, x=(look_at() + .5) * step if knob["x"] is None else knob["x"], at=e.x, moved=False); touched(None)
        elif e.type == Gdk.EventType.MOTION_NOTIFY and knob["pull"]:
            if knob["moved"] or abs(e.x - knob["at"]) > 3: knob.update(moved=True, x=e.x); a.queue_draw()
        elif e.type == Gdk.EventType.BUTTON_RELEASE and knob["pull"]:
            step = a.get_allocated_width() / 3; i = min(max(int(e.x / step), 0), 2); knob["pull"] = False; knob["x"] = min(max(knob["x"], step / 2), 2.5 * step); glide((i + .5) * step); dress(LOOKS[i][0]); touched(2)
        return True
    for n in ("button-press-event", "motion-notify-event", "button-release-event"): slider.connect(n, pull)
    slider.connect("draw", draw_slider)
    def touched(seconds):
        """Closes the slider by itself after a while."""
        st["touched"] += 1; n = st["touched"]
        if seconds: GLib.timeout_add(int(seconds * 1000), lambda: (n == st["touched"] and st["slider"] and slide(False)) and False)
    def slide(on=None):
        if held.pop("opened", None) and on is None: return  # the click that ends a hold
        st["slider"] = not st["slider"] if on is None else on; knob["x"] = None; mark(look_b, "hot", st["slider"]); show_if(slider, st["slider"]); touched(8 if st["slider"] else None)
    held = {}
    def hold(_, e):
        if e.button != 1 or st["slider"]: return False
        held.clear(); held["t"] = GLib.timeout_add(350, lambda: (held.update(t=None), slide(True), held.update(opened=True)) and False); return False
    def unhold(*_):
        if held.get("t"): GLib.source_remove(held["t"])
        held.pop("t", None); return False
    look_b.connect("button-press-event", hold); look_b.connect("button-release-event", unhold)
    def desktop_night():
        try:
            c = Gio.SettingsSchemaSource.get_default(); c = c and c.lookup("org.gnome.desktop.interface", True)
            if c and c.has_key("color-scheme") and Gio.Settings.new("org.gnome.desktop.interface").get_string("color-scheme") == "prefer-dark": return True
        except GLib.Error: pass
        g = Gtk.Settings.get_default(); return bool(g.props.gtk_application_prefer_dark_theme) or "dark" in (g.props.gtk_theme_name or "").lower()
    def dress(l=None):
        if l: keep(look=l)
        n = kept["look"] == "night" or kept["look"] == "auto" and desktop_night()
        if n != st["night"] or not dress.__dict__.get("done"): st["night"] = n; dress.done = True; css.load_from_data(CSS.format(**theme()).encode())
        if "look" in picks: picks["look"].show_now(kept["look"])
        w.queue_draw()

    # -- the parts below the header
    strip = Gtk.Box(spacing=8); strip_pic = picture(lambda: {"listening": "mic", "speaking": "speaker"}.get(st["phase"], "hourglass"), 14, white); strip_say = text(""); strip.add(strip_pic); strip.add(strip_say); cls(strip, "strip")
    lights = Gtk.Grid(column_homogeneous=True, column_spacing=8, row_spacing=5)
    tabs, tab = Gtk.Box(spacing=6), {}
    for key, name, pic in (("chat", "Chat", "chat"), ("routines", "Routines", "routines"), ("activity", "Activity", "list"), ("guide", "Setup", "gear")):
        b = cls(Gtk.Button(can_focus=False), "tab"); r = Gtk.Box(spacing=6); r.add(picture(pic, 13, lambda cr, key=key: cr.set_source_rgb(*ORANGE) if st["panel"] == key else dim(cr))); r.add(Gtk.Label(label=name)); b.add(r); b.get_accessible().set_name(name)
        b.connect("clicked", lambda _, key=key: open_(None if st["panel"] == key else key)); tab[key] = b; tabs.add(b)
    fold = button(lambda: "down" if kept.get("folded") else "up", "Show only the newest message", lambda: (keep(folded=not kept.get("folded")), draw_chat()), "tiny", size=10, color=dim); tabs.pack_end(fold, False, False, 0)
    lines = column(7); roll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER, can_focus=False); roll.add(lines); newest = wrapped(""); newest.set_lines(3); newest.set_ellipsize(Pango.EllipsizeMode.END)
    page = column(8); said = wrapped(""); said.set_lines(8); said.set_ellipsize(Pango.EllipsizeMode.END)
    row = cls(Gtk.Box(spacing=6), "field"); entry = Gtk.Entry(placeholder_text="Message Wingmate", has_frame=False, hexpand=True); entry.get_accessible().set_name("Message Wingmate"); send_b = button("send", "Send", lambda: typed(), "round", size=12); send_b.set_size_request(24, 24); row.add(entry); row.pack_end(send_b, False, False, 0)
    for x in (top, slider, strip, lights, tabs, page, newest, roll, said, row): box.add(x)

    # -- the conversation
    def bottom(*_): a = roll.get_vadjustment(); a.set_value(a.get_upper() - a.get_page_size())
    def draw_chat():
        on, folded = st["panel"] == "chat", kept.get("folded"); fold.queue_draw(); show_if(fold, on and len(chat) > 1); named(fold, "Show the whole conversation" if folded else "Show only the newest message")
        show_if(newest, on and folded and chat); show_if(roll, on and not folded and chat); show_if(row, on)
        if chat: newest.set_text(chat[-1][1]); mark(newest, "dim", chat[-1][0])
        # A scroll view has no height of its own, so the window follows the measured conversation up to a limit.
        lines.show_all(); roll.set_size_request(-1, min(lines.get_preferred_height_for_width(WIDTH - 24)[1], TALLEST)); GLib.idle_add(lambda: bottom() and False); GLib.timeout_add(120, lambda: bottom() and False)
    def add(t, mine):
        """The conversation so far. Kept only in memory until Wingmate quits, just like the AI's own memory of it."""
        t = t.strip()
        if not t: return
        chat.append((mine, t)); l = cls(text(t, wrap=True, wrap_mode=Pango.WrapMode.WORD_CHAR, max_width_chars=38), "bubble", *(["mine"] if mine else [])); l.set_halign(Gtk.Align.END if mine else Gtk.Align.START); lines.add(l)
        if len(chat) > 60: chat.pop(0); lines.get_children()[0].destroy()
        if st["small"] and not mine: st["unseen"] = True; little.queue_draw(); tap.get_accessible().set_description("new answer")
        draw_chat()
    def show(t): t = one_line(t, 400); said.set_text(t); show_if(said, t)

    # -- which AI apps are here, and whether each has Wingmate open
    def draw_lights():
        open_now = power.links(); mine = agent_of(s.pick[0]); all_ = st["installed"] + sorted(open_now - set(st["installed"])); now = [(n, n in open_now or n == mine) for n in all_]
        if now == st["links"]: return
        st["links"] = now; empty(lights)
        for i, (n, on) in enumerate(now):
            b = Gtk.Button(can_focus=False); r = Gtk.Box(spacing=6); d = Gtk.DrawingArea(valign=Gtk.Align.CENTER); d.set_size_request(8, 8)
            def dot(_, cr, on=on): c = Gdk.RGBA(); c.parse(theme()["good" if on else "bad"]); Gdk.cairo_set_source_rgba(cr, c); cr.arc(4, 4, 4, 0, 7); cr.fill()
            d.connect("draw", dot); r.add(d); r.add(text(n, "note", *([] if on else ["dim"]))); b.add(r); named(b, f"{n}: " + ("connected" if on else "not connected"))
            if not on: b.connect("clicked", lambda _, n=n: connect(n))
            lights.attach(b, i % 4, i // 4, 1, 1)
        [c.show_all() for c in lights.get_children()]; show_if(lights, now)
    def connect(n):
        if n in ("Ollama", "LM Studio", "Jan"): open_("guide"); show(f"Start {n} and choose its model under Your AI."); return
        # Any AI that may edit its own settings can do the rest.
        Gtk.Clipboard.get(Gdk.SELECTION_CLIPBOARD).set_text(f'Connect yourself to Wingmate. Add an MCP server named "wingmate" to your own settings, with the command {os.path.expanduser("~")}/.local/bin/wingmate and the argument mcp. Change nothing else. Then tell me how to restart you.', -1)
        show(f"Copied. Paste it into {n}, then restart {n}.")
    def recount(): threading.Thread(target=lambda: ui(lambda l: (st.update(installed=l), draw_lights()))(minds.installed()), daemon=True).start(); return True

    # -- the other tabs
    def scrolled(rows, tall): r = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER, can_focus=False); r.add(rows); r.set_size_request(-1, min(tall, 300)); return r
    def routines():
        l = store.all(); page.add(wrapped("Nothing saved yet. Ask your AI to do something once, then say “save that as a routine”. It appears here and runs with one click.", "note", "dim")) if not l else None
        rows = column()
        for r in l:
            on = st["running"] == r.name; b = Gtk.Box(spacing=10); b.set_size_request(-1, 44); title = title_of(r); p = button("stop" if on else "play", ("Stop " if on else "Run ") + title, lambda r=r: play(r), "round", "hot", size=12); p.set_sensitive(on or not st["running"]); c = column(1, valign=Gtk.Align.CENTER, hexpand=True); c.add(text(title, "head", ellipsize=Pango.EllipsizeMode.END, max_width_chars=1, hexpand=True))
            if r.about: c.add(text(one_line(r.about), "dim", "small", ellipsize=Pango.EllipsizeMode.END, max_width_chars=1, hexpand=True))
            d = button("trash", "Delete " + title, lambda r=r: remove(r), "plain", color=dim); d.set_sensitive(not on); b.add(p); b.add(c); b.pack_end(d, False, False, 0); rows.add(b)
        if l: page.add(scrolled(rows, 44 * len(l)))
    def activity():
        l = diary.last(300)[::-1]
        if not l: page.add(wrapped("Nothing yet. Everything an AI reads, clicks or types through Wingmate is listed here.", "note", "dim")); return
        rows = column()
        for a in l:
            b = Gtk.Box(spacing=8); b.set_size_request(-1, 36); b.add(text(time.strftime("%H:%M:%S", time.localtime(a["time"])), "dim", "small", valign=Gtk.Align.START)); c = column(1); short = {"ellipsize": Pango.EllipsizeMode.END, "max_width_chars": 1, "hexpand": True}
            c.add(text(a["what"], "note", *([] if a["ok"] else ["bad"]), **short)); c.add(text(f"{a['app']} · {a['who']}" if a["app"] else a["who"], "dim", "small", **short)); b.add(c); rows.add(b)
        page.add(scrolled(rows, 36 * len(l))); f = Gtk.Box(spacing=8); f.add(wrapped("The last 300 actions, only on this computer. Typed text is not kept.", "note", "dim")); f.pack_end(push("Clear", lambda: (diary.clear(), open_("activity"))), False, False, 0); page.add(f)

    picks = {}
    def menu(options, active, act):
        """options are (value, words); a value of None is a heading. A list of its own, because the desktop's look would not fit on the glass."""
        b = cls(Gtk.Button(can_focus=False, valign=Gtk.Align.START), "push"); r = Gtk.Box(spacing=6); say = text("", ellipsize=Pango.EllipsizeMode.END, max_width_chars=16); r.add(say); r.pack_end(picture("choose", 11, ink), False, False, 0); b.add(r)
        b.show_now = lambda v: say.set_text(next((t for x, t in options if x == v), v)); b.show_now(active); m = Gtk.Menu(); m.get_style_context().add_class("wmmenu")
        def chosen(v): b.show_now(v); act(v)
        for v, t in options:
            i = Gtk.MenuItem(label=t, sensitive=v is not None); i.get_style_context().add_class("pick" if v is not None else "head"); m.append(i)
            if v is not None: i.connect("activate", lambda _, v=v: chosen(v))
        m.show_all(); b.list = m; b.connect("clicked", lambda *_: m.popup_at_widget(b, Gdk.Gravity.SOUTH_EAST, Gdk.Gravity.NORTH_EAST, None)); return b
    def guide_page():
        picks.clear(); wide, e = os.environ.get("DISPLAY") and not os.environ.get("WAYLAND_DISPLAY"), s.pick[0]; name = TITLES[e] if e != "own" else s.model or "Your model"; ok = minds.ready(e); deaf_ = voice.why_deaf(); mouth = Voice.mouth()
        def item(n, ok, head, note, side=None):
            r = Gtk.Box(spacing=9); d = Gtk.DrawingArea(valign=Gtk.Align.START); d.set_size_request(20, 20)
            def draw(_, cr):
                if ok: c = Gdk.RGBA(); c.parse(theme()["good"]); Gdk.cairo_set_source_rgba(cr, c); cr.arc(10, 10, 8.5, 0, 7); cr.fill(); cr.set_source_rgb(*((1, 1, 1) if not st["night"] else (.1, .1, .1))); icon(cr, "check", 2, 2); return
                dim(cr); cr.set_line_width(1.3); cr.arc(10, 10, 8, 0, 7); cr.stroke(); l = d.create_pango_layout(str(n)); l.set_font_description(Pango.FontDescription.from_string("sans 11px")); a, b = l.get_pixel_size(); cr.move_to(10 - a / 2, 10 - b / 2); PangoCairo.show_layout(cr, l)
            d.connect("draw", draw); c = column(2); c.add(text(head, "head")); c.add(wrapped(note, "small", "dim")); r.add(d); r.add(c)
            if side: r.pack_end(side, False, False, 0)
            page.add(r)
        item(1, wide, "Permission", "Wingmate can control apps and see the screen." if wide else "On Wayland Wingmate can only press buttons and fill in fields. Log in with an X11 session for everything.")
        opts, last = [], None
        for p, t in st["choices"]:
            if p[0] != last: opts.append((None, TITLES[p[0]])); last = p[0]
            opts.append((pick_id(p), t))
        now = pick_id(s.pick)
        if now not in [o[0] for o in opts]: opts.insert(0, (now, s.pick[1] or TITLES[e]))
        side = menu(opts, now, lambda i: think(parse_pick(i))); side.set_sensitive(not (mind and mind.busy)); picks["ai"] = side; side.get_accessible().set_name("Choose your AI")
        item(2, ok, "Your AI", (f"{name} answers when you talk. Other AI apps can connect too." if ok else f"{name} is not on this computer. Choose another one." if st["choices"] else "Talking needs Claude Code, Codex, or a model in Ollama or LM Studio.") + (" Looking for others…" if st["looking"] else " " + st["found"] if st["found"] else ""), side)
        side = menu([("id-ID", "Indonesia"), ("en-US", "English")], "id-ID" if s.id else "en-US", speak_in); side.get_accessible().set_name("Choose your language"); item(3, True, "Your language", "What you speak, and what Wingmate answers in.", side)
        item(4, bool(mouth and not deaf_), "Voice", ("Answers are read out by this computer. " if mouth else "To hear the answers, install speech-dispatcher or espeak-ng. ") + (deaf_ or "Your voice is understood on this computer."))
        picks["look"] = side = menu([(l, n) for l, _, n in LOOKS], kept["look"], dress); side.get_accessible().set_name("Choose day or night"); item(5, True, "Look", "Day, night, or the same as your desktop.", side)
        f = Gtk.Box(spacing=8); f.add(wrapped("Then press Start, and turn the microphone on to talk.", "note", "dim")); f.pack_end(push("Done", lambda: open_("chat")), False, False, 0); page.add(f); page.add(text(f"Wingmate {version}", "dim", "small", halign=Gtk.Align.CENTER))
    def redraw():
        """Fills the open tab again."""
        picks.clear(); empty(page); f = {"routines": routines, "activity": activity, "guide": guide_page}.get(st["panel"])
        if f: f(); [c.show_all() for c in page.get_children()]
        show_if(page, f)
    def open_(p):
        if st["panel"] == "guide" and p != "guide": keep(guided=True)
        st["panel"] = p; st["seen"] = state_of(p); [(mark(b, "on", k == p), b.queue_draw()) for k, b in tab.items()]
        if p == "guide": search()
        redraw(); draw_chat()
        if p != "chat": release()
    def state_of(p): return diary.changed() if p == "activity" else [r.name for r in store.all()] if p == "routines" else None
    def refresh():
        """Once a second, and only for the list that is open."""
        draw_lights(); dress()
        if st["panel"] in ("activity", "routines") and state_of(st["panel"]) != st["seen"]: st["seen"] = state_of(st["panel"]); redraw()
        return True
    def search():
        if st["looking"] or demo_seconds: return
        st["looking"] = True
        def found(r):
            st.update(choices=r[0] + ([(("own", s.model or ""), s.model or "Your model")] if s.api else []), found=r[1], looking=False)
            if st["panel"] == "guide": redraw()
        threading.Thread(target=lambda: ui(found)(minds.look()), daemon=True).start()
    def save(**k):
        try: save_config(file, **k)
        except (KError, OSError) as e: show(f"The choice could not be saved: {e}")
    def speak_in(l): s.language = l; save(language=l)
    def new_mind():
        # Late words of an AI that was replaced are not part of this conversation.
        st["brains"] += 1; n = st["brains"]; return brain.make(s, guide, ui(lambda k, t: event(k, t) if n == st["brains"] else None))
    def think(p):
        """Another model of the same AI keeps the conversation. Another AI starts fresh, so it is told what was said."""
        nonlocal mind
        old = s.pick
        if not p or p == old or not mind or mind.busy or st["runner"]: return
        save(brain=s.choose(p))
        if p[0] == old[0] != "own": mind.use(p[1])
        else:
            mind.quit(); mind = new_mind(); mind.warm(); t = "\n".join(("User: " if m else "You: ") + one_line(x, 400) for m, x in chat[-12:])
            st["earlier"] = f"[Earlier in this conversation, for context only:\n{t}\n]\n" if t else ""
        draw_lights(); GLib.idle_add(lambda: redraw() and False)

    # -- saved work, run as its own process so that it can be stopped like everything else
    def title_of(r): t = r.name.replace("-", " "); return t[:1].upper() + t[1:]
    def dialog(head, note, yes, extra=None):
        d = Gtk.MessageDialog(message_type=Gtk.MessageType.QUESTION, text=head, secondary_text=note, title="Wingmate"); d.set_wmclass("wingmate", "wingmate"); d.add_button("Cancel", 0); d.add_button(yes, 1); d.set_default_response(1); d.set_keep_above(True)
        if extra: d.get_content_area().add(extra); extra.show_all()
        r = d.run() == 1; return d, r
    def remove(r):
        d, yes = dialog(f"Delete “{title_of(r)}”?", "It goes to the trash.", "Delete"); d.destroy()
        if yes:
            try: Gio.File.new_for_path(os.path.join(store.folder, r.name + ".json")).trash(None)
            except GLib.Error as e: show(f"It could not be moved to the trash: {e.message}")
        open_("routines")
    def play(r):
        if st["running"] == r.name: st["runner"].terminate(); return
        if st["runner"] or mind.busy: return
        values = []
        if r.params:
            g = column(6, margin=12); f = {}
            for p in r.params: g.add(Gtk.Label(label=p.replace("_", " "), xalign=0)); f[p] = Gtk.Entry(activates_default=True); g.add(f[p])
            d, yes = dialog(title_of(r), r.about, "Run", g); values = [f"{p}={e.get_text()}" for p, e in f.items()]; d.destroy()
            if not yes: return
        stop_work()
        if not st["on"]: turn(True); st["once"] = True
        st.update(halted=False, speaking=0); p = subprocess.Popen([sys.executable, *minds.SERVER[:1], "run", r.name, *values], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, text=True); st.update(runner=p, running=r.name); phase("working", "Running " + title_of(r)); redraw()
        def ended(why):
            if st["runner"] is not p: return
            st.update(runner=None, running=None); last = [l.split("STOPPED: ", 1)[1] for l in why.splitlines() if "STOPPED: " in l]; t = title_of(r) + (": done." if p.returncode == 0 else ": stopped." if p.returncode < 0 else " stopped: " + one_line(last[-1] if last else why.replace("wingmate: ", ""), 160)); redraw()
            if st["on"]: following(); show(t)
        threading.Thread(target=lambda: ui(ended)((p.stderr.read(), p.wait())[0]), daemon=True).start()

    # -- the conversation as a machine: off, ready, listening, working, speaking
    def phase(p, t=None):
        st["phase"] = p; now = {"off": "Off", "ready": "On", "listening": "Listening", "working": "Working", "speaking": "Speaking"}[p]; say = {"listening": "Your turn: speak now", "speaking": "Wingmate is speaking: listen", "working": "Working: one moment"}.get(p)
        status.set_text(now); word.set_text(now); show_if(status, not say); show_if(strip, say); strip_say.set_text(say or ""); [mark(strip, k, k == p) for k in ("listening", "speaking", "working")]
        if t is not None: show(t)
        [show_if(b, p in ("working", "speaking")) for b in cuts]; [show_if(b, p != "off") for b in stops]; show_if(start_b, p == "off"); pill.set_margin_end(16 if p == "off" else 10)
        if "ai" in picks: picks["ai"].set_sensitive(p != "working")
        draw_mic(); w.queue_draw(); over.send(mood="busy" if p == "working" or (p == "speaking" and mind and mind.busy) else "calm" if st["on"] else "off")
    def draw_mic(): mark(mic_b, "hot", st["mic"]); named(mic_b, "Turn the microphone off" if st["mic"] else "Turn the microphone on"); mic_b.queue_draw()
    def turn(on):
        st["on"] = on; st["once"] = st["once"] and on
        if not demo_seconds: power.switch(on)
    def deaf(why):
        """Without ears the conversation cannot go on, so the microphone goes off with the reason. The power stays on."""
        voice.stop_listening()
        if st["once"]: turn(False)
        else: st["mic"] = False
        phase("ready" if st["on"] else "off", why)
    def event(kind, t):
        if kind in ("done", "failed"):
            if st["pending"]: q, st["pending"] = st["pending"], None; st["cutting"] = False; mind.ask(q); return
            stopped, st["cutting"] = st["cutting"], False
            if st["halted"]: return
            if kind == "failed" and not stopped: deaf("Stopped: " + t); return
            if not st["speaking"]: following()
        elif st["halted"] or st["cutting"] or st["pending"]: return
        elif kind == "working": st["speaking"] or phase("working")
        else: show(""); add(t, False); speak(t)
    mind = new_mind() if not demo_seconds else None
    def speak(t):
        st["speaking"] += 1; phase("speaking")
        def done():
            st["speaking"] = max(0, st["speaking"] - 1)
            if st["speaking"] or st["halted"] or voice.rec: return
            if mind.busy: phase("working")
            else: following()
        voice.say(t, ui(done))
    def following():
        """What comes next once the model is done and nothing is being read out. It never listens while it talks."""
        if st["speaking"] or mind.busy or voice.rec or st["runner"]: return
        if st["once"] or not st["on"]: turn(False); phase("off"); return
        if not live(): phase("ready"); return
        if voice.why_deaf(): deaf(voice.why_deaf()); return
        if time.time() - st["heard_at"] > PATIENCE: deaf("Microphone off for now. Your AI may still work."); return
        phase("listening"); voice.listen(ui(lambda v: (st.update(level=v), big.queue_draw(), little.queue_draw())), ui(heard))
    def heard(t):
        if not live(): return
        if t is None:
            st["fails"] += 1
            if st["fails"] >= 3: deaf("The microphone or whisper is not working."); return
        elif t:
            st["heard_at"], st["fails"] = time.time(), 0
            if t.lower().strip(" .,!?") in BYE: end(); return
            send(t); return
        GLib.timeout_add(300, lambda: following() and False)
    def begin():
        turn(True); st.update(halted=False, heard_at=time.time(), fails=0); d = st["mic"] and voice.why_deaf(); mind.warm()
        if d: deaf(d); return
        if not live(): phase("ready", "On. Your AI may work now."); return
        t = s.say("Halo, saya siap. Mau dibantu apa?", "Hi, I'm ready. What can I do?"); show(""); add(t, False); speak(t)
    def switch_mic():
        st["mic"] = not st["mic"]
        if st["mic"]: open(mic_file, "w").close()
        elif os.path.exists(mic_file): os.remove(mic_file)
        draw_mic()
        if not st["on"] or st["once"]: return
        if st["mic"]: st.update(halted=False, heard_at=time.time(), fails=0); show("Go ahead, I'm listening."); following()
        elif st["phase"] == "listening": voice.stop_listening(); phase("ready", "Microphone off. Your AI may still work.")
    seen = {n: power.mark(n) for n in ("knock", "stop", "show")}
    if "--knock" in args: seen["knock"] = 0
    def signals():
        for n in seen:
            m = power.mark(n)
            if m == seen[n]: continue
            seen[n] = m
            if n == "stop" and st["on"]: end("Stopped. Press Start to go on.")
            elif n == "show": whole()
            elif n == "knock":
                if not st["on"]: phase("off", "An AI wants to work. Press Start to allow it.")
                whole()
        return True
    def stop_work():
        voice.stop_listening(); voice.hush(); st["pending"] = None
        if st["runner"]: st["runner"].terminate()
        if mind.busy: st["cutting"] = True; mind.interrupt()
    def end(t=None): turn(False); st.update(halted=True, speaking=0); stop_work(); phase("off", t if t is not None else "See you.")
    def send(t):
        t = t.strip()
        if not t: return
        # One request without Start is the user's own wish, so it switches on just for that.
        if not st["on"]: turn(True); st["once"] = True
        busy = mind.busy; stop_work(); st.update(halted=False, speaking=0, heard_at=time.time()); add(t, True); phase("working", ""); q = st["earlier"] + (f"[front app: {st['front']}]\n" if st["front"] else "") + t; st["earlier"] = ""
        # An interrupted turn has to finish first; its result must not be mistaken for this answer.
        if busy: st["pending"] = q
        else: mind.ask(q)
    def cut_in(): stop_work(); st.update(speaking=0, heard_at=time.time()); GLib.timeout_add(400, lambda: following() and False)
    def typed():
        t = entry.get_text()
        if t.strip(): entry.set_text(""); release(); send(t)
    def watch_front():
        """Remembers the app the user is in, so that "this" has a meaning."""
        a = Gdk.Screen.get_default().get_active_window() if hasattr(Gdk.Screen, "get_active_window") else None
        try:
            if a and display():
                c = display().create_resource_object("window", a.get_xid()).get_wm_class()
                if c and c[1].lower() != "wingmate": st["front"] = c[1]
        except Exception: pass
        return True

    # -- the window only takes the keyboard while its text box is in use
    lent = {}
    def active():
        a = w.get_screen().get_active_window() if display() else None
        return a.get_xid() if a and a != w.get_window() else None
    def release(*_):
        """Gives the keyboard back to the window that had it."""
        had, x = w.is_active(), lent.pop("from", None); w.set_accept_focus(False); w.set_focus(None)
        if had and x:
            try:
                from Xlib import X as k; from Xlib.protocol import event as ev
                d = display(); d.screen().root.send_event(ev.ClientMessage(window=d.create_resource_object("window", x), client_type=d.intern_atom("_NET_ACTIVE_WINDOW"), data=(32, [2, Gtk.get_current_event_time(), 0, 0, 0])), event_mask=k.SubstructureRedirectMask | k.SubstructureNotifyMask); d.flush()
            except Exception: pass
        return False
    def focus_entry(*_):
        if not w.is_active(): lent["from"] = active()
        w.set_accept_focus(True); w.present_with_time(Gtk.get_current_event_time()); entry.grab_focus()
    entry.connect("activate", lambda *_: typed()); entry.connect("button-press-event", focus_entry); entry.connect("key-press-event", lambda _, e: (release(), True)[1] if e.keyval == Gdk.KEY_Escape else False); w.connect("focus-out-event", lambda *_: w.set_accept_focus(False) and False)
    entry.connect("changed", lambda *_: (mark(send_b, "hot", entry.get_text().strip()), send_b.set_sensitive(bool(entry.get_text().strip())))); send_b.set_sensitive(False)

    # -- place and size: the top right corner stays where the user put it
    spot = {"dragged": False, "size": None}
    def area():
        g = w.get_display(); p = kept.get("corner"); m = g.get_monitor(0).get_workarea(); m = m if m.width else g.get_monitor(0).get_geometry(); x, y = m.x + m.width - 16, m.y + 12
        if isinstance(p, list) and len(p) == 2 and all(isinstance(i, int) for i in p): m = g.get_monitor_at_point(p[0] - 20, p[1] + 20).get_workarea(); x, y = p
        W, H = w.get_allocated_width(), w.get_allocated_height()
        return min(max(x, m.x + min(W, m.width)), m.x + m.width), max(min(y, m.y + m.height - min(H, m.height)), m.y)
    def fit():
        W, H = w.get_size(); x, y = area()
        if tuple(w.get_position()) != (x - W, y): w.move(x - W, y)
        return False
    def sized(_, a):
        if (a.width, a.height) != spot["size"]: spot.update(size=(a.width, a.height), dragged=False); shape(); GLib.idle_add(fit)
    w.connect("size-allocate", sized)
    def moved(_, e):
        if spot["dragged"] and spot["size"] and (e.width, e.height) == spot["size"]:
            o = w.get_window().get_origin(); kept["corner"] = [o[1] + e.width, o[2]]; spot["save"] = spot.get("save", 0) + 1; n = spot["save"]; GLib.timeout_add(500, lambda: (n == spot["save"] and keep(corner=kept["corner"])) and False)
        return False
    w.connect("configure-event", moved)
    def carry(e, button=1): spot["dragged"] = True; w.begin_move_drag(button, int(e.x_root), int(e.y_root), e.time)
    def press(_, e):
        if e.type == Gdk.EventType.BUTTON_PRESS and e.button == 1: carry(e)
        elif e.type == Gdk.EventType.BUTTON_PRESS and e.button == 3: more.popup_at_pointer(e)
        return False
    more = Gtk.Menu(); more.get_style_context().add_class("wmmenu"); about = Gtk.MenuItem(label=f"Version {version}", sensitive=False); more.add(about); quit_ = Gtk.MenuItem(label="Quit Wingmate"); quit_.connect("activate", lambda *_: w.destroy()); more.add(quit_); more.show_all()
    w.connect("button-press-event", press)
    # A click on the small window opens it, a drag moves it.
    grab = {}
    tap.add_events(Gdk.EventMask.POINTER_MOTION_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK)
    def tap_press(_, e):
        if e.button != 1: return False
        grab["at"] = (e.x_root, e.y_root); return True
    def tap_move(_, e):
        if "at" in grab and max(abs(e.x_root - grab["at"][0]), abs(e.y_root - grab["at"][1])) > 4: x, y = grab.pop("at"); spot["dragged"] = True; w.begin_move_drag(1, int(x), int(y), e.time)
        return True
    def tap_up(_, e):
        if grab.pop("at", None): whole()
        return True
    tap.connect("button-press-event", tap_press); tap.connect("motion-notify-event", tap_move); tap.connect("button-release-event", tap_up)
    def sizes(): box.set_visible(not st["small"]); pill.set_visible(st["small"]); w.queue_draw()
    def shrink(): release(); slide(False); st["small"] = True; sizes()
    def whole():
        """Brings back the whole window, also when it was small or closed."""
        st.update(small=False, unseen=False); sizes(); w.show(); GLib.idle_add(fit); w.get_window().raise_()
    def close():
        """Stops everything first, so that it is never on unseen. Starting Wingmate again brings the window back."""
        end(); release(); slide(False); w.hide(); st["small"] = False; sizes()
    w.connect("destroy", Gtk.main_quit)

    show_if(slider, False); show_if(lights, False); frame.show_all(); pill.hide(); dress(); recount(); phase("off", "Press Start to let your AI work."); open_("chat" if kept.get("guided") or demo_seconds else "guide"); w.realize(); x, y = area(); w.move(x - w.get_preferred_width()[1], y); w.show()
    if not demo_seconds:
        mind.warm(); GLib.timeout_add(700, watch_front); GLib.timeout_add(250, signals); GLib.timeout_add(1000, refresh); GLib.timeout_add(10000, recount)
    else:
        scenes = [("off", None, ""), ("ready", None, "On. Your AI may work now."), ("listening", True, s.say("Buka Firefox dan cari resep rendang", "Open Firefox and find a pasta recipe")), ("working", False, s.say("Oke, saya buka Firefox dan cari resepnya.", "Okay, opening Firefox to look for it.")), ("speaking", False, s.say("Sudah. Ada tiga resep di layar.", "Done. There are three recipes on screen."))]
        class Idle: busy = False
        mind = Idle()
        def scene(p, mine, t):
            st.update(on=p != "off", mic=p not in ("off", "ready"), level=0.7); phase(p, t if mine is None else "")
            if mine is not None: add(t, mine)
        for i, x in enumerate(scenes): GLib.timeout_add(int(i * demo_seconds * 1000) + 1, lambda x=x: scene(*x) and False)
        GLib.timeout_add(int(len(scenes) * demo_seconds * 1000), Gtk.main_quit)
    Gtk.main()
    turn(False)
    if mind and not demo_seconds: stop_work(); mind.quit()
    over.close()


def demo(config, guide, args): main(config, guide, args, float(args[0]) if args else 3)
