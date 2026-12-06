import sys, collections
S = sys.argv[1]
exec(open(S + "/jip305.py", encoding="utf-8").read().split('if __name__ == "__main__":')[0])
off, m, sim4, sim2, tiles, ps = main()
sim = sim4 if sys.argv[2] == "4" else sim2
bad = collections.defaultdict(collections.Counter); allc = collections.defaultdict(collections.Counter)
ex = collections.defaultdict(list)
for i, (p, err) in m.items():
    if i not in sim: continue
    r = sim[i]
    fr = r["beat"] - int(r["beat"])
    if abs(fr * 4 - round(fr * 4)) > 0.03: continue
    q = int(round(fr * 4)) % 4
    jh = MIRROR[JHAND[p[1]]]
    lab = r["lab"].split("·")[0].strip()
    allc[q][lab] += 1
    if jh != r["hand"]:
        bad[q][lab] += 1
        if len(ex[(q, lab)]) < 4: ex[(q, lab)].append("%d(%.2fs %s%s)" % (i, r["t"], r["hand"], r["key"]))
for q in range(4):
    out("== %.2f 박 위치: 다른 손 %d / %d" % (q / 4, sum(bad[q].values()), sum(allc[q].values())))
    for lab, n in bad[q].most_common(8):
        out("   %-24s %3d / %3d   예: %s" % (lab, n, allc[q][lab], " ".join(ex[(q, lab)])))
