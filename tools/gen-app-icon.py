# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Generates the Parametrus application icon (own design: three nodes joined by wires).
Usage: python tools/gen-app-icon.py  ->  src/Parametrus.Editor/Assets/parametrus.ico (+ parametrus.png)"""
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
    """Bold, simplified motif: two inputs wired into one orange node. Full-bleed tile, thick strokes,
    solid blocks (no headers/outlines) so it stays readable at 16-48 px on light and dark taskbars."""
    k = size / S
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    def r(v): return int(round(v * k))
    teal, orange, light, tile = (96, 224, 196, 255), (255, 160, 56, 255), (244, 248, 250, 255), (22, 28, 38, 255)
    small = size <= 40
    d.rounded_rectangle([r(8), r(8), r(1016), r(1016)], radius=r(230), fill=tile)
    if not small:
        d.rounded_rectangle([r(8), r(8), r(1016), r(1016)], radius=r(230), outline=(96, 224, 196, 255), width=max(1, r(26)))
    # wires (thick)
    w = max(2, r(120 if small else 84))
    for a, b in [((300, 300), (620, 512)), ((300, 724), (620, 512))]:
        pts = bez(a, (a[0] + 190, a[1]), (b[0] - 190, b[1]), b)
        d.line([(r(x), r(y)) for x, y in pts], fill=light, width=w, joint="curve")
    # nodes: solid blocks
    def node(cx, cy, wd, ht, col, rad):
        d.rounded_rectangle([r(cx - wd / 2), r(cy - ht / 2), r(cx + wd / 2), r(cy + ht / 2)], radius=r(rad), fill=col)
    node(230, 300, 260, 240, teal, 70)
    node(230, 724, 260, 240, teal, 70)
    node(770, 512, 300, 330, orange, 80)
    if not small:  # port dots
        for (x, y) in [(360, 300), (360, 724), (620, 512)]:
            d.ellipse([r(x - 48), r(y - 48), r(x + 48), r(y + 48)], fill=light, outline=tile, width=max(1, r(14)))
    return img

out = os.path.join(os.path.dirname(__file__), "..", "src", "Parametrus.Editor", "Assets")
os.makedirs(out, exist_ok=True)
big = draw(1024)
big.resize((256, 256), Image.LANCZOS).save(os.path.join(out, "parametrus.png"))
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
imgs = [draw(s * 8).resize((s, s), Image.LANCZOS) for s in sizes]
imgs[-1].save(os.path.join(out, "parametrus.ico"), sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
print("ok")
