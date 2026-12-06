# 구간별 지퍼 누름 길이(레인, ms)와 손 안 순서(밖안/안밖), 매크로 누름 길이
import sys, os, collections, statistics as st
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from h24lib import *
S = sys.argv[1]; off = float(sys.argv[2])
ps = load_presses(S + '/h24/presses.txt')
pm = sorted((f / 60.0 - off, k, d / 60.0, f) for f, k, d in ps)
ev_path = S + '/maps/h2024_events_v306.csv'
downs = {}; mlen = []
for l in open(ev_path, encoding='utf-8-sig').read().splitlines()[1:]:
    c = l.split(',')
    if len(c) < 3: continue
    t, s, d = float(c[0]), int(c[1]), c[2] == '1'
    if d: downs[s] = t
    elif s in downs: mlen.append((downs.pop(s), t - downs.get(s, t) if False else None, s, t))
mp = []
downs = {}
for l in open(ev_path, encoding='utf-8-sig').read().splitlines()[1:]:
    c = l.split(',')
    if len(c) < 3: continue
    t, s, d = float(c[0]), int(c[1]), c[2] == '1'
    if d: downs[s] = t
    elif s in downs: mp.append((downs[s], t - downs.pop(s)))
out = open(S + '/h24/lane.txt', 'w', encoding='utf-8')
SEC = [('14~30 (8·10키)', 14, 30), ('84~92', 84, 92), ('116~126 (12키)', 116, 126.5), ('126.5~144 (12·16키)', 126.5, 144), ('144~156 (10·12키)', 144, 156), ('156~167 (12·16키)', 156, 167), ('느린 곳 30~84', 30, 84)]
for name, a, b in SEC:
    jl = [d * 1000 for x, k, d, f in pm if a <= x < b]
    ml = [d * 1000 for x, d in mp if a <= x < b]
    # 손 안 순서: 같은 손, 3프레임 안 이어진 두 누름의 밖→안 / 안→밖
    oi = io = same = 0
    by = collections.defaultdict(list)
    for x, k, d, f in pm:
        if a <= x < b: by[JHAND[k]].append((f, SWEEP[JROLE[k]]))
    for h, lst in by.items():
        lst.sort()
        for (f1, r1), (f2, r2) in zip(lst, lst[1:]):
            if f2 - f1 > 3: continue
            if f2 == f1: same += 1
            elif r2 > r1: oi += 1
            elif r2 < r1: io += 1
    if jl:
        out.write('%-22s 지퍼 누름 중앙 %3.0fms (25%% %3.0f, 75%% %3.0f) n=%d | 매크로 %3.0fms | 순서 밖안 %d 안밖 %d 같은프레임 %d\n' % (
            name, st.median(jl), sorted(jl)[len(jl) // 4], sorted(jl)[len(jl) * 3 // 4], len(jl), st.median(ml) if ml else 0, oi, io, same))
