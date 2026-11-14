# .adofai -> 타일 시각 (곡 시간, pitch 1 기준)
import sys, re, json
src, out = sys.argv[1], sys.argv[2]
t = open(src, encoding='utf-8-sig').read()
t = re.sub(r',(\s*[}\]])', r'\1', t)          # 끝 쉼표
lv = json.loads(t)
st = lv['settings']
if 'angleData' in lv: ang = [float(a) for a in lv['angleData']]
else: raise SystemExit('pathData 형식은 아직')
n = len(ang)                                   # 타일 수 = n+1 (0번 포함)
ev = {}
for a in lv['actions']:
    ev.setdefault(a['floor'], []).append(a)
bpm = float(st['bpm']); cw = True
times = [0.0]; bpms = []; mids = [False]
offs = []; holds = []
for k in range(n + 1):
    es = ev.get(k, [])
    for e in es:
        if e['eventType'] == 'Twirl': cw = not cw
        if e['eventType'] == 'SetSpeed':
            if float(e.get('angleOffset', 0) or 0) != 0: offs.append(k)
            if e.get('speedType', 'Bpm') == 'Multiplier': bpm *= float(e['bpmMultiplier'])
            else: bpm = float(e['beatsPerMinute'])
    if k == n: bpms.append(bpm); break
    exitA = ang[k]
    mid = exitA == 999
    if k == 0: entry = 180.0
    else:
        p = ang[k - 1]
        entry = (ang[k - 2] if k >= 2 else 0.0) if p == 999 else p + 180.0
    if mid: travel = 0.0
    else:
        travel = ((entry - exitA) if cw else (exitA - entry)) % 360.0
        if travel < 1e-9: travel = 360.0
    hl = -1
    for e in es:
        if e['eventType'] == 'Pause': travel += float(e['duration']) * 180.0
        if e['eventType'] == 'Hold': travel += float(e['duration']) * 360.0; hl = int(e['duration'])
    holds.append(hl)
    bpms.append(bpm)
    times.append(times[-1] + travel / 180.0 * 60.0 / bpm)
    mids.append(ang[k + 1] == 999 if k + 1 < n else False)
with open(out, 'w') as f:
    for i in range(n + 1):
        f.write("%.9f,%d,%.6f,%d\n" % (times[i], 1 if (i < n and ang[i] == 999) else 0, bpms[i], holds[i] if i < len(holds) else -1))
print("tiles", n + 1, "length %.1fs" % times[-1], "pitch", st.get('pitch'), "angleOffset!=0 floors", offs[:10], "midspins", sum(1 for a in ang if a == 999))
