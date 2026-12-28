#!/usr/bin/env python3
"""A tiny window used by e2e.py, so tests never touch real apps. `canvas` draws everything itself, like a game."""
import sys, time, gi
gi.require_version("Gtk", "3.0"); gi.require_version("Gdk", "3.0")
from gi.repository import Gdk, GLib, Gtk
w = Gtk.Window(title="Wingmate Fixture"); w.set_wmclass("fixture", "fixture"); w.set_default_size(360, 260); w.move(200, 200); w.connect("destroy", Gtk.main_quit)
if "canvas" in sys.argv:
    s = {"dots": 0, "wheel": 0, "hits": 0, "held": 0.0, "down": None}
    c = Gtk.DrawingArea(); c.set_can_focus(True); c.get_accessible().set_name(""); w.add(c)
    c.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON1_MOTION_MASK | Gdk.EventMask.SCROLL_MASK | Gdk.EventMask.KEY_PRESS_MASK | Gdk.EventMask.KEY_RELEASE_MASK)
    def tell(**k): s.update(k); w.set_title(f"dots {s['dots']} wheel {s['wheel']} hits {s['hits']} held {s['held']:.1f}")
    def draw(_, cr):
        cr.set_source_rgb(1, 1, 1); cr.paint(); cr.set_source_rgb(1, .6, .2); cr.rectangle(100, 40, 160, 50); cr.fill()
        cr.set_source_rgb(0, 0, 0); cr.select_font_face("sans"); cr.set_font_size(22); cr.move_to(122, 73); cr.show_text("LEVEL UP")
    c.connect("draw", draw); c.connect("motion-notify-event", lambda *_: tell(dots=s["dots"] + 1)); c.connect("scroll-event", lambda *_: tell(wheel=s["wheel"] + 1))
    c.connect("button-press-event", lambda _, e: tell(hits=s["hits"] + 1) if 100 < e.x < 260 and 40 < e.y < 90 else None)
    c.connect("key-press-event", lambda *_: s.update(down=s["down"] or time.time())); c.connect("key-release-event", lambda *_: tell(held=time.time() - s["down"], down=None) if s["down"] else None)
    tell(); w.show_all(); c.grab_focus()
else:
    b, n = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6), 0
    name, secret, label = Gtk.Entry(), Gtk.Entry(visibility=False, text="hunter2"), Gtk.Label(label="count 0")
    name.get_accessible().set_name("Name"); secret.get_accessible().set_name("Secret")
    def add(*_):
        global n
        n += 1; label.set_text(f"count {n} {name.get_text()}")
    bar, view, dev, bump = Gtk.MenuBar(), Gtk.MenuItem(label="View"), Gtk.MenuItem(label="Developer"), Gtk.MenuItem(label="Bump")
    m1, m2 = Gtk.Menu(), Gtk.Menu(); view.set_submenu(m1); m1.append(dev); dev.set_submenu(m2); m2.append(bump); bar.append(view); bump.connect("activate", add)
    a, l, d = Gtk.Button(label="Add"), Gtk.Button(label="Later"), Gtk.Button(label="Delete")
    a.connect("clicked", add); l.connect("clicked", lambda *_: GLib.timeout_add(1000, lambda: label.set_text("Ready"))); d.connect("clicked", lambda *_: label.set_text("DELETED"))
    for x in (bar, name, secret, a, l, d, label): b.add(x)
    w.add(b); w.show_all(); name.grab_focus()
GLib.timeout_add_seconds(90, Gtk.main_quit); w.present(); Gtk.main()
