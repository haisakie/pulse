"""Builds the controller drawings (PS5, PS4, Xbox) as one JSON file both the web preview and Vanta draw from."""
import json, math

def rot(points, deg, cx, cy):
    a = math.radians(deg); c, s = math.cos(a), math.sin(a)
    return [(cx + x * c - y * s, cy + x * s + y * c) for x, y in points]

def poly(pts):
    return "M " + " L ".join(f"{x:.1f} {y:.1f}" for x, y in pts) + " Z"

# One d-pad arrow round its centre, pointing up (a rounded-ish pentagon).
ARROW = [(-10, -33), (10, -33), (13, -30), (13, -19), (0, -8), (-13, -19), (-13, -30)]
def arrow(cx, cy, deg): return poly(rot(ARROW, deg, cx, cy))
def circle_path(cx, cy, r):
    return f"M {cx-r:.1f} {cy:.1f} A {r} {r} 0 1 0 {cx+r:.1f} {cy:.1f} A {r} {r} 0 1 0 {cx-r:.1f} {cy:.1f} Z"
def pill_path(cx, cy, w, h, deg=0):
    # A capsule as a polygon of its two round ends (so it can be turned).
    r = min(w, h) / 2
    long_ = abs(h - w) / 2
    if h > w:
        top = [(r * math.cos(math.pi + math.pi * i / 12), -long_ + r * math.sin(math.pi + math.pi * i / 12)) for i in range(13)]
        bot = [(r * math.cos(math.pi * i / 12), long_ + r * math.sin(math.pi * i / 12)) for i in range(13)]
    else:
        top = [(long_ + r * math.cos(-math.pi / 2 + math.pi * i / 12), r * math.sin(-math.pi / 2 + math.pi * i / 12)) for i in range(13)]
        bot = [(-long_ + r * math.cos(math.pi / 2 + math.pi * i / 12), r * math.sin(math.pi / 2 + math.pi * i / 12)) for i in range(13)]
    return poly(rot(top + bot, deg, cx, cy))

# Flat, dark, quiet: one grey body, slightly lighter buttons with a fine edge, rings round the sticks.
G = {
    "body":   {"k": "l", "s": [[0, "#303036"], [1, "#26262b"]]},
    "lower":  {"k": "l", "s": [[0, "#222227"], [1, "#1b1b1f"]]},
    "trig":   {"k": "l", "s": [[0, "#36363c"], [1, "#2a2a30"]]},
    "btn":    {"k": "l", "s": [[0, "#45454d"], [1, "#393940"]]},
    "btnHi":  {"k": "l", "s": [[0, "#56565f"], [1, "#48484f"]]},
    "ring":   {"k": "l", "s": [[0, "#2f2f35"], [1, "#27272c"]]},
    "ringHi": {"k": "l", "s": [[0, "#3c3c43"], [1, "#323238"]]},
    "tpad":   {"k": "l", "s": [[0, "#29292e"], [1, "#232327"]]},
    "tpadHi": {"k": "l", "s": [[0, "#323238"], [1, "#2b2b30"]]},
}
EDGE = "#ffffff26"
INK = "#e4e2ee"

def tab(x, w=62, top=10, bottom=84):
    """A trigger seen from the front: a tall rounded tab."""
    return f"M {x-w/2} {bottom} C {x-w/2-2} {top+40} {x-w/2+6} {top+4} {x} {top} C {x+w/2-6} {top+4} {x+w/2+2} {top+40} {x+w/2} {bottom} Z"

def triggers(lx, rx, w=62, top=10, bottom=84, xbox=False):
    out = []
    for x, lab in ((lx, "LT" if xbox else "L2 → LT"), (rx, "RT" if xbox else "R2 → RT")):
        out.append({"d": tab(x, w, top, bottom), "f": "g:trig", "st": "#ffffff14", "tip": "Triggers stay triggers"})
        out.append({"d": f"M {x-w/2-1} {bottom-14} L {x+w/2+1} {bottom-14} L {x+w/2+2} {bottom} L {x-w/2-2} {bottom} Z", "f": "#1d1d21"})
    return out

def bumpers(lx, rx, y, w=86):
    return {
        "L1": {"d": f"M {lx-w/2} {y+16} C {lx-w/2+4} {y+4} {lx+w/2-6} {y} {lx+w/2} {y+6} L {lx+w/2} {y+16} Z", "f": "g:btn", "hv": "g:btnHi", "lx": lx + 2, "ly": y + 10, "size": 10.5},
        "R1": {"d": f"M {rx+w/2} {y+16} C {rx+w/2-4} {y+4} {rx-w/2+6} {y} {rx-w/2} {y+6} L {rx-w/2} {y+16} Z", "f": "g:btn", "hv": "g:btnHi", "lx": rx - 2, "ly": y + 10, "size": 10.5},
    }

def body(shell, lower=None):
    art = [{"d": shell, "f": "#2b2b30"}]
    if lower: art.append({"d": lower, "f": "g:lower"})
    art.append({"d": shell, "st": "#ffffff12", "sw": 1.2})
    return art

def face(cx, cy, gap, r=20):
    return {n: {"d": circle_path(x, y, r), "f": "g:btn", "hv": "g:btnHi", "lx": x, "ly": y, "size": 13.5}
            for n, x, y in (("Triangle", cx, cy - gap), ("Cross", cx, cy + gap), ("Square", cx - gap, cy), ("Circle", cx + gap, cy))}

BIG_ARROW = [(-17, -50), (17, -50), (19, -47), (19, -30), (0, -13), (-19, -30), (-19, -47)]
def dpad(cx, cy):
    return {n: {"d": poly(rot(BIG_ARROW, deg, cx, cy)), "f": "g:btn", "hv": "g:btnHi", "lx": cx + ox, "ly": cy + oy, "size": 13}
            for n, deg, ox, oy in (("Up", 0, 0, -33), ("Right", 90, 33, 0), ("Down", 180, 0, 33), ("Left", 270, -33, 0))}

def cross_dpad(cx, cy, r=48):
    """Xbox's d-pad: one cross in a round dish; each arm is its own button."""
    art = [{"d": circle_path(cx, cy, r), "f": "#2c2c31", "st": "#ffffff2a", "sw": 1.4}]
    a, t = 13, r - 8   # half the arm's width, how far it reaches
    arms = {"Up": f"M {cx-a} {cy-a} L {cx-a} {cy-t} L {cx+a} {cy-t} L {cx+a} {cy-a} Z",
            "Down": f"M {cx-a} {cy+a} L {cx-a} {cy+t} L {cx+a} {cy+t} L {cx+a} {cy+a} Z",
            "Left": f"M {cx-a} {cy-a} L {cx-t} {cy-a} L {cx-t} {cy+a} L {cx-a} {cy+a} Z",
            "Right": f"M {cx+a} {cy-a} L {cx+t} {cy-a} L {cx+t} {cy+a} L {cx+a} {cy+a} Z"}
    art.append({"d": f"M {cx-a} {cy-a} L {cx+a} {cy-a} L {cx+a} {cy+a} L {cx-a} {cy+a} Z", "f": "#3d3d44"})
    off = {"Up": (0, -(a + t) / 2), "Down": (0, (a + t) / 2), "Left": (-(a + t) / 2, 0), "Right": ((a + t) / 2, 0)}
    spots = {n: {"d": d, "f": "#3d3d44", "hv": "g:btnHi", "lx": cx + off[n][0], "ly": cy + off[n][1], "size": 12.5, "edge": "none"} for n, d in arms.items()}
    return art, spots

def stick(name, x, y, r=40):
    """A stick: a lighter ring with a soft white halo round a dark top."""
    return {name: {"d": circle_path(x, y, r), "f": "#3a3a40", "hv": "#46464d", "st": "#ffffff40", "lx": x, "ly": y, "size": 13.5,
                   "extra": [{"d": circle_path(x, y, r + 1), "st": "#ffffff", "sw": 4, "fx": "glow", "o": .35},
                             {"d": circle_path(x, y, r - 12), "f": "#28282d", "st": "#00000099", "sw": 2}]}}

def mirror_shape(left, cx):
    """A closed outline from its left half (points and curves from top centre round to bottom centre, as
    [("M"|"L"|"C", [x, y, ...])]), mirrored round x = cx."""
    def flip(nums): return [2 * cx - v if i % 2 == 0 else v for i, v in enumerate(nums)]
    out = [f"{op} " + " ".join(f"{v:.1f}" for v in nums) for op, nums in left]
    # Back up the right side: walk the left half backwards, mirrored.
    rev = []
    pts = [nums[-2:] for _, nums in left]
    for i in range(len(left) - 1, 0, -1):
        op, nums = left[i]
        if op == "C":
            c1, c2 = nums[0:2], nums[2:4]
            rev.append("C " + " ".join(f"{v:.1f}" for v in flip(c2 + c1 + pts[i - 1])))
        else:
            rev.append("L " + " ".join(f"{v:.1f}" for v in flip(pts[i - 1])))
    return " ".join(out + rev) + " Z"

def scaled(path, ox, oy, k, cx=300):
    """Moves a path drawn in the screenshot's pixels into the drawing's space."""
    import re
    nums = [float(v) for v in re.findall(r"-?\d+(?:\.\d+)?", path)]
    ops = re.findall(r"[MLCZ]", path)
    it = iter(nums); out = []
    for tok in re.findall(r"[MLCZ]|-?\d+(?:\.\d+)?", path):
        if tok in "MLCZ": out.append(tok); continue
    # Pairs in order.
    xy = [((nums[i] - ox) * k + cx, (nums[i + 1] - oy) * k) for i in range(0, len(nums), 2)]
    res, j = [], 0
    for tok in re.findall(r"[MLCZ]|-?\d+(?:\.\d+)?", path):
        if tok in "MLCZ": res.append(tok); continue
        if j % 2 == 0: res.append(f"{xy[j // 2][0]:.1f} {xy[j // 2][1]:.1f}")
        j += 1
    return " ".join(res)

def tri(cx, cy, deg, size=5):
    """A small arrow-head icon."""
    return {"d": poly(rot([(0, -size), (size * 0.95, size * 0.7), (-size * 0.95, size * 0.7)], deg, cx, cy)), "f": "#9a9aa4"}

def ps5():
    # Measured off a front view of a DualSense: x round its middle (458), y from the top of the triggers.
    K, OX, OY = 0.95, 458, 135
    S = lambda path: scaled(path, OX, OY, K)
    P = lambda x, y: ((x - OX) * K + 300, (y - OY) * K)
    left = [("M", [458, 228]), ("L", [345, 228]), ("C", [298, 228, 250, 231, 222, 245]), ("C", [196, 260, 184, 290, 175, 330]),
            ("C", [162, 392, 152, 470, 150, 540]), ("C", [148, 592, 153, 624, 180, 631]), ("C", [204, 637, 222, 627, 238, 602]),
            ("C", [254, 576, 270, 540, 290, 512]), ("C", [306, 493, 324, 486, 346, 486]), ("L", [458, 486])]
    shell = S(mirror_shape(left, 458))
    # The grips' lower, darker half.
    lower_left = [("M", [458, 470]), ("L", [340, 470]), ("C", [300, 470, 272, 480, 250, 500]), ("C", [222, 528, 200, 560, 186, 600]),
                  ("C", [190, 620, 206, 632, 222, 626]), ("C", [236, 618, 250, 590, 268, 556]), ("C", [286, 522, 312, 488, 346, 486]), ("L", [458, 486])]
    lower = S(mirror_shape(lower_left, 458))
    touch_l = [("M", [458, 238]), ("L", [330, 238]), ("L", [352, 336]), ("C", [356, 352, 366, 360, 384, 360]), ("L", [458, 360])]
    touch = S(mirror_shape(touch_l, 458))
    outline = S("M 330 238 L 352 336 C 356 352 366 360 384 360 L 532 360 C 550 360 560 352 564 336 L 586 238")
    art = []
    # Triggers, each with its dark band where it meets the shoulder.
    for cx in (262, 654):
        art.append({"d": S(f"M {cx-34} 208 C {cx-34} 172 {cx-24} 146 {cx} 142 C {cx+24} 146 {cx+34} 172 {cx+34} 208 Z"), "f": "#2e2e33", "st": "#ffffff10", "tip": "Triggers stay triggers"})
        art.append({"d": S(f"M {cx-37} 196 L {cx+37} 196 L {cx+38} 212 L {cx-38} 212 Z"), "f": "#1e1e22"})
    # The dark band behind the shoulders.
    art.append({"d": S("M 326 216 L 590 216 L 590 236 L 326 236 Z"), "f": "#1b1b1f"})
    core_l = [("M", [458, 470]), ("L", [346, 470]), ("C", [322, 472, 304, 488, 288, 512]), ("C", [268, 542, 252, 576, 236, 604]),
              ("C", [230, 616, 226, 626, 222, 634]), ("L", [458, 640])]
    core = S(mirror_shape(core_l, 458))
    art += [{"d": core, "f": "#19191c"}, {"d": shell, "f": "#2b2b30"}, {"d": shell, "st": "#ffffff0e", "sw": 1}]
    # The seam down each grip, just inside its inner edge.
    art += [{"d": S("M 296 504 C 278 528 262 562 246 596 C 240 608 234 618 228 626"), "st": "#ffffff1c", "sw": 1.6},
            {"d": S("M 620 504 C 638 528 654 562 670 596 C 676 608 682 618 688 626"), "st": "#ffffff1c", "sw": 1.6}]
    art += [{"d": outline, "st": "#ffffff", "sw": 10, "fx": "glow", "o": .75}, {"d": outline, "st": "#f6f6fa", "sw": 4.4}]
    for i in range(6): x, y = P(436 + i * 9, 377); art.append({"d": circle_path(x, y, 2.4), "f": "#4a4a52"})
    for i in range(5): x, y = P(440 + i * 9, 387); art.append({"d": circle_path(x, y, 2.4), "f": "#4a4a52"})
    def C(name, x, y, r, **kw):
        cx, cy = P(x, y)
        d = {"d": circle_path(cx, cy, r * K), "f": "#3b3b41", "hv": "#4b4b53", "lx": cx, "ly": cy, "size": 13}
        d.update(kw); return name, d
    spots = dict([C("Triangle", 652, 294, 22), C("Cross", 652, 384, 22), C("Square", 607, 339, 22), C("Circle", 697, 339, 22)])
    # D-pad: four keys, each pointing at the middle, with a small arrow on it.
    dx, dy = P(265, 338)
    KEY = [(-17, -50), (17, -50), (20, -47), (20, -25), (0, -12), (-20, -25), (-20, -47)]
    for n, deg in (("Up", 0), ("Right", 90), ("Down", 180), ("Left", 270)):
        ix, iy = rot([(0, -34)], deg, dx, dy)[0]
        spots[n] = {"d": poly(rot(KEY, deg, dx, dy)), "f": "#3b3b41", "hv": "#4b4b53", "lx": ix, "ly": iy, "size": 12, "extra": [tri(ix, iy, deg)]}
    for name, (x, y) in (("L3", (358, 418)), ("R3", (558, 418))):
        cx, cy = P(x, y)
        spots[name] = {"d": circle_path(cx, cy, 39), "f": "#3a3a40", "hv": "#46464d", "st": "#ffffff40", "lx": cx, "ly": cy, "size": 13,
                       "extra": [{"d": circle_path(cx, cy, 40), "st": "#ffffff", "sw": 4, "fx": "glow", "o": .35},
                                 {"d": circle_path(cx, cy, 27), "f": "#28282d", "st": "#00000099", "sw": 2}]}
    px, py = P(458, 418)
    spots["PS"] = {"d": circle_path(px, py, 12), "f": "#26262b", "hv": "#34343a", "st": "#8e8e98", "lx": px, "ly": py, "size": 10}
    mx, my = P(458, 449)
    spots["Mute"] = {"d": pill_path(mx, my, 26, 6), "f": "#3b3b41", "hv": "#4b4b53", "lx": mx + 26, "ly": my, "size": 11, "out": True}
    sx, sy = P(312, 270); ox_, oy_ = P(604, 270)
    spots["Share"] = {"d": pill_path(sx, sy, 11, 28, -14), "f": "#3b3b41", "hv": "#4b4b53", "lx": sx, "ly": sy - 26, "size": 11, "out": True}
    spots["Options"] = {"d": pill_path(ox_, oy_, 11, 28, 14), "f": "#3b3b41", "hv": "#4b4b53", "lx": ox_, "ly": oy_ - 26, "size": 11, "out": True}
    tx, ty = P(458, 298)
    spots["Touchpad"] = {"d": touch, "f": "#27272c", "hv": "#2f2f35", "lx": tx, "ly": ty, "size": 13, "touch": True, "edge": "none"}
    # Bumpers: the dark strips just under the triggers.
    # Bumpers: dark bands riding the top of the shell, from its outer corner in to the touchpad, lit along the top.
    l1 = "M 328 216 C 296 216 250 218 218 232 C 204 238 194 246 186 256 L 196 266 C 204 258 212 250 222 245 C 250 231 298 228 330 228 Z"
    r1 = "M 588 216 C 620 216 666 218 698 232 C 712 238 722 246 730 256 L 720 266 C 712 258 704 250 694 245 C 666 231 618 228 586 228 Z"
    spots["L1"] = {"d": S(l1), "f": "#1d1d21", "hv": "#2a2a2f", "st": "#ffffff1a", "lx": P(262, 226)[0], "ly": P(262, 226)[1] - 1, "size": 10,
                   "extra": [{"d": S("M 328 217 C 296 217 250 219 219 233 C 205 239 195 247 187 257"), "st": "#ffffff26", "sw": 1.2}]}
    spots["R1"] = {"d": S(r1), "f": "#1d1d21", "hv": "#2a2a2f", "st": "#ffffff1a", "lx": P(654, 226)[0], "ly": P(654, 226)[1] - 1, "size": 10,
                   "extra": [{"d": S("M 588 217 C 620 217 666 219 697 233 C 711 239 721 247 729 257"), "st": "#ffffff26", "sw": 1.2}]}
    return {"key": "ps5", "name": "PS5", "art": art, "spots": spots, "edge": True}

def xbox():
    # Measured off a front view of an Xbox Series controller: x round its middle (358).
    K, OX, OY = 0.95, 358, 70
    S = lambda path: scaled(path, OX, OY, K)
    P = lambda x, y: ((x - OX) * K + 300, (y - OY) * K)
    left = [("M", [358, 186]), ("L", [262, 186]), ("C", [236, 180, 200, 176, 172, 182]), ("C", [140, 190, 112, 214, 96, 256]),
            ("C", [76, 310, 60, 400, 52, 480]), ("C", [46, 548, 54, 596, 84, 606]), ("C", [110, 614, 132, 598, 152, 568]),
            ("C", [176, 534, 200, 494, 234, 484]), ("C", [262, 478, 300, 480, 358, 480])]
    shell = S(mirror_shape(left, 358))
    art = []
    for cx in (210, 506):
        art.append({"d": S(f"M {cx-38} 164 C {cx-38} 118 {cx-28} 84 {cx-2} 80 C {cx+26} 82 {cx+36} 116 {cx+38} 164 Z"), "f": "#2e2e33", "st": "#ffffff10", "tip": "Triggers stay triggers"})
        art.append({"d": S(f"M {cx-40} 152 L {cx+40} 152 L {cx+41} 166 L {cx-41} 166 Z"), "f": "#1e1e22"})
    art.append({"d": S("M 150 168 L 566 168 L 576 200 L 140 200 Z"), "f": "#1f1f23"})
    art += [{"d": shell, "f": "#2b2b30"}, {"d": shell, "st": "#ffffff0e", "sw": 1}]
    def C(name, x, y, r, **kw):
        cx, cy = P(x, y)
        d = {"d": circle_path(cx, cy, r * K), "f": "#45454c", "hv": "#53535b", "st": "#ffffff40", "lx": cx, "ly": cy, "size": 13}
        d.update(kw); return name, d
    spots = dict([C("Triangle", 515, 248, 20), C("Cross", 515, 332, 20), C("Square", 473, 290, 20), C("Circle", 557, 290, 20)])
    # D-pad: a cross in its round dish.
    dcx, dcy = P(277, 394)
    art.append({"d": circle_path(dcx, dcy, 46), "f": "#2c2c31", "st": "#ffffff3a", "sw": 1.6})
    a, t = 12, 40
    arms = {"Up": (0, -1), "Down": (0, 1), "Left": (-1, 0), "Right": (1, 0)}
    art.append({"d": f"M {dcx-a} {dcy-a} L {dcx+a} {dcy-a} L {dcx+a} {dcy+a} L {dcx-a} {dcy+a} Z", "f": "#38383e"})
    for n, (ux, uy) in arms.items():
        if ux == 0: d = f"M {dcx-a} {dcy+uy*a} L {dcx-a} {dcy+uy*t} L {dcx+a} {dcy+uy*t} L {dcx+a} {dcy+uy*a} Z"
        else: d = f"M {dcx+ux*a} {dcy-a} L {dcx+ux*t} {dcy-a} L {dcx+ux*t} {dcy+a} L {dcx+ux*a} {dcy+a} Z"
        spots[n] = {"d": d, "f": "#38383e", "hv": "#48484f", "lx": dcx + ux * 26, "ly": dcy + uy * 26, "size": 12, "edge": "none"}
    for name, (x, y) in (("L3", (200, 296)), ("R3", (438, 390))):
        cx, cy = P(x, y)
        spots[name] = {"d": circle_path(cx, cy, 39), "f": "#3a3a40", "hv": "#46464d", "st": "#ffffff40", "lx": cx, "ly": cy, "size": 13,
                       "extra": [{"d": circle_path(cx, cy, 40), "st": "#ffffff", "sw": 4, "fx": "glow", "o": .35},
                                 {"d": circle_path(cx, cy, 27), "f": "#28282d", "st": "#00000099", "sw": 2}]}
    gx, gy = P(357, 226)
    spots["PS"] = {"d": circle_path(gx, gy, 22), "f": "#26262b", "hv": "#34343a", "st": "#ffffff30", "lx": gx, "ly": gy, "size": 11,
                   "extra": [{"d": circle_path(gx, gy, 13), "st": "#8e8e98", "sw": 3}]}
    vx, vy = P(313, 294); mx, my = P(403, 296); shx, shy = P(357, 328)
    spots["Share"] = {"d": circle_path(vx, vy, 13), "f": "#2f2f35", "hv": "#3d3d44", "lx": vx, "ly": vy, "size": 11,
                      "extra": [{"d": f"M {vx-5} {vy-2} L {vx+1} {vy-2} L {vx+1} {vy+4} L {vx-5} {vy+4} Z M {vx-2} {vy-5} L {vx+5} {vy-5} L {vx+5} {vy+1}", "st": "#c4c4cc", "sw": 1.3}]}
    spots["Options"] = {"d": circle_path(mx, my, 13), "f": "#2f2f35", "hv": "#3d3d44", "lx": mx, "ly": my, "size": 11,
                        "extra": [{"d": f"M {mx-6} {my-4} L {mx+6} {my-4} M {mx-6} {my} L {mx+6} {my} M {mx-6} {my+4} L {mx+6} {my+4}", "st": "#c4c4cc", "sw": 1.3}]}
    spots["Touchpad"] = {"d": pill_path(shx, shy, 32, 20), "f": "#2f2f35", "hv": "#3d3d44", "lx": shx, "ly": shy, "size": 11,
                         "extra": [{"d": f"M {shx} {shy+2} L {shx} {shy-5} M {shx-3} {shy-2} L {shx} {shy-5} L {shx+3} {shy-2} M {shx-6} {shy+1} L {shx-6} {shy+4} L {shx+6} {shy+4} L {shx+6} {shy+1}", "st": "#c4c4cc", "sw": 1.3}]}
    spots["L1"] = {"d": S("M 152 168 L 262 168 L 262 186 C 236 180 200 176 172 182 C 160 184 150 188 144 192 Z"), "f": "#26262b", "hv": "#34343a", "lx": P(205, 176)[0], "ly": P(205, 176)[1], "size": 10.5}
    spots["R1"] = {"d": S("M 564 168 L 454 168 L 454 186 C 480 180 516 176 544 182 C 556 184 566 188 572 192 Z"), "f": "#26262b", "hv": "#34343a", "lx": P(511, 176)[0], "ly": P(511, 176)[1], "size": 10.5}
    return {"key": "xbox", "name": "Xbox", "art": art, "spots": spots, "edge": False, "xbox": True}

def ps4():
    shell = "M 74 112 C 120 98 196 96 230 98 L 370 98 C 404 96 480 98 526 112 C 560 122 574 150 582 196 C 594 266 598 360 590 420 C 584 462 556 478 528 466 C 506 456 486 424 464 392 C 440 360 416 346 384 344 L 216 344 C 184 346 160 360 136 392 C 114 424 94 456 72 466 C 44 478 16 462 10 420 C 2 360 6 266 18 196 C 26 150 40 122 74 112 Z"
    touch = "M 200 104 L 400 104 C 406 104 410 108 409 114 L 399 196 C 398 204 393 208 385 208 L 215 208 C 207 208 202 204 201 196 L 191 114 C 190 108 194 104 200 104 Z"
    art = triggers(128, 472) + body(shell)
    # The lightbar along the top edge, in the lightbar's colour.
    art += [{"line": [206, 99, 394, 99], "f": "#ffffff", "sw": 7, "fx": "glow", "o": .55}, {"line": [206, 99, 394, 99], "f": "#f2f2f6", "sw": 3}]
    art += [{"d": circle_path(116, 200, 62), "f": "#222227", "st": "#ffffff10"}, {"d": circle_path(484, 200, 66), "f": "#222227", "st": "#ffffff10"}]
    art += [{"d": f"M {288+i*6} 300 L {288+i*6} 316", "st": "#45454d", "sw": 2.2} for i in range(5)]
    spots = {**bumpers(128, 472, 92), **face(484, 200, 42, 19), **dpad(116, 200), **stick("L3", 222, 278, 38), **stick("R3", 378, 278, 38),
             "Touchpad": {"d": touch, "f": "g:tpad", "hv": "g:tpadHi", "lx": 300, "ly": 156, "size": 13, "touch": True, "edge": "none"},
             "Share": {"d": pill_path(176, 124, 10, 24, -12), "f": "g:btn", "hv": "g:btnHi", "lx": 168, "ly": 152, "size": 11, "out": True},
             "Options": {"d": pill_path(424, 124, 10, 24, 12), "f": "g:btn", "hv": "g:btnHi", "lx": 432, "ly": 152, "size": 11, "out": True},
             "PS": {"d": circle_path(300, 250, 13), "f": "#2a2a2f", "hv": "g:btnHi", "st": "#8e8e98", "lx": 300, "ly": 250, "size": 10.5}}
    return {"key": "ps4", "name": "PS4", "art": art, "spots": spots, "edge": False}

doc = {"w": 600, "h": 520, "labels": "changed", "ink": INK, "edge": EDGE, "g": G, "layouts": [ps5(), ps4(), xbox()]}
if __name__ == "__main__":
    # Writes the C# file Vanta draws from (run from the repo root: python tools/padart/gen.py).
    import os, sys
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join("src", "PulseOptimizer", "Pages", "PadArt.cs")
    j = json.dumps(doc, separators=(",", ":"))
    with open(out, "w", newline="\n") as f:
        f.write('namespace Pulse.Pages;\n\n/// <summary>\n/// The Controller page\'s drawings of a PS5, PS4 and Xbox controller, as data: gradients, art and the clickable\n'
                '/// buttons. Made by tools/padart/gen.py; regenerate rather than edit by hand.\n/// </summary>\npublic static class PadArt\n{\n'
                '    public const string Json = """\n' + j + '\n""";\n}\n')
    print(out, len(j))
