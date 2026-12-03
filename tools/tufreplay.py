# -*- coding: utf-8 -*-
# TUFReplay 기록으로 "N타일에서 픽 죽음"을 분석한다 (3.0.3).
# TUFReplay 모드는 판마다 입력(키·시각·사람/매크로 구분)과 판정을 Mods/TUFReplay/Data/tufreplay.sqlite에 남긴다.
# 그 기록을 매크로 계획(Sim.exe가 쓴 events.csv)과 맞춰서
#   빠진 누름 / 더 들어간 누름 / 늦게 나간 누름(입력 스레드 멈춤) / 손으로 누른 키 / 죽기 직전 타임라인 을 보여 준다.
#
#   python -I tools/tufreplay.py runs [개수]
#       최근 판 목록: id 앞 8자리, 시작 시각(UTC), 맵, 시작→마지막 타일, 결과, 0이 아닌 판정
#   python -I tools/tufreplay.py check <id 앞부분> <events.csv> [죽기 전 ms]
#       events.csv = 같은 맵을 그 판과 같은 버전·설정으로 Sim.exe에 돌린 이벤트 파일 (3.0.3부터 머리줄에 VK, 줄 끝에 타일)
#   환경 변수 TUFDB = DB 경로 (기본: 이 모드 옆 TUFReplay/Data/tufreplay.sqlite)
#
# 판정 코드(resolvedHitMargin, 사용자 기록으로 맞춰 봄): 0 너무 빠름, 4 XP, 5 Perfect+, 6 LatePerfect, 7 Late, 8 너무 늦음(죽음)
# 입력 플래그: 3 누름, 2 뗌. nativeflags 0x10 = 주입(매크로), 0x20 = Alt가 눌린 상태
# 시각: TUFReplay 입력 시각(곡 위치)과 계획 시각(파싱한 타일 시각)의 차이는 판마다 일정해서 가장 잘 맞는 값으로 맞춘다.
import gzip, json, os, shutil, sqlite3, sys, tempfile, zlib

HERE = os.path.dirname(os.path.abspath(__file__))
MARGIN = {0: "너무빠름", 1: "Early", 2: "EarlyPerfect", 4: "XP", 5: "Perfect+", 6: "LatePerfect", 7: "Late", 8: "너무늦음"}
VKNAME = {8: "BS", 9: "Tab", 13: "Ent", 16: "Shift", 17: "Ctrl", 18: "Alt", 20: "Caps", 21: "한영", 25: "한자", 27: "Esc", 32: "Spc",
          145: "ScrLk", 160: "LSft", 161: "RSft", 162: "LCtl", 163: "RCtl", 164: "LAlt", 165: "RAlt", 186: ";", 187: "=", 188: ",",
          189: "-", 190: ".", 191: "/", 219: "[", 220: "\\", 221: "]", 222: "'"}


def out(s):
    sys.stdout.buffer.write((s + "\n").encode("utf-8"))


def vkname(vk):
    if vk in VKNAME: return VKNAME[vk]
    if 48 <= vk <= 57 or 65 <= vk <= 90: return chr(vk)
    return "vk%d" % vk


def open_db():
    src = os.environ.get("TUFDB") or os.path.join(HERE, "..", "..", "TUFReplay", "Data", "tufreplay.sqlite")
    tmp = tempfile.mkdtemp(prefix="tufreplay_")
    for ext in ("", "-wal", "-shm"):   # 게임이 쓰는 중일 수 있으니 복사해서 읽는다
        if os.path.exists(src + ext): shutil.copyfile(src + ext, os.path.join(tmp, "r.sqlite" + ext))
    return sqlite3.connect(os.path.join(tmp, "r.sqlite")), tmp


def unpack(b):
    b = bytes(b)
    for f in (gzip.decompress, zlib.decompress, lambda x: zlib.decompress(x, -15)):
        try: return f(b).decode("utf-8")
        except Exception: pass
    return b.decode("utf-8", "replace")


def runs(c, n):
    jc = [r[1] for r in c.execute("pragma table_info(runs)") if r[1].startswith("judgment_") and r[1] not in ("judgment_difficulty", "judgment_system")]
    q = ("select r.id, r.started_at_utc, l.song, r.start_tile, r.last_tile, r.result, " + ",".join("r." + x for x in jc) +
         " from runs r join level_sessions s on r.level_session_id=s.id join levels l on s.level_id=l.id order by r.started_at_utc desc limit ?")
    for row in c.execute(q, (n,)):
        song = row[2] or ""
        while "<" in song and ">" in song: song = song[:song.index("<")] + song[song.index(">") + 1:]
        js = " ".join("%s %d" % (k[9:], v) for k, v in zip(jc, row[6:]) if v)
        out("%s %s  %-24s %5d→%-5s %-8s %s" % (row[0][:8], row[1][:19], song[:24], row[3], row[4], row[5], js))


def load_events(path):
    lines = open(path, encoding="utf-8").read().splitlines()
    head = lines[0].split(";")
    names = head[0].split("|")
    if len(head) >= 3: vks = [int(x) for x in head[2].split("|")]
    else:   # 3.0.2까지의 events.csv: 키 이름으로 VK를 찾는다 (줄 끝 타일도 없음 → 타일 -1)
        byname = dict((v, k) for k, v in VKNAME.items())
        vks = [byname.get(n, ord(n) if len(n) == 1 and n.isalnum() else -1) for n in names]
    ev = []
    for l in lines[1:]:
        p = l.split(",")
        ev.append((float(p[0]), vks[int(p[1])], p[2] == "1", int(p[3]), int(p[6]) if len(p) > 6 else -1))
    return names, vks, ev


def check(c, prefix, evpath, tail_ms):
    row = c.execute("select r.id, a.input_csv, a.hit_context_csv, a.metadata_json, r.start_tile, r.last_tile, r.result "
                    "from runs r join replay_artifacts a on a.run_id=r.id where r.id like ?", (prefix + "%",)).fetchone()
    if not row: sys.exit("판을 못 찾음: " + prefix)
    rid, inp, hit, meta, st, lt, res = row
    meta = json.loads(meta)
    g0 = meta["gameplayStartSongPosition"]
    end = (meta.get("failedTimeUs") or meta.get("wonTimeUs") or meta.get("terminalTimeUs") or 0) / 1e6
    rec = []   # (시작 기준 초, vk, 누름?, 주입?, nativeflags, 스캔코드: -1이면 기록 시작 때 이미 눌려 있던 키)
    for l in unpack(inp).splitlines():
        p = l.split(",")
        if len(p) >= 5: rec.append((int(p[0]) / 1e6, int(p[1]), p[2] == "3", (int(p[4]) & 0x10) != 0, int(p[4]), int(p[3])))
    hits = []
    for l in unpack(hit).splitlines():
        p = l.split(",")
        if len(p) >= 13: hits.append((int(float(p[12])) / 1e6, int(p[0]), int(p[11])))
    names, vks, ev = load_events(evpath)
    out("판 %s: 타일 %d→%s %s, 곡 %.3f초에 시작, %.3f초에 끝 · 입력 %d · 판정 %d" % (rid[:8], st, lt, res, g0, end, len(rec), len(hits)))

    # 계획 시각 → 판 시각 (시작 기준) 차이: 처음 누름들로 가장 많이 맞는 값
    downs = [(t, vk, note, tile) for (t, vk, d, note, tile) in ev if d]
    rd = [(t, vk) for (t, vk, d, inj, nf, sc) in rec if d and inj]
    hist = {}
    for (t, vk) in rd[:40]:
        for (pt, pvk, note, tile) in downs_near(downs, t + g0 - 3, t + g0 + 3):
            if pvk == vk:
                k = round((t + g0 - pt) * 1000)
                hist[k] = hist.get(k, 0) + 1
    best, bestN = None, -1
    for k in sorted(hist, key=lambda x: -hist[x])[:8]:
        off = k / 1000.0
        n = 0
        for (t2, vk2) in rd[:200]:
            lo, hi = t2 + g0 - off - 0.008, t2 + g0 - off + 0.008
            if any(pvk2 == vk2 for (pt2, pvk2, _, _) in downs_near(downs, lo, hi)): n += 1
        if n > bestN: best, bestN = off, n
    if best is None: sys.exit("맞는 누름이 없음 (다른 맵·다른 배치의 events.csv?)")
    off = best
    out("계획 시각 + %.4f초 = 곡 위치 (처음 200개 누름 중 %d개가 8ms 안)" % (off, bestN))

    # 계획 누름 ↔ 기록 누름 (같은 키, 25ms 안, 가까운 것)
    used = set(); missing = []; errs = []
    rdi = sorted([(t + g0 - off, vk, i) for i, (t, vk) in enumerate(rd)])
    for (pt, pvk, note, tile) in downs:
        if pt < g0 - off + 0.005 or pt > end + g0 - off: continue
        cand = [(abs(rt - pt), i, rt) for (rt, vk, i) in rdi if vk == pvk and i not in used and abs(rt - pt) < 0.025]
        if cand:
            _, i, rt = min(cand); used.add(i); errs.append((rt - pt) * 1000)
        else: missing.append((pt, pvk, tile))
    extra = [(rt, vk) for (rt, vk, i) in rdi if i not in used and g0 - off + 0.005 < rt < end + g0 - off + 0.05]
    errs.sort()
    if errs:
        out("맞춘 누름 %d개, 오차 ms 중앙 %.1f · 1%% %.1f · 99%% %.1f · 최대 %.1f" %
            (len(errs), errs[len(errs) // 2], errs[len(errs) // 100], errs[len(errs) * 99 // 100], max(abs(errs[0]), abs(errs[-1]))))
    out("빠진 누름 %d · 더 들어간 누름 %d" % (len(missing), len(extra)))
    for (pt, vk, tile) in missing[:12]: out("  빠짐  %8.3f초 타일 %-5d %s" % (pt + off - g0, tile, vkname(vk)))
    for (rt, vk) in extra[:12]: out("  더    %8.3f초 %s" % (rt + off - g0, vkname(vk)))

    # 입력 스레드 멈춤: 매크로 키가 계획보다 12ms 넘게 늦게 나간 곳 (0.3초 안은 한 덩어리)
    late = []
    for (t, vk, d, inj, nf, sc) in rec:
        if not inj: continue
        ts = [pt for (pt, pvk, pd, note, tile) in ev if pvk == vk and pd == d and pt <= t + g0 - off + 0.010]
        if ts and (t + g0 - off - max(ts)) * 1000 > 12: late.append((t, (t + g0 - off - max(ts)) * 1000))
    grp = []
    for (t, l) in late:
        if grp and t - grp[-1][-1][0] < 0.3: grp[-1].append((t, l))
        else: grp.append([(t, l)])
    out("늦게 나간 매크로 키 (12ms 넘게) %d묶음" % len(grp))
    for g in grp[:10]: out("  %8.3f초: %d개, 최대 %.0fms 늦음" % (g[0][0], len(g), max(x[1] for x in g)))

    phys = [(t, vk, d, nf, sc) for (t, vk, d, inj, nf, sc) in rec if not inj or (nf & 0x20)]
    out("손으로 누른 키·Alt 상태·처음부터 눌려 있던 키 %d개" % len(phys))
    for (t, vk, d, nf, sc) in phys[:12]:
        what = "처음부터 눌려 있음" if sc < 0 else ("누름" if d else "뗌") + (" (손)" if not (nf & 0x10) else "") + (" (Alt 눌린 상태)" if nf & 0x20 else "")
        out("  %8.3f초 %s %s" % (t, vkname(vk), what))

    if tail_ms > 0 and end > 0:
        out("--- 끝나기 전 %d ms (판 시작 기준 초) ---" % tail_ms)
        rows = []
        a, b = end - tail_ms / 1000.0, end + 0.03
        for (pt, vk, d, note, tile) in ev:
            gt = pt + off - g0
            if a <= gt <= b: rows.append((gt, "계획 %s %-4s 타일 %d" % ("누름" if d else "뗌  ", vkname(vk), tile)))
        for (t, vk, d, inj, nf, sc) in rec:
            if a <= t <= b: rows.append((t, "                        기록 %s %-4s%s" % ("누름" if d else "뗌  ", vkname(vk), "" if inj else " (손)")))
        for (t, fl, m) in hits:
            if a <= t <= b: rows.append((t, "                                              판정 타일 %d→%d %s" % (fl, fl + 1, MARGIN.get(m, str(m)))))
        rows.sort(key=lambda r: r[0])
        for (t, s) in rows: out("  %8.4f %s" % (t, s))


def downs_near(downs, lo, hi):
    # downs는 시각 순 → 이분 탐색으로 [lo, hi] 근처만
    import bisect
    if not hasattr(downs_near, "key") or downs_near.src is not downs:
        downs_near.src = downs; downs_near.key = [d[0] for d in downs]
    i = bisect.bisect_left(downs_near.key, lo)
    j = bisect.bisect_right(downs_near.key, hi)
    return downs[i:j]


def main():
    if len(sys.argv) < 2 or sys.argv[1] not in ("runs", "check"):
        out(__doc__ if __doc__ else "사용법은 파일 머리 주석"); return
    c, tmp = open_db()
    try:
        if sys.argv[1] == "runs": runs(c, int(sys.argv[2]) if len(sys.argv) > 2 else 20)
        else: check(c, sys.argv[2], sys.argv[3], int(sys.argv[4]) if len(sys.argv) > 4 else 300)
    finally:
        c.close(); shutil.rmtree(tmp, ignore_errors=True)


main()
