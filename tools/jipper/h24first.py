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
    m = re.match(r'\s*(\d+)\s+([\d.]+)\s+Δ\s+([\d.]+)ms\s+beat\s+([-\d.]+)\s+t(\d+)\s+(\S+)\s+(\S+)\s+[-\d.]+\s+뗌\+\s*\d+\s+(.*)$', l)
    if m: rows.append((float(m.group(2)), float(m.group(4)), m.group(6), m.group(8)))
out = open(S + '/h24/first.txt', 'w', encoding='utf-8')
c = collections.Counter()
for i, (t, beat, h, lab) in enumerate(rows):
    if not lab.startswith('폭타'): continue
    if i > 0 and rows[i - 1][3].startswith('폭타') and t - rows[i - 1][0] < 0.04: continue
    # 폭타 첫 음: 지퍼 손, 앞 음 손(지퍼), 박 위치
    jh = jhand(t); prevj = jhand(rows[i - 1][0]) if i > 0 else None
    fr8 = int((beat * 8) // 1) % 2; fr4 = int((beat * 4) // 1) % 2
    out.write('%7.3f beat %8.3f 1/8칸%d 1/4칸%d 지퍼 %s 앞음지퍼 %s (%.0fms 전) 매크로 %s\n' % (t, beat, fr8, fr4, jh, prevj, (t - rows[i - 1][0]) * 1000 if i > 0 else 0, h))
    if jh: c[('first', jh)] += 1
    if jh and prevj: c[('vsprev', 'same' if jh == prevj else 'opp')] += 1
out.write('%s\n' % dict(c))
