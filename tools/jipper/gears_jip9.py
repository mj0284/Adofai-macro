import sys, collections, statistics as st
S = sys.argv[1]
exec(open(S + "/jip305.py", encoding="utf-8").read().split('if __name__ == "__main__":')[0])
off, m, sim4, sim2, tiles, ps = main()
def lgap(i):
    g = []
    j = i - 1
    while j >= 0 and tiles[i] - tiles[j] <= 0.025: j -= 1
    if j >= 0: g.append(tiles[i] - tiles[j])
    j = i + 1
    while j < len(tiles) and tiles[j] - tiles[i] <= 0.025: j += 1
    if j < len(tiles): g.append(tiles[j] - tiles[i])
    return min(g) if g else 9
for name, sim, four in (("2키기반 설정 2키 음", sim2, False), ("4키기반 설정 4키 음", sim4, True)):
    c = collections.defaultdict(list); mc = collections.defaultdict(list)
    for i, (p, err) in m.items():
        if i not in sim: continue
        r = sim[i]
        if (r["tier"] >= 4) != four: continue
        g = lgap(i)
        b = "<50" if g < 0.05 else "50-75" if g < 0.075 else "75-100" if g < 0.1 else "100-150" if g < 0.15 else ">=150"
        c[(b, JROLE[p[1]])].append(p[2] * 1000)
        mc[(b, MROLE.get(r["key"], "?"))].append(r["hold"])
    out("== " + name + ": 앞뒤 간격별 손가락 누름 (지퍼 중앙값 n / 매크로 중앙값 n)")
    for b in ("<50", "50-75", "75-100", "100-150", ">=150"):
        row = []
        for role in ("검", "중", "약", "소", "엄지", "엄지2"):
            j = c.get((b, role), []); mm = mc.get((b, role), [])
            if len(j) >= 8 or len(mm) >= 8:
                row.append("%s %s/%s" % (role, "%3.0f(%d)" % (st.median(j), len(j)) if j else "-", "%3.0f(%d)" % (st.median(mm), len(mm)) if mm else "-"))
        out("  %-8s " % b + "  ".join(row))
