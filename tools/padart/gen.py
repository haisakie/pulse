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

G = {
    # Shared button materials.
    "cap":      {"k": "r", "cx": .4, "cy": .3, "r": .8, "s": [[0, "#4a4760"], [.55, "#1b1924"], [1, "#0b0a10"]]},
    "capHi":    {"k": "r", "cx": .4, "cy": .3, "r": .8, "s": [[0, "#6a6688"], [.55, "#2a2738"], [1, "#14121c"]]},
    "stick":    {"k": "r", "cx": .42, "cy": .34, "r": .72, "s": [[0, "#55526e"], [.5, "#26242f"], [1, "#101016"]]},
    "stickHi":  {"k": "r", "cx": .42, "cy": .34, "r": .72, "s": [[0, "#75719a"], [.5, "#363345"], [1, "#18171f"]]},
    "well":     {"k": "r", "cx": .5, "cy": .56, "r": .56, "s": [[.62, "#050408"], [1, "#24222e"]]},
    "wellLight":{"k": "r", "cx": .5, "cy": .56, "r": .56, "s": [[.55, "#c9c9d3"], [1, "#f4f4f8"]]},
    "rim":      {"k": "l", "s": [[0, "#ffffff70"], [.3, "#ffffff14"], [1, "#ffffff00"]]},
    "shade":    {"k": "l", "s": [[0, "#00000000"], [.6, "#00000000"], [1, "#00000059"]]},
    "shoulder": {"k": "l", "s": [[0, "#4e4a66"], [1, "#1c1a24"]]},
    "shoulderHi": {"k": "l", "s": [[0, "#6a6588"], [1, "#2a2738"]]},
    # PS5: white wings, black core, white touchpad.
    "ps5shell": {"k": "l", "s": [[0, "#ffffff"], [.5, "#ebebf0"], [1, "#c4c4cf"]]},
    "ps5core":  {"k": "l", "s": [[0, "#17161d"], [1, "#07070a"]]},
    "ps5touch": {"k": "l", "s": [[0, "#fafafc"], [1, "#dcdce4"]]},
    "ps5touchHi": {"k": "l", "s": [[0, "#ffffff"], [1, "#ececf4"]]},
    # PS4: jet black.
    "ps4shell": {"k": "l", "s": [[0, "#34323f"], [.5, "#1d1c24"], [1, "#0e0d13"]]},
    "ps4touch": {"k": "l", "s": [[0, "#22212b"], [1, "#121118"]]},
    "ps4touchHi": {"k": "l", "s": [[0, "#33313f"], [1, "#1c1a24"]]},
    # Xbox: carbon black.
    "xshell":   {"k": "l", "s": [[0, "#40414a"], [.5, "#26272d"], [1, "#141418"]]},
    "xcap":     {"k": "r", "cx": .4, "cy": .3, "r": .8, "s": [[0, "#3b3c46"], [.6, "#17171c"], [1, "#0a0a0d"]]},
}

def base(shell, fill):
    return [
        {"d": shell, "f": fill, "fx": "drop"},
        {"d": shell, "f": "g:shade"},
        {"d": shell, "f": "g:rim", "o": .55, "st": "#ffffff40", "sw": 1.2},
    ]

def triggers(fill="g:shoulder", xbox=False):
    out = []
    for x, lab in ((132, "LT" if xbox else "L2 → LT"), (468, "RT" if xbox else "R2 → RT")):
        out.append({"d": f"M {x-46} 44 C {x-42} 18 {x+42} 12 {x+46} 32 L {x+42} 46 L {x-42} 50 Z", "f": fill, "st": "#ffffff24", "tip": "Triggers stay triggers"})
        out.append({"t": lab, "x": x, "y": 30, "size": 9.5, "ink": "#9a94b8"})
    return out

def shoulders(y=0):
    return {
        "L1": {"d": f"M 90 {50+y} C 110 {37+y} 152 {33+y} 178 {40+y} C 184 {42+y} 184 {52+y} 178 {54+y} C 152 {50+y} 116 {54+y} 96 {64+y} C 86 {66+y} 82 {54+y} 90 {50+y} Z", "f": "g:shoulder", "hv": "g:shoulderHi", "lx": 134, "ly": 48 + y},
        "R1": {"d": f"M 510 {50+y} C 490 {37+y} 448 {33+y} 422 {40+y} C 416 {42+y} 416 {52+y} 422 {54+y} C 448 {50+y} 484 {54+y} 504 {64+y} C 514 {66+y} 518 {54+y} 510 {50+y} Z", "f": "g:shoulder", "hv": "g:shoulderHi", "lx": 466, "ly": 48 + y},
    }

def face(cx, cy, gap, r=15.5, fill="g:cap", hv="g:capHi"):
    return {
        "Triangle": {"d": circle_path(cx, cy - gap, r), "f": fill, "hv": hv, "lx": cx, "ly": cy - gap},
        "Cross": {"d": circle_path(cx, cy + gap, r), "f": fill, "hv": hv, "lx": cx, "ly": cy + gap},
        "Square": {"d": circle_path(cx - gap, cy, r), "f": fill, "hv": hv, "lx": cx - gap, "ly": cy},
        "Circle": {"d": circle_path(cx + gap, cy, r), "f": fill, "hv": hv, "lx": cx + gap, "ly": cy},
    }

def dpad(cx, cy, fill="g:cap", hv="g:capHi"):
    return {n: {"d": arrow(cx, cy, deg), "f": fill, "hv": hv, "lx": cx + ox, "ly": cy + oy, "size": 12}
            for n, deg, ox, oy in (("Up", 0, 0, -22), ("Right", 90, 22, 0), ("Down", 180, 0, 22), ("Left", 270, -22, 0))}

def sticks(l, r):
    out, art = {}, []
    for n, (x, y) in (("L3", l), ("R3", r)):
        art.append({"d": circle_path(x, y, 34), "f": "g:well", "st": "#ffffff12"})
        out[n] = {"d": circle_path(x, y, 24), "f": "g:stick", "hv": "g:stickHi", "lx": x, "ly": y, "size": 13,
                  "extra": [{"d": circle_path(x, y, 19), "st": "#ffffff1c", "sw": 1.6},
                            # The grip ridge round the top of the stick.
                            *[{"d": circle_path(x + 21.5 * math.cos(a), y + 21.5 * math.sin(a), 1.1), "f": "#ffffff1a"} for a in [i * math.pi / 12 for i in range(24)]]]}
    return out, art

def ps5():
    shell = "M 150 76 C 180 60 228 58 262 62 L 338 62 C 372 58 420 60 450 76 C 498 86 530 110 549 158 C 571 216 590 286 566 320 C 548 345 506 342 488 316 C 468 288 452 258 428 245 C 396 232 204 232 172 245 C 148 258 132 288 112 316 C 94 342 52 345 34 320 C 10 286 29 216 51 158 C 70 110 102 86 150 76 Z"
    core = "M 212 64 L 388 64 C 404 106 430 152 446 202 C 452 224 448 238 428 245 C 396 232 204 232 172 245 C 152 238 148 224 154 202 C 170 152 196 106 212 64 Z"
    touch = "M 220 56 L 380 56 C 388 56 392 61 390 69 L 378 134 C 376 142 370 146 362 146 L 238 146 C 230 146 224 142 222 134 L 210 69 C 208 61 212 56 220 56 Z"
    art = triggers() + base(shell, "g:ps5shell")
    art += [{"d": core, "f": "g:ps5core", "st": "#00000080"}]
    # Light strips beside the touchpad, in the lightbar's colour.
    for x1, x2 in ((208, 220), (392, 380)):
        art += [{"line": [x1, 72, x2, 138], "f": "light", "sw": 5, "fx": "glow", "o": .9}, {"line": [x1, 72, x2, 138], "f": "lightCore", "sw": 1.6}]
    art += [{"d": circle_path(284 + i * 4, 160, .9), "f": "#3a3848"} for i in range(9)]
    st, sa = sticks((230, 198), (370, 198))
    art += sa
    spots = {**shoulders(), **face(466, 138, 30), **dpad(134, 138), **st,
             "Touchpad": {"d": touch, "f": "g:ps5touch", "hv": "g:ps5touchHi", "lx": 300, "ly": 101, "ink": "#2b2a38", "size": 12.5, "touch": True},
             "Share": {"d": pill_path(197, 86, 8, 22, -18), "f": "g:cap", "hv": "g:capHi", "lx": 178, "ly": 98, "ink": "#4a4860", "size": 10.5, "out": True},
             "Options": {"d": pill_path(403, 86, 8, 22, 18), "f": "g:cap", "hv": "g:capHi", "lx": 422, "ly": 98, "ink": "#4a4860", "size": 10.5, "out": True},
             "PS": {"d": circle_path(300, 206, 11), "f": "g:cap", "hv": "g:capHi", "lx": 300, "ly": 206, "size": 10},
             "Mute": {"d": pill_path(300, 226, 20, 6), "f": "g:cap", "hv": "g:capHi", "lx": 322, "ly": 226, "size": 10.5, "out": True, "quiet": True}}
    return {"key": "ps5", "name": "PS5", "art": art, "spots": spots, "edge": True}

def ps4():
    shell = "M 128 78 C 160 64 210 62 236 64 L 364 64 C 390 62 440 64 472 78 C 512 90 538 118 552 162 C 568 214 582 268 574 302 C 566 332 532 346 506 328 C 486 314 470 286 452 264 C 432 246 412 240 392 240 L 208 240 C 188 240 168 246 148 264 C 130 286 114 314 94 328 C 68 346 34 332 26 302 C 18 268 32 214 48 162 C 62 118 88 90 128 78 Z"
    touch = "M 226 70 L 374 70 C 379 70 382 73 381 78 L 373 136 C 372 142 368 145 362 145 L 238 145 C 232 145 228 142 227 136 L 219 78 C 218 73 221 70 226 70 Z"
    art = triggers() + base(shell, "g:ps4shell")
    # The lightbar along the top edge.
    art += [{"line": [232, 63, 368, 63], "f": "light", "sw": 5, "fx": "glow", "o": .9}, {"line": [232, 63, 368, 63], "f": "lightCore", "sw": 1.8}]
    # Recesses round the d-pad and the face buttons.
    art += [{"d": circle_path(134, 140, 42), "f": "g:well", "o": .85}, {"d": circle_path(466, 140, 46), "f": "g:well", "o": .85}]
    art += [{"d": f"M {286+i*4.5:.1f} 212 L {286+i*4.5:.1f} 224", "st": "#3a3848", "sw": 1.6} for i in range(7)]
    st, sa = sticks((232, 196), (368, 196))
    art += sa
    spots = {**shoulders(), **face(466, 140, 30), **dpad(134, 140), **st,
             "Touchpad": {"d": touch, "f": "g:ps4touch", "hv": "g:ps4touchHi", "lx": 300, "ly": 106, "size": 12.5, "touch": True},
             "Share": {"d": pill_path(206, 82, 8, 20, -15), "f": "g:cap", "hv": "g:capHi", "lx": 202, "ly": 62, "size": 10.5, "out": True},
             "Options": {"d": pill_path(394, 82, 8, 20, 15), "f": "g:cap", "hv": "g:capHi", "lx": 398, "ly": 62, "size": 10.5, "out": True},
             "PS": {"d": circle_path(300, 178, 12), "f": "g:cap", "hv": "g:capHi", "lx": 300, "ly": 178, "size": 10}}
    return {"key": "ps4", "name": "PS4", "art": art, "spots": spots, "edge": False}

def xbox():
    shell = "M 172 80 C 205 66 245 68 268 76 L 332 76 C 355 68 395 66 428 80 C 488 94 524 126 544 180 C 562 230 576 286 556 318 C 540 342 502 342 484 318 C 468 298 454 274 434 262 C 410 250 190 250 166 262 C 146 274 132 298 116 318 C 98 342 60 342 44 318 C 24 286 38 230 56 180 C 76 126 112 94 172 80 Z"
    art = triggers(xbox=True) + base(shell, "g:xshell")
    # The dotted grip texture low on each handle.
    for side in (-1, 1):
        for row in range(6):
            for col in range(5):
                x = 300 + side * (205 + col * 10 + row * 3); y = 262 + row * 10
                if 44 < x < 556: art.append({"d": circle_path(x, y, 1.3), "f": "#ffffff2e"})
    # Glowing ring round the Xbox button, the d-pad's dish.
    art += [{"d": circle_path(300, 108, 21), "f": "g:well"},
            {"d": circle_path(300, 108, 16), "st": "#ffffffcc", "sw": 1.6, "fx": "glow"},
            {"d": circle_path(228, 210, 36), "f": "g:well", "o": .85}]
    st, sa = sticks((156, 144), (372, 210))
    art += sa
    spots = {**shoulders(4), **face(444, 144, 27, 14.5, "g:xcap"), **dpad(228, 210, "g:xcap"), **st,
             "PS": {"d": circle_path(300, 108, 14), "f": "g:xcap", "hv": "g:capHi", "lx": 300, "ly": 108, "size": 10.5},
             "Share": {"d": circle_path(262, 142, 7.5), "f": "g:xcap", "hv": "g:capHi", "lx": 262, "ly": 125, "size": 10.5, "out": True},
             "Options": {"d": circle_path(338, 142, 7.5), "f": "g:xcap", "hv": "g:capHi", "lx": 338, "ly": 125, "size": 10.5, "out": True},
             "Touchpad": {"d": pill_path(300, 164, 16, 8), "f": "g:xcap", "hv": "g:capHi", "lx": 300, "ly": 179, "size": 10.5, "out": True}}
    return {"key": "xbox", "name": "Xbox", "art": art, "spots": spots, "edge": False, "xbox": True}

doc = {"w": 600, "h": 360, "g": G, "layouts": [ps5(), ps4(), xbox()]}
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
