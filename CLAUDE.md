# TabeopMacro (타법 매크로) — Claude Code 작업 메모

얼불춤(A Dance of Fire and Ice) UMM 모드. 레벨 타일을 읽어 사람 타법(16키까지)으로 키 입력 계획을 세우고,
SendInput으로 진짜 키를 보낸다. 현재 버전은 `Info.json` 참고 (2.5.0).

사용자와는 한국어, 적당히 편한 반말로 이야기한다. 사용자는 직접 게임에서 돌려 보고 결과를 알려 준다.

## 사용자가 정한 타법 규칙 (바꾸지 말 것, 바꿀 땐 먼저 물어보기)

- 동시입력 시스템으로 칠 수 있는 BPM은 무한, **한 손은 1120 BPM까지** (손마다 따로 설정 가능).
- **동타 기본은 검지+중지.** 같은 손이 0.13초 안에 다시 동타를 칠 만큼 매우 빠를 때만 중지+약지 / 검지+엄지 짝을 번갈아.
- **4동타가 이어지면 "4 4"**: 오른손 4(검지·중지·약지·소지) → 왼손 4 번갈아. 0.4초 안에 이어지는 동타는 손을 번갈아.
- **24비트 → 6키**: 오른손 약지+중지 동타 → 오른손 검지+엄지 동타 → 왼손 중지+검지. 손속 초과면 12키(엄지 2키 + 네 손가락, 양손).
- **32비트 → 8키**(양손 중지+약지, 검지+엄지). 손속 초과면 16키(모든 손가락 + 손날 2키).
- **4·6·8키 구간은 손마다 누르는 시각은 달라도 떼는 시각은 같게** (키뷰어 레인 정렬). 다음 누름과 붙어 보이지 않게 남은 시간 40%는 비움.
- 키 설정: 윗줄 4+4(손가락), 아랫줄 4+4(왼손 손날 손날 엄지 엄지 | 오른손 엄지 엄지 손날 손날), 키마다 버튼으로 지정.
- 오른손·왼손 매커니즘(손마다 손속), 사람 손가락 모델(손가락마다 회복·누름 시간 배수).
- TUF에서 맵을 받을 땐 버전이 여러 개면 **좋아요가 가장 많은 것**.

## 구조

- `src/Core/` — 게임과 무관한 순수 계획 로직 (테스트·시뮬레이션이 이것만 컴파일)
  - `Model.cs` TileData/Note/Strike/Plan/FingerOptions(손속, 회복·누름 배수, 키 수별 최소 간격)
  - `KeyNames.cs` 키 이름↔VK, `Layout`(역할: 검지·중지·약지·소지·엄지1·2·손날1·2), `Layout.Parse`(빈 칸은 `-`)
  - `PressBuilder.cs` 타일 → 입력(미드스핀, 홀드는 다음 타일에서 뗌, 다중탭, 박자 위치)
  - `Fingering.cs` 동타 묶기, 구간·키 수(1·2·4·6·8·10), 롤 순환, 동타 모양
  - `Patterns.cs` 24·32·48·64비트 짝 타법 (사용자 규칙)
  - `Strikes.cs` 손 타격 스케줄(손속, 동시입력 오차 E), 키 배정
  - `Planner.cs` 전체 파이프라인 + 키 이벤트 + 레인 정렬(`SyncReleases`)
- `src/Game/` — 게임 연결 (리플렉션, Harmony 없음)
  - `GameBridge.cs` scrController/scrConductor/scrFloor 읽기, `Driver.cs` 매 프레임 상태·재생·오버레이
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

리눅스/맥 (mono): `LANG=C.UTF-8 ./build.sh` (스텁으로 빌드 + 테스트)

맵 시뮬레이션:
```
python tools\parse.py 레벨\main.adofai tools\tiles.csv
dotnet run --project tools\Sim.csproj -- tools\tiles.csv tools\events.csv 450 700
python tools\rain.py tools\events.csv tools\rain.png "63:65:제목"
```
parse.py가 아는 이벤트: Twirl, SetSpeed(angleOffset 0만), Pause, Hold, 미드스핀(999). MultiPlanet·FreeRoam은 아직 모름.

## 작업 습관

- 규칙을 고치면 `tests/Test.cs`에 그 규칙을 검사하는 케이스를 넣고 `ALL OK` 확인.
- 사용자가 맵을 주면 `tools/`로 그 구간을 직접 돌려 보고 키·손·오차를 확인한 뒤 고친다.
- 버전을 올리면 `Info.json`과 `README.md`의 "N에서 바뀐 점"을 같이 고친다.
- 판정 창: XPerfect ±16.67ms, 엄격 Perfect ±25ms, Perfect ±30°. 오차는 동시입력 오차 E(기본 15ms, 손 간격의 1/4 이상) 안.
- 실제 게임 동작(SkyHook 비동기 입력, 훅, SendInput)은 윈도우에서만 확인 가능 — 추측으로 단정하지 말고 사용자에게 확인 요청.
