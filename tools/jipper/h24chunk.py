# 타일마다 지퍼 손(좌우 바꿈)을 붙이고, 같은 손이 이어지는 덩어리 크기 · 덩어리 경계의 간격 · 박 위치를 본다
import sys, os, bisect, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from h24lib import *
S = sys.argv[1]; off = float(sys.argv[2])
ps = load_presses(S + '/h24/presses.txt')
rows = []
for l in open(S + '/maps/h2024_tiles.csv', encoding='utf-8-sig'):
    f = l.strip().split(',')
    if len(f) >= 3 and f[0]:
        rows.append((float(f[0]), float(f[2]) if len(f) > 2 else 0.0))
rows.sort()
tiles = [r[0] for r in rows]
# 프레임 f에 새로 눌린 손 집합
onset = collections.defaultdict(set)
for fr, k, d in ps:
    onset[fr].add(JHAND[k])
def hand_of(t):
    v = (t + off) * 60.0
    f = int(v) + 1   # 그 시각 뒤 첫 프레임에 보임
    hs = set()
    for ff in (f - 1, f, f + 1):
        hs |= onset.get(ff, set())
    if len(hs) == 1: return list(hs)[0]
    if len(onset.get(f, set())) == 1: return list(onset[f])[0]
    return '?'
out = open(S + '/h24/chunk.txt', 'w', encoding='utf-8')
for arg in sys.argv[3:]:
    a, b = [float(x) for x in arg.split('-')]
    idx = [i for i, t in enumerate(tiles) if a <= t < b]
    seq = []
    for i in idx:
        g = tiles[i] - tiles[i - 1] if i > 0 else 9
        seq.append((i, round(g * 1000, 1), hand_of(tiles[i])))
    # 한 줄: 간격(ms)+손
    out.write('== %.2f-%.2f\n' % (a, b))
    line = []
    for i, g, h in seq:
        line.append('%s%s' % ('%.1f' % g if g < 1000 else '-', h))
    for k in range(0, len(line), 24):
        out.write('  ' + ' '.join(line[k:k + 24]) + '\n')
    # 덩어리 크기 분포
    runs = []; cur = None; n = 0
    for i, g, h in seq:
        if h == '?': continue
        if h == cur: n += 1
        else:
            if cur: runs.append(n)
            cur = h; n = 1
    if cur: runs.append(n)
    out.write('  덩어리 크기: %s\n' % dict(sorted(collections.Counter(runs).items())))
