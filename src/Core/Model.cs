using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    // 게임의 scrFloor에서 값만 복사해 온 것. 메인 스레드 밖에서도 안전하게 쓸 수 있다.
    public struct TileData
    {
        public double EntryTime;   // 곡 시간(초). 실제 시간은 EntryTime / pitch
        public bool MidSpin;
        public int HoldLength;     // -1이면 홀드 아님
        public int TapsNeeded;     // 다중탭 횟수 (없으면 1)
        public bool Auto;          // 자동 타일
        public double Bpm;         // 이 타일에서 출발할 때의 곡 BPM (기본 BPM × 타일 속도). 모르면 0
        public double SongBpm;     // 레벨의 기본 BPM (음악 박자). 있으면 타일 BPM을 2배·절반으로 이 근처에 맞춰 박자를 센다. 모르면 0
        public int KeyLimit;       // 이 타일 입력에 걸린 키 제한 (채보의 KeyLimiter 이벤트, 3.0.18). 0이면 제한 없음
    }

    // 실제로 키를 한 번 눌러야 하는 입력
    public sealed class Note
    {
        public double Time;          // 타일 시각(실제 초)
        public double Press;         // 실제로 누르는 시각. 동시입력으로 묶이면 Time과 다를 수 있다
        public double Release = -1;  // 홀드면 떼는 시간(초), 아니면 -1
        public int Tile;             // 이 입력이 속한 타일 번호
        public int Slot = -1;        // 최종 키 슬롯
        public int Proposed = -1;    // 타법 규칙이 고른 키 (손 속도 제한 전)
        public int Hand = -1;        // 타법 규칙이 고른 손
        public int Chord = -1;       // 동타 묶음 번호
        public int Strike = -1;      // 손 타격 번호
        public int Round;            // 같은 타격 안에서 몇 번째 재입력인지
        public double Beat = double.NaN; // 곡 박자 위치 (타일 entryBeat). 모르면 NaN
        public double BeatSec = double.NaN; // 그 자리 곡 한 박의 길이(초). 고BPM 박 칸 손(3.0.17)에 씀. 모르면 NaN
        public int Group = -1;       // 비트 패턴이 정한 짝(동타) 번호
        public int Tier;             // 이 입력이 속한 구간의 키 수 (1·2·4·6·8·10 / 비트 패턴 6·8·12·16)
        public int Section = -1;     // 구간 번호 (같은 구간끼리만 손 묶음을 만든다)
        public int Sync = -1;        // 떼는 시각을 맞춘 손 묶음 번호 (4·6·8키 구간 레인 정렬). 없으면 -1
        public int RollId = -1;      // 빠른 동타+1키 롤 번호 (한 손이 약지+중지 동타 → 검지 1키). 없으면 -1
        public bool RollTail;        // 롤의 마지막 1키 (동타를 친 손이 그대로 친다)
        public bool Burst;           // 질주식 묶음의 음: 일직선 질주(2.9) 또는 트릴(2.9.2). 묶음 크기·빠르기로 키 수, 손마다 밖→안, 레인 정렬
        public bool Trill;           // 각도 트릴의 음 (사용자 규칙 2.9.2: 꺾인 각도로 공이 도는 빠른 연타, 3음 = 3·6·12키 / 4음 = 4·8·16키)
        public bool Barrage;         // 폭타 덩어리의 음 (3.0.7, 지퍼 Hello (BPM) 2024: 손을 덩어리째 번갈아, 덩어리 음 수만큼 키, 레인 짧게)
        public bool Wiper;           // 와이퍼로 뗄 음 (사용자 규칙 3.0.1: 4연타가 8키·16키로 늘어난 질주와 4음 트릴 8키·16키만. 나머지 손 묶음은 같은 시각에 뗀다)
        public double Angle = double.NaN; // 앞 타일에서 이 타일까지 공이 도는 각도(도). 180 = 일직선, 90·45·30 … = 꺾임. 모르면 NaN
        public string Label = "";    // 오버레이에 보여 줄 타법 이름
        public bool IsHold { get { return Release >= 0; } }
    }

    // 한 손이 한 순간에 누르는 키 묶음 (동시입력)
    public sealed class Strike
    {
        public int Hand;
        public double Time;       // 누르는 순간
        public double First, Last;
        public double MinTime;    // 같은 손의 앞 타격 + 손 간격
        public readonly List<int> Notes = new List<int>();
        public bool Chord;        // 동타로만 이루어짐
        public bool CapBroken;    // 손 속도 제한을 지킬 수 없어 정확한 시각을 택함
        public bool Tremble;      // 기본 손속(1200)으로는 못 지켜 떨기(1300까지)로 친 타격 (3.0.16)
        public bool RollTail;     // 동타+1키 롤의 1키: 앞 동타와 한 동작이라 손속 제한을 받지 않는다
        public int Group = -1;    // 비트 패턴 짝이면 그 번호
        public bool Exact;        // 짝을 각 타일 시각 그대로 누름 (키 모양만 동타)
        public int Rounds = 1;
        public bool UsesThumb, UsesPalm;
    }

    // 스레드가 그대로 재생할 키 이벤트
    public struct KeyEvent
    {
        public double Time;  // 실제 시간(초)
        public int Slot;
        public bool Down;
        public int Note;     // Notes 인덱스
    }

    public sealed class Plan
    {
        public List<Note> Notes = new List<Note>();
        public List<Strike> Strikes = new List<Strike>();
        public KeyEvent[] Events = new KeyEvent[0];
        public double[] TileTimes = new double[0];   // 타일마다 실제 시각(초) = EntryTime / pitch. 재생 시작 타일 확인용
        public int Holds, Chords, MaxTier, Repairs;
        public int Simul, MaxStrike, MaxRounds, CapBroken, ThumbStrikes, PalmStrikes;
        public int Trembles, TrembleTwoKey;   // 떨기 (3.0.16): 손 속도를 1300까지 끌어올린 타격 · 2키 교대가 1200을 넘은 음
        public double MaxErrorMs;
        public int PatternPairs, Escalated, SyncedGroups, Rolls, Bursts, Trills, Barrages;
        public readonly Dictionary<string, int> PatternUse = new Dictionary<string, int>();
        public string Summary = "";
        public int WiperGroups;      // 그중 와이퍼로 뗀 묶음 (4연타 8키·16키 질주, 4음 트릴 8키·16키)
        public int LoneThumbFixes;   // 엄지·손날이 손가락 없이 혼자 눌리려던 것을 손가락으로 바꾼 수 (3.0 사용자 규칙)
        public int FingerGapFixes;   // 검지부터 이어지지 않던 손 동작을 고친 수 (3.0.12 사용자 규칙)
        public int HighCells;        // 고BPM 반 박 칸 쓸기로 손·키를 바꾼 음 수 (3.0.17)
        public int ChordMoves;       // 한 손이 쓸고 난 바로 뒤 동타를 반대 손으로 옮긴 음 수 (3.0.14)
        public int ThumbReorders;    // 검지 앞에 붙은 엄지를 검지 뒤로 돌린 수 (3.0.14)
        public int ThumbOrderLeft;   // 같은 키 재입력·회복 때문에 검지 앞에 그대로 둔 엄지 수 (3.0.14)
        public int SweepReorders;    // 한 손 롤·타격의 누르는 차례를 밖안으로 바로잡은 묶음 수 (3.0.21)
        public int LaneFixes;        // 레인 차례를 바로잡은 덩어리·동타·엄지 짝 수 (3.0.26)
        public int ChatterLost, ChatterFirst = -1;   // 채터 방지 임계값 안에 같은 키를 다시 눌러 게임이 무시할 누름 수 · 첫 음 (3.0.26)
        public int PalmFixes;        // 손날 하나만 쓰던 것을 고친 음 수 (3.0.15)
        public int PalmLeft;         // 손날 하나만 쓰는데 못 고친 묶음 수 (3.0.15)
        // 16키로도 사람 손속을 못 지키는 음 (3.0.15): 손 속도 초과 타격 · 한 타격 안 재입력 · 같은 키를 회복의 절반 안에 다시
        //  재생을 막는 것은 손 속도 초과·한 타격 안 재입력(16키로도 손이 못 따라감)만. 회복의 절반 안 재입력은 타법을 더 고치면 피할 수 있는 곳이 많아 알리기만
        public int BeyondCap, BeyondRound, BeyondRepress, BeyondFirst = -1;
        public int BeyondTotal { get { return BeyondCap + BeyondRound; } }
        public bool NeedsMoreKeys { get { return BeyondTotal > 0; } }
        public int FingerGapLeft;    // 홀드 때문에 못 고친 동작 수
        public double MinRepressMs = double.PositiveInfinity; // 같은 키를 다시 누르는 가장 짧은 간격 (누름→누름). 채터 방지 모드가 이보다 길면 입력이 빠진다
        public string KeyLimitInfo = "";  // 키 제한 구간 (3.0.18): 예 "10키 0:00~0:20 · 4키 0:20~0:35". 없으면 빈 문자열
    }

    // 롤 방식. 3.0부터 밖안만 남겼다 (사용자: 밖안을 완벽하게 만든 뒤에 다른 타법을 만든다).
    public enum RollStyle { OutIn = 1 }

    public sealed class FingerOptions
    {
        // 2키기반 → 4키기반으로 넘어가는 타일 BPM (사용자 규칙 3.0). 동작(홑음·동타) 사이 간격이 이 BPM보다 빠른 곳만 4키기반.
        //  기반 설정 2키기반 = 1200 (1200을 넘으면 4키기반), 4키기반 = 800 (800 이상이면 4키기반).
        public double FourKeyBpm = 1200;
        // 4키기반 구간이 이어지는 동안 유지하는 타일 BPM (3.0.2). 0이면 FourKeyBpm과 같음 (유지 없음).
        //  4키기반 설정 = 600 (800의 3/4): 질주 사이사이 조금 느린 곳도 4키로. 2키기반 설정은 유지 없음 ("어떻게든 2키")
        public double FourKeyKeepBpm = 0;
        // 4키기반 구간 사이에 낀 조금 느린 구간을 4키로 잇는 타일 BPM (3.0.4). 0이면 잇지 않음.
        //  4키기반 설정 = 450: 앞뒤가 4키인 구간은 동작 간격이 450 BPM(133ms)보다 빠르면 4키 그대로 (GEARS OF FATE 69~73초·179~183초 482 BPM).
        //  2키기반 설정 = 0: 그런 구간은 2키 (사용자: "2키기반 설정일 때랑 4키기반일 때랑 구분해서, 비슷한 구간들도 다 이런 방식으로")
        public double FourKeyFillBpm = 0;
        // 같은 키를 다시 누를 수 있는 최소 간격 (누름→누름). 0이면 제한 없음(재입력을 2ms 안에 나눔).
        // 채터 방지 모드(KeyboardChatterBlocker)가 있으면 그 임계값 + 1ms를 넣는다.
        public double RepressSec = 0;
        // 같은 키를 이보다 빨리 다시 누르지 않게 키를 고른다 (3.0.26): 사람 손가락으로도 어려운 40ms, 채터 방지 임계값이 더 길면 그 값 + 3ms
        //  (키가 실제로 나가는 시각이 몇 ms 흔들린다: 쿼모도 372 → 376타일 계획 31.2ms, 기록 30.9·34.5ms)
        public double RepressFloor { get { return Math.Max(0.040, RepressSec > 0 ? RepressSec + 0.003 : 0); } }
        // 한 순간에 같이 누르는 동타: 앞 음과 이 간격 이하로 붙은 음만 (눈으로 구분이 안 되는 초고속 동타, 예: Phantigma 5·6·10동타).
        // 그 밖의 음은 손 동작으로 묶였어도 각자 자기 타일 시각에 누른다 (사용자 규칙, 2.8.1)
        public double SimulGapSec = 0.005;
        public RollStyle Style = RollStyle.OutIn;
        public int MainHand = 1;          // 0 왼손, 1 오른손 (3.0부터 설정 창에는 없고 오른손 고정)
        public bool FourKeyBase = false;  // false 2키기반, true 4키기반
        // 한 손가락 최소 간격 (사용자 규칙 2.9.1: 손속에 비례).
        // FingerRatio > 0 이면 손 h의 간격 = 그 손 간격(60/손속) × FingerRatio. 구간 판정처럼 손을 모를 때는 느린 손 기준.
        // FingerRatio = 0 이면 FingerSec에 넣은 값을 그대로 쓴다 (테스트·예전 방식).
        public double FingerRatio = 0;
        double fingerSec = 0.130;
        public double FingerSec
        {
            get { return FingerRatio > 0 ? HandSec * FingerRatio : fingerSec; }
            set { fingerSec = value; }
        }
        public double FingerSecOf(int h) { return FingerRatio > 0 ? HandSecOf(h) * FingerRatio : fingerSec; }
        public double ChordGapSec = 0.012;
        public double ChordSpanSec = 0.035;
        // 타법상 동타로 보는 좁은 짝 (사용자 규칙 2.9.2): ChordGapSec보다 벌어져도 이 간격 이하이고 앞뒤 간격의 1/4 이하면
        // 한 동타(한 손 검지+중지)로 친다. 누르는 시각은 각자 타일 시각 그대로 (피포피포 230 BPM의 1/12박 = 21.7ms 짝)
        public double NarrowChordSec = 0.025;
        // 반 간격 짝 (3.0.21, 사용자 인페르노 "동타를 검지 2개로", He He He 256·257 "오른손 약중"): 이 간격 이하이고 앞뒤 간격의 절반 이하인 홑음 짝도 동타.
        //  인페르노 14.7ms 짝이 29.4ms마다(1/24박 짝, 1/12박 간격), He He He 19.8ms 짝 뒤 39.5ms 홑음(1/12박 짝 + 1/6박). 0이면 안 씀 (Settings 0.021)
        public double NarrowHalfSec = 0;
        // 폭타 (3.0.7, 지퍼 Hello (BPM) 2024): 음 간격이 BarrageGapSec 이하로 BarrageMinNotes개 넘게 이어지고 평균 간격이 BarrageAvgSec 이하인 4키기반 구간.
        //  박 칸(BarrageBlockSec에 가장 가까운 1/2^n박, 2024는 1/8박 = 59ms)마다 음 수로 손마다 키 수를 정하고 덩어리째 손을 번갈아 친다.
        //  가까운 폭타끼리(BarrageClusterSec 안)는 같은 키 수. 누름 시간은 BarrageHoldSec (지퍼 폭타 레인 중앙값 50ms)
        public double BarrageGapSec = 0.031, BarrageAvgSec = 0.025, BarrageBlockSec = 0.060, BarrageClusterSec = 2.0, BarrageHoldSec = 0.050;
        public int BarrageMinNotes = 12;
        // 폭타 덩어리 계획 (3.0.7, 사용자 "지퍼처럼 바꿔"): 폭타 구간에서는 질주·트릴·비트 짝 규칙보다 먼저.
        //  같은 키는 BarrageReuseSec(지퍼: 모든 손가락 117~133ms) 넘게 쉬었을 때만 다시 쓰고, 덜 쉬었으면 오래 쉰 키로 돌린다
        public bool Barrages = true;
        public double BarrageReuseSec = 0.115;
        public double TapSec = 0.060;     // 키를 누르고 있는 시간
        public double OffsetSec = 0;      // + 면 늦게
        public double LeftBpm = 1120;     // 왼손 손속: 한 손이 누를 수 있는 최대 빠르기 (동작/분)
        // 떨기 (3.0.16, 사용자 "떨기는 1210부터 1300까지, 기본 최대 손속은 1200" 2026-11-26 · "1300까진 떨기로 넘기는걸로 하자" 2026-12-12):
        //  기본 손속으로 못 지키는 타격은 이 BPM까지 손을 떨어서 친다. 0이면 떨기 없음
        public double TrembleBpm = 0;
        public double TrembleSecOf(int h) { return TrembleBpm > 0 ? Math.Min(HandSecOf(h), 60.0 / TrembleBpm) : HandSecOf(h); }
        public double RightBpm = 1120;    // 오른손 손속
        public double SimulErrorSec = 0.015; // 동시입력으로 묶을 때 허용하는 판정 오차
        public bool HumanFingers = true;  // 사람 손가락 모델 (손가락마다 회복·누름 시간이 다름)
        public bool BeatPatterns = true;  // 24·32·48·64비트 짝 타법 (일직선이나 각도를 모르는 연타에만. 각도 트릴은 트릴 규칙)
        // 각도 트릴 규칙 (사용자 규칙 2.9.2): 꺾인 각도로 공이 도는 빠른 홑음 연타는 박 나눔으로 3음/4음씩 묶어 질주처럼 3·6·12 / 4·8·16키.
        // 끄면 각도와 상관없이 예전처럼 (짝 타법·4구간 흐름을 따로 검사하는 테스트용, 설정 창에는 없음)
        public bool Trills = true;
        // 2키기반 질주 (3.0.8, PP67 "Gears of Fate 풀 2키기반 클리어" 키뷰어, 사용자 "2키기반 질주는 이 영상 보면 돼").
        //  2키기반 설정에서 질주·트릴·밖안 쓸기를 2키기반 사람처럼: 키 수는 회복의 절반 기준(32분 3음·4음 = 3키·4키),
        //  3음 = 주손 중 → 검 → 부손 검, 쓸기 = 주손이 동타·홑음 두 개까지(약중 → 검 / 중 → 검) 치고 나머지는 부손.
        //  4키기반 설정은 끔 (지퍼식 6·8키, 한 손 쓸기 그대로)
        public bool TwoKeyRuns = false;
        // 2키 구간 손을 이어지는 동작 단위 동적 계획으로 (3.0.14 TwoKeyHands). 3.0.20부터 4키기반 설정도 (사용자 "양손을 쓸수있는데 한손이 과도하게
        //  빠르게 나온다", 인페르노: 4키기반 2키 구간이 0.75박·정박을 둘 다 오른손 검지로 88ms 만에)
        public bool TwoKeyPlan = false;
        public bool PairExact = false;    // 짝을 각 타일 시각 그대로 (끄면 한 순간에 동타)
        // 손 묶음 떼기 (키뷰어 레인): 4·6·8키 구간·질주·짝은 손마다 같은 시각에 뗀다 (2.2부터, 3.0.1에서 사용자가 되돌림).
        // 4연타가 8키·16키로 늘어난 질주와 4음 트릴 8키·16키(Note.Wiper)만 와이퍼: 밖→안으로 누른 키를 안쪽부터 (3.0 고수 밖안 영상)
        public bool SyncRelease = true;

        // 동작 사이 간격이 4키기반으로 넘어가는 간격보다 짧은지
        public bool FourKeyGap(double gap) { return gap > 1e-9 && 60.0 / gap > FourKeyBpm * (1 + 1e-9); }

        // 손 h(0 왼손, 1 오른손)의 두 동작 사이 최소 간격
        public double HandSecOf(int h)
        {
            double bpm = h == 0 ? LeftBpm : RightBpm;
            return 60.0 / (bpm > 1 ? bpm : 1);
        }

        // 두 손 중 느린 쪽 (빈틈없이 덮는 데 필요한 오차 계산용)
        public double HandSec { get { return Math.Max(HandSecOf(0), HandSecOf(1)); } }

        // ---- 사람 손가락 모델 ----
        // 회복: 같은 손가락이 다시 누를 수 있는 간격 배수. 약지·소지는 독립성이 낮고, 엄지는 옆으로 움직여야 하고,
        //       손날은 손목을 써야 해서 느리다.
        // 누름: 키를 누르고 있는 시간 배수. 힘이 약하거나 큰 부위일수록 늦게 뗀다.
        static readonly double[] recovery = { 1.0, 1.0, 1.15, 1.3, 1.2, 1.2, 1.6, 1.6 };
        //  누름 배수는 지퍼 GEARS OF FATE 키뷰어 중앙값 (3.0.5, TapSec 90ms 기준): 검 83 · 중 100 · 약 133 · 소 167 · 엄지 50 · 엄지2 67 · 손날 150ms
        //  엄지1은 3.0.9부터 검지의 0.9배 (사용자: 가장 안쪽 엄지 레인은 검지보다 살짝 작게. 예전 지퍼 0.56 = 50ms)
        static readonly double[] hold = { 0.92, 1.11, 1.48, 1.85, 0.83, 0.74, 1.67, 1.67 };

        public double RecoveryOf(Role r) { return FingerSec * (HumanFingers ? recovery[(int)r] : 1.0); }
        // 손 h의 그 손가락 회복 (손속에 비례)
        public double RecoveryOf(Role r, int h) { return FingerSecOf(h) * (HumanFingers ? recovery[(int)r] : 1.0); }
        public double HoldOf(Role r) { return TapSec * (HumanFingers ? hold[(int)r] : 1.0); }

        // 키 누름 시간 (레인 길이). 3.0.5: 지퍼 GEARS OF FATE 키뷰어를 재 보니 빨라져도 짧아지지 않는다.
        //  2키: 앞뒤 간격 150ms(400 BPM)보다 느리면 TapSec × 손가락 배수 (검지 83ms, 지퍼 83ms),
        //       그보다 빠르면 × 1.2 (검지 100ms, 지퍼 2키 400~1200 BPM 100~117ms).
        //  4키기반 음: × 1.1 (지퍼 4키 구간 중앙값 100~117ms, 매크로 110ms. 중지·약지가 많아 2키보다 레인이 길다).
        //  3.0.2의 "빨라질수록 짧게"(최소 40%)는 사용자가 "레인이 너무 짧다"고 해서 지퍼 기준으로 바꿈.
        //  같은 키를 다시 누르기 전에는 뗀다 (Planner.BuildEvents).
        //  2키기반 타법 (2키·3키, 2키기반 설정의 3키·4키 질주·트릴. 4키기반 설정의 2키 구간도):
        //   3.0.9 사용자 "2키기반일 때 키 누르는 시간이 너무 길다" → PP67 Gears of Fate 2키기반 키뷰어(검지 간격 50ms 안 50 · 83ms 안 67 · 150ms 안 100ms).
        //   3.0.13 사용자 "2키 기반일 때 키누름은 왼손 오른손 번갈아가며 치는 속도에 따라 짧아져야 해, 지금은 너무 짧아"
        //   (3.0.10의 × 0.92 · √(간격/150ms)는 400 BPM 76 → 1150 BPM 45ms로 너무 짧았다):
        //   2키 누름 = 반대 손이 다음에 누르기까지(번갈아 치는 간격) × 손가락 누름 배수 비율, 위는 그 손가락 누름(검지 83ms), 아래는 그 절반.
        //   검지: 720 BPM 이하 83 · 800 BPM 75 · 960 BPM 62 · 1150 BPM 52 · 1200 BPM 50ms (PP67: 간격 50ms 안 50 · 83ms 안 67~83)
        public double HoldFourKeyFactor = 1.1;
        public double HoldTwoKeyAltRatio = 1.0, HoldTwoKeyMinRatio = 0.5;
        // alt = 이 음에서 반대 손이 다음에 누르기까지 (모르면 무한대)
        public double HoldFor(Role r, double alt, bool fourKey)
        {
            if (fourKey) return HoldOf(r) * HoldFourKeyFactor;
            double cap = HoldOf(r);
            if (double.IsInfinity(alt) || double.IsNaN(alt) || alt <= 0) return cap;
            double byAlt = alt * HoldTwoKeyAltRatio * HoldOf(r) / HoldOf(Role.Index);
            return Math.Max(HoldOf(r) * HoldTwoKeyMinRatio, Math.Min(cap, byAlt));
        }

        // 양손이 번갈아 빈틈없이 덮으려면 오차가 손 간격의 1/4은 돼야 한다
        public double EffectiveErrorSec
        {
            get { double need = HandSec / 4 + 0.0005; return SimulErrorSec > need ? SimulErrorSec : need; }
        }

        // 키 수 k를 쓰는 최소 입력 간격 = FingerSec × 계수.
        // 계수는 지퍼 키뷰어 분석표(ADOFAI-AutoPlay-Keyviewer- README)에서 역산:
        //  2키기반: 1키 ≥1.4W, 2키 ≥0.68W, 4키 ≥0.28W / 4키기반: 1키 ≥2W, 2키 ≥W, 4키 ≥W/2
        static readonly int[] tierKeys = { 1, 2, 4, 6, 8 };
        static readonly double[] coef2 = { 1.4, 0.68, 0.28, 0.19, 0.14 };
        static readonly double[] coef4 = { 2.0, 1.0, 0.5, 0.33, 0.25 };

        public double MinGapFor(int tier)
        {
            double[] c = FourKeyBase ? coef4 : coef2;
            for (int i = 0; i < tierKeys.Length; i++) if (tierKeys[i] == tier) return FingerSec * c[i];
            return 0;
        }

        // 간격 gap에 필요한 키 수 (1, 2, 4, 6, 8, 10=8+엄지)
        public int TierForGap(double gap)
        {
            foreach (int k in tierKeys) if (gap >= MinGapFor(k)) return k;
            return 10;
        }

        // 이 간격 이상 쉬면 구간을 끊고 1키로 친다
        public double SplitSec { get { return MinGapFor(1); } }
    }
}
