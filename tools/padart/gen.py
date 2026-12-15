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
        out.append({"t": lab, "x": x, "y": top + 34, "size": 10, "ink": "#8e8c9c"})
    return out

def bumpers(lx, rx, y, w=86):
    return {
        "L1": {"d": f"M {lx-w/2} {y+16} C {lx-w/2+4} {y+4} {lx+w/2-6} {y} {lx+w/2} {y+6} L {lx+w/2} {y+16} Z", "f": "g:btn", "hv": "g:btnHi", "lx": lx + 2, "ly": y + 10, "size": 10.5},
        "R1": {"d": f"M {rx+w/2} {y+16} C {rx+w/2-4} {y+4} {rx-w/2+6} {y} {rx-w/2} {y+6} L {rx-w/2} {y+16} Z", "f": "g:btn", "hv": "g:btnHi", "lx": rx - 2, "ly": y + 10, "size": 10.5},
    }

def body(shell, lower=None):
    art = [{"d": shell, "f": "g:body", "fx": "drop"}]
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
    """A stick: a ring round a dark, slightly dished top."""
    return {name: {"d": circle_path(x, y, r), "f": "g:ring", "hv": "g:ringHi", "st": "#ffffff30", "lx": x, "ly": y, "size": 13.5,
                   "extra": [{"d": circle_path(x, y, r - 12), "f": "#2a2a2f", "st": "#00000066", "sw": 2},
                             {"d": circle_path(x, y, r - 13), "st": "#ffffff10", "sw": 1}]}}

def ps5():
    shell = "M 70 104 C 120 92 200 90 240 92 L 360 92 C 400 90 480 92 530 104 C 562 112 574 142 582 192 C 594 272 600 382 596 440 C 592 480 568 496 540 488 C 520 482 500 450 478 412 C 450 372 420 352 380 350 L 220 350 C 180 352 150 372 122 412 C 100 450 80 482 60 488 C 32 496 8 480 4 440 C 0 382 6 272 18 192 C 26 142 38 112 70 104 Z"
    lower = "M 150 318 C 210 300 390 300 450 318 C 470 340 476 360 478 412 C 450 372 420 352 380 350 L 220 350 C 180 352 150 372 122 412 C 124 360 130 340 150 318 Z"
    touch = "M 178 96 L 422 96 L 408 196 C 404 220 390 228 366 228 L 234 228 C 210 228 196 220 192 196 Z"
    art = triggers(126, 474) + body(shell, lower)
    art += [{"d": "M 178 96 L 192 196 C 196 220 210 228 234 228 L 366 228 C 390 228 404 220 408 196 L 422 96", "st": "light", "sw": 5, "fx": "glow", "o": .85},
            {"d": "M 178 96 L 192 196 C 196 220 210 228 234 228 L 366 228 C 390 228 404 220 408 196 L 422 96", "st": "lightCore", "sw": 2.6}]
    art += [{"d": circle_path(285 + i * 6, 244, 2.2), "f": "#45454d"} for i in range(6)]
    art += [{"d": circle_path(288 + i * 6, 254, 2.2), "f": "#45454d"} for i in range(5)]
    spots = {**bumpers(126, 474, 86), **face(484, 196, 44), **dpad(116, 196), **stick("L3", 214, 290), **stick("R3", 386, 290),
             "Touchpad": {"d": touch, "f": "g:tpad", "hv": "g:tpadHi", "lx": 300, "ly": 156, "size": 13, "touch": True, "edge": "none"},
             "Share": {"d": pill_path(158, 132, 11, 26, -12), "f": "g:btn", "hv": "g:btnHi", "lx": 158, "ly": 108, "size": 11, "out": True},
             "Options": {"d": pill_path(442, 132, 11, 26, 12), "f": "g:btn", "hv": "g:btnHi", "lx": 442, "ly": 108, "size": 11, "out": True},
             "PS": {"d": circle_path(300, 290, 12), "f": "#2a2a2f", "hv": "g:btnHi", "st": "#d8d6e4", "lx": 300, "ly": 290, "size": 10.5},
             "Mute": {"d": pill_path(300, 318, 26, 7), "f": "g:btn", "hv": "g:btnHi", "lx": 328, "ly": 318, "size": 11, "out": True, "quiet": True}}
    return {"key": "ps5", "name": "PS5", "art": art, "spots": spots, "edge": True}

def ps4():
    shell = "M 74 112 C 120 98 196 96 230 98 L 370 98 C 404 96 480 98 526 112 C 560 122 574 150 582 196 C 594 266 598 360 590 420 C 584 462 556 478 528 466 C 506 456 486 424 464 392 C 440 360 416 346 384 344 L 216 344 C 184 346 160 360 136 392 C 114 424 94 456 72 466 C 44 478 16 462 10 420 C 2 360 6 266 18 196 C 26 150 40 122 74 112 Z"
    touch = "M 200 104 L 400 104 C 406 104 410 108 409 114 L 399 196 C 398 204 393 208 385 208 L 215 208 C 207 208 202 204 201 196 L 191 114 C 190 108 194 104 200 104 Z"
    art = triggers(128, 472) + body(shell)
    # The lightbar along the top edge, in the lightbar's colour.
    art += [{"line": [206, 99, 394, 99], "f": "light", "sw": 6, "fx": "glow", "o": .85}, {"line": [206, 99, 394, 99], "f": "lightCore", "sw": 2.6}]
    art += [{"d": circle_path(116, 200, 62), "f": "#222227", "st": "#ffffff10"}, {"d": circle_path(484, 200, 66), "f": "#222227", "st": "#ffffff10"}]
    art += [{"d": f"M {288+i*6} 300 L {288+i*6} 316", "st": "#45454d", "sw": 2.2} for i in range(5)]
    spots = {**bumpers(128, 472, 92), **face(484, 200, 42, 19), **dpad(116, 200), **stick("L3", 222, 278, 38), **stick("R3", 378, 278, 38),
             "Touchpad": {"d": touch, "f": "g:tpad", "hv": "g:tpadHi", "lx": 300, "ly": 156, "size": 13, "touch": True, "edge": "none"},
             "Share": {"d": pill_path(176, 124, 10, 24, -12), "f": "g:btn", "hv": "g:btnHi", "lx": 168, "ly": 152, "size": 11, "out": True},
             "Options": {"d": pill_path(424, 124, 10, 24, 12), "f": "g:btn", "hv": "g:btnHi", "lx": 432, "ly": 152, "size": 11, "out": True},
             "PS": {"d": circle_path(300, 250, 13), "f": "#2a2a2f", "hv": "g:btnHi", "st": "#d8d6e4", "lx": 300, "ly": 250, "size": 10.5}}
    return {"key": "ps4", "name": "PS4", "art": art, "spots": spots, "edge": False}

def xbox():
    shell = "M 110 140 C 160 120 210 124 232 130 L 368 130 C 390 124 440 120 490 140 C 530 152 548 190 558 240 C 570 320 582 420 576 470 C 570 510 532 520 506 500 C 482 480 462 442 442 422 C 422 402 402 394 372 394 L 228 394 C 198 394 178 402 158 422 C 138 442 118 480 94 500 C 68 520 30 510 24 470 C 18 420 30 320 42 240 C 52 190 70 152 110 140 Z"
    art = triggers(162, 438, 70, 18, 126, xbox=True) + body(shell)
    art += [{"d": circle_path(300, 172, 24), "f": "#222227", "st": "#ffffff1a"}]
    da, ds = cross_dpad(230, 328)
    art += da
    spots = {**bumpers(162, 438, 118, 96), **face(470, 230, 42, 20), **ds, **stick("L3", 154, 232), **stick("R3", 384, 328),
             "PS": {"d": circle_path(300, 172, 17), "f": "#2a2a2f", "hv": "g:btnHi", "st": "#e8e6f2", "lx": 300, "ly": 172, "size": 11},
             "Share": {"d": circle_path(258, 232, 13), "f": "g:btn", "hv": "g:btnHi", "lx": 258, "ly": 232, "size": 11},
             "Options": {"d": circle_path(344, 232, 13), "f": "g:btn", "hv": "g:btnHi", "lx": 344, "ly": 232, "size": 11},
             "Touchpad": {"d": pill_path(301, 266, 34, 18), "f": "g:btn", "hv": "g:btnHi", "lx": 301, "ly": 266, "size": 11}}
    return {"key": "xbox", "name": "Xbox", "art": art, "spots": spots, "edge": False, "xbox": True}

doc = {"w": 600, "h": 520, "ink": INK, "edge": EDGE, "g": G, "layouts": [ps5(), ps4(), xbox()]}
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
