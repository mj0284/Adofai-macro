# 지퍼 GEARS OF FATE 키뷰어 누름 ↔ 맵 타일 ↔ 매크로 계획 대조
# 입력: presses.txt (영상 프레임 60fps 기준: onset 프레임, 키 0~15, 길이 프레임), tiles.csv, sim txt (4키기반, 2키기반)
import sys, re, bisect, collections, statistics as st

S = sys.argv[1]
PRESS = S + "/jip_presses.txt"
TILES = S + "/maps/gears_tiles.csv"
SIM4 = S + "/maps/gears_sim_v305.txt"
SIM2 = S + "/maps/gears_sim_v305b2.txt"

# 지퍼 키 (왼손 주손) → (손, 역할). 손은 매크로 기준으로 좌우를 바꾼다 (지퍼 왼손 = 매크로 오른손)
JK = ['Tab', '1', '2', 'E', 'P', '=', 'BS', '\\', 'Cap', 'LSh', 'C', 'Spc', ',', '.', 'H', 'Ent']
JROLE = ['소', '약', '중', '검', '검', '중', '약', '소', '손날2', '손날1', '엄지2', '엄지', '엄지', '엄지2', '손날1', '손날2']
JHAND = ['왼'] * 4 + ['오'] * 4 + ['왼'] * 4 + ['오'] * 4
MIRROR = {'왼': '오', '오': '왼'}
# 매크로 사용자 배치 키 → 역할
MROLE = {'Tab': '소', '1': '약', '2': '중', '3': '검', 'P': '검', '=': '중', 'BS': '약', '\\': '소',
         'Spc': '엄지', 'C': '엄지2', 'Caps': '손날1', 'LCtl': '손날2', '한영': '엄지', '.': '엄지2', '한자': '손날1', 'RSft': '손날2'}


def out(s): sys.stdout.buffer.write((s + "\n").encode("utf-8"))


def load_presses():
    ps = []
    for l in open(PRESS):
        f, k, d = l.split()
        ps.append((int(f) / 60.0, int(k), int(d) / 60.0))
    return ps


def load_tiles():
    return [float(l.split(",")[0]) for l in open(TILES)]


def load_sim(p):
    rows = {}
    for l in open(p, encoding="utf-8"):
        m = re.match(r"^\s*(\d+) (\d+\.\d+) Δ\s*([\d.]+)ms beat ([\d.]+) t(\d+) (\S+) (\S+)\s+(-?[\d.]+) 뗌\+\s*(\d+)\s+(.*)$", l)
        if m:
            rows[int(m.group(1))] = dict(t=float(m.group(2)), gap=float(m.group(3)), beat=float(m.group(4)), tier=int(m.group(5)),
                                         hand=m.group(6), key=m.group(7), hold=int(m.group(9)), lab=m.group(10).strip())
    return rows


def align(ps, tiles):
    on = sorted(p[0] for p in ps)
    hist = collections.Counter()
    for v in on[:2000]:
        i = bisect.bisect_left(tiles, v - 30)
        while i < len(tiles) and tiles[i] <= v + 30:
            hist[round((v - tiles[i]) / 0.004)] += 1
            i += 1
    best = max(hist, key=lambda k: hist[k] + hist.get(k - 1, 0) + hist.get(k + 1, 0))
    return best * 0.004


def match(ps, tiles, off):
    # 타일마다 가장 가까운 누름 (±45ms, 같은 누름은 한 번만)
    idx = sorted(range(len(ps)), key=lambda i: ps[i][0])
    ons = [ps[i][0] - off for i in idx]
    used = set()
    res = {}
    for ti, t in enumerate(tiles):
        j = bisect.bisect_left(ons, t - 0.045)
        best = None
        while j < len(ons) and ons[j] <= t + 0.045:
            if idx[j] not in used and (best is None or abs(ons[j] - t) < abs(ons[best] - t)): best = j
            j += 1
        if best is not None:
            used.add(idx[best]); res[ti] = (ps[idx[best]], (ons[best] - t) * 1000)
    return res


def main():
    ps = load_presses(); tiles = load_tiles()
    off = align(ps, tiles)
    # 오프셋을 국소적으로 다듬기: 맞은 타일 잔차 중앙값
    m = match(ps, tiles, off)
    res = [e for (_, e) in m.values()]
    off += st.median(res) / 1000.0
    m = match(ps, tiles, off)
    out("영상 시각 = 맵 시각 + %.3f초, 누름 %d개, 타일 %d개 중 맞음 %d" % (off, len(ps), len(tiles) - 1, len(m)))
    sim4, sim2 = load_sim(SIM4), load_sim(SIM2)
    # 구간별 맞음 비율 (10초 단위)
    line = []
    for s in range(0, int(tiles[-1]) + 10, 10):
        tt = [i for i in range(1, len(tiles)) if s <= tiles[i] < s + 10]
        if tt: line.append("%d:%d%%" % (s, 100 * sum(1 for i in tt if i in m) // len(tt)))
    out("10초 구간 맞음: " + " ".join(line))
    return off, m, sim4, sim2, tiles, ps


if __name__ == "__main__":
    off, m, sim4, sim2, tiles, ps = main()
    import json
    json.dump({"off": off, "m": {str(k): [v[0][0], v[0][1], v[0][2], v[1]] for k, v in m.items()}}, open(S + "/jip_match.json", "w"))


def local_match(ps, tiles, off0):
    # 5초 창마다 오프셋을 다시 맞춘다 (영상 프레임 밀림 대비)
    res = {}
    t_end = tiles[-1]
    s = 0.0
    while s < t_end + 5:
        cand = [off0 + d / 1000.0 for d in range(-200, 201, 4)]
        idx = [i for i in range(1, len(tiles)) if s <= tiles[i] < s + 5]
        if idx:
            sub = [tiles[i] for i in idx]
            best, bn = off0, -1
            ons = sorted(p[0] for p in ps)
            for o in cand:
                n = 0
                for t in sub:
                    j = bisect.bisect_left(ons, t + o - 0.020)
                    if j < len(ons) and ons[j] <= t + o + 0.020: n += 1
                if n > bn: best, bn = o, n
            mm = match(ps, tiles, best)
            for i in idx:
                if i in mm: res[i] = (mm[i][0], mm[i][1], best)
        s += 5
    return res
