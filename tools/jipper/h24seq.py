# 구간의 타일 시각과 지퍼 누름(좌우 바꿈)을 시간 순으로 나란히: 타일 시각(ms, 구간 시작 기준) | 그 무렵 시작한 누름
import sys, os, bisect
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from h24lib import *
S = sys.argv[1]; off = float(sys.argv[2])
ps = load_presses(S + '/h24/presses.txt'); tiles = load_tiles(S + '/maps/h2024_tiles.csv')
pm = sorted((f / 60.0 - off, k, d / 60.0) for f, k, d in ps)
AB = {'소': '소', '손날2': '날2', '약': '약', '손날1': '날1', '중': '중', '엄지2': '엄2', '엄지': '엄', '검': '검'}
out = open(S + '/h24/seq.txt', 'w', encoding='utf-8')
for arg in sys.argv[3:]:
    a, b = [float(x) for x in arg.split('-')]
    out.write('== %.2f-%.2f\n' % (a, b))
    ti = [x for x in tiles if a <= x < b]
    # 프레임(16.7ms)마다: 그 프레임에 든 타일 수, 그 프레임에서 새로 눌린 키
    f0 = int((a + off) * 60); f1 = int((b + off) * 60) + 1
    for f in range(f0, f1):
        ta = f / 60.0 - off; tb = ta + 1 / 60.0
        nt = [x for x in ti if ta - 1 / 120.0 <= x < tb - 1 / 120.0]
        pk = [p for p in pm if abs(p[0] - ta) < 1e-6]
        on = ' '.join('%s%s(%d)' % (JHAND[k], AB[JROLE[k]], round(d * 60)) for x, k, d in sorted(pk, key=lambda p: (JHAND[p[1]], SWEEP[JROLE[p[1]]])))
        gaps = ' '.join('%.1f' % ((y - x) * 1000) for x, y in zip(nt, nt[1:]))
        out.write('%7.0f  타일%2d [%s] | %s\n' % ((ta - a) * 1000, len(nt), gaps, on))
