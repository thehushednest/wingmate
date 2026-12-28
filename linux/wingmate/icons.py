"""Small drawings on a grid of 16, because symbol fonts are missing on many systems. The caller sets the colour."""
import math
PI = math.pi


def rounded(cr, x, y, w, h, r):
    r = min(r, w / 2, h / 2); cr.new_sub_path(); cr.arc(x + w - r, y + r, r, -PI / 2, 0); cr.arc(x + w - r, y + h - r, r, 0, PI / 2); cr.arc(x + r, y + h - r, r, PI / 2, PI); cr.arc(x + r, y + r, r, PI, 1.5 * PI); cr.close_path()


def icon(cr, name, x, y, size=16):
    import cairo
    def line(*p, w=1.6):
        cr.set_line_width(w); cr.new_path(); [cr.line_to(*q) for q in p]; cr.stroke()
    def dot(x, y, r): cr.new_path(); cr.arc(x, y, r, 0, 2 * PI); cr.fill()
    def ring(x, y, r, w=1.4): cr.set_line_width(w); cr.new_path(); cr.arc(x, y, r, 0, 2 * PI); cr.stroke()
    def fill(*p): cr.new_path(); [cr.line_to(*q) for q in p]; cr.close_path(); cr.fill()
    cr.save(); cr.translate(x, y); cr.scale(size / 16, size / 16); cr.set_line_cap(cairo.LineCap.ROUND); cr.set_line_join(cairo.LineJoin.ROUND)
    if name in ("mic", "muted"):
        cr.new_path(); rounded(cr, 5.6, .8, 4.8, 8.6, 2.4); cr.fill(); cr.set_line_width(1.5); cr.new_path(); cr.arc(8, 7.2, 4.6, 0, PI); cr.stroke(); line((8, 11.8), (8, 14.6)); line((5.6, 14.8), (10.4, 14.8))
        if name == "muted": line((2, 2), (14, 14), w=1.8)
    elif name == "stop": cr.new_path(); rounded(cr, 3, 3, 10, 10, 1.6); cr.fill()
    elif name == "sun":
        dot(8, 8, 3.1); [line((8 + 5.2 * math.cos(a), 8 + 5.2 * math.sin(a)), (8 + 6.8 * math.cos(a), 8 + 6.8 * math.sin(a)), w=1.5) for a in (i * PI / 4 for i in range(8))]
    elif name == "half": ring(8, 8, 6, 1.6); cr.new_path(); cr.arc(8, 8, 6, -PI / 2, PI / 2); cr.close_path(); cr.fill()
    elif name == "moon":
        cr.push_group_with_content(cairo.Content.COLOR_ALPHA); dot(7.6, 8.4, 6.2); cr.set_source_rgba(0, 0, 0, 1); cr.set_operator(cairo.Operator.DEST_OUT); dot(10.8, 5.4, 5.2); cr.pop_group_to_source(); cr.paint()
    elif name == "hand":
        for fx, top in ((5.3, 3.8), (7.4, 2.2), (9.5, 2.4), (11.6, 4)): line((fx, top), (fx, 9), w=1.7)
        cr.new_path(); rounded(cr, 4.5, 7.5, 7.9, 7, 3.2); cr.fill(); line((2.8, 8.8), (5.6, 12), w=1.8)
    elif name == "minus": line((3.5, 8), (12.5, 8))
    elif name == "close": line((4, 4), (12, 12)); line((12, 4), (4, 12))
    elif name == "up": line((3.5, 10.2), (8, 5.8), (12.5, 10.2), w=2)
    elif name == "down": line((3.5, 5.8), (8, 10.2), (12.5, 5.8), w=2)
    elif name == "choose": line((4.5, 6), (8, 2.6), (11.5, 6), w=1.7); line((4.5, 10), (8, 13.4), (11.5, 10), w=1.7)
    elif name == "send": line((8, 13), (8, 3.4), w=1.9); line((3.8, 7.4), (8, 3.2), (12.2, 7.4), w=1.9)
    elif name == "chat": cr.set_line_width(1.4); cr.new_path(); rounded(cr, 1.6, 2.4, 12.8, 9, 2.6); cr.stroke(); line((4.6, 11.6), (4.6, 14.2), (7.6, 11.6), w=1.4)
    elif name == "routines": cr.set_line_width(1.3); cr.new_path(); rounded(cr, 2.4, 5.2, 11.2, 9.4, 2); cr.stroke(); fill((6.5, 7.4), (6.5, 12.4), (10.6, 9.9)); line((3.8, 3), (12.2, 3), w=1.3); line((5.4, .9), (10.6, .9), w=1.3)
    elif name == "list":
        for ly in (3.6, 8, 12.4): dot(2.4, ly, 1); line((5.6, ly), (14, ly), w=1.4)
    elif name == "gear":
        ring(8, 8, 4.7, 1.4); ring(8, 8, 1.9, 1.3); [line((8 + 5.2 * math.cos(a), 8 + 5.2 * math.sin(a)), (8 + 6.6 * math.cos(a), 8 + 6.6 * math.sin(a)), w=2) for a in (i * PI / 4 for i in range(8))]
    elif name == "play": fill((4.4, 2.4), (4.4, 13.6), (13.4, 8))
    elif name == "trash": line((2.8, 4.2), (13.2, 4.2), w=1.3); line((6, 4), (6.3, 2.2), (9.7, 2.2), (10, 4), w=1.3); line((4, 4.4), (4.8, 14), (11.2, 14), (12, 4.4), w=1.3); line((6.7, 7), (6.9, 11.4), w=1.1); line((9.3, 7), (9.1, 11.4), w=1.1)
    elif name == "speaker":
        fill((1.6, 5.6), (4.4, 5.6), (8, 2.4), (8, 13.6), (4.4, 10.4), (1.6, 10.4))
        for r in (3.2, 6): cr.set_line_width(1.5); cr.new_path(); cr.arc(8.4, 8, r, -.8, .8); cr.stroke()
    elif name == "hourglass": line((3.6, 1.8), (12.4, 1.8)); line((3.6, 14.2), (12.4, 14.2)); fill((4.8, 2), (11.2, 2), (8, 8)); fill((8, 8), (4.8, 14), (11.2, 14))
    elif name == "pointer": fill((4, 2), (13, 9.2), (9, 9.6), (11.2, 13.8), (9.2, 14.8), (7.1, 10.5), (4, 13.2))
    elif name == "check": line((4.2, 8.3), (7, 11), (11.8, 5.2), w=1.7)
    cr.restore()
