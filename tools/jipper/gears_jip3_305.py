import sys, collections, statistics as st
S = sys.argv[1]
src = open(S + "/jip305.py", encoding="utf-8").read().split('if __name__ == "__main__":')[0]
exec(src)
off, m, sim4, sim2, tiles, ps = main()
FR = 1000 / 60.0
def lgap(i):
    # 앞뒤 타일 간격 중 짧은 것 (25ms 이하 짝은 건너뜀)
    g = []
    j = i - 1
    while j >= 0 and tiles[i] - tiles[j] <= 0.025: j -= 1
    if j >= 0: g.append(tiles[i] - tiles[j])
    j = i + 1
    while j < len(tiles) and tiles[j] - tiles[i] <= 0.025: j += 1
    if j < len(tiles): g.append(tiles[j] - tiles[i])
    return min(g) if g else 9
bins = [(0, 0.05), (0.05, 0.075), (0.075, 0.1), (0.1, 0.15), (0.15, 0.25), (0.25, 9)]
for simname, sim in (("4키기반", sim4), ("2키기반", sim2)):
    out("== 누름 시간 (ms, 중앙값) — 매크로 %s 계획과 비교. 지퍼는 키뷰어 1/60초 단위" % simname)
    tab = collections.defaultdict(lambda: ([], []))
    for i, (p, err) in m.items():
        if i not in sim: continue
        r = sim[i]
        g = lgap(i)
        b = next(k for k, (a, c) in enumerate(bins) if a <= g < c)
        key = (r["tier"] >= 4, b)
        tab[key][0].append(p[2] * 1000)
        tab[key][1].append(r["hold"])
    for four in (False, True):
        for b, (a, c) in enumerate(bins):
            j, mm = tab[(four, b)]
            if len(j) < 15: continue
            out("  %s 앞뒤 간격 %3d~%3sms (%4.0f~%4s BPM): 지퍼 %3.0f (25%% %3.0f, 75%% %3.0f) / 매크로 %3.0f  n=%d" % (
                "4키" if four else "2키", a * 1000, "∞" if c > 5 else int(c * 1000), 60 / c if c < 5 else 0, "∞" if a == 0 else int(60 / a),
                st.median(j), sorted(j)[len(j) // 4], sorted(j)[len(j) * 3 // 4], st.median(mm), len(j)))
# 손 비교 (지퍼 좌우 바꿈)
for simname, sim in (("4키기반", sim4), ("2키기반", sim2)):
    c = collections.Counter(); cb = collections.Counter(); cl = collections.Counter()
    for i, (p, err) in m.items():
        if i not in sim: continue
        r = sim[i]
        jh = MIRROR[JHAND[p[1]]]
        same = jh == r["hand"]
        c[(r["tier"] >= 4, same)] += 1
        fr = r["beat"] - int(r["beat"])
        pos = "정박" if fr < 0.01 or fr > 0.99 else "반박" if abs(fr - 0.5) < 0.01 else "그밖"
        cb[(pos, "지퍼" , jh)] += 1; cb[(pos, "매크로", r["hand"])] += 1
        lab = r["lab"].split("·")[0].strip()
        cl[(lab, same)] += 1
    out("== 손이 같은 비율 (매크로 %s)" % simname)
    for four in (False, True):
        a, b = c[(four, True)], c[(four, False)]
        if a + b: out("  %s: %d%% (%d/%d)" % ("4키" if four else "2키", 100 * a // (a + b), a, a + b))
    for pos in ("정박", "반박", "그밖"):
        out("  %s: 지퍼(좌우 바꿈) 오%d 왼%d / 매크로 오%d 왼%d" % (pos, cb[(pos, "지퍼", "오")], cb[(pos, "지퍼", "왼")], cb[(pos, "매크로", "오")], cb[(pos, "매크로", "왼")]))
    labs = sorted(set(k[0] for k in cl), key=lambda x: -(cl[(x, True)] + cl[(x, False)]))
    for lab in labs[:12]:
        a, b = cl[(lab, True)], cl[(lab, False)]
        out("    %-22s 같은 손 %3d%% (%d)" % (lab, 100 * a // (a + b), a + b))
