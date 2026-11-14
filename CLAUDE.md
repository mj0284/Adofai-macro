# TabeopMacro (타법 매크로) — Claude Code 작업 메모

얼불춤(A Dance of Fire and Ice) UMM 모드. 레벨 타일을 읽어 사람 타법(16키까지)으로 키 입력 계획을 세우고,
SendInput으로 진짜 키를 보낸다. 현재 버전은 `Info.json` 참고 (2.9.2).

사용자와는 한국어, 적당히 편한 반말로 이야기한다. 사용자는 직접 게임에서 돌려 보고 결과를 알려 준다.

## 사용자가 정한 타법 규칙 (바꾸지 말 것, 바꿀 땐 먼저 물어보기)

- 동시입력 시스템으로 칠 수 있는 BPM은 무한, **한 손은 1120 BPM까지** (손마다 따로 설정 가능).
- **"동시입력"(한 순간에 같이 누름)은 같이 눌러도 눈으로 구분이 안 되는 초고속 동타만** (2026-11-14, Phantigma 5·6·10동타처럼).
  앞 음과 `SimulGapSec`(5ms) 이하로 붙고 폭이 35ms 안인 동타만 같이 누르고, 나머지는 손 동작으로 묶여도 각자 타일 시각에 누른다
  (`Planner.BuildEvents`의 together). 24·32비트 짝도 손가락 모양만 짝, 누르는 시각은 각자. 판정 오차를 늘리는 쪽으로 바꾸지 말 것.
- **동타 기본은 검지+중지.** 같은 손이 0.13초 안에 다시 동타를 칠 만큼 매우 빠를 때만 중지+약지 / 검지+엄지 짝을 번갈아.
- **4동타가 이어지면 "4 4"**: 오른손 4(검지·중지·약지·소지) → 왼손 4 번갈아. 0.4초 안에 이어지는 동타는 손을 번갈아.
- **24비트 → 6키**: 오른손 약지+중지 동타 → 오른손 검지+엄지 동타 → 왼손 중지+검지. 손속 초과면 12키(엄지 2키 + 네 손가락, 양손).
- **32비트 → 8키**(양손 중지+약지, 검지+엄지). 손속 초과면 16키(모든 손가락 + 손날 2키).
- **밖안 타법을 주로 쓴다** (2026-11-14). 롤 방식 기본 = 밖안. 밖안의 32비트는 손마다 **약지+중지 → 검지+엄지** (`Patterns.EightOutIn`).
- **빠른 동타+1키** = 한 손이 약지+중지 동타 → 검지 1키를 밖안 롤 한 번으로, 다음 짝은 반대 손 (`오[BS =] 오[P] 왼[1 2] 왼[3]`).
  사용자가 "동타 손 / 1키 손 따로"(오[BS =] 왼[3] 오[BS =] 왼[3])가 아니라 이 방식을 골랐다. 롤 안의 1키는 손속 제한 없이 제시간 (`Note.RollTail`, `Strike.RollTail`).
- **빠르면 양손**: 한 손이 빠르게 몰아치지 말고 양손으로 (같은 손 연속은 두 손가락 롤만).
- **2키기반이 기본, 어려운 곳만 4키기반** (2026-11-14). 주손가락은 검지. 2키기반 = 동작마다 손 번갈아, 홑음 검지, 동타 검지+중지.
  "어려운 곳" = 2키기반으로 치면 같은 손가락이 회복 전에 다시 눌려야 하는 곳 (`Fingering.FourKeySpots`).
  사용자가 알려 준 타법은 대부분 4키기반이다: 16비트 = 한 박 4구간 `오 중→검, 왼 중→검`(손마다 2개씩 롤),
  24비트 = 동타 3구간, 32비트 = 동타 4구간. 4키기반은 `Fingering.Zone` 4구간 흐름 하나로 처리한다
  (머리 자리 홑음 중지·2동타 약중·3동타 소약중 / 꼬리 자리 홑음 검지·2동타 검엄).
- **동타+1키 / 3동타+1키**: 2키기반으로 칠 수 있는 빠르기면 동타 한 손 · 1키 반대 손. 4키기반 빠르기면 한 손 롤(약중 → 검 / 소약중 → 검), 짝마다 손 번갈아.
- **좁은 짝 = 동타** (2026-11-14, 피포피포 230 BPM 1/12박 21.7ms 짝): 앞뒤 간격보다 훨씬 좁은 홑음 짝(25ms 이하, 앞뒤 간격의 1/4 이하)은
  `ChordMs`보다 벌어져도 타법상 동타 (`Fingering.Units/NarrowJoin`, `FingerOptions.NarrowChordSec`). 누르는 시각은 각자 타일 시각 그대로.
  그래서 느린 동타+1키(8분마다 짝·홑음)는 2키기반 = 짝 한 손 검지+중지, 홑음 반대 손 검지. 이미 동타인 덩어리에 1키를 붙이지는 않는다
  (10.9ms 동타 + 16분 1키 같은 빠른 동타+1키는 그대로 롤).
- **양손 동타: 정박 오른손, 엇박 왼손** (2026-11-14): 동타가 이어지면(바로 앞·뒤 동작도 0.4초 안의 동타) 박 위치로 손을 정한다
  (`Fingering.ChainHand`, 2키기반·4키기반 모두). 박 칸 = 이웃 동타와의 박 간격(8분 = 반 박, 16분 = 1/4박), 칸의 짝수 자리(박의 앞자리) = 오른손.
  정한 손이 손가락 회복 안에 막 움직였고 반대 손이 더 쉬었으면 반대 손. 4분 이상·셋잇단·박 모름·5동타 이상은 예전처럼 번갈아.
- **큰 동타(5~6) 연속** (Phantigma 37~41초 6동타 71ms마다): 동타마다 손을 바꿔 한 손에 (네 손가락 + 엄지).
- **일직선 질주** (2026-11-14, 같은 간격 3~8연타 묶음, 타법·순환 방식 모두, `Fingering.FindBursts/BurstKeys`):
  3연타 느리면 `1 2` = 왼손(부손) 검지 1 → 오른손(주손) 중·검 2 (사용자 확인, `왼[3] 오[= P]`), 빠르면 `3 3`(묶음마다 손 바꿔 약중검), 매우 빠르면 12키.
  4연타 4키(오 중검 왼 중검) → 8키(묶음마다 손 바꿔 소약중검) → 16키. 5 = 오 약중검 → 왼 중검("4키 + 오른손 약지 끌어치기",
  5연타가 이어지면 오3 왼2 반복. 2026-11-14 피포피포 4.30초로 다시 물어봤을 때 사용자가 "지금 그대로"를 골랐다),
  6 = 오3 왼3, 7 = 오4 왼3, 8 = 오4 왼4 (6~8은 같은 날 사용자가 "지금대로 둬"). 손마다 차례로 오른손 먼저,
  손 안은 밖안이면 밖→안 (안밖이면 안→밖). 키뷰어 레인이 밖→안으로 짧아지게. 빠름 판단은 손가락 회복.
- **3동타 여러 개**: 기본 3 3(손 번갈아). 빠르면 24비트 9키 = 오 소약중 → 오 검+엄지2 → 왼 약중검, 32비트(그 밖) 12키 = 오 소약중 → 오 검엄엄 → 왼 소약중 → 왼 검엄엄.
- 사용자는 타법 방식과 순환 방식을 번갈아 쓴다 (게임에서 직접 바꿈). 순환 방식도 질주·손 순서 규칙을 따른다.
- **2키기반으로 어려운데 위 4키기반 규칙에 없는 패턴이 나오면 어떻게 칠지 사용자에게 물어본다.** 사용자도 "다른 질주도 궁금하면 물어봐"라고 했다.
- 사용자가 말하는 "타법 겹침" = 한 손가락이 손속에 안 맞게 연달아 누름, 2키로 될 곳을 4키로 무리하게, 중지 위주, 밖안인데 역계단처럼 섞임.
- **4·6·8키 구간은 손마다 누르는 시각은 달라도 떼는 시각은 같게** (키뷰어 레인 정렬). 다음 누름과 붙어 보이지 않게 남은 시간 40%는 비움.
- 키 설정: 윗줄 4+4(손가락), 아랫줄 4+4(왼손 손날 손날 엄지 엄지 | 오른손 엄지 엄지 손날 손날), 키마다 버튼으로 지정.
- 오른손·왼손 매커니즘(손마다 손속), 사람 손가락 모델(손가락마다 회복·누름 시간 배수).
- **한 손가락 최소 간격은 손속에 비례** (2026-11-14): 그 손 간격(60/손속) × `FingerRatio` (`FingerOptions.FingerSecOf(h)`,
  `RecoveryOf(role, hand)`). 손을 모르는 판정은 느린 손 기준 `FingerSec`. 설정은 `FingerRatio`(기본 2.43), 예전 `FingerMs`는 불러올 때 배수로 옮김.
- TUF에서 맵을 받을 땐 버전이 여러 개면 **좋아요가 가장 많은 것**.

## 구조

- `src/Core/` — 게임과 무관한 순수 계획 로직 (테스트·시뮬레이션이 이것만 컴파일)
  - `Model.cs` TileData/Note/Strike/Plan/FingerOptions(손속, 회복·누름 배수, 키 수별 최소 간격)
  - `KeyNames.cs` 키 이름↔VK, `Layout`(역할: 검지·중지·약지·소지·엄지1·2·손날1·2), `Layout.Parse`(빈 칸은 `-`)
  - `PressBuilder.cs` 타일 → 입력(미드스핀, 홀드는 다음 타일에서 뗌, 다중탭, 박자 위치)
  - `Fingering.cs` 동타 묶기, 2키기반(손 번갈아 검지) / 어려운 곳 찾기(`FourKeySpots`) / 4키기반 4구간 흐름(`Zone`, `PosShape`),
    손가락 회복(`State.Rested`, 회복의 절반 안에는 같은 키 안 누름), 사람 손 밖 빠르기(`FastZone`)
  - `Patterns.cs` 24·32·48·64비트 짝 타법 (사용자 규칙)
  - `Strikes.cs` 손 타격 스케줄(손속, 동시입력 오차 E), 키 배정
  - `Planner.cs` 전체 파이프라인 + 키 이벤트 + 레인 정렬(`SyncReleases`)
  - `Cycle.cs` 순환 입력 방식(`InputMode.Cycle`, 2.6): 타일마다 키 하나를 타일 시각 그대로, 빠르기에 따라 2·4·8·16키(셋잇단은 3·6·12키),
    손마다 차례로 주손 먼저(2.9). 질주 묶음은 `Fingering.CycleBursts`. 사용자의 파이썬 매크로에서 가져온 방식이고 타법 규칙과는 따로 고르는 설정이다
- `src/Game/` — 게임 연결 (리플렉션, Harmony 없음)
  - `GameBridge.cs` scrController/scrConductor/scrFloor 읽기, `Driver.cs` 매 프레임 상태·재생·오버레이.
    켜진 채 레벨에 들어가면 시작 전에 계획을 미리 만들고(`EnsurePlan`), 재생 중 시계는 처음 20프레임 중앙값으로 고정(`UpdateClock`)
  - `LimiterWatch.cs` + `Core/LimiterFile.cs` 다른 모드(KeyboardChatterBlocker)의 키 제한·채터 임계값을 읽어 경고, 재입력 간격(`FingerOptions.RepressSec`) 맞춤
  - `InputSender.cs` 입력 스레드 + SendInput, `KeyHook.cs` 저수준 키보드 훅(Alt·Win 단축키 막기, 키 지정 버튼 입력 잡기)
- `src/Main.cs` UMM 설정 창, `src/Settings.cs` Settings.txt 저장/불러오기
- `tests/Test.cs` 불변식 검사 (마지막 줄 `ALL OK`가 나와야 함)
- `tools/` 맵 시뮬레이션: `parse.py`(.adofai → 타일 시각), `Sim.cs`(계획 돌려 보기), `rain.py`(키뷰어 레인 PNG)
- `stubs/` 게임 없이 컴파일하기 위한 UnityEngine/UMM 스텁 (리눅스 build.sh 전용)

## 빌드·테스트

윈도우 (게임 설치된 PC, .NET SDK 필요):
```
dotnet build -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\A Dance of Fire and Ice"
dotnet run --project tests\Tests.csproj
```
결과 DLL은 `bin\Release\TabeopMacro.dll` → 게임 폴더 `Mods\TabeopMacro\`에 `Info.json`과 함께 넣는다.

.NET SDK가 없는 윈도우 PC: 내장 컴파일러 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`(C# 5)로 빌드된다.
모드는 `/noconfig /nostdlib+ /target:library`에 게임 `Managed`의 mscorlib·System·System.Core·netstandard·UnityEngine*·UnityModManager를 `/r:`로,
테스트·`tools/Sim.cs`·`tools/Parse.cs`는 `/target:exe`로 `src\Core\*.cs`와 함께 컴파일한다. 그래서 소스에는 C# 6 이상 문법(튜플, `$""`, `?.`, `out var`)을 쓰지 않는다.
파이썬이 없으면 `parse.py` 대신 `tools/Parse.cs`를 쓴다 (출력 형식 같음 + 자동 타일 칸 + 레벨 기본 BPM 칸).
테스트·Sim은 `Console.OutputEncoding = UTF8`을 바꾸므로 PowerShell에서 같은 명령 안에서 바로 실행하면 그 뒤 출력이 사라진다.
`cmd /c "exe > 파일"`로 따로 실행하고 다음 명령에서 파일을 읽는다.

리눅스/맥 (mono): `LANG=C.UTF-8 ./build.sh` (스텁으로 빌드 + 테스트)

맵 시뮬레이션:
```
python tools\parse.py 레벨\main.adofai tools\tiles.csv
dotnet run --project tools\Sim.csproj -- tools\tiles.csv tools\events.csv 450 700
python tools\rain.py tools\events.csv tools\rain.png "63:65:제목"
```
parse.py가 아는 이벤트: Twirl, SetSpeed(angleOffset 0만), Pause, Hold, 미드스핀(999). MultiPlanet·FreeRoam은 아직 모름.

## 사용자 환경 (2026-11-13 확인)

- 사용자는 **타법 방식**(`InputMode=0`)을 쓴다. 순환 방식은 설정으로만 남겨 둔다.
- 사용자 설정 (2026-11-14, 피포피포 신고 때 PC 세션 확인): 손속 양손 1000, 손가락 140ms → 배수 약 2.33, 롤 밖안, `ChordMs` 12.
  (그 전엔 1140·129ms, 더 전 700은 `Settings.txt.bak-700`). 손속이 낮으면 동시입력 오차가
  손 간격의 1/4로 올라가 XPerfect 밖 입력이 생긴다 (700이면 21.4ms). "XP가 안 뜬다"는 신고면 먼저 손속부터 본다 (930 이상이면 E ≤ 16.7ms).
- 게임은 꺼질 때 `Settings.txt`를 메모리 값으로 다시 쓴다. 게임이 켜져 있을 때 파일을 고치면 덮어써지므로, 기본값을 바꿀 땐 `Settings.CurrentVersion`을 올리고 `Load`에서 옮긴다 (예: 4 = 밖안).
- `Mods\KeyboardChatterBlocker.v0.1.2\Setting.json`: 키 제한 켜짐, 채터 임계값 10ms. 허용 키(비동기, VK)는
  `Tab 1 2 3 P = Backspace \ Space C . CapsLock LCtrl RShift 한영(21) 한자(25)` + F8·F1. 이 16키가 사용자의 실제 배치다
  (지퍼 리소스팩 `key16`: 9~12번 엄지 `Space C 한영 .`, 13~16번 손날 `CapsLock LCtrl 한자 RShift`).
  매크로 배치는 윗줄 `Tab 1 2 3 | P = Backspace \`, 아랫줄 `LCtrl CapsLock C Space | Hangul . Hanja RShift`.
- **"N타일에서 죽는다"는 신고는 먼저 키 제한부터 의심한다.** 허용 목록에 없는 키를 누르면 입력이 하나 빠져서 그 타일에서 죽는다.
  확인 순서: 게임 로그의 `[TabeopMacro] 계획 생성:` 줄로 그때 쓴 방식·설정을 보고
  (`%USERPROFILE%\AppData\LocalLow\7th Beat Games\A Dance of Fire and Ice\Player.log`, 이전 실행은 `Player-prev.log`),
  `tools/Sim.cs`를 `SETTINGS=Settings.txt 경로`, `LIMITER=Setting.json 경로`로 돌려 "무시될 입력"의 첫 타일이 신고한 타일과 맞는지 본다.
- Ctrl·Shift가 배치에 있으면 `KeyHook`이 레벨 안에서 그 키를 윈도우에 넘기지 않는다(게임 훅에는 먼저 넘김). 게임이 실제로 받는지는 아직 사용자 확인 전.

## 작업 습관

- 규칙을 고치면 `tests/Test.cs`에 그 규칙을 검사하는 케이스를 넣고 `ALL OK` 확인.
- 사용자가 맵을 주면 `tools/`로 그 구간을 직접 돌려 보고 키·손·오차를 확인한 뒤 고친다.
- 버전을 올리면 `Info.json`과 `README.md`의 "N에서 바뀐 점"을 같이 고친다.
- 판정 창: XPerfect ±16.67ms, 엄격 Perfect ±25ms, Perfect ±30°. 오차는 동시입력 오차 E(기본 15ms, 손 간격의 1/4 이상) 안.
- 실제 게임 동작(SkyHook 비동기 입력, 훅, SendInput)은 윈도우에서만 확인 가능 — 추측으로 단정하지 말고 사용자에게 확인 요청.
