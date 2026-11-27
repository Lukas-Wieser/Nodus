# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Generates the Nodus application icon (own design: three nodes joined by wires).
Usage: python tools/gen-app-icon.py  ->  src/Nodus.Editor/Assets/nodus.ico (+ nodus.png)"""
from PIL import Image, ImageDraw
import os

S = 1024
def bez(p0, p1, p2, p3, n=80):
    pts = []
    for i in range(n + 1):
        t = i / n; u = 1 - t
        pts.append((u**3*p0[0] + 3*u*u*t*p1[0] + 3*u*t*t*p2[0] + t**3*p3[0],
                    u**3*p0[1] + 3*u*u*t*p1[1] + 3*u*t*t*p2[1] + t**3*p3[1]))
    return pts

def draw(size):
    k = size / S
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    def r(v): return int(round(v * k))
    # background tile
    d.rounded_rectangle([r(40), r(40), r(984), r(984)], radius=r(200), fill=(30, 36, 44, 255), outline=(78, 201, 176, 255), width=max(1, r(22)))
    teal, orange, light, body = (78, 201, 176, 255), (240, 150, 60, 255), (230, 236, 240, 255), (52, 60, 72, 255)
    # wires
    w = max(2, r(46))
    for a, b in [((360, 330), (640, 512)), ((360, 700), (640, 512))]:
        p0 = a; p3 = b
        pts = bez(p0, (p0[0] + 170, p0[1]), (p3[0] - 170, p3[1]), p3)
        d.line([(r(x), r(y)) for x, y in pts], fill=light, width=w, joint="curve")
    # nodes
    def node(cx, cy, wdt, hgt, accent):
        x0, y0, x1, y1 = cx - wdt / 2, cy - hgt / 2, cx + wdt / 2, cy + hgt / 2
        d.rounded_rectangle([r(x0), r(y0), r(x1), r(y1)], radius=r(48), fill=body, outline=accent, width=max(1, r(20)))
        d.rounded_rectangle([r(x0), r(y0), r(x1), r(y0 + hgt * 0.32)], radius=r(48), fill=accent)
        d.rectangle([r(x0), r(y0 + hgt * 0.18), r(x1), r(y0 + hgt * 0.32)], fill=accent)
    node(250, 330, 250, 190, teal)
    node(250, 700, 250, 190, teal)
    node(760, 512, 270, 230, orange)
    # port dots
    for (x, y) in [(375, 330), (375, 700), (625, 512), (895, 512)]:
        rr = 40
        d.ellipse([r(x - rr), r(y - rr), r(x + rr), r(y + rr)], fill=light, outline=(30, 36, 44, 255), width=max(1, r(10)))
    return img

out = os.path.join(os.path.dirname(__file__), "..", "src", "Nodus.Editor", "Assets")
os.makedirs(out, exist_ok=True)
big = draw(1024)
big.resize((256, 256), Image.LANCZOS).save(os.path.join(out, "nodus.png"))
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
imgs = [draw(s * 4).resize((s, s), Image.LANCZOS) for s in sizes]
imgs[-1].save(os.path.join(out, "nodus.ico"), sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
print("ok")
