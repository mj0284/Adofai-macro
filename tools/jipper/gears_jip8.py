import sys, collections
S = sys.argv[1]
exec(open(S + "/jip305.py", encoding="utf-8").read().split('if __name__ == "__main__":')[0])
off, m, sim4, sim2, tiles, ps = main()
for a, b in [(int(x.split("-")[0]), int(x.split("-")[1])) for x in sys.argv[2:]]:
    out("-- 타일 %d~%d" % (a, b))
    for i in range(a, b + 1):
        r = sim4.get(i)
        if i in m:
            p, err = m[i]
            j = "%s%s(%s) %3.0fms 오차%+.0f" % (MIRROR[JHAND[p[1]]], JROLE[p[1]], JK[p[1]], p[2] * 1000, err)
        else: j = "-"
        out("  %4d beat %8.3f | 지퍼 %-26s | 매크로 %s%s %s" % (i, r["beat"] if r else -1, j, r["hand"] if r else "", r["key"] if r else "", r["lab"][:30] if r else ""))
