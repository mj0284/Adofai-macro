# 지퍼 Hello (BPM) 2024: 구간(빠르기)마다 쓴 키 수(12·14·16키), 손 순서, 레인 길이를 매크로 계획과 비교
# 사용: python -I h24ana.py <scratchpad> [off]
import sys, os, bisect, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from h24lib import *

S = sys.argv[1]
ps = load_presses(S + '/h24/presses.txt')
tiles = load_tiles(S + '/maps/h2024_tiles.csv')
out = open(S + '/h24/ana.txt', 'w', encoding='utf-8')
def P(*a):
    out.write(' '.join(str(x) for x in a) + '\n')

if len(sys.argv) > 2:
    off = float(sys.argv[2]); n = None
else:
    o1, n1 = align(ps, tiles, 44.0, 56.0, 0.01, 0.030)
    off, n = align(ps, tiles, o1 - 0.05, o1 + 0.05, 0.001, 0.020)
P('영상 = 맵 + %.3f초 (±20ms 안 누름 있는 타일 %s / %d), 누름 %d' % (off, n, len(tiles), len(ps)))

# 매크로 계획 (events.csv: 시각, 슬롯, 누름, 노트, 키 수, 정렬, 타일)
def load_events(path):
    head = open(path, encoding='utf-8-sig').readline().strip()
    names = head.split(';')[0].split('|')
    hands = head.split(';')[1].split('|')
    ev = []
    for l in open(path, encoding='utf-8-sig').read().splitlines()[1:]:
        c = l.split(',')
        if len(c) < 3: continue
        ev.append((float(c[0]), int(c[1]), c[2] == '1'))
    return names, hands, ev

MACRO_ROLE = {}
def macro_presses(path):
    names, hands, ev = load_events(path)
    downs = collections.defaultdict(list)
    res = []
    for t, s, d in ev:
        if d: downs[s].append(t)
        elif downs[s]:
            t0 = downs[s].pop(0); res.append((t0, s, t - t0))
    res.sort()
    return names, hands, res

# 구간: 맵 타일을 빠르기로 나눈다 (앞뒤 간격 중앙값). 0.5초 창
def local_gap(i):
    a = max(0, i - 6); b = min(len(tiles) - 1, i + 6)
    g = sorted(tiles[k + 1] - tiles[k] for k in range(a, b) if tiles[k + 1] - tiles[k] > 0.003)
    return g[len(g) // 2] if g else 1.0

# 영상 누름을 맵 시각으로
pm = [(f / 60.0 - off, k, d / 60.0) for f, k, d in ps]
pm = [p for p in pm if -1 <= p[0] <= tiles[-1] + 1]

# 2초 창마다: 타일 수, 타일 BPM(중앙 간격), 지퍼가 쓴 키 집합(역할·손, 좌우 바꿈), 손가락/엄지/손날 수, 매크로가 쓴 키 수
names, mhands, mp = macro_presses(S + '/maps/h2024_events_v306.csv')
P('\n== 2초마다: 타일 · 빠르기 · 지퍼 키(좌우 바꿈) · 매크로 키')
W = 2.0
t = 0.0
while t < tiles[-1] + 0.1:
    ti = [x for x in tiles if t <= x < t + W]
    if not ti:
        t += W; continue
    gaps = sorted(b - a for a, b in zip(ti, ti[1:]) if b - a > 0.003)
    med = gaps[len(gaps) // 2] if gaps else 0
    jk = collections.Counter(k for x, k, d in pm if t <= x < t + W)
    mk = collections.Counter(s for x, s, d in mp if t <= x < t + W)
    def summarize(cnt, role_of, hand_of):
        roles = collections.Counter()
        for k, c in cnt.items():
            roles[(hand_of(k), role_of(k))] += c
        nkeys = len([k for k, c in cnt.items() if c >= 2])
        fing = sum(c for (h, r), c in roles.items() if r in FINGER)
        thumb = sum(c for (h, r), c in roles.items() if r.startswith('엄지'))
        palm = sum(c for (h, r), c in roles.items() if r.startswith('손날'))
        return nkeys, fing, thumb, palm
    jn = summarize(jk, lambda k: JROLE[k], lambda k: JHAND[k])
    P('%6.1f  타일 %4d  간격 %5.1fms (%5.0f)  | 지퍼 키 %2d (손가락 %3d 엄지 %3d 손날 %3d) 누름 %4d | 매크로 키 %2d 누름 %4d' % (
        t, len(ti), med * 1000, 60 / med if med else 0, jn[0], jn[1], jn[2], jn[3], sum(jk.values()), len([s for s, c in mk.items() if c >= 2]), sum(mk.values())))
    t += W
out.close()
