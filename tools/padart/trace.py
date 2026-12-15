"""Traces a flat front-view controller picture into PadArt shapes: the outline, the shell, triggers, the
touchpad glow and each button, by their tones. Usage: python trace.py picture.png out.json"""
import cv2, json, sys, numpy as np

src, out = sys.argv[1], sys.argv[2]
im = cv2.imread(src)
# Only the controller: the picture's middle (above any caption, below any header).
X0, Y0, X1, Y1 = [int(v) for v in sys.argv[3].split(",")] if len(sys.argv) > 3 else (0, 0, im.shape[1], im.shape[0])
im = im[Y0:Y1, X0:X1]
g = cv2.cvtColor(im, cv2.COLOR_BGR2GRAY)
g = cv2.GaussianBlur(g, (3, 3), 0).astype(int)

sil = (g >= 19).astype(np.uint8)
# The controller's box (its own big shapes only, not stray bits of the page), and how it maps into the drawing.
_cs, _ = cv2.findContours(sil, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
_big = [cv2.boundingRect(c) for c in _cs if cv2.contourArea(c) > 2000]
x0 = min(b[0] for b in _big); y0 = min(b[1] for b in _big)
x1 = max(b[0] + b[2] for b in _big); y1 = max(b[1] + b[3] for b in _big)
cx = (x0 + x1) / 2
K = 580 / (x1 - x0)
def raw(x, y): return (x + X0, y + Y0)
def P(x, y): return (round((x - cx) * K + 300, 1), round((y - y0) * K + 6, 1))

def contours(mask, min_area=20, mode=cv2.RETR_EXTERNAL):
    cs, _ = cv2.findContours(mask.astype(np.uint8), mode, cv2.CHAIN_APPROX_NONE)
    return [c for c in cs if cv2.contourArea(c) >= min_area]

def path(c, eps=0.7):
    c = cv2.approxPolyDP(c, eps, True)
    pts = [P(float(p[0][0]), float(p[0][1])) for p in c]
    return "M " + " L ".join(f"{x} {y}" for x, y in pts) + " Z"

def centre(c):
    m = cv2.moments(c); return (m["m10"] / m["m00"], m["m01"] / m["m00"])

res = {"scale": K, "box": [int(x0), int(y0), int(x1), int(y1)]}
# 1. The whole outline (the dark lower body shows wherever nothing lighter covers it).
big = max(contours(sil), key=cv2.contourArea)
res["outline"] = path(big)
# 2. The lighter shell and the triggers (body tone and up), minus the stick tops (their own circles).
body = (g >= 31).astype(np.uint8)
parts = []
for c in contours(body, 400):
    x, y, w, h = cv2.boundingRect(c)
    circular = abs(w - h) < 6 and 4 * np.pi * cv2.contourArea(c) / cv2.arcLength(c, True) ** 2 > 0.8
    if circular and w < 120: continue
    parts.append({"d": path(c), "top": int(y), "bottom": int(y + h), "x": int(x + w / 2)})
res["shell"] = parts
# 3. The touchpad's glowing edge.
glow = (g >= 120).astype(np.uint8)
gl = [c for c in contours(glow, 200)]
res["glow"] = [path(c, 0.5) for c in gl]
# The touchpad: the area the glowing edge wraps round.
res["touchpad"] = path(cv2.convexHull(max(gl, key=cv2.contourArea)), 0.5) if gl else None
# 4. Buttons: the lighter tone, each by where it is.
near_glow = cv2.dilate(glow, np.ones((15, 15), np.uint8))
btn = ((g >= 50) & (g < 120) & (near_glow == 0)).astype(np.uint8)
bs = []
for c in contours(btn, 12):
    x, y, w, h = cv2.boundingRect(c); mx, my = centre(c)
    bs.append({"d": path(c, 0.5), "c": P(mx, my), "raw": [round(mx), round(my)], "w": int(w), "h": int(h), "area": float(cv2.contourArea(c))})
res["buttons"] = bs
# 5. Small dark-on-body details: stick tops and the speaker dots/mute/PS ring live in the body/dark layers.
stick_tops = []
for c in contours(body, 400):
    x, y, w, h = cv2.boundingRect(c)
    if abs(w - h) < 6 and w < 120 and 4 * np.pi * cv2.contourArea(c) / cv2.arcLength(c, True) ** 2 > 0.8:
        mx, my = centre(c); stick_tops.append({"c": P(mx, my), "r": round(w / 2 * K, 1)})
res["stick_tops"] = stick_tops
# 6. Every dark piece of outline (the triggers' own outlines and bands are separate from the body's).
res["dark"] = [path(c) for c in contours(sil, 2000)]
# 7. The bumpers: the dark bands just above the shell's top corners.
bump = ((g >= 22) & (g <= 27)).astype(np.uint8)
top = int(y0 + (y1 - y0) * 0.17); bot = int(y0 + (y1 - y0) * 0.27)
band = np.zeros_like(bump); band[top:bot, :] = bump[top:bot, :]
bs2 = sorted(contours(band, 120), key=cv2.contourArea, reverse=True)[:2]
res["bumpers"] = sorted([{"d": path(c), "c": P(*centre(c))} for c in bs2], key=lambda b: b["c"][0])
res["colors"] = {"P": "see gen.py"}
json.dump(res, open(out, "w"), indent=1)
print("box", res["box"], "scale", round(K, 3), "shell parts", len(parts), "glow", len(gl), "buttons", len(bs), "sticks", stick_tops)
for b in sorted(bs, key=lambda b: (b["raw"][1], b["raw"][0])): print(b["raw"], b["w"], b["h"], int(b["area"]))
