"""Click-through drawing above everything: the neon frame, highlights and a status line. Its own process, fed with JSON lines."""
import json, math, os, subprocess, sys, threading, time


class Overlay:
    """The side that sends. Without a display it silently does nothing."""
    def __init__(self): self.p, self.kept, self.lock = None, 0, threading.Lock()
    @property
    def pid(self): return self.p.pid if self.p else -1
    def send(self, **m):
        with self.lock:
            try:
                if not self.p or self.p.poll() is not None:
                    self.p = subprocess.Popen([sys.executable, "-m", "wingmate", "overlay"], stdin=subprocess.PIPE, stdout=subprocess.DEVNULL,
                                              stderr=subprocess.DEVNULL, env={**os.environ, "PYTHONPATH": os.pathsep.join(sys.path)})
                self.p.stdin.write((json.dumps(m) + "\n").encode()); self.p.stdin.flush()
            except OSError: pass
    def hold(self, seconds=6):
        # The voice app already draws the frame for the server it starts itself.
        if "WINGMATE_CHILD" not in os.environ: self.send(mood="busy", hold=seconds)
    def keep(self, status):
        if time.time() - self.kept > 1.5: self.kept = time.time(); self.send(marks=[], status=status, seconds=2.5)
    def close(self):
        if self.p:
            try: self.p.stdin.close()
            except OSError: pass


def main():
    import cairo, gi
    gi.require_version("Gtk", "3.0"); gi.require_version("Gdk", "3.0")
    from gi.repository import Gdk, GLib, Gtk
    from .desk import X
    ORANGE = (1.0, 0.42, 0.13)
    state = {"mood": "off", "until": 0, "edges": [], "marks": [], "gen": 0}

    def window(x, y, w, h, draw):
        win = Gtk.Window(type=Gtk.WindowType.POPUP); win.set_wmclass("wingmate-overlay", "wingmate-overlay"); win.set_title("wingmate-overlay")
        win.set_app_paintable(True); win.set_accept_focus(False); win.set_keep_above(True); win.move(x, y); win.set_default_size(max(1, w), max(1, h)); win.resize(max(1, w), max(1, h))
        v = win.get_screen().get_rgba_visual(); clear = bool(v and win.get_screen().is_composited())
        if clear: win.set_visual(v)
        def paint(_, cr):
            if clear: cr.set_operator(cairo.Operator.SOURCE); cr.set_source_rgba(0, 0, 0, 0); cr.paint(); cr.set_operator(cairo.Operator.OVER)
            draw(cr, w, h, clear); return True
        win.connect("draw", paint); win.realize(); win.input_shape_combine_region(cairo.Region()); win.show_all()
        return win

    def frame():
        """Four strips per monitor, so the middle of the screen stays free even without transparency."""
        d, out = Gdk.Display.get_default(), []
        deep = 34 if Gdk.Screen.get_default().is_composited() else 5
        for i in range(d.get_n_monitors()):
            g = d.get_monitor(i).get_geometry()
            for side, (x, y, w, h) in enumerate(((g.x, g.y, g.width, deep), (g.x, g.y + g.height - deep, g.width, deep), (g.x, g.y, deep, g.height), (g.x + g.width - deep, g.y, deep, g.height))):
                def draw(cr, w, h, clear, side=side):
                    if not clear: cr.set_source_rgb(*ORANGE); cr.paint(); return
                    a = strength()
                    p = [(0, 0, 0, h), (0, h, 0, 0), (0, 0, w, 0), (w, 0, 0, 0)][side]
                    grad = cairo.LinearGradient(*p)
                    for at, c, alpha in ((0, ORANGE, 1), (0.06, (1, 0.9, 0.8), 1), (0.12, (1, 0.9, 0.8), 1), (0.2, ORANGE, 0.95), (0.35, ORANGE, 0.35), (1, ORANGE, 0)): grad.add_color_stop_rgba(at, *c, alpha * a)
                    cr.set_source(grad); cr.paint()
                out.append(window(x, y, w, h, draw))
        return out

    def strength():
        low, high, t = (0.3, 1, 0.9) if state["mood"] == "busy" else (0.12, 0.5, 2.4)
        return low + (high - low) * (0.5 - 0.5 * math.cos(time.time() * math.pi / t))

    def set_mood(m):
        if m == state["mood"]: return
        was, state["mood"] = state["mood"], m
        if m == "off": [w.destroy() for w in state["edges"]]; state["edges"] = []
        elif was == "off": state["edges"] = frame()

    def show(marks, status, seconds):
        state["gen"] += 1; g = state["gen"]
        [w.destroy() for w in state["marks"]]; out = []
        def solid(cr, w, h, clear): cr.set_source_rgb(0.85, 0.42, 0.27); cr.paint()
        def label(text, bg):
            def draw(cr, w, h, clear): cr.set_source_rgb(*bg); cr.paint(); cr.set_source_rgb(1, 1, 1); cr.select_font_face("sans"); cr.set_font_size(13); cr.move_to(9, 18); cr.show_text(text)
            return draw
        for m in marks:
            x, y, w, h = (int(v) for v in m["rect"]); x, y, w, h = x - 4, y - 4, w + 8, h + 8
            for r in ((x, y, w, 3), (x, y + h - 3, w, 3), (x, y, 3, h), (x + w - 3, y, 3, h)): out.append(window(*r, solid))
            if m.get("label"): out.append(window(x, y - 30 if y > 34 else y + h + 4, 18 + 8 * len(m["label"]), 26, label(m["label"], (0.85, 0.42, 0.27))))
        if status:
            s = Gdk.Display.get_default().get_monitor(0).get_geometry(); w = 18 + 8 * len(status)
            out.append(window(s.x + (s.width - w) // 2, s.y + 40, w, 26, label(status, (0.12, 0.12, 0.12))))
        state["marks"] = out
        def end():
            if g == state["gen"]: [w.destroy() for w in state["marks"]]; state["marks"] = []
        GLib.timeout_add(int(seconds * 1000), end)

    def tick():
        if state["until"] and time.time() > state["until"]: state["until"] = 0; set_mood("off")
        if state["edges"] and Gdk.Screen.get_default().is_composited(): [w.queue_draw() for w in state["edges"]]
        return True

    def got(m):
        if "mood" in m: state["until"] = time.time() + m["hold"] if m.get("hold") else 0; set_mood(m["mood"])
        if "marks" in m: show(m["marks"], m.get("status", ""), m.get("seconds", 2))

    def listen():
        for l in sys.stdin:
            try: GLib.idle_add(got, json.loads(l))
            except ValueError: pass
        GLib.idle_add(Gtk.main_quit)
    threading.Thread(target=listen, daemon=True).start()
    GLib.timeout_add(50, tick); Gtk.main()


def ask(title, body):
    """A dialog in its own process. No is the default, and silence means no."""
    r = subprocess.run([sys.executable, "-m", "wingmate", "dialog", title, body], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                       env={**os.environ, "PYTHONPATH": os.pathsep.join(sys.path)})
    return r.returncode == 10


def dialog(title, body):
    import gi
    gi.require_version("Gtk", "3.0")
    from gi.repository import GLib, Gtk
    d = Gtk.MessageDialog(message_type=Gtk.MessageType.WARNING, text=title, secondary_text=body, title="Wingmate"); d.set_wmclass("wingmate", "wingmate")
    d.add_button("Tidak / No", 0); d.add_button("Izinkan / Allow", 10); d.set_default_response(0); d.set_keep_above(True)
    GLib.timeout_add_seconds(60, lambda: d.response(0)); r = d.run()
    return 10 if r == 10 else 0
