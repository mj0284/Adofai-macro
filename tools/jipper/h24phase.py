# 폭타 음에서 지퍼 손(좌우 바꿈)이 박 칸(1/8박·1/4박) 짝·홀과 맞는지
import sys, os, collections, re
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from h24lib import *
S = sys.argv[1]; off = float(sys.argv[2]); tag = sys.argv[3]
ps = load_presses(S + '/h24/presses.txt')
onset = collections.defaultdict(set)
for fr, k, d in ps: onset[fr].add(JHAND[k])
def jhand(t):
    v = (t + off) * 60.0; f = int(v) + 1
    hs = set()
    for ff in (f - 1, f, f + 1): hs |= onset.get(ff, set())
    if len(hs) == 1: return list(hs)[0]
    if len(onset.get(f, set())) == 1: return list(onset[f])[0]
    return None
rows = []
for l in open(S + '/maps/h2024_sim%s.txt' % tag, encoding='utf-8'):
    m = re.match(r'\s*(\d+)\s+([\d.]+)\s+Δ\s+[\d.]+ms\s+beat\s+([-\d.]+)\s+t(\d+)\s+(\S+)\s+(\S+)\s+[-\d.]+\s+뗌\+\s*\d+\s+(.*)$', l)
    if m: rows.append((float(m.group(2)), float(m.group(3)), int(m.group(4)), m.group(5), m.group(7)))
out = open(S + '/h24/phase.txt', 'w', encoding='utf-8')
for name, a, b in [('14~30', 14, 30), ('84~92', 84, 92), ('116~144', 116, 144), ('144~167', 144, 167)]:
    for div in (8, 4):
        c = collections.Counter()
        for t, beat, tier, h, lab in rows:
            if not (a <= t < b) or not lab.startswith('폭타'): continue
            jh = jhand(t)
            if jh is None: continue
            blk = int((beat * div) // 1 + 1e-6) if beat >= 0 else 0
            par = blk % 2
            c[(par, jh)] += 1
            c[('mac', jh == h)] += 1
        tot = sum(v for k, v in c.items() if k[0] in (0, 1))
        if tot:
            even_r = c[(0, '오')] / max(1, c[(0, '오')] + c[(0, '왼')])
            odd_r = c[(1, '오')] / max(1, c[(1, '오')] + c[(1, '왼')])
            out.write('%-8s 1/%d박 칸: 짝수 칸 오른손 %.0f%% (n%d), 홀수 칸 오른손 %.0f%% (n%d) | 매크로 손 같음 %.0f%%\n' % (
                name, div, 100 * even_r, c[(0, '오')] + c[(0, '왼')], 100 * odd_r, c[(1, '오')] + c[(1, '왼')], 100 * c[('mac', True)] / max(1, c[('mac', True)] + c[('mac', False)])))
