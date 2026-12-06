# 2초마다 키별(좌우 바꾼 역할) 누름 수: 지퍼 vs 매크로
import sys, os, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from h24lib import *
S = sys.argv[1]; off = float(sys.argv[2])
ev_path = sys.argv[5] if len(sys.argv) > 5 else S + '/maps/h2024_events_v306.csv'
ps = load_presses(S + '/h24/presses.txt'); tiles = load_tiles(S + '/maps/h2024_tiles.csv')
pm = [(f / 60.0 - off, k, d / 60.0) for f, k, d in ps]
head = open(ev_path, encoding='utf-8-sig').readline().strip()
mnames = head.split(';')[0].split('|'); mhand = head.split(';')[1].split('|')
BSL = chr(92)
# 매크로 슬롯 → 역할 (배치: 윗줄 Tab 1 2 3 | P = BS \, 아랫줄 LCtl Caps C Spc | 한영 . 한자 RSft)
MROLE = {'Tab': '소', '1': '약', '2': '중', '3': '검', 'P': '검', '=': '중', 'BS': '약', BSL: '소',
         'Caps': '손날1', 'LCtl': '손날2', 'C': '엄지2', 'Spc': '엄지', '한영': '엄지', '.': '엄지2', '한자': '손날1', 'RSft': '손날2'}
ev = []
for l in open(ev_path, encoding='utf-8-sig').read().splitlines()[1:]:
    c = l.split(',')
    if len(c) >= 3 and c[2] == '1': ev.append((float(c[0]), int(c[1])))
ORDER = ['소', '손날2', '약', '손날1', '중', '엄지2', '엄지', '검']
def fmt(cnt):
    parts = []
    for h in ('오', '왼'):
        parts.append(h + ' ' + ' '.join('%s%d' % (r, cnt.get((h, r), 0)) for r in ORDER if cnt.get((h, r), 0)))
    return ' | '.join(parts)
out = open(S + '/h24/keys.txt', 'w', encoding='utf-8')
a = float(sys.argv[3]) if len(sys.argv) > 3 else 14; b = float(sys.argv[4]) if len(sys.argv) > 4 else 168
t = a
while t < b:
    jc = collections.Counter((JHAND[k], JROLE[k]) for x, k, d in pm if t <= x < t + 2)
    mc = collections.Counter(('오' if mhand[s] == '1' else '왼', MROLE.get(mnames[s], mnames[s])) for x, s in ev if t <= x < t + 2)
    ti = [x for x in tiles if t <= x < t + 2]
    gaps = sorted(q - p for p, q in zip(ti, ti[1:]) if q - p > 0.003); med = gaps[len(gaps) // 2] * 1000 if gaps else 0
    out.write('%5.0f %5.1fms 지퍼: %s\n%13s매크로: %s\n' % (t, med, fmt(jc), '', fmt(mc)))
    t += 2
