# 2키 단계 홑음: PP67 손 vs 박 위치, 번갈아 치는지
# 사용: python -I pp67_hand.py <작업 폴더> <off> <Sim 결과(BASE=2)>
import sys, os, re, bisect, collections
sys.stdout.reconfigure(encoding='utf-8')
S = sys.argv[1]; off = float(sys.argv[2]); SIM = sys.argv[3]
PH = ['L', 'L', 'L', 'L', 'R', 'R', 'R', 'R', 'L', 'L', 'R', 'R']
ps = sorted(tuple(map(int, l.split())) for l in open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'gears2k_presses.txt')) if l.strip())
on = [(f / 60.0 - 0.008 - off, k) for f, k, d in ps]
times = [x[0] for x in on]
pat = re.compile(r'\s*(\d+)\s+([\d.]+)\s+Δ\s+([\d.]+)ms\s+beat\s+([-\d.]+)\s+t(\d+)\s+(\S+)\s+(\S+)\s+[-\d.]+\s+뗌\+\s*\d+\s+(.*)$')
rows = []
for l in open(SIM, encoding='utf-8'):
    m = pat.match(l)
    if m: rows.append(dict(t=float(m.group(2)), gap=float(m.group(3)), beat=float(m.group(4)), tier=int(m.group(5)), hand=m.group(6), lab=m.group(8)))
def ph(t):
    i = bisect.bisect_left(times, t - 0.025); best = None
    while i < len(on) and on[i][0] <= t + 0.025:
        if best is None or abs(on[i][0] - t) < abs(best[0] - t): best = on[i]
        i += 1
    return PH[best[1]] if best else None
byb = collections.defaultdict(collections.Counter); alt = collections.Counter(); mac = collections.Counter()
prevh = None; prevt = -9
for i, r in enumerate(rows):
    nxt = rows[i + 1]['gap'] if i + 1 < len(rows) else 999
    single = r['gap'] > 15 and nxt > 15
    h = ph(r['t'])
    if r['tier'] <= 2 and single and h and 50 <= r['gap'] <= 200:
        f = round((r['beat'] % 1) * 16) / 16 % 1
        byb[f][h] += 1
        if prevh and r['t'] - prevt < 0.2: alt['alt' if h != prevh else 'same'] += 1
        mh = 'R' if r['hand'] == '오' else 'L'
        mac['agree' if mh == h else 'differ'] += 1
    if h: prevh, prevt = h, r['t']
print('beat frac -> PP67 hand counts (2키 홑음, 50~200ms)')
for f in sorted(byb): print('  %.4f  R %4d  L %4d' % (f, byb[f]['R'], byb[f]['L']))
print('alternation vs previous press:', dict(alt))
print('macro(BASE=2) hand vs PP67:', dict(mac))
