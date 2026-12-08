# 매크로(BASE=2) 4키 단계(t>=3) 구간마다 PP67 누름 키 순서 비교
# 사용: python -I pp67_ana2.py <작업 폴더(maps/gears_tiles.csv)> <off> <Sim 결과(BASE=2)>
import sys, os, re, bisect, collections
sys.stdout.reconfigure(encoding='utf-8')
S = sys.argv[1]; off = float(sys.argv[2]); SIM = sys.argv[3]
# PP67 키 → 역할 (오른손 주손 그대로)
KN = ['Tab', '2', '3', 'R', '\\', 'Ins', 'Home', 'PgDn', 'V', 'Spc', '*', 'RSh']
PR = ['왼소', '왼약', '왼중', '왼검', '오검', '오중', '오약', '오소', '왼엄', '왼엄2', '오엄', '오엄2']
MR = {'P': '오검', '=': '오중', 'BS': '오약', '\\': '오소', '3': '왼검', '2': '왼중', '1': '왼약', 'Tab': '왼소',
      'Spc': '왼엄', 'C': '왼엄2', '한영': '오엄', '.': '오엄2', 'Caps': '왼날1', 'LCtl': '왼날2', '한자': '오날1', 'RSft': '오날2'}
ps = sorted(tuple(map(int, l.split())) for l in open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'gears2k_presses.txt')) if l.strip())
pat = re.compile(r'\s*(\d+)\s+([\d.]+)\s+Δ\s+([\d.]+)ms\s+beat\s+([-\d.]+)\s+t(\d+)\s+(\S+)\s+(\S+)\s+[-\d.]+\s+뗌\+\s*\d+\s+(.*)$')
rows = []
for l in open(SIM, encoding='utf-8'):
    m = pat.match(l)
    if m:
        rows.append(dict(t=float(m.group(2)), gap=float(m.group(3)), beat=float(m.group(4)), tier=int(m.group(5)), key=m.group(7), lab=m.group(8).split('  [')[0]))
# 타일 ↔ 누름 (순서대로, 누름 프레임 시각 - 8ms가 타일 시각 ±25ms)
on = [(f / 60.0 - 0.008 - off, k, d) for f, k, d in ps]
used = [False] * len(on)
times = [x[0] for x in on]
match = []
for r in rows:
    i = bisect.bisect_left(times, r['t'] - 0.030)
    best = -1
    while i < len(on) and on[i][0] <= r['t'] + 0.030:
        if not used[i] and (best < 0 or abs(on[i][0] - r['t']) < abs(on[best][0] - r['t'])): best = i
        i += 1
    if best >= 0: used[best] = True
    match.append(best)
print('matched %d / %d tiles' % (sum(1 for m in match if m >= 0), len(rows)))
# 구간: t>=3 이 이어지는 곳 (사이 간격 0.3초 미만)
i = 0
while i < len(rows):
    if rows[i]['tier'] < 3: i += 1; continue
    j = i
    while j + 1 < len(rows) and (rows[j + 1]['tier'] >= 3 or rows[j + 1]['gap'] < 70) and rows[j + 1]['t'] - rows[j]['t'] < 0.3: j += 1
    seg = range(max(0, i - 1), min(len(rows), j + 2))
    labs = collections.Counter(rows[k]['lab'].split(' · ')[0] for k in range(i, j + 1))
    print('\n== %.3f~%.3f  %d음  %s' % (rows[i]['t'], rows[j]['t'], j - i + 1, ', '.join('%s %d' % kv for kv in labs.most_common(3))))
    line = []
    for k in seg:
        r = rows[k]; m = match[k]
        pk = PR[on[m][1]] if m >= 0 else '--'
        line.append('%.3f(%2.0f) b%.3f %s %-4s | %s' % (r['t'], r['gap'], r['beat'] % 1, MR.get(r['key'], r['key']), '', pk))
    for x in line[:60]: print('   ' + x)
    if len(line) > 60: print('   ...')
    i = j + 1
