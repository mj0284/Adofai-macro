# 지퍼 Hello (BPM) 2024 키뷰어 누름 ↔ 맵 타일 대조 공용 함수
# presses: (onset 프레임(60fps), 키 0~15, 길이 프레임)
import bisect, collections

# 영상 키 (지퍼는 왼손 주손) → 이름, 역할, 손. 손은 매크로 기준으로 좌우를 바꾼다 (지퍼 왼손 = 매크로 오른손)
JK = ['Tab', '1', '2', 'E', 'P', '=', 'BS', '\\', 'Cap', 'LSh', 'C', 'Spc', 'RAlt', '.', 'K14', 'RCtl']
JROLE = ['소', '약', '중', '검', '검', '중', '약', '소', '손날2', '손날1', '엄지2', '엄지', '엄지', '엄지2', '손날1', '손날2']
JHAND = ['오'] * 4 + ['왼'] * 4 + ['오'] * 4 + ['왼'] * 4      # 좌우 바꿈: 지퍼 왼손 키 = 매크로 오른손
# 손 안 밖→안 순서 (소 0 … 검 7): 매크로 16키 쓸기 순서 소 → 손날2 → 약 → 손날1 → 중 → 엄지2 → 엄지 → 검
SWEEP = {'소': 0, '손날2': 1, '약': 2, '손날1': 3, '중': 4, '엄지2': 5, '엄지': 6, '검': 7}
FINGER = {'소', '약', '중', '검'}


def load_presses(path):
    ps = []
    for l in open(path, encoding='utf-8'):
        f = l.split()
        if len(f) == 3:
            ps.append((int(f[0]), int(f[1]), int(f[2])))
    ps.sort()
    return ps


def load_tiles(path):
    t = []
    for l in open(path, encoding='utf-8-sig'):
        f = l.strip().split(',')
        if f and f[0]:
            try:
                t.append(float(f[0]))
            except ValueError:
                pass
    return sorted(t)


def align(ps, tiles, lo, hi, step=0.001, win=0.020):
    """영상 시각 = 맵 시각 + off. 타일마다 ±win 안에 누름 시작이 있는 수가 가장 많은 off"""
    on = sorted(p[0] / 60.0 for p in ps)
    best = None
    o = lo
    while o <= hi:
        n = 0
        for t in tiles:
            v = t + o
            i = bisect.bisect_left(on, v - win)
            if i < len(on) and on[i] <= v + win:
                n += 1
        if best is None or n > best[1]:
            best = (o, n)
        o += step
    return best


def bursts(ps, gap_frames=4):
    """누름 시작이 gap_frames 프레임보다 가깝게 이어지는 덩어리"""
    out = []
    cur = []
    for p in ps:
        if cur and p[0] - cur[-1][0] > gap_frames:
            out.append(cur)
            cur = []
        cur.append(p)
    if cur:
        out.append(cur)
    return out
