# TabeopMacro (타법 매크로) — Claude Code 작업 메모

얼불춤(A Dance of Fire and Ice) UMM 모드. 레벨 타일을 읽어 사람 타법(16키까지)으로 키 입력 계획을 세우고,
SendInput으로 진짜 키를 보낸다. 현재 버전은 `Info.json` 참고 (3.0.8).

사용자와는 한국어, 적당히 편한 반말로 이야기한다. 사용자는 직접 게임에서 돌려 보고 결과를 알려 준다.
GitHub 저장소: `mj0284/Adofai-macro` (**공개**, main. 2026-12-08 사용자 요청으로 공개 — 커밋 작성자는 GitHub noreply 주소만, 파일에 PC 사용자 이름·개인 경로를 쓰지 말고 `%USERPROFILE%`로). 버전을 올리면 커밋·푸시하고 **GitHub 릴리스로도 올린다** (2026-12-08 사용자 "저장소에 릴리스로 올리는거 아니었나", 3.0.7부터).

## 사용자가 정한 타법 규칙 (바꾸지 말 것, 바꿀 땐 먼저 물어보기)

### 3.0 방향 (2026-11-26)
- **밖안만 만든다.** "밖안을 완벽하게 개발한 뒤에 나머지 타법을 만든다". 안밖·계단·역계단, 순환 입력 방식, 주손 선택은 지웠다 (주손 = 오른손).
- **설정은 켜기 단축키 · 키 배치 · 기반(2키기반/4키기반) · 화면 표시 · 단축키 막기만.** 세부 값은 `Settings.ToOptions()`에 고정.
  사용자 말: "매크로는 사람이 아닌 느낌이 나야하니까 세부 설정은 빼고 2키기반 4키기반 타법 이런 설정들만 남기자".
- **손속 양손 1200** (떨기 없음). 한 손가락 최소 간격 = 손 간격 × 2.43 = 122ms ("한 손당 움직일 수 있는 최대 속도 기반").
- **2키기반 / 4키기반은 타일 BPM으로** (`FingerOptions.FourKeyBpm`, `FourKeyGap`, `Fingering.FourKeySpots`):
  2키기반 설정 = 동작 사이가 1200을 넘으면 4키기반 ("2키기반일 때는 어떻게든 손속 끌어올려서 치다가 1200 넘으면 4키기반"),
  4키기반 설정 = 800 이상이면 4키기반. 1200·800은 **타일 BPM**(곡 입력 빠르기)이다 (사용자 확인).
  2키기반 구간은 같은 손가락을 회복의 절반까지 당겨 써서 검지로 친다. 질주·트릴·비트 짝도 4키기반 빠르기에서만.
- **손가락 우선순위: 검지 > 중지 > 약지 > 소지 > 엄지 > 손날** (사용자 확인). **아직 안 배운 모양과 n동타에만** 쓴다 (2026-11-29:
  "원래 있던 패턴 처리방식은 그대로 유지해, 우선순위는 아직 학습이 안된 패턴을 그렇게 처리하라는 거였어"). 한 손 동작에 n개면 앞에서 n개
  (`Layout.ByPriority`, `Fingering.OneHand`), 누르는 순서는 밖 → 안 (**동타만 안 → 밖**, 아래). 4키기반 머리+꼬리 (`Fingering.GroupShape/TailSize`):
  배운 모양 1+1 중→검, 2+1 약중→검, 3+1 소약중→검, 2+2 약중→검엄 / 안 배운 1+2 약→중검(우선순위), 혼자인 머리 홑음 검지.
- **검지로 정한 음은 검지로** (2026-11-29 "한번씩 검지대신 중지나 약지로 처리하는데 그거도 고치고"): `Strikes.Choose`는 회복의 절반도 안 지났을 때만
  다른 손가락으로 바꾸고, 반대 손으로 옮긴 음은 같은 역할로 매핑. 테스트 `ThreeZeroTests`가 "검지로 정했는데 다른 손가락"을 센다.
- **2키기반 동타** (2026-11-29, 사용자 확인): 이어지지 않아도 정박 오른손 · 엇박 왼손 (`Fingering.ChainHand(anyNeighbor)`), 검지+중지(+약지, +소지).
  같은 손이 손속을 넘겨 다시 동타를 칠 때만 중약 / 검엄 번갈아 (`StackedSlots`, 2키기반은 회복의 절반 기준).
- **엄지·손날은 독립적으로 못 쓴다**: 같은 손의 같은 동작(타격·롤·짝)에 손가락이 있어야 한다. 홑음에는 안 고르고(`State.Pick fingersOnly`),
  남으면 `Planner.FixLoneThumbs`가 손가락으로 바꾼다. `tools/Sim.cs`가 "혼자 눌린 엄지·손날" 수를 찍는다 (0이어야 함).
- **떼는 시각** (2026-11-29, 사용자 확인): 4·6·8키 구간·질주(4·5·6·8연타)·4키기반 질주+동타·짝은 원래처럼 **손마다 같은 시각**.
  **와이퍼는 4연타가 8키·16키로 늘어난 질주와 4음 트릴 8키·16키만** (`Note.Wiper`, "질주 8키 16키는 아주 좋아").
  와이퍼 = 밖→안으로 누른 키를 안쪽부터 (`Planner.Close`): 마지막 키 +누름 시간, 앞 키일수록 누른 간격 × 0.5만큼 늦게.
  새 손 동작(롤·짝 첫 음)이 시작되면 새 묶음 (`motionHead`), 와이퍼는 손가락이 바깥으로 돌아가도(`SweepRank`) 새 바퀴.
- **키 누름 시간(레인)은 지퍼 GEARS OF FATE 키뷰어 기준** (3.0.5, 2026-12-03 "레인이 너무 짧은 상황이라 레인 분석 요청한거고",
  "레인길이도 bpm이나 2키기반인지 4키기반인지 분석해서 조정"): 지퍼는 빨라져도 레인이 짧아지지 않아서 3.0.2의 "BPM에 비례해 짧게"(2026-11-30)는 뺐다.
  `TapSec` 90ms × 손가락 배수(검 0.92 · 중 1.11 · 약 1.48 · 소 1.85 · 엄지 0.56 · 엄지2 0.74 · 손날 1.67), 2키는 앞뒤 간격 150ms(400 BPM)보다
  빠르면 × 1.2, 4키기반(Tier ≥ 4) × 1.1 (`FingerOptions.HoldFor`, `Planner.HoldLengths`). 같은 키를 다시 누르기 전엔 간격의 1/4(최대 10ms) 먼저 뗀다.
- **2동타 레인은 안쪽이 길게** (2026-11-30 "2동타는 안이 굵고 밖이 짧은 레인"): 한 손 2동타 안쪽 키 × 1.35, 바깥 × 0.75 (같은 시각 묶음에 들면 묶음 시각).
  지퍼 GEARS는 바깥(중 133)이 안쪽(검 83)보다 길었지만 사용자가 "지금 그대로" (2026-12-04) → 지퍼처럼 바꾸지 말 것.
- **동타는 안 → 밖으로 누른다** (3.0.8, 2026-12-08 사용자 "2동타 처리할때 중->검이던 순서를 레인길이 유지하면서 검->중 순서로, 3,4동타도 검->중->약->소,
  레인길이 안이 길고 밖에 짧도록, 동타만"): 손가락은 그대로, 먼저 오는 음에 안쪽 키 (`Strikes.InnerFirstChord`). 3·4동타 레인은 가장 안쪽 = 그 키 × 1.35,
  바깥으로 갈수록 줄여 가장 바깥 = 안쪽의 2/3 (`Planner.HoldLengths`, 4동타 112 · 100 · 87 · 75ms). 동타+1키 롤·비트 짝·폭타·질주·트릴은 밖안 그대로.
- **박 위치로 손 (지퍼, 3.0.5)**: 박의 0.69~1.19(정박과 박 직전 16분)는 주손(오른손), 0.19~0.69(16분 뒷박·반박)는 부손 (`Fingering.BeatWindowHand`).
  4구간 흐름은 박에 맞춰 시작(`ZonePhase`), 롤 머리·쓸기·짧은 트릴의 손도 이걸로. 사용자 "2키나 4키기반일때 왼손 기반으로 하는거도 고치고".
- **지퍼 4키 타법 (3.0.5)**: 동타 = 롤 머리(바로 뒤 16분은 같은 손 꼬리, `ChordHead`), 16분으로 붙은 2동타 둘 = 한 손 약중 → 검엄(`TailSize`),
  32분 3~4음 = 한 손 밖안 쓸기 약중검 / 소약중검(`SweepRuns`, 동타+32분 홑음 2개 = 소약 → 중 → 검), 묶음 앞 16분 홑음은 반대 손(`NextGroupHand`),
  짧은 32분 4음 트릴은 한 손. 테스트 `JipperTests`. 분석은 `docs/expert-video-analysis.md` "지퍼 GEARS OF FATE".
- **16분 2동타 줄 = 한 손 2+2** (3.0.6, 2026-12-04 사용자 "지퍼처럼 2+2로", 지퍼 GEARS 76~77초): 4키기반 빠르기에서 16분으로 붙은 2동타 둘이
  박 안 같은 손 칸(0.75·1.0 오른손, 0.25·0.5 왼손)이면 한 손 약중 → 검엄 (`Fingering.WindowChordPair`, 짝 머리 손은 박 칸 손).
  짝 뒤 동타가 혼자 남고 바로 뒤에 동타가 이어지거나, 짝 바로 앞 동작이 이미 같은 손이면 예전처럼 동타마다 번갈아.
  2키기반 빠르기의 동타 줄은 그대로 정박 오른손 · 엇박 왼손. 테스트 "피포피포 16분 동타 연속"(예전 규칙: 동타마다 번갈아 → 2+2로 바꿈).
- **폭타 = 지퍼식 덩어리** (3.0.7, 2026-12-06 사용자 "지퍼처럼 바꿔", 지퍼 Hello (BPM) 2024 키뷰어): 음 간격 31ms 이하로 12음 넘게, 평균 25ms 이하인
  4키기반 구간(`Fingering.FindBarrages/AssignBarrage`, `FingerOptions.Barrage*`). 덩어리째 손을 번갈아(첫 덩어리는 늘 주손), 덩어리 음 수 n만큼 그 손 키
  (우선순위 앞 n개를 밖→안: 4 소약중검 · 5 +엄지 · 6 +엄지2 · 8 = 16키 쓸기). 덩어리 = 60ms에 가까운 1/2ⁿ박 칸 D: 2초 안 폭타 중 가장 빽빽한 칸 음 수가 K(4~8),
  2D 음이 K 이하면 2D, 넘으면 D. 같은 키는 115ms(`BarrageReuseSec`) 넘게 쉬고(지퍼: 모든 손가락 117~133ms), 칸 덩어리로 같은 손이 그 안에 돌아오면 K = 8.
  레인 50ms(`BarrageHoldSec`), 4음 이상 덩어리는 와이퍼. **폭타 구간에서는 질주 3연타 12키·각도 트릴 12·16키·비트 짝(32비트 8키·64비트 이상 16키)보다 폭타가 먼저**
  (그보다 느린 곳은 아래 규칙 그대로). 테스트 `BarrageTests`.
  3.0.8: 8동타 넘는 묶음·홀드에서만 폭타 구간을 끊고(예전엔 구간 전체를 버려 6·8키 돌리기로 가서 동타 뒤 중약소가 나옴),
  1~2음 덩어리는 가까운 이웃 덩어리에 붙인다(합쳐 8음까지, 예전엔 "폭타 2키"로 음마다 손을 번갈아 침). 분석·데이터: `docs/expert-video-analysis.md`, `tools/jipper/`.
- **2키기반 질주 = PP67 "Gears of Fate 풀 2키기반 클리어"** (3.0.8, 2026-12-08 사용자 "2키기반 질주는 [영상] 여기서 보면 돼", `FingerOptions.TwoKeyRuns`, 2키기반 설정만):
  질주·트릴은 3키·4키로 칠 수 있으면(회복의 절반 + 한 손 롤 끝 → 다음 머리 손속, `Fingering.TwoKeyLevel0`) 3키·4키, 그보다 빠르면 4키기반과 같은 6~16키.
  3음 = 주손 중 → 검 → 부손 검 ("3연타 2 1", 4키기반은 사용자 규칙 1 2 그대로), 4음 = 주손 중검 → 부손 중검. 2키기반 3·4키 트릴은 첫 음부터 묶고 머리는 주손
  (첫 음 손이 막 쳤으면 그 음만 반대 손 검지). 밖안 쓸기는 주손이 동타+홑음 하나(약중 → 검)나 홑음 둘(중 → 검)까지, 나머지는 부손 (오 약중 → 오 검 → 왼 검).
  PP67은 2키 홑음을 박과 상관없이 번갈아 치지만(93%) 매크로는 3.0.5 박 칸 손 그대로. 4음 PP67 왼 검 → 왼 중(한 방향)은 밖안 규칙이라 안 따름. 분석·데이터: `tools/pp67/`.
- **4키기반 설정은 질주가 이어지면 600 BPM까지 4키 유지** (2026-11-30 GEARS OF FATE 61~66초 723 BPM 질주): `FingerOptions.FourKeyKeepBpm`
  (Settings: 4키기반 600, 2키기반 0 = 유지 없음).
- **4키 사이에 낀 구간은 기반 설정대로** (2026-12-03 "2키기반 설정일때랑 4키기반일때랑 구분해서 하자 비슷한 구간들도 다 이런방식으로"):
  4키기반 설정은 앞뒤가 4키인 구간을 동작 간격이 모두 450 BPM(133ms)보다 빠르면 4키로 (`FingerOptions.FourKeyFillBpm`, `Fingering.FourKeySpots`),
  2키기반 설정은 2키 그대로. GEARS OF FATE 69~73초·179~183초(홑음 → 좁은 짝 482 BPM)가 이 경우. 테스트 `FillTests`.
- **16키 = 한 손이 8키를 다 쓸고 반대 손** (고수 영상): 소 → 손날2 → 약 → 손날1 → 중 → 엄지2 → 엄지 → 검 (`Fingering.Sweep8`).
  4연타 질주·4음 트릴 16키는 묶음 하나가 그 반쪽 (주손 바깥 반 → 주손 안쪽 반 → 부손 바깥 반 → 부손 안쪽 반), 64비트 16키 짝도 같은 순서.
- **지퍼(Jipper) = 고수 자료** (유튜브 @jipper1214, 왼손 주손 → 이 매크로는 오른손 주손이라 좌우를 바꿔서 본다). 사용자가 "지퍼 채널 영상들 보면서 타법 공부해"라고 함.
  Parallel Universe Shifter 영상도 지퍼. 분석은 `docs/expert-video-analysis.md`.
- 사용자는 16키 고수가 아니다. 사용자 영상은 대략적인 방향만, 고수 자료(영상·사진)가 오면 그걸 기준으로. 둘이 다르면 물어본다.
  분석 결과는 `docs/expert-video-analysis.md`, 인터넷 자료는 `docs/tabeop-research.md` (참고용, 규칙은 이 파일이 우선).

### 그 전부터 이어지는 규칙
- 동시입력 시스템으로 칠 수 있는 BPM은 무한.
- **"동시입력"(한 순간에 같이 누름)은 같이 눌러도 눈으로 구분이 안 되는 초고속 동타만** (2026-11-14, Phantigma 5·6·10동타처럼).
  앞 음과 `SimulGapSec`(5ms) 이하로 붙고 폭이 35ms 안인 동타만 같이 누르고, 나머지는 손 동작으로 묶여도 각자 타일 시각에 누른다
  (`Planner.BuildEvents`의 together). 짝도 손가락 모양만 짝, 누르는 시각은 각자. 판정 오차를 늘리는 쪽으로 바꾸지 말 것.
- **동타 기본은 검지+중지.** 같은 손이 손속을 넘겨 다시 2동타를 치면 중약 ↔ 검엄 번갈아 (3.0.1에서 원래대로). 2키기반은 회복의 절반 기준.
- **4동타가 이어지면 "4 4"**: 오른손 4(검지·중지·약지·소지) → 왼손 4 번갈아. 0.4초 안에 이어지는 동타는 손을 번갈아.
- **비트 짝 (사용자 규칙, 3.0.1에서 원래대로)**: 24비트 6키 = 오 약중 → 오 검엄 → 왼 중검, 32비트 8키 = 손마다 약중 → 검엄 (오른손 먼저),
  손속 초과면 12키(손마다 소약 / 중·엄지2 / 엄지·검) · 16키(8키 쓸기) — 12·16키 짝은 엄지 단독 금지 때문에 3.0 표 그대로.
  일직선이나 각도를 모르는 연타에만 (꺾인 각도는 트릴).
- **빠른 동타+1키** = 한 손이 약지+중지 동타 → 검지 1키를 밖안 롤 한 번으로, 다음 짝은 반대 손 (`오[BS =] 오[P] 왼[1 2] 왼[3]`).
  롤 안의 1키는 손속 제한 없이 제시간 (`Note.RollTail`, `Strike.RollTail`). 4키기반 빠르기일 때만.
- **빠르면 양손**: 한 손이 빠르게 몰아치지 말고 양손으로 (같은 손 연속은 롤만).
- 2키기반 = 동작마다 손 번갈아, 홑음 검지, 동타 중검. 4키기반 = `Fingering.Zone` 4구간 흐름 (16비트 한 박 `오 중→검, 왼 중→검`,
  24비트 동타 3구간, 32비트 동타 4구간). 3.0.5부터 박 위치에 맞춰 시작 (정박 오른손 머리, 반박 왼손 머리).
- **동타+1키 / 3동타+1키**: 2키기반 빠르기면 동타 한 손 · 1키 반대 손. 4키기반 빠르기면 한 손 롤(약중 → 검 / 소약중 → 검), 짝마다 손 번갈아.
- **좁은 짝 = 동타** (피포피포 230 BPM 1/12박 21.7ms 짝): 앞뒤 간격보다 훨씬 좁은 홑음 짝(25ms 이하, 앞뒤 간격의 1/4 이하)은
  타법상 동타 (`Fingering.Units/NarrowJoin`). 누르는 시각은 각자 타일 시각 그대로.
- **양손 동타: 정박 오른손, 엇박 왼손**: 동타가 이어지면 박 위치로 손을 정한다 (`Fingering.ChainHand`). 4키기반 16분 2동타 줄은 3.0.6부터 박 칸 짝 2+2 (위).
- **큰 동타(5~8) 연속** (Phantigma 6동타 71ms마다): 동타마다 손을 바꿔 한 손에 (2키기반 구간에서도).
- **일직선 질주** (같은 간격 3~8연타 묶음, `Fingering.FindBursts/BurstKeys`): 3연타 `1 2`(왼 검 → 오 중검) → `3 3` → 12키,
  4연타 4키 → 8키(묶음마다 손 바꿔 소약중검) → 16키(한 손 8키 쓸기), 5 = 오 약중검 → 왼 중검(사용자가 "지금 그대로"),
  6 = 오3 왼3, 7 = 오4 왼3, 8 = 오4 왼4. 손마다 차례로 오른손 먼저, 손 안은 밖→안.
- **각도 트릴** (`Fingering.FindTrills/AssignTrill`): 꺾인 각도(45°·90°·30° …)로 도는 빠른 홑음 연타. 질주 = 일직선(180°).
  박 나눔으로 3음/4음씩 묶어 질주 3연타·4연타 키로. 짝 타법은 안 씀.
- **3동타 여러 개**: 기본 3 3. 빠르면 24비트 9키 = 오 소약중 → 오 검+엄지2 → 왼 약중검, 그 밖 12키 = 오 소약중 → 오 검엄엄 → 왼 소약중 → 왼 검엄엄.
- **어려운데 위 규칙에 없는 패턴이 나오면 어떻게 칠지 사용자에게 물어본다.** 사용자가 "다른 질주도 궁금하면 물어봐"라고 했다.
- 사용자가 말하는 "타법 겹침" = 한 손가락이 손속에 안 맞게 연달아 누름, 2키로 될 곳을 4키로 무리하게, 중지 위주, 밖안인데 역계단처럼 섞임.
- 키 설정: 윗줄 4+4(손가락), 아랫줄 4+4(왼손 손날 손날 엄지 엄지 | 오른손 엄지 엄지 손날 손날), 키마다 버튼으로 지정.
- TUF에서 맵을 받을 땐 버전이 여러 개면 **좋아요가 가장 많은 것**.

## 구조

- `src/Core/` — 게임과 무관한 순수 계획 로직 (테스트·시뮬레이션이 이것만 컴파일)
  - `Model.cs` TileData/Note/Strike/Plan/FingerOptions(손속, `FourKeyBpm`, 회복·누름 배수). `RollStyle`은 `OutIn` 하나
  - `KeyNames.cs` 키 이름↔VK, `Layout`(역할: 검지·중지·약지·소지·엄지1·2·손날1·2 = 우선순위 순), `Layout.Parse`(빈 칸은 `-`)
  - `PressBuilder.cs` 타일 → 입력(미드스핀, 홀드는 다음 타일에서 뗌, 다중탭, 박자 위치, 공이 도는 각도 `Note.Angle`)
  - `Fingering.cs` 동타 묶기, 2키기반 / 4키기반 구간(`FourKeySpots`, 타일 BPM 기준) / 4구간 흐름(`Zone`, `TailSize`, `GroupShape`, `PosShape`),
    일직선 질주(`FindBursts`) / 각도 트릴(`FindTrills`), 16키 쓸기(`Sweep8`), 사람 손 밖 빠르기(`FastZone`, 한 손 롤로),
    폭타(`FindBarrages`/`AssignBarrage`, 3.0.7: 덩어리째 손 번갈아, 질주·트릴·비트 짝보다 먼저)
  - `Patterns.cs` 24·32·48·64비트 짝 타법
  - `Strikes.cs` 손 타격 스케줄(손속, 동시입력 오차 E), 키 배정
  - `Planner.cs` 전체 파이프라인 + 엄지·손날 단독 고치기(`FixLoneThumbs`) + 키 이벤트 + 와이퍼 떼기(`SyncReleases`)
  - `Playback.cs` 재생 시작 노트 (3.0.3): 게임의 지금 타일(행성 타일) 다음 노트부터. `Plan.TileTimes`로 그 타일이 지금 시각과 맞는지 본다
- `src/Game/` — 게임 연결 (리플렉션, Harmony 없음)
  - `GameBridge.cs`(`CurrentFloor` = currFloor.seqID, `CheckpointNum` = GCS.checkpointNum),
    `Driver.cs`(매 프레임 상태·재생·오버레이, 시작 전 계획 `EnsurePlan`, 시계 고정 `UpdateClock`, 재생 시작·끝 로그)
  - `GcControl.cs` 매크로가 치는 동안 유니티 GC 끄기 (3.0.3, 리플렉션, 힙 1GB 안전장치)
  - `LimiterWatch.cs` + `Core/LimiterFile.cs` KeyboardChatterBlocker 키 제한·채터 경고 (그 모드가 없으면 조용함)
  - `InputSender.cs` 입력 스레드 + SendInput (시작 노트 `MinNote`, 카운트다운 동안 누름 막기 `Gate`, 멈춤·늦음 기록 `PlayReport`,
    시작할 때 눌린 채 남은 키 떼기), `KeyHook.cs` 저수준 키보드 훅 (단축키 막기, 재생 중 손 키 막기, 재생마다 다시 달기)
- `src/Main.cs` UMM 설정 창, `src/Settings.cs` Settings.txt (Version 5: 키 배치 · `Base` · 표시 · 단축키 막기만)
- `tests/Test.cs` 불변식 검사 (마지막 줄 `ALL OK`). 3.0·3.0.1 규칙은 `ThreeZeroTests`. 예전 4키 모양 테스트는 `FourKeyBpm = 800`(4키기반 설정)으로 본다
- `tools/` 맵 시뮬레이션: `Parse.cs`/`parse.py`(.adofai → 타일 시각), `Sim.cs`(계획 돌려 보기), `rain.py`(키뷰어 레인 PNG),
  `tufreplay.py`(TUFReplay 기록 ↔ 계획: 빠진·늦은 누름, 손 키, 죽기 직전 타임라인),
  `jipper/`(지퍼 키뷰어 누름 데이터 GEARS·Hello (BPM) 2024와 분석 스크립트, 읽는 법은 그 README), `pp67/`(PP67 GEARS 2키기반 키뷰어 데이터)
- `docs/` 자료 조사 · 고수 영상 분석
- `stubs/` 게임 없이 컴파일하기 위한 UnityEngine/UMM 스텁 (리눅스 build.sh 전용)

## 빌드·테스트

윈도우 (이 PC는 .NET SDK 없음): `powershell -ExecutionPolicy Bypass -File build.ps1` → `build\`에 TabeopMacro.dll·Test.exe·Sim.exe·Parse.exe,
테스트를 돌려 `build\test.txt` 마지막 줄 `ALL OK` 확인. `-Install`이면 모드 폴더 DLL도 바꾼다(이전은 `.bak`).
내장 csc(C# 5)라서 소스에 C# 6 이상 문법(튜플, `$""`, `?.`, `out var`)을 쓰지 않는다. 스크립트 파일은 BOM 있는 UTF-8이어야 PowerShell 5.1이 한글을 읽는다.
테스트·Sim은 `Console.OutputEncoding = UTF8`을 바꾸므로 `cmd /c "exe > 파일"`로 실행하고 다음 명령에서 파일을 읽는다.
Bash 도구로 Python을 돌릴 때 소스 안 `\\`가 `\` 하나로 줄어드니, C# 문자열의 백슬래시는 `chr(92)`로 넣는다.

리눅스/맥 (mono): `LANG=C.UTF-8 ./build.sh` (스텁으로 빌드 + 테스트)

맵 시뮬레이션 (윈도우):
```
build\Parse.exe 레벨\main.adofai tiles.csv
set SETTINGS=Settings.txt 경로 & build\Sim.exe tiles.csv events.csv 450 700     (BASE=4 / BASE=2 로 기반 바꿔 보기)
```
Parse가 아는 이벤트: Twirl, SetSpeed(angleOffset 0만), Pause, Hold, 미드스핀(999). pathData 형식(옛 맵), MultiPlanet·FreeRoam은 아직 모름.
Sim 출력 줄: 타일 · 시각 · 간격 · 박 · 키 수 · 손 · 키 · 오차 · 뗌(누른 뒤 ms) · 타법 이름.
events.csv: 머리줄 `이름|…;손|…;VK|…`, 줄마다 시각·슬롯·누름·노트·키 수·정렬·타일 (3.0.3부터 VK·타일 칸).

## 사용자 환경 (2026-11-26 확인)

- 맵: `%USERPROFILE%\OneDrive\Desktop\ADOFAI\1ADOFAI CUSTOM\`, `%USERPROFILE%\OneDrive\문서\[ADOFAI CUSTOM]\[ADOFAI CUSTOM]\`, `Downloads`.
  Parallel Universe Shifter(`Parallel_Universe_Shifter\ForPlayer.adofai`)는 고수 영상과 같은 맵 (영상 시각 + 272.5초 = 맵 시각).
- 사용자 설정 (2026-11-29): 기반 4키기반(`Base=1`), 켜기 단축키 ScrollLock.
- 실제 배치: 윗줄 `Tab 1 2 3 | P = Backspace \`, 아랫줄 `LCtrl CapsLock C Space | Hangul . Hanja RShift`.
- KeyboardChatterBlocker는 2026-11-26 기준 Mods에 없다 (키 제한 경고·채터 맞춤은 그 모드가 있을 때만). LineKeyViewer 모드(키뷰어)가 있다.
- 게임은 꺼질 때 `Settings.txt`를 메모리 값으로 다시 쓴다. 게임이 켜져 있을 때 파일을 고치면 덮어써진다.
  기본값을 바꿀 땐 `Settings.CurrentVersion`을 올리고 `Load`에서 옮긴다 (5 = 3.0, 2.x 세부 값은 버림. 백업 `Settings.txt.bak-2.9`).
- **"N타일에서 죽는다"는 신고는 먼저 키 제한부터 의심한다.** 게임 로그 `[TabeopMacro] 계획 생성:` 줄
  (`%USERPROFILE%\AppData\LocalLow\7th Beat Games\A Dance of Fire and Ice\Player.log`)과 `Sim.exe`(`SETTINGS`, `LIMITER`)로 확인.
- Ctrl·Shift가 배치에 있으면 `KeyHook`이 레벨 안에서 그 키를 윈도우에 넘기지 않는다(게임 훅에는 먼저 넘김). 게임이 실제로 받는지는 아직 사용자 확인 전.
- **죽은 판 분석 (3.0.3)**: TUFReplay 모드가 판마다 입력(사람/매크로 구분)·판정을 `Mods\TUFReplay\Data\tufreplay.sqlite`에 남긴다.
  `python -I tools/tufreplay.py runs` → `check <판 id> <events.csv> [ms]` (events.csv는 그 판 버전·설정으로 돌린 Sim 결과).
  Player.log의 `[TabeopMacro] 재생 시작:`(상태·시작 타일)·`재생 끝:`(늦은 누름, 입력 스레드 멈춤·그 사이 GC, 막은 손 키, GC 끈 동안 힙)도 본다.
  판정 코드: 0 너무 빠름, 4 XP, 5 Perfect+, 6 LatePerfect, 7 Late, 8 너무 늦음. nativeflags 0x10 주입, 0x20 Alt 눌림.
- 3.0.2까지 죽은 원인 (Phantigma 11-30, 3.0.1): ① 체크포인트 시작(게임 상태 `Checkpoint`)에 늦게 붙어 첫 타일을 건너뛰어 한 타일씩 밀림
  ② 게임 프로세스 멈춤(GC로 보임) 70~130ms 동안 입력 스레드도 멈춤 ③ 사용자가 직접 Alt+Tab·한영+Space를 누름.
  게임 상태: None·Start·Countdown·Checkpoint·PlayerControl·Fail·Fail2·Won. 유니티 6000.3.25f1, 증분 GC(`gc-max-time-slice=3`), PC 메모리 32GB.
  GC를 꺼도 멈춤이 남으면(`재생 끝:`의 멈춤이 GC 0번) 입력 스레드·훅을 게임 밖 프로세스로 옮기는 게 다음 단계.

## 작업 습관

- 규칙을 고치면 `tests/Test.cs`에 그 규칙을 검사하는 케이스를 넣고 `ALL OK` 확인.
- 사용자가 맵을 주면 `Parse.exe`·`Sim.exe`로 그 구간을 직접 돌려 보고 키·손·오차·뗌을 확인한 뒤 고친다.
- 영상(키뷰어)을 보려면 ffmpeg이 없으니 built-in 브라우저로: 로컬 파일은 PowerShell HttpListener로 localhost에 띄우고,
  유튜브는 그대로 열어서 `video`를 canvas에 그려 키 칸 밝기를 프레임마다 읽는다 (`docs/expert-video-analysis.md`의 방법).
- 버전을 올리면 `Info.json`과 `README.md`의 "N에서 바뀐 점"을 같이 고치고 GitHub에 올린다. 푸시한 뒤 릴리스: 태그 `vX.Y.Z`, 제목 `TabeopMacro X.Y.Z`,
  첨부 `TabeopMacro-X.Y.Z.zip` = `TabeopMacro/` 폴더 안 `Info.json`·`TabeopMacro.dll`(build)·`README.md` (Settings.txt 빼고, zip 경로는 `/` — PowerShell 5.1 Compress-Archive는 `\`라 파이썬 zipfile로),
  노트 = README의 "X.Y.Z에서 바뀐 점" + 설치 방법. `gh release create vX.Y.Z zip --target main --notes-file …` (`--target`에 짧은 SHA는 안 됨).
- 판정 창: XPerfect ±16.67ms, 엄격 Perfect ±25ms, Perfect ±30°. 오차는 동시입력 오차 E(기본 15ms, 손 간격의 1/4 이상) 안.
- 실제 게임 동작(SkyHook 비동기 입력, 훅, SendInput)은 윈도우에서만 확인 가능 — 추측으로 단정하지 말고 사용자에게 확인 요청.
