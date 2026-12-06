# 지퍼가 같은 키를 다시 누르는 간격 (누름→누름), 손가락 역할별, 빠른 구간에서
import sys, os, collections, statistics as st
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from h24lib import *
S = sys.argv[1]; off = float(sys.argv[2])
ps = load_presses(S + '/h24/presses.txt')
out = open(S + '/h24/reuse.txt', 'w', encoding='utf-8')
for name, a, b in [('14~30', 14, 30), ('84~92', 84, 92), ('116~144', 116, 144), ('144~167', 144, 167)]:
    by = collections.defaultdict(list)
    for f, k, d in ps:
        t = f / 60.0 - off
        if a <= t < b: by[k].append(f)
    res = collections.defaultdict(list)
    for k, fs in by.items():
        fs.sort()
        for x, y in zip(fs, fs[1:]):
            g = (y - x) / 60.0 * 1000
            if g < 400: res[JROLE[k]].append(g)
    line = []
    for r in ['검', '중', '약', '소', '엄지', '엄지2', '손날1', '손날2']:
        v = sorted(res.get(r, []))
        if len(v) >= 5:
            line.append('%s 최소%.0f 10%%%.0f 중앙%.0f (n%d)' % (r, v[0], v[len(v) // 10], st.median(v), len(v)))
    out.write(name + ': ' + ' | '.join(line) + '\n')
