# 지퍼(Jipper) 키뷰어 데이터와 분석 스크립트

유튜브 영상의 키뷰어 16칸을 60Hz로 읽어 뽑은 누름 목록과, 그걸 맵 타일·매크로 계획(Sim 결과)과 맞춰 보는 스크립트.
분석 결과는 `docs/expert-video-analysis.md`. 지퍼는 왼손 주손이라 스크립트가 손을 좌우로 바꿔(지퍼 왼손 = 매크로 오른손) 센다.

## 데이터

| 파일 | 영상 | 맵 | 영상 시각 |
|---|---|---|---|
| `h2024_presses.txt` | [Hello (BPM) 2024 World First Clear](https://www.youtube.com/watch?v=H7SHcejTyYY) 1080p60 | HELLO_BPM_2024 `2024.adofai` | 맵 시각 + 48.302초 |
| `gears_presses.txt` | [GEARS OF FATE](https://www.youtube.com/watch?v=ZNKp4Ivqch4) | AWC2025 GEARS OF FATE | 맵 시각 + 1.468초 |
| `crown_presses.txt` | [QuomodocunquizE CROWN CHALLENGE World First Clear](https://www.youtube.com/watch?v=vq6QxGGrzKU) 720p60 | QuomodocunquizE `scam (16K LIMIT).adofai` | 맵 시각 + 2.278초 (맵 24초 전은 영상 앞부분이라 없음) |

한 줄 = `시작 프레임(60fps) 키 길이(프레임)`. 키 번호 0~15 = 윗줄 `Tab 1 2 E | P = BS \`, 아랫줄 `Caps LShift C Space | RAlt . (손날1) RCtrl`.
CROWN 영상은 키 글자가 달라도(윗줄 `Tab 1 2 E | Pg↓ 4 / 9`, 아랫줄 `⇧ H C ␣ | ↓ ↑ . 6`) 자리 = 역할은 같다. 키뷰어 칸은 x 1+53i, 윗줄 y 735~780, 아랫줄 787~833 (1080p 기준),
눌림 = 순백 픽셀(최솟값 > 200, 채도 < 20) 35% 이상이고 칸 채도 < 20. 백그라운드 탭에서는 seek가 느려 720p로 40초씩 나눠 읽었다.

## 읽는 법 (2024 영상)

- built-in 브라우저로 유튜브를 열고 1080p로 바꾼 뒤, `video.currentTime`을 1/60초씩 옮기며(seek) 키뷰어 칸(왼쪽 아래 x 2~404, 윗줄 y 744~791,
  아랫줄 797~842, 칸 폭 45 · 간격 50.2px)을 canvas로 읽었다. 창이 숨겨져 있으면 재생이 그려지지 않아 seek만 된다.
- 배경이 하얗게·연두로 번쩍이는 프레임이 많아 밝기로는 못 가른다. **눌린 칸 = 순백 픽셀(최솟값 > 215, 채도 < 14) 비율 40% 이상이고,
  칸 채도가 그 프레임에서 4번째로 높은 칸 채도의 0.65배 이하**로 갈랐다 (안 눌린 칸은 배경색에 물든다).
- 유튜브가 중간에 `video` 요소를 새로 바꿔 끼울 수 있어서, 매 프레임 `document.querySelector('video')`를 다시 찾아야 한다.
- 꺼낸 문자열(시작 프레임 차이 base36 + 키 글자 A~P + 길이 base36)을 체크섬과 함께 파일로 옮겼다.

## 스크립트 (python -I, 인자 = 작업 폴더, 오프셋)

`h24lib.py` 공용(키 역할·좌우 바꿈·정렬), `h24ana.py` 시각 맞추기 + 2초마다 키 수, `h24keys.py` 2초마다 키별 누름 수,
`h24win.py` 0.5초마다 키 집합, `h24seq.py` 프레임마다 누름 순서, `h24chunk.py` 타일마다 손·덩어리 크기, `h24lane.py` 레인·손 안 순서,
`h24reuse.py` 손가락별 재입력 간격, `h24cmp.py` 매크로 손과 비교, `h24phase.py` 폭타 손과 박 칸 짝·홀, `h24first.py` 폭타 첫 덩어리 손. `gears_*.py`는 GEARS 분석(3.0.5).
스크립트는 작업 폴더에 `h24/presses.txt`, `maps/h2024_tiles.csv`, `maps/h2024_sim<태그>.txt`가 있다고 본다.
