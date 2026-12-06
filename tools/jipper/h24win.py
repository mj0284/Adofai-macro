# 0.5초 창마다: 타일 간격 패턴, 지퍼가 쓴 키(손마다 역할 집합), 매크로 키 수
import sys, os, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from h24lib import *
S = sys.argv[1]; off = float(sys.argv[2]); a0 = float(sys.argv[3]); b0 = float(sys.argv[4]); W = float(sys.argv[5]) if len(sys.argv) > 5 else 0.5
ps = load_presses(S + '/h24/presses.txt'); tiles = load_tiles(S + '/maps/h2024_tiles.csv')
pm = [(f / 60.0 - off, k, d / 60.0) for f, k, d in ps]
ORDER = ['소', '손날2', '약', '손날1', '중', '엄지2', '엄지', '검']
AB = {'소': '소', '손날2': 'N', '약': '약', '손날1': 'n', '중': '중', '엄지2': 'T', '엄지': 't', '검': '검'}
out = open(S + '/h24/win.txt', 'w', encoding='utf-8')
t = a0
while t < b0:
    ti = [x for x in tiles if t <= x < t + W]
    gaps = [q - p for p, q in zip(ti, ti[1:])]
    gc = collections.Counter(round(g * 1000, 1) for g in gaps if g > 0.003)
    jc = collections.Counter((JHAND[k], JROLE[k]) for x, k, d in pm if t <= x < t + W)
    hs = []
    for h in ('오', '왼'):
        hs.append(h + ':' + ''.join(AB[r] for r in ORDER if jc.get((h, r), 0)))
    nk = len(jc)
    out.write('%6.1f 타일%3d 키%2d %-22s 간격 %s\n' % (t, len(ti), nk, ' '.join(hs), ' '.join('%s×%d' % (g, c) for g, c in gc.most_common(4))))
    t += W
