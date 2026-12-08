# 질주·트릴·쓸기 음에서 매크로(BASE=2) 손·손가락이 PP67과 같은 비율
# 사용: python -I pp67_agree.py <작업 폴더> <off> <Sim 결과(BASE=2)>...
import sys, os, re, bisect, collections
sys.stdout.reconfigure(encoding='utf-8')
S = sys.argv[1]; off = float(sys.argv[2])
PR = ['왼소', '왼약', '왼중', '왼검', '오검', '오중', '오약', '오소', '왼엄', '왼엄2', '오엄', '오엄2']
MR = {chr(92): '오소', 'P': '오검', '=': '오중', 'BS': '오약', '3': '왼검', '2': '왼중', '1': '왼약', 'Tab': '왼소', 'Spc': '왼엄', 'C': '왼엄2', '한영': '오엄', '.': '오엄2'}
ps = sorted(tuple(map(int, l.split())) for l in open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'gears2k_presses.txt')) if l.strip())
on = [(f / 60.0 - 0.008 - off, k) for f, k, d in ps]; times = [x[0] for x in on]
pat = re.compile(r'\s*(\d+)\s+([\d.]+)\s+Δ\s+([\d.]+)ms\s+beat\s+([-\d.]+)\s+t(\d+)\s+(\S+)\s+(\S+)\s+[-\d.]+\s+뗌\+\s*\d+\s+(.*)$')
for tag in sys.argv[3:]:
    SIM = tag
    rows = [m for m in (pat.match(l) for l in open(SIM, encoding='utf-8')) if m]
    used = set(); cnt = collections.Counter()
    for m in rows:
        t = float(m.group(2)); lab = m.group(8)
        if not any(w in lab for w in ('트릴', '쓸기', '질주')): continue
        i = bisect.bisect_left(times, t - 0.025); best = -1
        while i < len(on) and on[i][0] <= t + 0.025:
            if i not in used and (best < 0 or abs(on[i][0] - t) < abs(on[best][0] - t)): best = i
            i += 1
        if best < 0: cnt['unmatched'] += 1; continue
        used.add(best); pk = PR[on[best][1]]; mk = MR.get(m.group(7), '?')
        cnt['n'] += 1; cnt['hand'] += pk[0] == mk[0]; cnt['finger'] += pk == mk
    n = cnt['n']
    print('%s: 질주·트릴·쓸기 %d음, 손 같음 %.0f%%, 손가락까지 같음 %.0f%%' % (tag, n, 100.0 * cnt['hand'] / n, 100.0 * cnt['finger'] / n))
