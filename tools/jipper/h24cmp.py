# 2024 맵: 타일마다 지퍼 손(좌우 바꿈)과 매크로 손 비교 + 구간별 매크로/지퍼 키 수
import sys, os, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from h24lib import *
S = sys.argv[1]; off = float(sys.argv[2]); tags = sys.argv[3:]
ps = load_presses(S + '/h24/presses.txt')
tiles = load_tiles(S + '/maps/h2024_tiles.csv')
onset = collections.defaultdict(set)
for fr, k, d in ps: onset[fr].add(JHAND[k])
def jhand(t):
    v = (t + off) * 60.0; f = int(v) + 1
    hs = set()
    for ff in (f - 1, f, f + 1): hs |= onset.get(ff, set())
    if len(hs) == 1: return list(hs)[0]
    if len(onset.get(f, set())) == 1: return list(onset[f])[0]
    return None
def load_sim(tag):
    d = {}
    for l in open(S + '/maps/h2024_sim%s.txt' % tag, encoding='utf-8'):
        f = l.split()
        if len(f) > 8 and f[0].isdigit() and f[2] == 'Δ': d[int(f[0])] = (float(f[1]), f[7], ' '.join(f[13:]))
    return d
out = open(S + '/h24/cmp.txt', 'w', encoding='utf-8')
SEC = [('전체', 0, 170), ('14~30', 14, 30), ('84~92', 84, 92), ('116~144', 116, 144), ('144~167', 144, 167)]
for tag in tags:
    sim = load_sim(tag)
    for name, a, b in SEC:
        same = tot = 0
        for i, (t, h, lab) in sim.items():
            if not (a <= t < b): continue
            jh = jhand(t)
            if jh is None: continue
            tot += 1; same += (jh == h)
        out.write('%-8s %-8s 손 같음 %3.0f%% (%d/%d)\n' % (tag, name, 100.0 * same / max(1, tot), same, tot))
