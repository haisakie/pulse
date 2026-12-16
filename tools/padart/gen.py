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
    # Face buttons: a dark dome, lit a little from the top left.
    "face":   {"k": "r", "cx": .42, "cy": .3, "r": .85, "s": [[0, "#3a3a42"], [.55, "#222227"], [1, "#151518"]]},
    "faceHi": {"k": "r", "cx": .42, "cy": .3, "r": .85, "s": [[0, "#4a4a54"], [.55, "#2c2c33"], [1, "#1b1b1f"]]},
    # D-pad keys: soft grey, a touch lighter at the top.
    "key":    {"k": "l", "s": [[0, "#46464d"], [1, "#38383e"]]},
    "keyHi":  {"k": "l", "s": [[0, "#55555d"], [1, "#46464d"]]},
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
    """The DualSense, traced from a flat front view (tools/padart/trace.py → ps5_trace.json): its outline, shell,
    triggers, bumpers and touchpad edge, with the buttons where the trace found them."""
    import os
    t = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "ps5_trace.json")))
    K = t["scale"]; bx0, by0, bx1, by1 = t["box"]
    X0, Y0 = 130, 120                        # where the trace's crop started in the picture
    cxp = (bx0 + bx1) / 2 + X0
    def P(x, y): return (round((x - cxp) * K + 300, 1), round((y - Y0 - by0) * K + 6, 1))
    DARK, SHELL, BTN, RING, TOP, BAND = "#151518", "#27282c", "#393a3f", "#3f4045", "#232327", "#18181b"
    art = [{"d": d, "f": DARK} for d in t["dark"]]
    # Shell pieces high up are the triggers ("trig": which side), so the clips overlay can fill them as they're pulled.
    mid = (bx0 + bx1) / 2
    art += [dict({"d": p["d"], "f": SHELL}, **({"trig": "L" if p["x"] < mid else "R"} if p["top"] < 60 else {})) for p in t["shell"]]
    # The touchpad's glowing edge goes on top of the touchpad itself (see the Touchpad spot).
    glow = [{"d": d, "f": "#ffffff", "fx": "glow", "o": .7} for d in t["glow"]] + [{"d": d, "f": "#f4f4f8"} for d in t["glow"]]
    for row, (y, xs, col) in enumerate(((376, [435, 446.5, 458, 469.5, 481], "#37373c"), (386, [441, 452.5, 464, 475.5], "#303035"))):
        for x in xs:
            px, py = P(x, y); art.append({"d": circle_path(px, py, 3.3 * K), "f": col})
    found = {tuple(b["raw"]): b for b in t["buttons"]}
    def near(x, y):
        return min(t["buttons"], key=lambda b: (b["raw"][0] + X0 - x) ** 2 + (b["raw"][1] + Y0 - y) ** 2)
    spots = {}
    for name, (x, y) in {"Triangle": (652, 293), "Cross": (652, 384), "Square": (606, 338), "Circle": (697, 338),
                         "Up": (264, 306), "Down": (264, 370), "Left": (232, 338), "Right": (296, 338)}.items():
        b = near(x, y)
        if name in ("Up", "Down", "Left", "Right"):
            deg = {"Up": 0, "Right": 90, "Down": 180, "Left": 270}[name]
            ax, ay = b["c"]
            spots[name] = {"d": b["d"], "f": "g:key", "hv": "g:keyHi", "st": "#ffffff24", "lx": ax, "ly": ay, "size": 12,
                           "bx": round(ax + 14, 1), "by": round(ay - 14, 1), "extra": [dict(tri(ax, ay, deg, 3.8), f="#b4b4bd", icon=True)]}
            continue
        r = (b["w"] / 2) * K
        spots[name] = {"d": b["d"], "f": "g:face", "hv": "g:faceHi", "st": "#ffffff33", "lx": b["c"][0], "ly": b["c"][1], "size": 13,
                       "bx": round(b["c"][0] + r * 0.85, 1), "by": round(b["c"][1] - r * 0.85, 1),
                       "extra": [ps_symbol(name, b["c"][0], b["c"][1], r)]}

    for name, (x, y) in {"Share": (313, 270), "Options": (602, 270)}.items():
        b = near(x, y)
        spots[name] = {"d": b["d"], "f": BTN, "hv": "#4a4b51", "edge": "none", "lx": b["c"][0], "ly": b["c"][1] - 24, "size": 11, "out": True}
    for name, x in (("L3", 358), ("R3", 558)):
        cx, cy = P(x, 423)
        spots[name] = {"d": circle_path(cx, cy, 38 * K), "f": "#121215", "hv": "#1c1c20", "edge": "none", "lx": cx, "ly": cy, "size": 13,
                       "extra": [{"d": circle_path(cx, cy, 37 * K), "st": "#ffffff", "sw": 3, "fx": "glow", "o": .22},
                                 {"d": circle_path(cx, cy, 36 * K), "f": RING}, {"d": circle_path(cx, cy, 25 * K), "f": TOP}]}
    px, py = P(458, 418)
    spots["PS"] = {"d": circle_path(px, py, 13 * K), "f": DARK, "hv": "#25252a", "st": "#38383d", "sw": 2.8, "lx": px, "ly": py, "size": 10}
    mx, my = P(458, 448)
    spots["Mute"] = {"d": pill_path(mx, my, 26 * K, 6 * K), "f": "#2c2c31", "hv": "#3a3a40", "edge": "none", "lx": mx + 26, "ly": my, "size": 11, "out": True, "quiet": True}
    tx, ty = P(458, 290)
    spots["Touchpad"] = {"d": t["touchpad"], "f": SHELL, "hv": "#2e2f34", "edge": "none", "lx": tx, "ly": ty, "size": 13, "touch": True, "extra": glow}
    l1, r1 = t["bumpers"]
    spots["L1"] = {"d": l1["d"], "f": BAND, "hv": "#26262b", "edge": "none", "lx": l1["c"][0], "ly": l1["c"][1], "size": 10}
    spots["R1"] = {"d": r1["d"], "f": BAND, "hv": "#26262b", "edge": "none", "lx": r1["c"][0], "ly": r1["c"][1], "size": 10}
    return {"key": "ps5", "name": "PS5", "art": art, "spots": spots, "edge": True}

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


# The buttons' own markings. "icon" ones hide while the button shows what it's been changed to.
PS_SYMBOL = {"Triangle": "#3fc1b0", "Circle": "#e5574d", "Cross": "#8e96ee", "Square": "#e07fc0"}
def ps_symbol(name, cx, cy, r):
    s = r * 0.5; col = PS_SYMBOL[name]
    if name == "Triangle": d = poly([(cx, cy - s * 1.05), (cx + s * 1.05, cy + s * 0.75), (cx - s * 1.05, cy + s * 0.75)])
    elif name == "Square": d = poly([(cx - s * .8, cy - s * .8), (cx + s * .8, cy - s * .8), (cx + s * .8, cy + s * .8), (cx - s * .8, cy + s * .8)])
    elif name == "Circle": d = circle_path(cx, cy, s * .9)
    else: d = f"M {cx - s*.85:.1f} {cy - s*.85:.1f} L {cx + s*.85:.1f} {cy + s*.85:.1f} M {cx + s*.85:.1f} {cy - s*.85:.1f} L {cx - s*.85:.1f} {cy + s*.85:.1f}"
    return {"d": d, "st": col, "sw": 2.5, "icon": True}

XBOX_LETTER = {"Triangle": ("Y", "#f2c230"), "Circle": ("B", "#e5483a"), "Square": ("X", "#2f90e6"), "Cross": ("A", "#5bbb47")}
def xbox_letter(name, cx, cy):
    t, col = XBOX_LETTER[name]
    return {"t": t, "x": cx, "y": cy, "size": 15, "ink": col, "icon": True}

def plus_dpad(cx, cy, half, reach, fill, hv, edge, grooves=False):
    """A one-piece d-pad: four arms meeting in the middle (each arm its own button)."""
    art, spots = [], {}
    r = half * 0.45
    for n, deg in (("Up", 0), ("Right", 90), ("Down", 180), ("Left", 270)):
        arm = [(-half, -half), (-half, -reach + r), (-half + r * .3, -reach + r * .3), (-half + r, -reach), (half - r, -reach), (half - r * .3, -reach + r * .3), (half, -reach + r), (half, -half)]
        lx, ly = rot([(0, -(half + reach) / 2)], deg, cx, cy)[0]
        spots[n] = {"d": poly(rot(arm, deg, cx, cy)), "f": fill, "hv": hv, "st": edge, "lx": round(lx, 1), "ly": round(ly, 1), "size": 12}
    middle = {"d": poly([(cx - half, cy - half), (cx + half, cy - half), (cx + half, cy + half), (cx - half, cy + half)]), "f": fill}
    after = [middle]
    if grooves:
        g = half * 1.15
        after += [{"d": f"M {cx-g:.1f} {cy-g:.1f} L {cx+g:.1f} {cy+g:.1f} M {cx+g:.1f} {cy-g:.1f} L {cx-g:.1f} {cy+g:.1f}", "st": "#0c0c0e", "sw": 2.4},
                  {"d": circle_path(cx, cy, 2.6), "f": "#0a0a0c"}]
    return spots, after

def clip_half(d, left, cx=300):
    """The part of a closed polygon path on one side of x = cx (to split one dark band into LB and RB)."""
    import re
    nums = [float(v) for v in re.findall(r"-?\d+(?:\.\d+)?", d)]
    pts = list(zip(nums[0::2], nums[1::2]))
    inside = (lambda p: p[0] <= cx) if left else (lambda p: p[0] >= cx)
    out = []
    for i, cur in enumerate(pts):
        prev = pts[i - 1]
        if inside(cur):
            if not inside(prev): out.append((cx, prev[1] + (cur[1] - prev[1]) * (cx - prev[0]) / (cur[0] - prev[0])))
            out.append(cur)
        elif inside(prev):
            out.append((cx, prev[1] + (cur[1] - prev[1]) * (cx - prev[0]) / (cur[0] - prev[0])))
    xs = [p[0] for p in out]; ys = [p[1] for p in out]
    return poly(out), (sum(xs) / len(xs), sum(ys) / len(ys))

def xbox():
    """The Xbox Series controller, traced from a flat front view (tools/padart/trace.py → xbox_trace.json)."""
    import os
    t = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "xbox_trace.json")))
    K = t["scale"]; bx0, by0, bx1, by1 = t["box"]
    X0, Y0 = 30, 60
    cxp = (bx0 + bx1) / 2 + X0
    def P(x, y): return (round((x - cxp) * K + 300, 1), round((y - Y0 - by0) * K + 6, 1))
    DARK, SHELL, BTN, RING, TOP, BAND = "#151518", "#27272b", "#3a3a3f", "#2a2a2e", "#232327", "#18181b"
    art = [{"d": d, "f": DARK} for d in t["dark"]]
    # Shell pieces high up are the triggers ("trig": which side), so the clips overlay can fill them as they're pulled.
    mid = (bx0 + bx1) / 2
    art += [dict({"d": p["d"], "f": SHELL}, **({"trig": "L" if p["x"] < mid else "R"} if p["top"] < 60 else {})) for p in t["shell"]]
    def near(x, y):
        return min(t["buttons"], key=lambda b: (b["raw"][0] + X0 - x) ** 2 + (b["raw"][1] + Y0 - y) ** 2)
    spots = {}
    for name, (x, y) in {"Triangle": (515, 248), "Square": (473, 290), "Circle": (557, 290), "Cross": (515, 331)}.items():
        b = near(x, y)
        r = (b["w"] / 2) * K
        spots[name] = {"d": b["d"], "f": "g:face", "hv": "g:faceHi", "st": "#ffffff33", "lx": b["c"][0], "ly": b["c"][1], "size": 13,
                       "bx": round(b["c"][0] + r * 0.85, 1), "by": round(b["c"][1] - r * 0.85, 1),
                       "extra": [xbox_letter(name, b["c"][0], b["c"][1])]}
    # D-pad: a plain plus; each arm is a button.
    dx, dy = P(277, 395)
    xspots, xmid = plus_dpad(dx, dy, 14.5, 44, "#1c1c20", "#29292e", "#ffffff22")
    art += [{"d": circle_path(dx, dy, 44 * K), "f": "#222226"}]      # the shallow dip it sits in
    spots.update(xspots)
    spots["Left"]["extra"] = xmid
    for name, (x, y) in (("L3", (199, 296)), ("R3", (438, 390))):
        cx, cy = P(x, y)
        spots[name] = {"d": circle_path(cx, cy, 41 * K), "f": "#3f3f44", "hv": "#4b4b51", "edge": "none", "lx": cx, "ly": cy, "size": 13,
                       "extra": [{"d": circle_path(cx, cy, 40 * K), "f": "#121215"}, {"d": circle_path(cx, cy, 38 * K), "f": RING},
                                 {"d": circle_path(cx, cy, 23 * K), "f": TOP}]}
    gx, gy = P(356.5, 226)
    spots["PS"] = {"d": circle_path(gx, gy, 23 * K), "f": BAND, "hv": "#25252a", "st": "#ffffff1a", "lx": gx, "ly": gy, "size": 11,
                   "extra": [{"d": circle_path(gx, gy, 14.5 * K), "st": "#38383d", "sw": 3}]}
    vx, vy = P(313, 294); mx, my = P(403, 296); shx, shy = P(357, 328)
    icon = "#939398"
    spots["Share"] = {"d": circle_path(vx, vy, 14 * K), "f": SHELL, "hv": "#33333a", "st": "#ffffff26", "lx": vx, "ly": vy, "size": 11,
                      "extra": [{"d": f"M {vx-5} {vy-2} L {vx+1} {vy-2} L {vx+1} {vy+4} L {vx-5} {vy+4} Z M {vx-2} {vy-5} L {vx+5} {vy-5} L {vx+5} {vy+1}", "st": icon, "sw": 1.3}]}
    spots["Options"] = {"d": circle_path(mx, my, 14 * K), "f": SHELL, "hv": "#33333a", "st": "#ffffff26", "lx": mx, "ly": my, "size": 11,
                        "extra": [{"d": f"M {mx-6} {my-4} L {mx+6} {my-4} M {mx-6} {my} L {mx+6} {my} M {mx-6} {my+4} L {mx+6} {my+4}", "st": icon, "sw": 1.3}]}
    spots["Touchpad"] = {"d": pill_path(shx, shy, 32 * K, 19 * K), "f": SHELL, "hv": "#33333a", "st": "#ffffff26", "lx": shx, "ly": shy, "size": 11,
                         "extra": [{"d": f"M {shx} {shy+2} L {shx} {shy-5} M {shx-3} {shy-2} L {shx} {shy-5} L {shx+3} {shy-2} M {shx-6} {shy+1} L {shx-6} {shy+4} L {shx+6} {shy+4} L {shx+6} {shy+1}", "st": icon, "sw": 1.3}]}
    # Bumpers: dark bands along the top of each shoulder, under the triggers.
    l1 = "M 98 125 C 114 110 144 102 198 101 L 199 111 C 148 112 118 120 104 132 Z"
    r1 = " ".join(str(round(600 - float(v), 1)) if i % 2 == 0 else v for i, v in enumerate(l1.replace("M ", "").replace("C ", "").replace("L ", "").replace(" Z", "").split()))
    nums = r1.split()
    r1 = f"M {nums[0]} {nums[1]} C {' '.join(nums[2:8])} L {nums[8]} {nums[9]} C {' '.join(nums[10:16])} Z"
    spots["L1"] = {"d": l1, "f": BAND, "hv": "#26262b", "st": "#ffffff1c", "lx": 132, "ly": 110, "size": 10}
    spots["R1"] = {"d": r1, "f": BAND, "hv": "#26262b", "st": "#ffffff1c", "lx": 468, "ly": 110, "size": 10}
    return {"key": "xbox", "name": "Xbox", "art": art, "spots": spots, "edge": False, "xbox": True}

doc = {"w": 600, "h": 520, "bg": "#111114", "labels": "changed", "ink": INK, "edge": EDGE, "g": G, "layouts": [ps5(), xbox()]}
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
