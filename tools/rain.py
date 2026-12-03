# 키뷰어 레인 미리보기: python rain.py events.csv out.png "시작초:끝초:제목" ...
# events.csv 는 Sim이 만든다. 아래가 최신(키 쪽), 주황 = 레인 정렬 묶음, 파랑 = 12·16키
import sys
from PIL import Image, ImageDraw, ImageFont
ev = open(sys.argv[1]).read().splitlines()
labels, hands = ev[0].split(';')[:2]; labels = labels.split('|'); hands = [int(h) for h in hands.split('|')]
press = {}  # (note) -> [slot, down, up, tier, sync]
for l in ev[1:]:
    t, s, d, n, tier, sync = l.split(',')[:6]; t = float(t); s = int(s); n = int(n)
    r = press.setdefault(n, [s, None, None, int(tier), int(sync)])
    if d == '1': r[1] = t
    else: r[2] = t
import os
F = next((f for f in ["C:/Windows/Fonts/malgunbd.ttf", "C:/Windows/Fonts/malgun.ttf", "/usr/share/fonts/opentype/noto/NotoSansCJK-Bold.ttc"] if os.path.exists(f)), None)
def font(n): return ImageFont.truetype(F, n) if F else ImageFont.load_default()
ft = font(26); fs = font(17); fk = font(15)
panels = [(float(a), float(b), c) for a, b, c in (p.split(':', 2) for p in sys.argv[3:])]
LW, GAP, MID = 44, 4, 22
nk = len(labels); W = 40 + nk * (LW + GAP) + MID + 40
PH = 760; H = len(panels) * (PH + 70) + 30
img = Image.new('RGB', (W * 1, H), (14, 15, 20)); d = ImageDraw.Draw(img)
def xof(s): return 40 + s * (LW + GAP) + (MID if hands[s] == 1 else 0)
for pi, (t0, t1, title) in enumerate(panels):
    y0 = 30 + pi * (PH + 70)
    d.text((40, y0), title, font=ft, fill=(235, 235, 240))
    top = y0 + 44; bot = top + PH - 90
    sc = (bot - top) / (t1 - t0)
    for s in range(nk):
        x = xof(s); d.rectangle([x, top, x + LW, bot], fill=(26, 28, 36))
    for n, (s, a, b, tier, sync) in press.items():
        if b is None or a is None or b < t0 or a > t1: continue
        x = xof(s)
        ya = bot - (t1 - max(a, t0)) * sc; yb = bot - (t1 - min(b, t1)) * sc   # 레인: 최신이 아래(키 쪽), 오래된 것이 위
        col = (255, 150, 50) if sync >= 0 else ((120, 190, 255) if tier >= 12 else (200, 200, 210))
        d.rectangle([x + 3, ya, x + LW - 3, max(ya + 1, yb)], fill=col)
    for s in range(nk):
        x = xof(s); d.rectangle([x, bot + 6, x + LW, bot + 40], fill=(48, 50, 62))
        tw = d.textlength(labels[s], font=fk); d.text((x + (LW - tw) / 2, bot + 13), labels[s], font=fk, fill=(240, 240, 240))
    d.text((40, bot + 46), "왼손", font=fs, fill=(170, 170, 180)); d.text((xof(hands.index(1)), bot + 46), "오른손", font=fs, fill=(170, 170, 180))
    d.text((W - 360, bot + 46), "주황 = 레인 정렬 묶음 · 파랑 = 12·16키", font=fs, fill=(170, 170, 180))
img.save(sys.argv[2])
