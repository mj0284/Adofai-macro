# PP67 "Gears of Fate 풀 2키기반 클리어" 키뷰어 누름 ↔ GEARS 타일 ↔ 매크로(BASE=2) 계획
# 사용: python -I pp67_ana.py <작업 폴더(maps/gears_tiles.csv)> <Sim 결과(BASE=2)> [off|-] [from] [to]
import sys, os, bisect, collections
sys.stdout.reconfigure(encoding="utf-8")

S = sys.argv[1]; SIM = sys.argv[2]; sys.argv = sys.argv[:1] + [S] + sys.argv[3:]
KN = ['Tab', '2', '3', 'R', '\\', 'Ins', 'Home', 'PgDn', 'V', 'Spc', '*', 'RSh']
HAND = ['L'] * 4 + ['R'] * 4 + ['L', 'L', 'R', 'R']

ps = []
for l in open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'gears2k_presses.txt'), encoding='utf-8'):
    f = l.split()
    if len(f) == 3:
        ps.append((int(f[0]), int(f[1]), int(f[2])))
ps.sort()

tiles = []
for l in open(S + '/maps/gears_tiles.csv', encoding='utf-8-sig'):
    f = l.strip().split(',')
    try:
        tiles.append(float(f[0]))
    except (ValueError, IndexError):
        pass
tiles.sort()

sim = {}
for l in open(SIM, encoding='utf-8'):
    f = l.split()
    if len(f) > 12 and f[2] == 'Δ' and f[0].isdigit():
        t = float(f[1])
        lab = ' '.join(f[12:])
        sim.setdefault(round(t, 3), []).append('%s %s %s|%s' % (f[6], f[7], f[8], lab))


def align(lo, hi, step, win):
    on = sorted(p[0] / 60.0 for p in ps)
    best = None
    o = lo
    while o <= hi:
        n = 0
        for t in tiles:
            v = t + o
            i = bisect.bisect_left(on, v - win)
            if i < len(on) and on[i] <= v + win:
                n += 1
        if best is None or n > best[1]:
            best = (o, n)
        o += step
    return best


if len(sys.argv) > 2 and sys.argv[2] != '-':
    off = float(sys.argv[2]); n = None
else:
    o1, n1 = align(-10.0, 30.0, 0.02, 0.030)
    off, n = align(o1 - 0.05, o1 + 0.05, 0.002, 0.020)
print('video = map + %.3f s (tiles with press within 20ms: %s / %d), presses %d' % (off, n, len(tiles), len(ps)))

cnt = collections.Counter(p[1] for p in ps)
print('presses per key:', ' '.join('%s=%d' % (KN[k], cnt[k]) for k in range(12)))

lo = float(sys.argv[3]) if len(sys.argv) > 3 else None
hi = float(sys.argv[4]) if len(sys.argv) > 4 else None
if lo is not None:
    # 프레임마다: 맵 시각, 이 프레임에 시작한 누름(키+길이), 그 프레임 창 안 타일(간격 ms)과 매크로 계획
    f0 = int((lo + off) * 60); f1 = int((hi + off) * 60) + 1
    byf = collections.defaultdict(list)
    for p in ps:
        if f0 <= p[0] <= f1:
            byf[p[0]].append(p)
    ti = bisect.bisect_left(tiles, lo - 0.05)
    for f in range(f0, f1 + 1):
        a = f / 60.0 - off; b = (f + 1) / 60.0 - off
        tt = []
        while ti < len(tiles) and tiles[ti] < b:
            if tiles[ti] >= a:
                t = tiles[ti]
                g = (t - tiles[ti - 1]) * 1000 if ti > 0 else 0
                tt.append('%.3f(%3.0f) %s' % (t, g, ';'.join(x.split('|')[0][3:] + ' ' + x.split('|')[1][:14] for x in sim.get(round(t, 3), ['? ?|?']))))
            ti += 1
        PR = ['왼소', '왼약', '왼중', '왼검', '오검', '오중', '오약', '오소', '왼엄', '왼엄2', '오엄', '오엄2']
        keys = ' '.join('%s/%d' % (PR[p[1]], p[2]) for p in sorted(byf.get(f, []), key=lambda p: p[1]))
        if keys or tt:
            print('%5d %7.3f  %-22s | %s' % (f, a, keys, '  '.join(tt)))
