using System;
using System.Collections.Generic;
using System.Linq;

namespace TabeopMacro.Core
{
    // 사용자 타법 (3.0: 밖안만). 2키기반이 기본이고, 빠른 곳만 4키기반으로 친다.
    //  0. 3.0 규칙: 손속 양손 1200 고정. 동작 사이가 타일 BPM 1200(기반 설정 4키기반이면 800)보다 빠른 곳만 4키기반.
    //     손가락 우선순위 검지 > 중지 > 약지 > 소지 > 엄지 > 손날 (n개가 필요하면 앞에서 n개, 누르는 순서는 밖 → 안).
    //     엄지·손날은 혼자 쓰지 않는다 (같은 손 동작에 손가락이 있어야 함). 16키는 손마다 8키를 밖 → 안으로 쓸기.
    //  1. 동타: 12ms 이내로 붙은 입력(전체 폭 35ms 이내)은 한 덩어리. 앞뒤 간격보다 훨씬 좁은 짝(25ms 이하, 앞뒤 간격의 1/4 이하)도
    //     타법상 동타다 (2.9.2, 피포피포 21.7ms 짝). 누르는 시각은 어느 쪽이든 각자 타일 시각 그대로.
    //  2. 2키기반: 동작(홑음 또는 동타)마다 손을 번갈아 친다. 홑음은 검지(주손가락), 동타는 그 손 검지+중지
    //     (3동타 검지·중지·약지, 4동타 네 손가락, 5동타 +엄지, 6동타부터 양손). 구간 첫 동작은 주손.
    //     동타가 이어지면(양손 동타) 정박(박의 앞자리)은 오른손, 엇박은 왼손 (2.9.2, ChainHand).
    //  3. "어려운 곳": 2키기반으로 칠 때 같은 손가락이 회복(FingerSec × 손가락 배수) 전에 다시 눌려야 하는 곳.
    //     그곳만 4키기반:
    //     - 홑음 흐름: 손마다 두 손가락 롤 (밖안: 오 중지→검지, 왼 중지→검지). 16비트는 박에 맞춰 한 박 = 4구간.
    //       (24·32·48·64비트 짝은 Patterns가 덮어쓴다)
    //     - 빠른 동타+1키 / 3동타+1키: 한 손이 약지+중지 / 소지+약지+중지 동타 → 검지 1키를 롤 한 번으로, 짝마다 손을 번갈아.
    //       (2키기반으로 칠 수 있는 속도면 동타 한 손, 1키 반대 손으로 나눈다)
    //     - 큰 동타(5~8개)가 이어지면 동타마다 손을 바꾸고 한 손에 다 담는다 (네 손가락 → 엄지 → 손날).
    //     - 같은 손 2동타가 회복 전에 돌아오면 중지+약지 / 검지+엄지 짝을 번갈아.
    //  4. 어디서든 회복된 손가락을 먼저 고른다 (한 손가락이 연달아 누르지 않게). 누르고 있는 홀드 키는 피한다.
    // 여기서 고른 키와 손은 '제안'이다. 손 속도 제한과 동시입력은 Strikes가 마지막에 정한다.
    public static class Fingering
    {
        static readonly int[] Tiers = { 1, 2, 4, 6, 8, 10 };
        const double MinRepress = 0.008;
        const int StreamRollBase = 1000000;   // 홑음 흐름 롤의 RollId (동타+1키 롤은 묶음 번호)
        const int ZoneBase = 2000000;         // 4키기반 구간 번호 (Note.Section)
        const int BurstBase = 3000000;        // 질주 묶음 번호 (Note.Section)
        const int BurstRollBase = 4000000;    // 질주 묶음 안 같은 손 롤의 RollId
        const int TrillBase = 5000000;        // 각도 트릴 번호 (Note.Section)
        const int TrillRollBase = 6000000;    // 트릴 안 같은 손 롤의 RollId
        const int BarrageBase = 7000000;      // 폭타 번호 (Note.Section, 3.0.7)
        const int BarrageRollBase = 8000000;  // 폭타 덩어리(한 손 동작)의 RollId
        const int TenBase = 9500000;          // 10키 질주 번호 (Note.Section, 3.0.21)
        const int TenRollBase = 9600000;      // 10키 질주 한 손 묶음의 RollId

        sealed class Unit { public int Start, Count; public double Time; }

        public static void Assign(List<Note> notes, Layout layout, FingerOptions o, Plan plan)
        {
            int n = notes.Count;
            if (n == 0) return;
            int main = layout.Inner[o.MainHand].Count > 0 ? o.MainHand : 1 - o.MainHand;
            var st = new State(layout, o);

            // 1. 동타 묶기 (앞뒤보다 훨씬 좁은 짝도 동타)
            List<Unit> units = Units(notes, o, true);
            for (int u = 0; u < units.Count; u++)
                if (units[u].Count > 1) for (int k = 0; k < units[u].Count; k++) notes[units[u].Start + k].Chord = u;

            // 2. 2키기반으로 어려운 곳 → 4키기반
            double split = o.SplitSec;
            // fast = 타일 BPM 기준(예전) 4키기반 빠르기: 질주·트릴·폭타를 찾는 데 쓴다 (2키기반 3키·4키 질주, 셋잇단 3·6·12, 4·8·16)
            bool[] fast = FourKeySpots(units, layout, o, split);
            // 2키기반 설정은 손속을 넘는 곳만 4키기반 흐름 (3.0.14): 간격으로 빠르고(예전 기준) 양손 번갈기로도 안 되는 곳만.
            //  (이어지는 빠르기만 보면 짧은 트릴 옆 88ms 홑음까지 4키 밖안이 됐다 — First Town 2.2초)
            bool[] four = fast;
            if (o.TwoKeyRuns)
            {
                bool[] need = TwoKeySpots(units, o, split);
                four = new bool[units.Count];
                for (int u = 0; u < units.Count; u++) four[u] = fast[u] && need[u];
            }
            bool[] roll = FindRolls(units, notes, o, four);
            var zone = new int[units.Count];
            for (int u = 0, z = -1; u < units.Count; u++)
            {
                if (four[u] && (u == 0 || !four[u - 1] || units[u].Time - units[u - 1].Time >= split)) z = ZoneBase + u;
                zone[u] = four[u] ? z : -1;
            }
            // 10키 질주 (3.0.21): 꺾이는 곳(U턴 두 칸)이 반 박마다 돌아오는 5음 묶음 줄 — 질주·트릴·비트 짝보다 먼저
            List<int[]> tens = FindTenKeyRuns(units, notes, layout, o, fast);
            var tenAt = new int[units.Count];
            for (int u = 0; u < units.Count; u++) tenAt[u] = -1;
            var inTen = new bool[units.Count];
            for (int i = 0; i < tens.Count; i++) { tenAt[tens[i][0]] = i; for (int u = tens[i][0]; u <= tens[i][tens[i].Length - 1]; u++) inTen[u] = true; }   // 마지막 칸 = 뒤에 붙인 일직선 끝
            // 일직선 질주 묶음 (2키기반으로 어려운 3~8연타)
            List<Burst> bursts = FindBursts(units, notes, o, fast);
            if (tens.Count > 0)
                for (int i = bursts.Count - 1; i >= 0; i--)
                {
                    bool hit = false; for (int u = bursts[i].A; u <= bursts[i].B; u++) hit |= inTen[u];
                    if (hit) bursts.RemoveAt(i);
                }
            var burstAt = new int[units.Count];
            for (int u = 0; u < units.Count; u++) burstAt[u] = -1;
            for (int i = 0; i < bursts.Count; i++) burstAt[bursts[i].A] = i;
            var inBurst = new bool[units.Count];
            foreach (Burst bu in bursts) for (int u = bu.A; u <= bu.B; u++) inBurst[u] = true;
            for (int u = 0; u < units.Count; u++) if (inTen[u]) inBurst[u] = true;
            // 각도 트릴 (2키기반으로 어려운, 꺾인 각도로 공이 도는 빠른 홑음 연타)
            List<TrillRun> trills = o.Trills ? FindTrills(units, notes, o, fast, inBurst) : new List<TrillRun>();
            var trillAt = new int[units.Count];
            for (int u = 0; u < units.Count; u++) trillAt[u] = -1;
            for (int i = 0; i < trills.Count; i++)
            {
                trillAt[trills[i].A] = i;
                for (int u = trills[i].A; u <= trills[i].B; u++) inBurst[u] = true;
            }
            // 폭타 (3.0.7, 지퍼 Hello (BPM) 2024, 사용자 "지퍼처럼 바꿔"): 덩어리째 손을 번갈아, 덩어리 음 수만큼 키.
            //  폭타 구간에서는 일직선 질주·각도 트릴·비트 짝 규칙보다 먼저 (그 음들은 Burst로 표시돼 비트 짝이 건너뛴다)
            List<Barrage> barrages = o.Barrages ? FindBarrages(units, notes, o, fast, new bool[units.Count]) : new List<Barrage>();
            // 10키 질주와 겹치는 폭타: 폭타 음 절반 넘게가 10키 질주면 폭타를 버리고, 아니면 10키 질주를 버린다 (3.0.21)
            for (int i = barrages.Count - 1; i >= 0 && tens.Count > 0; i--)
            {
                int over = 0;
                for (int u = barrages[i].A; u <= barrages[i].B; u++) if (inTen[u]) over++;
                if (over == 0) continue;
                if (over * 2 >= barrages[i].B - barrages[i].A + 1) { barrages.RemoveAt(i); continue; }
                for (int t = tens.Count - 1; t >= 0; t--)
                {
                    int t0 = tens[t][0], t1 = tens[t][tens[t].Length - 1];
                    if (t1 < barrages[i].A || t0 > barrages[i].B) continue;
                    tenAt[t0] = -1;
                    for (int u = t0; u <= t1; u++) inTen[u] = false;
                    tens.RemoveAt(t);
                }
                for (int t = 0; t < tens.Count; t++) tenAt[tens[t][0]] = t;
            }
            var barrageAt = new int[units.Count];
            for (int u = 0; u < units.Count; u++) barrageAt[u] = -1;
            if (barrages.Count > 0)
            {
                var inBarrage = new bool[units.Count];
                for (int i = 0; i < barrages.Count; i++) { barrageAt[barrages[i].A] = i; for (int u = barrages[i].A; u <= barrages[i].B; u++) inBarrage[u] = true; }
                // 폭타와 겹치는 질주·트릴은 폭타로 친다
                for (int i = 0; i < bursts.Count; i++)
                {
                    bool hit = false; for (int u = bursts[i].A; u <= bursts[i].B; u++) hit |= inBarrage[u];
                    if (hit && burstAt[bursts[i].A] == i) burstAt[bursts[i].A] = -1;
                }
                for (int i = 0; i < trills.Count; i++)
                {
                    bool hit = false; for (int u = trills[i].A; u <= trills[i].B; u++) hit |= inBarrage[u];
                    if (hit && trillAt[trills[i].A] == i) trillAt[trills[i].A] = -1;
                }
                for (int u = 0; u < units.Count; u++) if (inBarrage[u]) inBurst[u] = true;
            }

            int lastHand = -1;                 // 직전 동작의 손 (2키기반은 동작마다 손을 번갈아)
            int lastChordHand = -1;            // 동타끼리는 구간이 끊겨도 0.4초 안이면 손을 번갈아 (오 4 → 왼 4)
            double lastChordAt = double.NegativeInfinity;
            var handChordAt = new[] { double.NegativeInfinity, double.NegativeInfinity };
            var handAt = new[] { double.NegativeInfinity, double.NegativeInfinity };  // 손마다 마지막 동작 시각 (손속)
            var shapeTurn = new int[2];
            int section = 0;
            // 2키기반 설정의 2키 구간 손 (3.0.14 TwoKeyHands): -2 = 아직 안 정함, -1 = 예전 규칙대로
            var tkPref = new int[units.Count];
            for (int u = 0; u < units.Count; u++) tkPref[u] = -2;
            Func<int, bool> tkUnit = k =>
            {
                if (four[k] || burstAt[k] >= 0 || trillAt[k] >= 0 || barrageAt[k] >= 0 || inBurst[k] || units[k].Count > 4) return false;
                for (int q = units[k].Start; q < units[k].Start + units[k].Count; q++) if (notes[q].IsHold) return false;
                return true;
            };

            for (int u = 0; u < units.Count;)
            {
                Unit unit = units[u];
                bool start = u == 0 || unit.Time - units[u - 1].Time >= split;
                if (start) { section++; lastHand = -1; }
                if ((o.TwoKeyRuns || o.TwoKeyPlan) && tkPref[u] == -2)
                {
                    if (!tkUnit(u)) tkPref[u] = -1;
                    else
                    {
                        int e = u;
                        while (e + 1 < units.Count && tkUnit(e + 1) && units[e + 1].Time - UnitEnd(notes, units[e]) < split) e++;
                        double prevEnd = u > 0 ? UnitEnd(notes, units[u - 1]) : double.NegativeInfinity;
                        TwoKeyHands(notes, units, u, e, main, layout, o, handAt, start ? -1 : lastHand, prevEnd, tkPref);
                    }
                }
                int tk = (o.TwoKeyRuns || o.TwoKeyPlan) && tkPref[u] >= 0 ? tkPref[u] : -1;
                bool alone = start && (u + 1 >= units.Count || units[u + 1].Time - unit.Time >= split);
                int hand = lastHand >= 0 && layout.Inner[1 - lastHand].Count > 0 ? 1 - lastHand : main;
                if (start && unit.Count > 1 && lastChordHand >= 0 && unit.Time - lastChordAt < ChordAlternateSec && layout.Inner[1 - lastChordHand].Count > 0)
                    hand = 1 - lastChordHand;
                // 동타가 이어지면 정박 오른손 · 엇박 왼손 (사용자 규칙 2.9.2)
                // 2키기반 동타는 이어지지 않아도 정박 오른손 · 엇박 왼손 (사용자 규칙 3.0.1)
                bool beatHand = false;
                if (tk >= 0 && unit.Count > 1) { hand = tk; beatHand = true; }
                else if (unit.Count > 1 && !four[u] && burstAt[u] < 0)
                {
                    int ch = ChainHand(notes, units, u, 0, units.Count - 1, main, layout, o, handAt, true);
                    if (ch >= 0) { hand = ch; beatHand = true; }
                }
                // 3.0.10: 2키 구간 정박 동타(2~4)는 주손 (사용자 "2키기반에서 왼손을 주손으로 쓰는 거, 정박인데도 왼손을 쓰는 것만 고쳐").
                //  오른손이 막 쳐서(이어지는 동타 번갈기·4분 동타 번갈기) 왼손으로 가던 것. 주손이 손속 안이고 그 모양 손가락이 회복의 절반을 쉬었을 때만
                //  (2키기반 규칙). 엇박 왼손 동타·큰 동타(5~8, 동타마다 손 바꿈)는 그대로
                if (tk < 0 && unit.Count > 1 && unit.Count <= 4 && !four[u] && burstAt[u] < 0 && hand != main && UnitOnBeat(notes, unit)
                    && layout.Inner[main].Count > 0 && unit.Time - handAt[main] >= o.HandSecOf(main) - 1e-9)
                {
                    string nm;
                    List<int> ms = ChordShape(layout, main, unit.Count, false, unit.Time, handChordAt, shapeTurn, o, out nm, 0.5);
                    if (ms.Count >= unit.Count && st.AllFree(ms, unit.Time)) { hand = main; beatHand = true; }
                }
                // 2키기반 홑음도 박 안 위치로 손 (3.0.5, 지퍼 GEARS OF FATE): 그 손 검지가 다 쉬었으면 칸의 손(박·박 직전 = 오른손,
                // 0.25·반박 = 왼손), 아니면 예전처럼 번갈아 (16분 연타는 2키 교대 그대로)
                if (tk >= 0 && unit.Count == 1) hand = tk;
                else if (unit.Count == 1 && !four[u] && burstAt[u] < 0 && trillAt[u] < 0)
                {
                    int wh = BeatWindowHand(notes[unit.Start], main);
                    if (wh >= 0 && wh != hand && layout.Inner[wh].Count > 0 && unit.Time - handAt[wh] >= o.FingerSecOf(wh) - 1e-9) hand = wh;
                    // 3.0.10: 정박 홑음은 주손 검지 (사용자 "정박인데도 왼손을 쓰는거만 고쳐"). 박 직전 16분을 주손이 쳐서 검지가 덜 쉬었어도
                    //  2키기반 규칙(회복의 절반)으로 누를 수 있으면 주손. 손속 안이 아니면 예전처럼 반대 손
                    if (hand != main && OnBeat(notes[unit.Start].Beat) && layout.Inner[main].Count > 0
                        && unit.Time - handAt[main] >= o.HandSecOf(main) - 1e-9 && st.IsFree(layout.Inner[main][0], unit.Time)) hand = main;
                }
                int sec = four[u] ? zone[u] : section;
                // 반대 손이 손속 안쪽에서 막 움직였으면 손가락 회복 때문에 반대 손으로 넘기지 않는다
                bool otherFree = unit.Time - handAt[1 - hand] >= o.HandSecOf(1 - hand) - 1e-9;

                // a00) 10키 질주 (3.0.21): 5음 묶음마다 손을 번갈아 소약중검엄, 엄지는 꺾이는 곳
                if (tenAt[u] >= 0)
                {
                    int[] ends = tens[tenAt[u]];
                    AssignTenKey(notes, units, ends, layout, o, st, plan, main, lastHand, handAt);
                    lastHand = notes[units[ends[ends.Length - 1]].Start].Hand;
                    u = ends[ends.Length - 1] + 1;
                    continue;
                }

                // a0) 폭타 (3.0.7): 덩어리째 손을 번갈아, 덩어리 음 수만큼 키
                if (barrageAt[u] >= 0)
                {
                    Barrage br = barrages[barrageAt[u]];
                    AssignBarrage(notes, br, layout, o, st, plan, main, handAt);
                    lastHand = notes[br.Last].Hand;
                    u = br.B + 1;
                    continue;
                }

                // a) 일직선 질주 묶음: 묶음 크기와 빠르기로 키 수 (사용자 규칙)
                if (burstAt[u] >= 0)
                {
                    Burst bu = bursts[burstAt[u]];
                    AssignBurst(notes, units, bu, layout, o, st, plan, main);
                    for (int k = bu.A; k <= bu.B; k++) { Note x = notes[units[k].Start]; handAt[x.Hand] = Math.Max(handAt[x.Hand], x.Time); }
                    lastHand = notes[units[bu.B].Start].Hand;
                    u = bu.B + 1;
                    continue;
                }

                // a') 각도 트릴: 박에 맞춰 3음/4음씩 묶고 빠르기로 키 수 (사용자 규칙 2.9.2)
                if (trillAt[u] >= 0)
                {
                    TrillRun tr = trills[trillAt[u]];
                    AssignTrill(notes, units, tr, layout, o, st, plan, main, handAt);
                    for (int k = tr.A; k <= tr.B; k++) { Note x = notes[units[k].Start]; handAt[x.Hand] = Math.Max(handAt[x.Hand], x.Time); }
                    lastHand = notes[units[tr.B].Start].Hand;
                    u = tr.B + 1;
                    continue;
                }

                // b) 4키기반 구간: 4구간 흐름 (홑음·동타 함께)
                if (four[u])
                {
                    int end = u;
                    while (end + 1 < units.Count && four[end + 1] && zone[end + 1] == zone[u] && !inBurst[end + 1]) end++;
                    Zone(notes, units, u, end, roll, layout, o, st, plan, main, sec, ref lastHand, handAt, handChordAt, shapeTurn);
                    for (int k = u; k <= end; k++)
                        if (units[k].Count > 1)
                        {
                            int h = notes[units[k].Start].Hand;
                            if (h >= 0) { lastChordHand = h; lastChordAt = units[k].Time; handChordAt[h] = units[k].Time; }
                        }
                    u = end + 1;
                    continue;
                }

                // b) 2키기반 동타
                if (unit.Count > 1)
                {
                    plan.Chords++;
                    int m = unit.Count;
                    // 큰 동타(5~8)가 이어지면 동타마다 손을 바꿔 한 손에 (사용자 규칙, Phantigma 6동타 71ms마다)
                    bool big = m >= 5 && m <= 8 && BigNeighbor(units, u, o.FingerSec) && layout.ByPriority[hand].Count >= m;
                    string name;
                    // 2키기반은 손속을 끌어올려 친다: 같은 손 동타 모양은 회복의 절반 안에 돌아올 때만 바꾼다
                    List<int> slots = ChordShape(layout, hand, m, big, unit.Time, handChordAt, shapeTurn, o, out name, 0.5);
                    // 이 손의 동타 손가락이 덜 쉬었고 반대 손은 쉬었으면 반대 손 (한 손가락이 연달아 누르지 않게).
                    // 박으로 손을 정한 동타는 그대로 (막 친 손이면 ChainHand가 이미 반대 손을 골랐다)
                    if (!beatHand && !st.AllRested(slots, unit.Time) && layout.Inner[1 - hand].Count > 0 && otherFree)
                    {
                        string name2;
                        List<int> other = ChordShape(layout, 1 - hand, m, big, unit.Time, handChordAt, shapeTurn, o, out name2, 0.5);
                        if (st.AllRested(other, unit.Time)) { hand = 1 - hand; slots = other; name = name2; }
                    }
                    if (name != null) shapeTurn[hand]++; else shapeTurn[hand] = 0;
                    handChordAt[hand] = unit.Time;
                    lastChordHand = hand;
                    lastChordAt = unit.Time;
                    string label = big ? "큰 동타 " + m + " · " + Patterns.HandName(hand) + " 한 손"
                        : name != null ? "빠른 동타 " + m + " · " + Patterns.HandName(hand) + " " + name : "동타 " + m;
                    for (int k = 0; k < m; k++)
                    {
                        Note note = notes[unit.Start + k];
                        var pref = new List<int>(slots.Count);
                        for (int q = 0; q < slots.Count; q++) pref.Add(slots[(k + q) % slots.Count]);
                        int slot = st.Pick(pref, note, plan, false);   // 동타는 정한 모양 그대로
                        Propose(note, slot, layout);
                        note.Tier = 2;
                        note.Section = sec;
                        note.Label = note.IsHold ? "홀드" : label;
                        handAt[layout.Hand[slot]] = unit.Time;
                    }
                    plan.MaxTier = Math.Max(plan.MaxTier, 2);
                    lastHand = hand;
                    u++;
                    continue;
                }

                // c) 2키기반 홑음: 손을 번갈아 검지. 그 검지가 덜 쉬었으면 반대 손 검지 → 중지
                {
                    Note note = notes[unit.Start];
                    var pref = new List<int>();
                    if (otherFree)
                        for (int f = 0; f < 4; f++)
                        {
                            if (f < layout.Inner[hand].Count) pref.Add(layout.Inner[hand][f]);
                            if (f < layout.Inner[1 - hand].Count) pref.Add(layout.Inner[1 - hand][f]);
                        }
                    else
                    {
                        pref.AddRange(layout.Inner[hand]);
                        pref.AddRange(layout.Inner[1 - hand]);
                    }
                    // 2키기반은 어떻게든 손속을 끌어올려 검지로 친다 (사용자 규칙 3.0): 회복을 다 기다리지 않고 눌 수만 있으면 그대로
                    int slot = st.Pick(pref, note, plan, false, true);
                    Propose(note, slot, layout);
                    note.Tier = alone ? 1 : 2;
                    note.Section = sec;
                    note.Label = note.IsHold ? "홀드" : alone ? "1키" : "2키 교대";
                    plan.MaxTier = Math.Max(plan.MaxTier, note.Tier);
                    lastHand = layout.Hand[slot];
                    handAt[lastHand] = unit.Time;
                    u++;
                }
            }

            foreach (Note note in notes) if (note.IsHold) plan.Holds++;
        }

        // 동타 덩어리: ChordGapSec 이내로 붙은 입력(전체 폭 ChordSpanSec 이내).
        // narrow면 앞뒤 간격보다 훨씬 좁은 홑음 짝(NarrowChordSec 이하, 앞뒤 간격의 1/4 이하)도 한 동타로 본다 (사용자 규칙 2.9.2).
        static List<Unit> Units(List<Note> notes, FingerOptions o, bool narrow)
        {
            int n = notes.Count;
            var units = new List<Unit>();
            // 3.0.16: 동시입력 간격(5ms) 안으로 쉬지 않고 이어지는 촘촘한 줄이 동타 폭(35ms)을 넘으면(16음 · 70ms 안), 그 줄만 한 덩어리
            //  (CROWN 29.9초: 3.1ms 간격 15음이 12 + 3으로, 32.5초 2.9ms 13음이 앞 5.9ms 음들과 섞여 잘려 한 손이 9음 ×2회.
            //   지퍼는 오른손 8 + 왼손 7로 손마다 쓸기)
            var tightEnd = new int[n];
            for (int s = 0; s < n; s++)
            {
                tightEnd[s] = -1;
                if (s > 0 && notes[s].Time - notes[s - 1].Time <= o.SimulGapSec + 1e-9) continue;
                int e = s;
                while (e + 1 < n && notes[e + 1].Time - notes[e].Time <= o.SimulGapSec + 1e-9) e++;
                double w = notes[e].Time - notes[s].Time;
                if (e - s + 1 >= 3 && e - s + 1 <= 16 && w > o.ChordSpanSec + 1e-9 && w <= 2 * o.ChordSpanSec + 1e-9) tightEnd[s] = e;
            }
            for (int i = 0; i < n;)
            {
                int j = i + 1;
                if (tightEnd[i] >= 0) j = tightEnd[i] + 1;
                else
                    while (j < n && tightEnd[j] < 0 && notes[j].Time - notes[j - 1].Time <= o.ChordGapSec && notes[j].Time - notes[i].Time <= o.ChordSpanSec) j++;
                units.Add(new Unit { Start = i, Count = j - i, Time = notes[i].Time });
                i = j;
            }
            if (!narrow || !(o.NarrowChordSec > o.ChordGapSec)) return units;
            var merged = new List<Unit>(units.Count);
            for (int u = 0; u < units.Count; u++)
            {
                Unit cur = units[u];
                while (u + 1 < units.Count && NarrowJoin(notes, cur, units[u + 1], o)) { cur.Count += units[u + 1].Count; u++; }
                merged.Add(cur);
            }
            return merged;
        }

        // 홑음 a와 바로 뒤 홑음 b를 한 동타(짝)로 볼지: 둘 사이가 NarrowChordSec 이하이고 a 앞·b 뒤 간격의 1/4 이하,
        // 폭이 동타 폭(ChordSpanSec) 안, 홀드 없음. 이미 동타인 덩어리에 1키를 붙이지는 않는다 (빠른 동타+1키는 롤)
        static bool NarrowJoin(List<Note> notes, Unit a, Unit b, FingerOptions o)
        {
            if (a.Count != 1 || b.Count != 1) return false;
            int aEnd = a.Start + a.Count - 1, bEnd = b.Start + b.Count - 1;
            double g = notes[b.Start].Time - notes[aEnd].Time;
            if (notes[bEnd].Time - notes[a.Start].Time > o.ChordSpanSec + 1e-9) return false;
            double before = a.Start > 0 ? notes[a.Start].Time - notes[a.Start - 1].Time : double.PositiveInfinity;
            double after = bEnd + 1 < notes.Count ? notes[bEnd + 1].Time - notes[bEnd].Time : double.PositiveInfinity;
            bool quarter = g <= o.NarrowChordSec + 1e-9 && g * 4 <= before + 1e-9 && g * 4 <= after + 1e-9;
            // 3.0.21: NarrowHalfSec(21ms) 이하면 앞뒤 간격의 절반까지 (박 나눔이 정확히 절반인 짝도 들게 0.6ms 여유)
            bool half = o.NarrowHalfSec > 0 && g <= o.NarrowHalfSec + 1e-9 && g * 2 <= before + 0.0006 && g * 2 <= after + 0.0006;
            if (!quarter && !half) return false;
            for (int k = a.Start; k <= bEnd; k++) if (notes[k].IsHold) return false;
            return true;
        }

        static double UnitEnd(List<Note> notes, Unit u) { return notes[u.Start + u.Count - 1].Time; }

        // 2키기반 설정의 2키 구간 손 (3.0.14, 사용자 "2키기반일때 한손으로 과도하게 치는게 좀 있고", "Little Rabbit and Deliverance 334~344타일처럼
        //  생긴구간은 오른손 동타 오른 검지 왼검지 오른손 동타 식으로 쳐야해"): 이어지는 2키 동작들(홑음·2~4동타, 홀드 없음)의 손을 한꺼번에 고른다.
        //  기본은 동작마다 손 번갈아(2키기반 규칙).
        //  - 동타 바로 옆(한 손가락 회복 안)에 홑음이 붙으면 한 동작 "오른손 동타 + 왼손 1키" (사용자 3.0.14): 동타 주손, 그 홑음은 반대 손 — 박 자리와 상관없이.
        //  - 그 밖의 동타는 예전 규칙: 이어지는 동타(0.4초 안)는 박 칸 손(16분이면 0.75·박 오른손, 0.25·반박 왼손), 홀로 있는 동타는 정박 오른손 · 엇박 왼손
        //    (3.0.1), 정박 동타는 오른손 (3.0.10).
        //  - 정박 홑음은 주손 (3.0.10) — 이웃에 엇박 음이 있을 때만 (모든 음이 정박인 4분 줄은 박 자리가 뜻이 없다: 777 Remix가 다 오른손이던 것).
        //    박 칸 손(0.75·박 오른손, 0.25·반박 왼손)은 살짝.
        //  같은 손이 이어 칠 수밖에 없으면 간격이 넓은 곳(검지가 다 쉰 곳)에서. 손속(50ms)·검지 회복의 절반 안에 같은 손은 안 된다.
        //  예: 동타(0.25) → 0.75 → 박 → 동타(0.25) 줄 = 오 동타 → 오 검 → 왼 검 → 오 동타 (예전 왼 동타 → 오 → 오 → 왼 동타).
        const double TkSame = 1.0, TkSameShort = 5.0, TkChordOff = 6.0, TkOnBeatOff = 3.0, TkWindowOff = 0.3, TkChainFree = 0.5;
        static void TwoKeyHands(List<Note> notes, List<Unit> units, int a, int b, int main, Layout layout, FingerOptions o, double[] handAt,
            int lastHand, double prevEnd, int[] pref)
        {
            int n = b - a + 1;
            const double INF = 1e18;
            var noHand = new[] { double.NegativeInfinity, double.NegativeInfinity };
            // 동작마다 손 비용
            var unary = new double[n, 2];
            int[] eighthWant = EighthChordHands(notes, units, a, b, main, o);
            Func<int, bool> single = k => k >= 0 && k < units.Count && units[k].Count == 1 && !notes[units[k].Start].IsHold;
            Func<int, bool> offBeat = k => { double x = notes[units[k].Start].Beat; return !double.IsNaN(x) && !OnBeat(x); };
            for (int i = 0; i < n; i++)
            {
                int k = a + i;
                Unit un = units[k];
                double bt = notes[un.Start].Beat;
                int want = -1;          // 동타가 바라는 손
                double wantCost = TkChordOff;
                bool onBeatMatters = false;
                if (un.Count > 1)
                {
                    bool chain = (k > 0 && units[k - 1].Count > 1 && un.Time - UnitEnd(notes, units[k - 1]) < ChordAlternateSec)
                        || (k + 1 < units.Count && units[k + 1].Count > 1 && units[k + 1].Time - UnitEnd(notes, un) < ChordAlternateSec);
                    double fs = o.FingerSecOf(main);
                    bool closeSingle = (single(k - 1) && un.Time - UnitEnd(notes, units[k - 1]) < fs - 1e-9)
                        || (single(k + 1) && units[k + 1].Time - UnitEnd(notes, un) < fs - 1e-9);
                    if (chain)
                    {
                        want = ChainHand(notes, units, k, 0, units.Count - 1, main, layout, o, noHand);
                        if (want < 0) { want = main; wantCost = TkChainFree; }
                        if (UnitOnBeat(notes, un)) { want = main; wantCost = TkChordOff; }      // 3.0.10 정박 동타는 오른손
                    }
                    else if (closeSingle) want = main;
                    else
                    {
                        want = ChainHand(notes, units, k, 0, units.Count - 1, main, layout, o, noHand, true);
                        if (UnitOnBeat(notes, un)) want = main;
                        if (want < 0) want = main;
                    }
                    if (eighthWant[i] >= 0) { want = eighthWant[i]; wantCost = TkChordOff; }
                }
                else
                {
                    onBeatMatters = !double.IsNaN(bt) && OnBeat(bt)
                        && ((k > 0 && un.Time - UnitEnd(notes, units[k - 1]) < ChordAlternateSec && offBeat(k - 1))
                         || (k + 1 < units.Count && units[k + 1].Time - un.Time < ChordAlternateSec && offBeat(k + 1)));
                }
                for (int h = 0; h < 2; h++)
                {
                    double c = 0;
                    if (layout.Inner[h].Count == 0) c = INF;
                    else if (un.Count > 1) { if (want >= 0 && h != want) c += wantCost; }
                    else
                    {
                        if (onBeatMatters && h != main) c += TkOnBeatOff;
                        int wh = BeatWindowHand(notes[un.Start], main);
                        if (wh >= 0 && h != wh) c += TkWindowOff;
                    }
                    // 앞 구간에서 그 손이 막 쳤으면 안 된다
                    if (un.Time - handAt[h] < o.HandSecOf(h) - 1e-9) c = INF;
                    unary[i, h] = c;
                }
            }
            double halfIdx = 0.5 * o.RecoveryOf(Role.Index);
            // cost[i, p, h]: 동작 i가 손 h, 앞 동작이 손 p (p = 2는 앞 동작 없음/구간 밖)
            var cost = new double[n, 3, 2];
            var back = new int[n, 3, 2];
            for (int i = 0; i < n; i++) for (int p = 0; p < 3; p++) for (int h = 0; h < 2; h++) { cost[i, p, h] = INF; back[i, p, h] = -1; }
            Func<int, int, double, double> sameCost = (i, h, last) =>
            {
                double gap = units[a + i].Time - last;
                if (gap < o.HandSecOf(h) - 1e-9 || gap < halfIdx - 1e-9) return INF;
                return gap >= o.FingerSecOf(h) - 1e-9 ? TkSame : TkSameShort;
            };
            for (int h = 0; h < 2; h++)
            {
                double c = unary[0, h];
                if (lastHand == h) c += sameCost(0, h, prevEnd);
                int p0 = lastHand >= 0 ? lastHand : 2;
                cost[0, p0, h] = Math.Min(cost[0, p0, h], c);
            }
            for (int i = 1; i < n; i++)
            {
                double endPrev = UnitEnd(notes, units[a + i - 1]);
                double endPrev2 = i >= 2 ? UnitEnd(notes, units[a + i - 2]) : prevEnd;
                for (int pp = 0; pp < 3; pp++)
                    for (int p = 0; p < 2; p++)
                    {
                        double c0 = cost[i - 1, pp, p];
                        if (c0 >= INF) continue;
                        for (int h = 0; h < 2; h++)
                        {
                            double c = c0 + unary[i, h];
                            if (c >= INF) continue;
                            if (p == h)
                            {
                                double sc = sameCost(i, h, endPrev);
                                if (sc >= INF) continue;
                                c += sc;
                            }
                            else if (pp == h)
                            {
                                // 두 동작 앞이 같은 손: 손속·검지 회복의 절반
                                double gap = units[a + i].Time - endPrev2;
                                if (gap < o.HandSecOf(h) - 1e-9 || gap < halfIdx - 1e-9) continue;
                            }
                            if (c < cost[i, p, h]) { cost[i, p, h] = c; back[i, p, h] = pp; }
                        }
                    }
            }
            double best = INF; int bp = -1, bh = -1;
            for (int p = 0; p < 3; p++) for (int h = 0; h < 2; h++) if (cost[n - 1, p, h] < best) { best = cost[n - 1, p, h]; bp = p; bh = h; }
            if (best >= INF)
            {
                for (int i = 0; i < n; i++) pref[a + i] = -1;
                return;
            }
            for (int i = n - 1; i >= 0; i--)
            {
                pref[a + i] = bh;
                int pp = back[i, bp, bh];
                bh = bp; bp = pp;
                if (i > 0 && (bh < 0 || bh > 1)) { for (int j = 0; j < i; j++) pref[a + j] = -1; break; }
            }
        }

        // 8분 칸 동타 줄에 엇박 동타가 섞이면 8분 칸(박·반박) 동타 = 주손, 엇박(0.25·0.75 등) 동타 = 부손 (3.0.21, 사용자 인페르노 186~229
        //  "정박 동타사이에 엇박 동타가 섞인거고 손속도 충분하니까 주손으로 정박처리하고 부손으로 엇박 처리"). 0.4초 안으로 이어지는 2~4동타 줄에서
        //  8분 칸 동타끼리 주손 한 손가락 회복(122ms) 넘게 떨어져 있고 엇박 동타가 하나라도 있을 때만. 예전엔 반박 동타가 박 칸 손(왼손)이라
        //  박·반박을 번갈아 치다가 엇박 동타가 끼면 같은 손이 73ms 만에 다시 쳤다. 반환: a..b 동작마다 바라는 손 (-1 = 이 규칙 아님)
        static int[] EighthChordHands(List<Note> notes, List<Unit> units, int a, int b, int main, FingerOptions o)
        {
            var want = new int[b - a + 1];
            for (int i = 0; i < want.Length; i++) want[i] = -1;
            Func<int, bool> chord = k => units[k].Count >= 2 && units[k].Count <= 4;
            for (int s = a; s <= b;)
            {
                if (!chord(s)) { s++; continue; }
                int e = s;
                while (e + 1 <= b && chord(e + 1) && units[e + 1].Time - units[e].Time < ChordAlternateSec) e++;
                int eighth = 0, off = 0;
                bool ok = true;
                double lastEighth = double.NegativeInfinity;
                for (int k = s; k <= e && ok; k++)
                {
                    double bt = notes[units[k].Start].Beat;
                    if (double.IsNaN(bt) || HighBeat(notes[units[k].Start])) { ok = false; break; }
                    if (Math.Abs(bt * 2 - Math.Round(bt * 2)) < 0.04)
                    {
                        if (units[k].Time - lastEighth < o.FingerSecOf(main) - 1e-9) ok = false;
                        lastEighth = units[k].Time;
                        eighth++;
                    }
                    else off++;
                }
                // 엇박 동타는 드문드문 (8분 칸 동타의 1/3 이하): 박마다 반박·0.75·박이 이어지는 16분 동타 줄(BIKE, 3.0.10 "엇박 왼손 동타는 놔두고")은 예전대로
                if (ok && off >= 1 && eighth >= 4 && off * 3 <= eighth)
                    for (int k = s; k <= e; k++)
                    {
                        double bt = notes[units[k].Start].Beat;
                        want[k - a] = Math.Abs(bt * 2 - Math.Round(bt * 2)) < 0.04 ? main : 1 - main;
                    }
                s = e + 1;
            }
            return want;
        }

        // 박 안 위치로 정하는 손 (3.0.5, 지퍼 GEARS OF FATE 키뷰어 3335음, 지퍼는 왼손 주손이라 좌우를 바꿈):
        //  박 직전 16분(0.69)부터 박 뒤 32분(0.19 앞)까지 = 주손(오른손), 0.19 ~ 0.69 (0.25·반박·0.625) = 부손(왼손).
        //  지퍼는 이 칸대로 92~95% (정박 오 363·왼 31, 반박 왼 378·오 30, 0.75 오 367·왼 77). 박을 모르면 -1.
        //  → 4키 흐름은 박 직전 16분이 주손 머리, 박이 주손 꼬리(검지), 0.25가 부손 머리, 반박이 부손 꼬리.
        // 고BPM 박 칸 (3.0.17, 지퍼 QuomodocunquizE CROWN 320 BPM, 사용자 "이건 bpm차이라서 고bpm일때 저패턴이면 이렇게 하는걸로 하자"):
        //  16분이 1200 BPM 이상(곡 BPM 300 이상)이면 박 칸을 16분 한 칸 앞당긴다 — 정박·0.25 = 주손, 반박·0.75 = 부손,
        //  4구간 흐름은 정박이 주손 머리(중지) → 0.25 주손 검지 → 반박 부손 중지 → 0.75 부손 검지. (GEARS 241 BPM은 0.75·정박이 주손)
        //  지퍼 CROWN: 4음 덩어리 정박 오 119/120 · 반박 왼 21/22, 1280 BPM 16분 줄도 정박 = 오른손 중지.
        internal const double HighSixteenthSec = 0.050;
        internal static bool HighBeat(Note n) { return n != null && n.BeatSec > 0 && n.BeatSec / 4 <= HighSixteenthSec + 1e-9; }
        // 손을 정할 때 쓰는 박 자리: 고BPM이면 0.25박 앞당긴 자리
        internal static double PhaseBeat(Note n) { return HighBeat(n) ? n.Beat - 0.25 : n.Beat; }
        internal static int BeatWindowHand(Note n, int main) { return BeatWindowHand(PhaseBeat(n), main); }
        static int ZonePhaseOf(Note n) { return HighBeat(n) ? 0 : ZonePhase; }

        internal static int BeatWindowHand(double beat, int main)
        {
            if (double.IsNaN(beat) || double.IsInfinity(beat)) return -1;
            double fr = beat - Math.Floor(beat);
            return fr >= BeatWindowMain || fr < BeatWindowOff ? main : 1 - main;
        }
        internal const double BeatWindowMain = 0.69, BeatWindowOff = 0.19;

        // 정박 = 박의 정수 자리 (3.0.10, 2키 구간 홑음·2~4동타는 주손). 박을 모르면 false
        internal static bool OnBeat(double beat)
        {
            if (double.IsNaN(beat) || double.IsInfinity(beat)) return false;
            double fr = beat - Math.Floor(beat);
            return fr < OnBeatTol || fr > 1 - OnBeatTol;
        }
        const double OnBeatTol = 0.02;

        // 동타는 음 하나라도 정박이면 정박 (박 앞에서 펼쳐 치는 동타·박 직전 좁은 짝: 퀘모 .969 → .997 → 1.024, Sentinel .917 → 1.0)
        static bool UnitOnBeat(List<Note> notes, Unit unit)
        {
            for (int k = unit.Start; k < unit.Start + unit.Count; k++) if (OnBeat(notes[k].Beat)) return true;
            return false;
        }
        // 4구간 흐름의 박 위상: 16분 칸 A(= 박×4)에서 자리 = (A + ZonePhase) mod 4. 1이면 박 직전 16분이 주손 머리 (3.0.5)
        const int ZonePhase = 1;

        // 동타가 이어지는 곳(바로 앞이나 뒤 동작도 0.4초 안의 동타)의 손 (사용자 규칙 2.9.2):
        //  양손 동타는 정박(박의 앞자리) = 주손(오른손), 엇박 = 부손(왼손).
        //  박 칸은 이웃 동타와의 박 간격으로 정한다: 8분(반 박)이면 정수 박이 정박·반 박이 엇박, 16분이면 1/4박 칸의 짝수 자리가 정박.
        //  박을 모르거나, 칸이 8분·16분이 아니거나(4분 이상·셋잇단), 동타가 5개 이상이면 -1 (예전처럼 번갈아).
        //  정한 손이 손가락 회복 안쪽에서 막 움직였고 반대 손이 더 쉬었으면 반대 손 (한 손이 몰아치지 않게).
        // anyNeighbor: 2키기반 동타 (사용자 규칙 3.0.1: 동타가 이어지지 않아도 정박 오른손 · 엇박 왼손).
        //  이웃 동타가 없으면 바로 앞·뒤 동작(홑음이어도)과의 박 간격으로 칸을 정한다.
        static int ChainHand(List<Note> notes, List<Unit> units, int k, int lo, int hi, int main, Layout layout, FingerOptions o, double[] handAt,
            bool anyNeighbor = false)
        {
            Unit unit = units[k];
            if (unit.Count < 2 || unit.Count > 4) return -1;
            double bt = notes[unit.Start].Beat;
            if (double.IsNaN(bt)) return -1;
            double db = double.PositiveInfinity;
            if (k > lo && units[k - 1].Count >= 2 && unit.Time - units[k - 1].Time < ChordAlternateSec)
                db = Math.Min(db, bt - notes[units[k - 1].Start].Beat);
            if (k < hi && units[k + 1].Count >= 2 && units[k + 1].Time - unit.Time < ChordAlternateSec)
                db = Math.Min(db, notes[units[k + 1].Start].Beat - bt);
            if (anyNeighbor && double.IsPositiveInfinity(db))
            {
                if (k > lo && unit.Time - units[k - 1].Time < ChordAlternateSec) db = Math.Min(db, bt - notes[units[k - 1].Start].Beat);
                if (k < hi && units[k + 1].Time - unit.Time < ChordAlternateSec) db = Math.Min(db, notes[units[k + 1].Start].Beat - bt);
            }
            int cls = Patterns.Snap(db);
            double q = cls == 8 ? 0.5 : cls == 16 ? 0.25 : 0;
            if (q == 0) return -1;
            double x = bt / q;
            if (Math.Abs(x - Math.Round(x)) > 0.15) return -1;   // 칸에 안 맞는 자리
            // 박 안 위치로 손 (3.0.5): 8분은 정박 주손 · 반박 부손 그대로, 16분은 박 직전(0.75)·박 = 주손, 0.25·반박 = 부손
            int bh = BeatWindowHand(notes[unit.Start], main);
            if (layout.Inner[bh].Count == 0) return -1;
            double t = unit.Time;
            if (t - handAt[bh] < o.FingerSecOf(bh) && handAt[1 - bh] < handAt[bh] && layout.Inner[1 - bh].Count > 0) return 1 - bh;
            return bh;
        }

        // ---- 일직선 질주 (사용자 규칙, 2.9) ----
        //  같은 간격으로 3~8개가 이어지고 앞뒤가 그 간격의 1.4배 이상 비는 홑음 묶음. 2키기반으로 어려운 곳만.
        //  0.4초 안에 같은 크기 묶음이 이어지면 한 줄(train)로 보고, 손가락이 회복할 수 있는 가장 적은 키 수를 고른다.
        //   3연타: 느리면 1 2 (왼손 검지 → 오른손 중지·검지), 빠르면 3 3 (묶음마다 손 바꿔 약·중·검), 매우 빠르면 12키
        //          (오 소약중 / 오 검·엄지2 / 왼 소약중 / 왼 검·엄지2 를 돌아가며)
        //   4연타: 4키 (오 중·검, 왼 중·검) → 8키 (묶음마다 손 바꿔 소약중검) → 16키 (손가락 4 / 엄지·손날 4 를 손마다 돌아가며)
        //   5연타: 오 약중검 → 왼 중검 / 6연타: 오 약중검 → 왼 약중검 / 7연타: 오 소약중검 → 왼 약중검 / 8연타: 오 소약중검 → 왼 소약중검
        //  손 안은 롤 방식 순서(밖안이면 밖→안), 주손(오른손) 먼저. 같은 손이 이어 치는 음은 롤(손속 제한 없이 같은 손).
        //  떼는 시각은 손마다 같게 → 키뷰어 레인이 밖→안으로 짧아진다.
        sealed class Burst { public int A, B, Level, Index; }

        static List<Burst> FindBursts(List<Unit> units, List<Note> notes, FingerOptions o, bool[] four)
        {
            var list = new List<Burst>();
            int c = units.Count;
            for (int k = 0; k + 2 < c;)
            {
                if (units[k].Count != 1 || units[k + 1].Count != 1) { k++; continue; }
                double g = units[k + 1].Time - units[k].Time;
                int e = k + 1;
                while (e + 1 < c && units[e + 1].Count == 1 && Math.Abs((units[e + 1].Time - units[e].Time) / g - 1) <= 0.12) e++;
                int n = e - k + 1;
                double before = k > 0 ? units[k].Time - units[k - 1].Time : double.PositiveInfinity;
                double after = e + 1 < c ? units[e + 1].Time - units[e].Time : double.PositiveInfinity;
                bool hard = false, hold = false, angled = false;
                for (int q = k; q <= e; q++) { hard |= four[q]; hold |= notes[units[q].Start].IsHold; }
                // 질주는 일직선(180°)으로 이어지는 연타 (사용자 규칙 2.9.2). 꺾인 각도로 공이 돌면 트릴이다. 각도를 모르면 질주로 본다
                for (int q = k + 1; q <= e && o.Trills; q++) angled |= Angled(notes[units[q].Start]);
                // 질주도 4키기반 빠르기(타일 BPM이 기준을 넘는 간격)인 묶음만 (사용자 규칙 3.0)
                if (n >= 3 && n <= 8 && g < o.FingerSec && o.FourKeyGap(g) && before >= g * 1.4 && after >= g * 1.4 && hard && !hold && !angled)
                {
                    list.Add(new Burst { A = k, B = e });
                    k = e + 1;
                }
                else k++;
            }
            // 같은 크기 묶음이 0.4초 안에 이어지면 한 줄: 묶음 시작 사이 간격(가장 짧은 것)으로 키 수를 정한다
            for (int i = 0; i < list.Count;)
            {
                int j = i, size = list[i].B - list[i].A + 1;
                while (j + 1 < list.Count && list[j + 1].B - list[j + 1].A + 1 == size
                    && units[list[j + 1].A].Time - units[list[j].B].Time < ChordAlternateSec) j++;
                double period = double.PositiveInfinity;
                for (int q = i; q < j; q++) period = Math.Min(period, units[list[q + 1].A].Time - units[list[q].A].Time);
                int level = 0;
                double inner = double.PositiveInfinity;   // 묶음 안 음 간격
                for (int q = i; q <= j; q++) inner = Math.Min(inner, units[list[q].A + 1].Time - units[list[q].A].Time);
                // 2키기반 설정은 6·8키도 회복의 절반까지 당겨 써서 12·16키보다 먼저 (3.0.14 사용자 "손속 안넘으면 그걸 우선으로")
                double recF = o.TwoKeyRuns ? 0.5 : 1.0;
                if (size == 3)
                    level = period >= o.RecoveryOf(Role.Middle) ? 0 : 2 * period >= recF * o.RecoveryOf(Role.Ring) ? 1 : 2;
                else if (size == 4)
                    level = period >= o.RecoveryOf(Role.Middle) ? 0 : 2 * period >= recF * o.RecoveryOf(Role.Pinky) ? 1 : 2;
                if (level > 0 && (size == 3 || size == 4) && TwoKeyLevel0(o, size, period, inner, 1.0)) level = 0;
                for (int q = i; q <= j; q++) { list[q].Level = level; list[q].Index = q - i; }
                i = j + 1;
            }
            return list;
        }

        // 2키기반 질주는 3키·4키(주손 2음 롤 → 부손)로 칠 수 있으면 3키·4키 (3.0.8, PP67 GEARS OF FATE 2키기반: 32분 3음·4음을 3키·4키로).
        //  같은 손가락은 회복의 절반까지 당겨 쓰고(2키기반 구간 규칙과 같은 기준), 한 손이 롤을 치고 다음 머리까지 (size-1)음이 손속 안이어야 한다
        //  (피포피포 148초 21.7ms 트릴이 3키로 손속에 걸리던 것). 그보다 빠른 곳의 6·8·12·16키는 4키기반과 같은 계산
        static bool TwoKeyLevel0(FingerOptions o, int size, double period, double g, double margin)
        {
            return o.TwoKeyRuns && period >= 0.5 * o.RecoveryOf(Role.Middle) * margin - 1e-9 && (size - 1) * g >= o.HandSec - 1e-9;
        }

        // 묶음의 음마다 칠 키 (차례대로)
        static List<int> BurstKeys(Layout layout, Burst bu, int size, int main, RollStyle style, bool twoKey, out string name)
        {
            int off = 1 - main;
            var keys = new List<int>();
            if (size == 3 && bu.Level == 0 && twoKey)
            {
                // 2키기반 질주 (3.0.8, PP67): 주손 중지 → 검지 롤, 그다음 부손 검지 (2 1)
                keys.AddRange(HandSeq(layout, main, 2, style));
                keys.AddRange(HandSeq(layout, off, 1, style));
                name = "3연타 2 1 (3키)";
            }
            else if (size == 3 && bu.Level == 0)
            {
                // 1 2 (사용자 답): 부손(왼손) 검지 1 → 주손(오른손) 2 (밖안이면 중지 → 검지)
                keys.AddRange(HandSeq(layout, off, 1, style));
                keys.AddRange(HandSeq(layout, main, 2, style));
                name = "3연타 1 2 (3키)";
            }
            else if (size == 3 && bu.Level == 1)
            {
                int h = bu.Index % 2 == 0 ? main : off;
                keys.AddRange(HandSeq(layout, h, 3, style));
                name = "3연타 3 3 (6키)";
            }
            else if (size == 3)
            {
                // 12키: 묶음마다 손을 바꿔 오 소약중 → 왼 소약중 → 오 검·엄지2 → 왼 검·엄지2 (손마다 두 묶음에 한 번)
                Role[][] groups = { new[] { Role.Pinky, Role.Ring, Role.Middle }, new[] { Role.Index, Role.Thumb1, Role.Thumb2 } };
                int g = bu.Index % 4;
                int h = g % 2 == 0 ? main : off;
                // 엄지 묶음은 검지 → 엄지 → 엄지2 (3.0.14 엄지는 검지 뒤, 3.0.21: 자리 순서로 엄지2 → 엄지 → 검이던 것)
                if (g / 2 == 1) foreach (Role r in groups[1]) { int s = layout.SlotOf[h, (int)r]; if (s >= 0) keys.Add(s); }
                else keys.AddRange(Ordered(layout, h, groups[g / 2], style));
                name = "3연타 12키";
            }
            else if (size == 4 && bu.Level == 0)
            {
                keys.AddRange(HandSeq(layout, main, 2, style));
                keys.AddRange(HandSeq(layout, off, 2, style));
                name = "4연타 4키";
            }
            else if (size == 4 && bu.Level == 1)
            {
                keys.AddRange(HandSeq(layout, bu.Index % 2 == 0 ? main : off, 4, style));
                name = "4연타 8키";
            }
            else if (size == 4)
            {
                // 16키 (사용자 규칙 3.0, 고수 밖안 영상): 한 손이 8키를 밖→안으로 다 쓸고 나서 반대 손
                // (소 → 손날2 → 약 → 손날1 → 중 → 엄지2 → 엄지 → 검). 4연타 묶음 하나가 그 반쪽이라 묶음마다 손가락이 들어간다.
                //  묶음 차례: 주손 바깥 반 → 주손 안쪽 반 → 부손 바깥 반 → 부손 안쪽 반
                int g = bu.Index % 4;
                int h = g < 2 ? main : off;
                keys.AddRange(Sweep(layout, h, g % 2 == 0 ? 0 : 4, 4));
                name = "4연타 16키";
            }
            else
            {
                // 5 = 오3 왼2, 6 = 오3 왼3, 7 = 오4 왼3, 8 = 오4 왼4
                int a = (size + 1) / 2;
                keys.AddRange(HandSeq(layout, main, a, style));
                keys.AddRange(HandSeq(layout, off, size - a, style));
                name = size + "연타 " + size + "키";
            }
            return keys;
        }

        // 16키 한 손 쓸기 순서 (사용자 규칙 3.0, 고수 밖안 영상: 소지 → 약지·손날 → 중지·손날 → 엄지 둘 → 검지)
        internal static readonly Role[] Sweep8 = { Role.Pinky, Role.Palm2, Role.Ring, Role.Palm1, Role.Middle, Role.Thumb2, Role.Thumb1, Role.Index };

        // 손 h의 쓸기 순서에서 from번째부터 count개 (없는 키는 빼고)
        internal static List<int> Sweep(Layout l, int h, int from, int count)
        {
            var r = new List<int>();
            for (int i = from; i < from + count && i < Sweep8.Length; i++) { int s = l.SlotOf[h, (int)Sweep8[i]]; if (s >= 0) r.Add(s); }
            return r;
        }

        // 손 h의 그 역할 키들을 롤 방식 순서로 (없는 키는 빼고)
        internal static List<int> Ordered(Layout l, int h, Role[] roles, RollStyle style)
        {
            var r = new List<int>();
            foreach (Role role in roles) { int s = l.SlotOf[h, (int)role]; if (s >= 0) r.Add(s); }
            bool inOut = InOut(h, style);
            r.Sort((a, b) =>
            {
                int c = Layout.SpatialRank(l.Roles[a]).CompareTo(Layout.SpatialRank(l.Roles[b]));
                return inOut ? c : -c;
            });
            return r;
        }

        static void AssignBurst(List<Note> notes, List<Unit> units, Burst bu, Layout layout, FingerOptions o, State st, Plan plan, int main)
        {
            int size = bu.B - bu.A + 1;
            string name;
            List<int> keys = BurstKeys(layout, bu, size, main, o.Style, o.TwoKeyRuns, out name);
            int sec = BurstBase + bu.A;
            int prevHand = -1, runId = -1;
            plan.Bursts++;
            for (int k = 0; k < size; k++)
            {
                Note note = notes[units[bu.A + k].Start];
                int want = k < keys.Count ? keys[k] : -1;
                var pref = new List<int>();
                if (want >= 0) pref.Add(want);
                int h = want >= 0 ? layout.Hand[want] : main;
                foreach (int s in keys) if (!pref.Contains(s) && layout.Hand[s] == h) pref.Add(s);
                foreach (int s in layout.ByPriority[h]) if (!pref.Contains(s)) pref.Add(s);
                foreach (int s in layout.ByPriority[1 - h]) if (!pref.Contains(s)) pref.Add(s);
                int slot = st.Pick(pref, note, plan, false);
                Propose(note, slot, layout);
                int hand = layout.Hand[slot];
                note.Tier = (size == 3 || size == 4) ? size * (bu.Level == 0 ? 1 : bu.Level == 1 ? 2 : 4) : size;
                note.Section = sec;
                note.Burst = true;
                // 4연타가 8키·16키로 늘어난 질주만 와이퍼로 뗀다 (사용자 규칙 3.0.1)
                note.Wiper = size == 4 && bu.Level >= 1;
                note.Label = "질주 " + name + " · " + Patterns.HandName(hand) + " " + Patterns.RoleName(layout.Roles[slot]);
                // 바로 앞 질주 묶음을 같은 손이 끝냈으면 이 묶음 첫 음도 그 롤의 이어짐 (16키: 한 손이 두 묶음을 이어 쓸기)
                if (k == 0 && bu.A > 0)
                {
                    Note prev = notes[units[bu.A - 1].Start];
                    if (prev.Burst && prev.Hand == hand && note.Time - prev.Time < o.FingerSec && !prev.IsHold && !note.IsHold)
                    {
                        runId = prev.RollId >= 0 ? prev.RollId : BurstRollBase + units[bu.A - 1].Start;
                        prev.RollId = runId;
                        note.RollId = runId;
                        note.RollTail = true;
                        prevHand = hand;
                        continue;
                    }
                }
                // 같은 손이 이어 치는 음은 롤 (손속 제한 없이 같은 손)
                if (hand == prevHand)
                {
                    Note prev = notes[units[bu.A + k - 1].Start];
                    if (runId < 0) { runId = BurstRollBase + units[bu.A + k - 1].Start; prev.RollId = runId; }
                    note.RollId = runId;
                    note.RollTail = true;
                }
                else runId = -1;
                prevHand = hand;
            }
            plan.MaxTier = Math.Max(plan.MaxTier, 4);
        }

        // ---- 폭타 (3.0.7, 지퍼 Hello (BPM) 2024 키뷰어. 지퍼는 왼손 주손이라 좌우를 바꿔 오른손 주손으로 옮김) ----
        //  폭타 = 음 간격이 BarrageGapSec(31ms) 이하로 BarrageMinNotes(12)개 넘게 이어지고 평균 간격이 BarrageAvgSec(25ms) 이하인 4키기반 구간.
        //  지퍼는 손을 덩어리째 번갈아 치고, 덩어리 음 수만큼 그 손의 키를 쓴다 (우선순위 앞에서 n개를 밖→안으로):
        //   4음 소약중검(8키) · 5음 +엄지(10키) · 6음 +엄지2(12키) · 7음 +손날1(14키) · 8음 +손날2(16키, 8키 쓸기).
        //  덩어리는 박 칸: D = BarrageBlockSec(60ms)에 가장 가까운 1/2^n박 (2024는 1/8박 = 59ms).
        //  손마다 키 수 K = 가까운 폭타들(BarrageClusterSec 안) 중 가장 빽빽한 칸 D의 음 수 (4~8).
        //  두 칸(2D)의 음이 K 이하면 두 칸을 한 덩어리, 넘으면 한 칸씩 (그래도 넘으면 반 칸씩).
        //  지퍼: 22초 4048 BPM 셋잇단(근처 최고 4음/칸) → 3음씩 8키, 125초 같은 셋잇단(근처 8096 BPM 8음/칸) → 6음씩 12키,
        //  127초 4048 BPM 줄 → 8음씩 16키, 129초 8096 셋잇단 → 6음씩 12키, 145초 5음 묶음 → 10키, 89초 16ms 줄 → 4음씩.
        //  사용자 "지퍼처럼 바꿔" (2026-12-06): 폭타 구간에서는 일직선 질주·각도 트릴·비트 짝 규칙보다 먼저.
        //  첫 덩어리는 주손 (지퍼는 폭타를 늘 주손부터). 같은 키는 BarrageReuseSec(115ms, 지퍼는 모든 손가락 117~133ms) 넘게 쉬고 다시,
        //  칸 덩어리로는 같은 손이 그 안에 돌아오면 8음(16키 쓸기)으로 키운다 (지퍼 PUS 72.9초). 4음 이상 덩어리는 와이퍼, 레인 50ms.
        sealed class Barrage { public int A, B, First, Last, K, MaxBlock, NeedK; public bool ByBeat; public double D, T0; }

        // 음 i가 든 칸 번호 (칸 크기 = D × scale; 박을 알면 박 단위, 모르면 초 단위)
        static long BlockOf(Note n, Barrage br, double scale)
        {
            // 박 단위면 0.01박 앞까지는 다음 칸 (3.0.16: 박 계산이 조금 밀려 정박 음이 앞 칸에 들던 것, CROWN 36.19초)
            double x = br.ByBeat ? (n.Beat + 0.01) / (br.D * scale) : (n.Time - br.T0) / (br.D * scale) + 1e-4;
            return (long)Math.Floor(x);
        }

        static List<Barrage> FindBarrages(List<Unit> units, List<Note> notes, FingerOptions o, bool[] four, bool[] skip)
        {
            var list = new List<Barrage>();
            int c = units.Count;
            // 폭타에 넣을 수 있는 묶음: 4키기반, 8음 이하, 홀드 없음. 아닌 묶음(큰 동타·홀드)은 그 자리에서만 폭타를 끊는다
            // (3.0.8: 예전엔 구간 안에 하나만 있어도 구간 전체를 뺐다 → 777 33초처럼 한 손 묶음 6키·8키로 쳐서 동타 뒤 홑음이 약지·중지)
            var can = new bool[c];
            for (int k = 0; k < c; k++)
            {
                // 3.0.16: 동타 폭보다 넓게 퍼진 촘촘한 줄(Units의 5ms 줄 덩어리)은 동타가 아니라 폭타 음 (8음이 넘어도)
                bool spread = units[k].Count > 8 && notes[units[k].Start + units[k].Count - 1].Time - units[k].Time > o.ChordSpanSec + 1e-9;
                can[k] = !skip[k] && four[k] && (units[k].Count <= 8 || spread);
                for (int q = 0; q < units[k].Count && can[k]; q++) if (notes[units[k].Start + q].IsHold) can[k] = false;
            }
            for (int a = 0; a < c;)
            {
                if (!can[a]) { a++; continue; }
                int b = a;
                while (b + 1 < c && can[b + 1] && units[b + 1].Time - notes[units[b].Start + units[b].Count - 1].Time <= o.BarrageGapSec + 1e-9) b++;
                int first = units[a].Start, last = units[b].Start + units[b].Count - 1, cnt = last - first + 1;
                bool ok = cnt >= o.BarrageMinNotes && (notes[last].Time - notes[first].Time) / (cnt - 1) <= o.BarrageAvgSec + 1e-9;
                if (ok)
                {
                    var br = new Barrage { A = a, B = b, First = first, Last = last, T0 = notes[first].Time };
                    // 칸 크기: 박 길이를 알면 BarrageBlockSec에 가장 가까운 1/2^n박
                    double db = notes[last].Beat - notes[first].Beat, dt = notes[last].Time - notes[first].Time;
                    if (!double.IsNaN(db) && !double.IsInfinity(db) && db > 0.05 && dt > 0)
                    {
                        double beatSec = dt / db, f = 1.0, best = double.PositiveInfinity;
                        for (int e = 0; e <= 7; e++)
                        {
                            double fr = 1.0 / (1 << e), d = Math.Abs(fr * beatSec - o.BarrageBlockSec);
                            if (d < best) { best = d; f = fr; }
                        }
                        br.ByBeat = true; br.D = f;
                    }
                    else { br.ByBeat = false; br.D = o.BarrageBlockSec; }
                    var cntBlock = new Dictionary<long, int>();
                    for (int i = first; i <= last; i++)
                    {
                        long k = BlockOf(notes[i], br, 1.0);
                        int v; cntBlock.TryGetValue(k, out v); cntBlock[k] = v + 1;
                    }
                    foreach (int v in cntBlock.Values) br.MaxBlock = Math.Max(br.MaxBlock, v);
                    // 같은 손이 BarrageReuseSec 안에 돌아오지 않으려면 덩어리에 몇 음이 필요한지 (손이 두 덩어리마다 돌아온다)
                    var gs = new List<double>();
                    for (int i = first + 1; i <= last; i++) gs.Add(notes[i].Time - notes[i - 1].Time);
                    gs.Sort();
                    double med = Math.Max(1e-4, gs[gs.Count / 2]);
                    br.NeedK = (int)Math.Ceiling(o.BarrageReuseSec / (2 * med) - 1e-9);
                    list.Add(br);
                }
                a = b + 1;
            }
            // 가까운 폭타끼리 같은 키 수 (가장 빽빽한 칸 기준, 4~8).
            // 칸 덩어리로는 같은 손이 BarrageReuseSec 안에 돌아오면 8음(16키 쓸기)까지 키운다 (지퍼 PUS 72.9초 4800 BPM = 한 손 8키 쓸기)
            for (int i = 0; i < list.Count;)
            {
                int j = i, mx = list[i].MaxBlock, need = list[i].NeedK;
                while (j + 1 < list.Count && notes[list[j + 1].First].Time - notes[list[j].Last].Time < o.BarrageClusterSec) { j++; mx = Math.Max(mx, list[j].MaxBlock); need = Math.Max(need, list[j].NeedK); }
                int k = Math.Max(4, Math.Min(8, mx));
                if (need > k) k = 8;
                for (int q = i; q <= j; q++) list[q].K = k;
                i = j + 1;
            }
            return list;
        }

        // 음 [i, j]를 칸(D × scale)으로 나눠 덩어리로: 칸의 음이 K 이하면 한 덩어리, 넘으면 반 칸으로
        static void BarrageChunks(List<Note> notes, int i, int j, Barrage br, double scale, List<int[]> chunks)
        {
            int s = i;
            while (s <= j)
            {
                long blk = BlockOf(notes[s], br, scale);
                int e = s;
                while (e + 1 <= j && BlockOf(notes[e + 1], br, scale) == blk) e++;
                int n = e - s + 1;
                if (n <= br.K) chunks.Add(new[] { s, e });
                else if (scale > 0.13) BarrageChunks(notes, s, e, br, scale / 2, chunks);
                else for (int q = s; q <= e; q += br.K) chunks.Add(new[] { q, Math.Min(e, q + br.K - 1) });
                s = e + 1;
            }
        }

        // 손 h의 키: 우선순위(검 > 중 > 약 > 소 > 엄지 > 엄지2 > 손날1 > 손날2) 앞에서 덩어리 음 수만큼을 밖→안(16키 쓸기 순서)으로.
        //  그 키를 누를 시각(press[q], 밖→안 차례)에 BarrageReuseSec만큼 쉬지 않았으면 쉰 키(우선순위 순, 없으면 가장 오래 쉰 키)로 바꾼다
        static List<int> BarrageKeys(Layout layout, int h, double[] press, double[] lastUse, double reuse)
        {
            return BarrageKeys(layout, h, press, lastUse, s => reuse);
        }

        static List<int> BarrageKeys(Layout layout, int h, double[] press, double[] lastUse, Func<int, double> reuseOf)
        {
            int n = press.Length;
            var pr = layout.ByPriority[h];
            List<int> keys = layout.HandSet(h, n);   // 7음 덩어리 = 손가락 4 + 엄지 + 손날 둘 (3.0.15)
            Comparison<int> bySweep = (x, y) => Array.IndexOf(Sweep8, layout.Roles[x]).CompareTo(Array.IndexOf(Sweep8, layout.Roles[y]));
            for (int iter = 0; iter < 4; iter++)
            {
                keys.Sort(bySweep);
                int bad = -1;
                for (int q = 0; q < keys.Count; q++) if (press[q] - lastUse[keys[q]] < reuseOf(keys[q]) - 1e-9) { bad = q; break; }
                if (bad < 0) break;
                int repl = -1;
                foreach (int s in pr) if (!keys.Contains(s) && press[bad] - lastUse[s] >= reuseOf(s) - 1e-9) { repl = s; break; }
                if (repl < 0)
                {
                    double best = lastUse[keys[bad]];
                    foreach (int s in pr) if (!keys.Contains(s) && lastUse[s] < best) { best = lastUse[s]; repl = s; }
                }
                if (repl < 0) break;
                keys[bad] = repl;
            }
            keys.Sort(bySweep);
            return keys;
        }

        // 2키기반 설정의 폭타 덩어리 (3.0.14, 사용자 "2키기반일때 6키나 8키나 12키나 16키 사용하는 구간에서 3키나 4키 6키나 8키 폭타로 넘겼을때
        //  손속 안넘으면 그걸 우선으로 해", "2키폭타로 손속을 넘으면 4키 폭타 … 8키 … 16키, 셋잇단은 3 6 12"): 손마다 n음 덩어리로 번갈아,
        //  n = 2(4키) → 4(8키) → 8(16키), 셋잇단은 3(6키) → 6(12키) 중 손속 안인 가장 작은 것. 같은 손은 덩어리 끝에서 다음 덩어리 머리까지 손 간격,
        //  같은 키는 그 손가락 회복의 절반 (2키기반 규칙). 같이 누르는 음은 한 덩어리에. 맞는 n이 없으면 null (예전 칸 덩어리)
        static List<int[]> LadderChunks(List<Note> notes, int first, int last, Layout layout, FingerOptions o)
        {
            var gb = new List<double>();
            for (int i = first + 1; i <= last; i++)
            {
                double db = notes[i].Beat - notes[i - 1].Beat;
                if (notes[i].Time - notes[i - 1].Time > o.SimulGapSec && db > 1e-6) gb.Add(db);
            }
            gb.Sort();
            int cls = gb.Count > 0 ? Patterns.Snap(gb[gb.Count / 2]) : 0;
            int[] sizes = cls > 0 && cls % 3 == 0 ? new[] { 3, 6 } : new[] { 2, 4, 8 };
            foreach (int n in sizes)
            {
                if (layout.ByPriority[0].Count < n || layout.ByPriority[1].Count < n) break;
                var ch = new List<int[]>();
                for (int s0 = first; s0 <= last;)
                {
                    int e = Math.Min(last, s0 + n - 1);
                    while (e + 1 <= last && notes[e + 1].Time - notes[e].Time <= o.SimulGapSec + 1e-9 && e - s0 + 1 < 8) e++;
                    ch.Add(new[] { s0, e });
                    s0 = e + 1;
                }
                // 끝에 혼자 남은 한 음은 앞 덩어리에
                if (ch.Count >= 2 && ch[ch.Count - 1][1] == ch[ch.Count - 1][0] && ch[ch.Count - 2][1] - ch[ch.Count - 2][0] + 2 <= 8) { ch[ch.Count - 2][1] = last; ch.RemoveAt(ch.Count - 1); }
                // 손가락 회복: 덩어리 음 수만큼 우선순위 앞 키 중 가장 느린 손가락
                int maxLen = 0;
                foreach (int[] c in ch) maxLen = Math.Max(maxLen, c[1] - c[0] + 1);
                double rec = 0;
                foreach (int s in layout.HandSet(0, maxLen)) rec = Math.Max(rec, 0.5 * o.RecoveryOf(layout.Roles[s]));
                bool ok = true;
                for (int c = 2; c < ch.Count && ok; c++)
                {
                    int[] me = ch[c], pv = ch[c - 2];
                    if (notes[me[0]].Time - notes[pv[1]].Time < o.HandSec - 1e-9) ok = false;
                    for (int q = 0; ok && q <= me[1] - me[0] && pv[0] + q <= pv[1]; q++)
                        if (notes[me[0] + q].Time - notes[pv[0] + q].Time < rec - 1e-9) ok = false;
                }
                if (ok) return ch;
            }
            return null;
        }

        static void AssignBarrage(List<Note> notes, Barrage br, Layout layout, FingerOptions o, State st, Plan plan, int main, double[] handAt)
        {
            List<int[]> ladder = o.TwoKeyRuns ? LadderChunks(notes, br.First, br.Last, layout, o) : null;
            var chunks = ladder ?? new List<int[]>();
            if (ladder == null) BarrageChunks(notes, br.First, br.Last, br, 2.0, chunks);
            // 1~2음 덩어리는 이웃 덩어리에 붙인다 (3.0.8: 칸 경계에 걸린 한두 음이 따로 손을 바꿔 "폭타 2키"로 2키 교대처럼 보이던 것).
            //  더 가까운 쪽(음 사이 간격이 짧은 쪽)에, 합쳐서 8음 이하일 때만
            for (int c = 0; c < chunks.Count && ladder == null; c++)
            {
                int[] me = chunks[c];
                if (me[1] - me[0] + 1 > 2 || chunks.Count < 2) continue;
                int[] pv = c > 0 ? chunks[c - 1] : null, nx = c + 1 < chunks.Count ? chunks[c + 1] : null;
                double gp = pv != null && pv[1] - pv[0] + 1 + me[1] - me[0] + 1 <= 8 ? notes[me[0]].Time - notes[pv[1]].Time : double.PositiveInfinity;
                double gn = nx != null && nx[1] - nx[0] + 1 + me[1] - me[0] + 1 <= 8 ? notes[nx[0]].Time - notes[me[1]].Time : double.PositiveInfinity;
                if (double.IsPositiveInfinity(gp) && double.IsPositiveInfinity(gn)) continue;
                if (gp <= gn) { pv[1] = me[1]; chunks.RemoveAt(c); c--; }
                else { nx[0] = me[0]; chunks.RemoveAt(c); c--; }
            }
            // 같이 누르는 음(SimulGapSec 안)은 한 덩어리로: 경계에 걸리면 앞 덩어리에 붙인다 (앞 덩어리가 8음이면 그대로)
            for (int c = 0; c + 1 < chunks.Count && ladder == null; c++)
            {
                int[] a = chunks[c], bb = chunks[c + 1];
                while (bb[0] <= bb[1] && a[1] - a[0] + 1 < 8 && notes[bb[0]].Time - notes[a[1]].Time <= o.SimulGapSec + 1e-9) { a[1]++; bb[0]++; }
                if (bb[0] > bb[1]) { chunks.RemoveAt(c + 1); c--; }
            }
            // 폭타 끝 2~4동타는 따로 한 덩어리 → 반대 손 동타 (3.0.14 사용자 "8키로 와이퍼 한후 동타나올때 한손 6키로 처리하는데 이건 반대손 동타로
            //  처리하게 해줘": 끝 동타가 1~2음 덩어리로 앞 쓸기 덩어리에 붙어 한 손 4키 쓸기 + 동타 = 6키가 됐다)
            int endChord = -1;
            if (chunks.Count > 1 && ladder == null)
            {
                // 마지막 덩어리가 이미 정박·반박에서 시작하는 2~4음(폭 25ms 안)이면 그대로 끝 동타 (3.0.18, CROWN 247.0박)
                int[] lc = chunks[chunks.Count - 1];
                int lm = lc[1] - lc[0] + 1;
                double lbx = notes[lc[0]].Beat * 2;
                double hs0 = Math.Max(o.HandSecOf(0), o.HandSecOf(1));
                bool free0 = lc[1] + 1 >= notes.Count || notes[lc[1] + 1].Time - notes[lc[1]].Time >= hs0 - 1e-9;
                if (lm >= 2 && lm <= 4 && !double.IsNaN(lbx) && Math.Abs(lbx - Math.Round(lbx)) < 0.04 && free0
                    && notes[lc[1]].Time - notes[lc[0]].Time <= o.NarrowChordSec + 1e-9) endChord = lc[0];
            }
            if (endChord < 0 && chunks.Count > 0 && ladder == null)
            {
                int[] lastCh = chunks[chunks.Count - 1];
                // 동타 = 끝에서 같이 누르는 음들(SimulGapSec 안), 그 앞 간격은 그 두 배보다 넓어야 (빽빽한 폭타 줄 자체는 동타가 아니다)
                int e = lastCh[1], s0 = e;
                while (s0 - 1 >= lastCh[0] && notes[s0].Time - notes[s0 - 1].Time <= o.SimulGapSec + 1e-9) s0--;
                int m = e - s0 + 1;
                bool apart = s0 - 1 >= lastCh[0] && notes[s0].Time - notes[s0 - 1].Time > 2 * o.SimulGapSec;
                // 반대 손(끝 덩어리 앞 덩어리를 친 손)이 한 손 간격을 쉬었고, 동타 뒤 한 손 간격 안에 다음 음이 없을 때만 (손 속도 초과가 생기지 않게)
                double hs = Math.Max(o.HandSecOf(0), o.HandSecOf(1));
                bool rested = lastCh[0] - 1 < 0 || notes[s0].Time - notes[lastCh[0] - 1].Time >= hs - 1e-9;
                bool free = e + 1 >= notes.Count || notes[e + 1].Time - notes[e].Time >= hs - 1e-9;
                if (m >= 2 && m <= 4 && apart && rested && free && s0 - lastCh[0] >= 2) { lastCh[1] = s0 - 1; chunks.Add(new[] { s0, e }); endChord = s0; }
                else
                {
                    // 정박·반박에 떨어지는 끝 2~4음(폭 25ms 안)도 끝 동타 (3.0.18, 사용자 "12키폭타후 2키동타 반대손으로 2동타",
                    //  CROWN 247.0박: 1/32박 폭타 뒤 15.6ms 짝 → 지퍼 반대 손 검중. 예전엔 마지막 덩어리에 붙어 16키 + 엄지만 두 개)
                    int s1 = -1;
                    for (int q = e - 1; q >= Math.Max(lastCh[0] + 2, e - 3); q--)
                    {
                        double bx = notes[q].Beat * 2;
                        if (!double.IsNaN(bx) && Math.Abs(bx - Math.Round(bx)) < 0.04) { s1 = q; break; }
                    }
                    if (s1 >= 0)
                    {
                        int m1 = e - s1 + 1;
                        bool narrow = notes[e].Time - notes[s1].Time <= o.NarrowChordSec + 1e-9;
                        bool rested1 = notes[s1].Time - notes[lastCh[0] - 1 >= 0 ? lastCh[0] - 1 : lastCh[0]].Time >= hs - 1e-9 || lastCh[0] == 0;
                        if (m1 >= 2 && m1 <= 4 && narrow && free && rested1) { lastCh[1] = s1 - 1; chunks.Add(new[] { s1, e }); endChord = s1; }
                    }
                }
            }
            // 첫 덩어리는 주손(오른손) (지퍼는 폭타를 늘 주손부터: 2024 17·21·66·89·119·123·125·129초, 앞 음 손과 상관없이).
            // 주손이 손속 안쪽(HandSec)에서 막 쳤으면 부손
            int h = main;
            Note prev = br.First > 0 ? notes[br.First - 1] : null;
            if (prev != null && prev.Hand == main && notes[br.First].Time - prev.Time < o.HandSecOf(main) - 1e-9 && layout.ByPriority[1 - main].Count > 0) h = 1 - main;
            if (layout.ByPriority[h].Count == 0) h = 1 - h;
            int sec = BarrageBase + br.A;
            plan.Barrages++;
            // 키마다 마지막으로 누른 시각 (폭타 바로 앞 0.3초의 음까지)
            var lastUse = new double[layout.Count];
            for (int s = 0; s < layout.Count; s++) lastUse[s] = double.NegativeInfinity;
            for (int i = br.First - 1; i >= 0 && notes[br.First].Time - notes[i].Time < 0.3; i--)
                if (notes[i].Slot >= 0) lastUse[notes[i].Slot] = Math.Max(lastUse[notes[i].Slot], notes[i].Time);
            foreach (int[] ch in chunks)
            {
                int n = ch[1] - ch[0] + 1;
                var press = new double[Math.Min(n, layout.ByPriority[h].Count)];
                for (int q = 0; q < press.Length; q++) press[q] = notes[ch[0] + q].Time;
                // 고BPM(곡 300 이상)은 같은 키를 90ms부터 다시 쓴다 (3.0.18, 지퍼 CROWN 46.1~46.5초: 12키 폭타를 손날 없이 100ms마다 같은 키로.
                //  115ms를 기다리면 손날로 넘어가 16키가 됐다)
                double reuse = HighBeat(notes[ch[0]]) ? Math.Min(o.BarrageReuseSec, HighBarrageReuseSec) : o.BarrageReuseSec;
                // 끝 동타는 회복의 절반만 쉬었으면 그 손 검중(약·소) 그대로 (지퍼 CROWN 247.0박: 반대 손 검중)
                List<int> keys = ladder != null || ch[0] == endChord ? BarrageKeys(layout, h, press, lastUse, s => 0.5 * o.RecoveryOf(layout.Roles[s]))
                    : BarrageKeys(layout, h, press, lastUse, reuse);
                bool wholeChord = ch[1] > ch[0];
                for (int q = ch[0] + 1; q <= ch[1] && wholeChord; q++) wholeChord = notes[q].Time - notes[q - 1].Time <= o.SimulGapSec + 1e-9;
                if (ch[0] == endChord) keys.Sort((x, y) => Layout.SpatialRank(layout.Roles[x]).CompareTo(Layout.SpatialRank(layout.Roles[y])));   // 끝 동타는 안 → 밖 (검 → 중)
                else if (ladder != null && wholeChord) keys.Reverse();   // 동타는 안 → 밖 (사용자 규칙 3.0.8)
                int id = BarrageRollBase + ch[0];
                for (int q = 0; q < n; q++)
                {
                    Note note = notes[ch[0] + q];
                    var pref = new List<int>();
                    if (keys.Count > 0) pref.Add(keys[q % keys.Count]);
                    foreach (int s in keys) if (!pref.Contains(s)) pref.Add(s);
                    foreach (int s in layout.ByPriority[h]) if (!pref.Contains(s)) pref.Add(s);
                    foreach (int s in layout.ByPriority[1 - h]) if (!pref.Contains(s)) pref.Add(s);
                    int slot = st.Pick(pref, note, plan, false);
                    Propose(note, slot, layout);
                    note.Tier = 2 * Math.Max(n, 1);
                    note.Section = sec;
                    note.Burst = true;
                    note.Barrage = true;
                    // 4음 이상 덩어리는 와이퍼로 뗀다 (지퍼 16키: 소·손날2 150ms → 엄지·검 50ms, 바깥을 오래. 질주 8키·16키와 같게)
                    note.Wiper = n >= 4;
                    lastUse[slot] = note.Time;
                    note.RollId = id;
                    note.RollTail = q > 0;
                    note.Label = "폭타 " + (2 * n) + "키 · " + Patterns.HandName(layout.Hand[slot]) + " " + Patterns.RoleName(layout.Roles[slot]);
                }
                handAt[h] = Math.Max(handAt[h], notes[ch[1]].Time);
                if (layout.ByPriority[1 - h].Count > 0) h = 1 - h;
            }
            int maxN = 0;
            foreach (int[] ch in chunks) maxN = Math.Max(maxN, ch[1] - ch[0] + 1);
            plan.MaxTier = Math.Max(plan.MaxTier, ladder != null ? 2 * maxN : 2 * br.K);
        }

        // ---- 각도 트릴 (사용자 규칙 2.9.2) ----
        //  트릴 = 꺾인 각도(90°·45°·30°·60° …)로 공이 돌면서 같은 간격으로 이어지는 빠른 홑음 연타 (3개 이상, 2키기반으로 어려운 곳).
        //  일직선(180°)은 질주, 동타는 동타 규칙이라 섞지 않는다 (동타·홀드가 나오면 트릴이 끊긴다).
        //  박 나눔으로 3음(셋잇단 계열: 12·24·48·96비트)과 4음(그 밖. 박을 모르면 4음)으로 나눠 박에 맞춰 묶고,
        //  묶음 하나를 질주 3연타 / 4연타처럼 친다. 빠르기(손가락 회복)에 따라
        //   3음: 3키(왼 검지 → 오 중·검) → 6키(묶음마다 손 바꿔 약중검) → 12키(오 소약중 / 왼 소약중 / 오 검·엄지2 / 왼 검·엄지2)
        //   4음: 4키(오 중·검 → 왼 중·검) → 8키(묶음마다 손 바꿔 소약중검) → 16키(손가락 4 / 엄지·손날 4)
        //  묶음 차례는 박에 붙인다 (박의 짝수 번째 묶음이 오른손 차례). 한 키씩 각자 타일 시각에, 같은 손이 이어 치는 음은 롤.
        //  짝 타법(24·32비트 동타 모양)은 쓰지 않는다. 묶음마다 손을 바꿔도 손속이 못 따라가면(사람 손 밖) 예전처럼 동시입력.
        sealed class TrillRun { public int A, B, Size, Level, Class; public bool OnBeat; }

        // 앞 타일에서 꺾여 들어온 음 (일직선·미드스핀·각도 모름이 아님)
        static bool Angled(Note n) { return !double.IsNaN(n.Angle) && n.Angle > 0.5 && Math.Abs(n.Angle - 180) > 3; }

        static bool Single(List<Unit> units, List<Note> notes, bool[] taken, int k)
        {
            return units[k].Count == 1 && !taken[k] && !notes[units[k].Start].IsHold;
        }

        static List<TrillRun> FindTrills(List<Unit> units, List<Note> notes, FingerOptions o, bool[] eligible, bool[] taken)
        {
            var list = new List<TrillRun>();
            int c = units.Count;
            for (int k = 0; k + 2 < c;)
            {
                if (!Single(units, notes, taken, k) || !Single(units, notes, taken, k + 1) || !Angled(notes[units[k + 1].Start])) { k++; continue; }
                double g = units[k + 1].Time - units[k].Time;
                // 바로 앞 동작과 트릴 간격보다 훨씬 촘촘하게 붙은 음(앞 묶음의 끝)에서는 트릴을 시작하지 않는다 (3.0.5: 동타 → 32분 → 32분 쓸기의 끝)
                if (k > 0 && units[k].Time - units[k - 1].Time < g * 0.75) { k++; continue; }
                int e = k + 1;
                while (e + 1 < c && Single(units, notes, taken, e + 1) && Angled(notes[units[e + 1].Start])
                    && Math.Abs((units[e + 1].Time - units[e].Time) / g - 1) <= 0.12) e++;
                //  3.0.21: 동타 → 세 음 → 동타 (동타 머리에서 트릴 간격으로 첫 음, 또는 동타 끝 음에 바짝 붙은 첫 음)는 트릴로 치지 않는다:
                //  첫 음은 동타+1키 롤 꼬리, 나머지 두 음은 반대 손 (He He He 256~265 · 1201~ "5키동타질주" = 오 약중 → 오 검 → 왼 중 → 왼 검,
                //  사용자 규칙). 긴 트릴(32분 트릴 사이 동타)은 그대로 트릴
                if (k > 0 && e - k + 1 <= 3 && units[k - 1].Count > 1 && (e + 1 >= c || units[e + 1].Count > 1)
                    && (units[k].Time - UnitEnd(notes, units[k - 1]) < g * 0.75 || Math.Abs(units[k].Time - units[k - 1].Time - g) <= 0.12 * g)) { k++; continue; }
                bool hot = false;
                for (int q = k; q <= e; q++) hot |= eligible[q];
                // 트릴도 4키기반 빠르기인 연타만 (사용자 규칙 3.0)
                TrillRun tr = e - k + 1 >= 3 && g > 1e-6 && g < o.FingerSec && o.FourKeyGap(g) && hot ? MakeTrill(units, notes, o, k, e, g) : null;
                if (tr != null) { list.Add(tr); k = e + 1; }
                else k++;
            }
            return list;
        }

        const double TrillFourMargin = 1.25;

        static TrillRun MakeTrill(List<Unit> units, List<Note> notes, FingerOptions o, int a, int b, double g)
        {
            int cls = Patterns.Snap(notes[units[a + 1].Start].Beat - notes[units[a].Start].Beat);
            bool onBeat = cls > 0;
            for (int q = a; q <= b && onBeat; q++) if (double.IsNaN(notes[units[q].Start].Beat)) onBeat = false;
            int size = onBeat && cls % 3 == 0 ? 3 : 4;
            // 세 음뿐인 트릴은 4음 묶음의 앞 세 칸(중 검 중)이 아니라 질주 3연타처럼 친다 (3.0.2, GEARS OF FATE 첫 음이 중지이던 것)
            if (b - a + 1 == 3) { size = 3; onBeat = false; }
            // 같은 키는 3·4키면 묶음마다, 6·8키면 두 묶음마다, 12·16키면 네 묶음마다 돌아온다
            double period = size * g;
            // 4음 트릴 4키(한 손이 두 음씩)는 중지 회복에 25% 여유가 있을 때만 (3.0.5, 지퍼 GEARS OF FATE: 32분 31ms 트릴은
            //  4키로도 회복이 겨우 맞지만 반 박씩 한 손으로 소약중검 쓸기 = 8키)
            //  2키기반 설정은 4키에 여유를 두지 않고, 6·8키도 회복의 절반으로 12·16키보다 먼저 (3.0.14 사용자 "손속 안넘으면 그걸 우선으로")
            double recF = o.TwoKeyRuns ? 0.5 : 1.0;
            int level = period >= o.RecoveryOf(Role.Middle) * (size == 4 ? TrillFourMargin : 1.0) ? 0
                : 2 * period >= recF * o.RecoveryOf(size == 3 ? Role.Ring : Role.Pinky) ? 1 : 2;
            if (level > 0 && TwoKeyLevel0(o, size, period, g, 1.0)) level = 0;
            // 한 묶음짜리 트릴(앞뒤로 한 손가락 회복 넘게 빔)은 같은 키를 그 뒤까지 다시 안 쓰니 12·16키로 늘리지 않는다 — 한 손 약중검 / 소약중검
            //  (3.0.15, 사용자 "저BPM에서 검지+엄지 2키만으로 3동타 하나를 처리할때가 있어": ASGORE (zsry Remix) 162초 20ms 3음이 326ms마다
            //  소약중 → 검+엄지+엄지2로 쳐졌다)
            if (level == 2 && b - a + 1 <= size)
            {
                double before = a > 0 ? units[a].Time - UnitEnd(notes, units[a - 1]) : double.PositiveInfinity;
                double after = b + 1 < units.Count ? units[b + 1].Time - UnitEnd(notes, units[b]) : double.PositiveInfinity;
                if (before >= o.FingerSec - 1e-9 && after >= o.FingerSec - 1e-9) level = 1;
            }
            // 묶음마다 손을 바꾸면 한 손의 롤 끝에서 다음 롤 머리까지 (size+1)음. 손속이 못 따라가면 트릴로 치지 않는다
            if (level > 0 && (size + 1) * g < o.HandSec - 1e-9) return null;
            // 한 묶음에 다 들어가는 짧은 트릴은 박 칸으로 나누지 않고 첫 음부터 한 손 쓸기 (3.0.5, 지퍼 GEARS OF FATE 87초 32분 4음 = 왼 소약중검)
            if (level > 0 && b - a + 1 <= size) onBeat = false;
            // 2키기반 3키·4키 트릴은 첫 음부터 묶음: 머리 손이 2음 롤(중 → 검)로 시작 (3.0.8, PP67 GEARS OF FATE 86~107초)
            if (level == 0 && o.TwoKeyRuns) onBeat = false;
            return new TrillRun { A = a, B = b, Size = size, Level = level, Class = cls, OnBeat = onBeat };
        }

        // handAt: 손마다 마지막 동작 시각 (순환 방식은 null)
        static void AssignTrill(List<Note> notes, List<Unit> units, TrillRun tr, Layout layout, FingerOptions o, State st, Plan plan, int main, double[] handAt)
        {
            int size = tr.Size;
            // 트릴 첫 음을 칠 손이 손속상 아직 못 치고(바로 앞 동타 등) 반대 손은 칠 수 있으면 트릴 전체의 손 차례를 한 칸 민다
            // (6키부터는 묶음 차례, 4키는 묶음 안 두 손 자리). 3키(왼1 오2)는 그대로
            int flipIdx = 0, flipPos = 0, leadHand = -1;
            // 묶음 차례를 이만큼 밀면 손이 바뀐다 (16키 4음은 한 손이 두 묶음). 3음 12키는 묶음마다 손이 바뀌어 한 칸 (3.0.21: 두 칸 밀어
            //  같은 손 검·엄지·엄지2 묶음이 돼 He He He 65초 3음 트릴이 오 엄지2 → 엄지 → 중, 레인이 거꾸로 보였다)
            int step = tr.Level == 2 && size == 4 ? 2 : 1;
            if (!tr.OnBeat && tr.Level > 0)
            {
                // 박에 맞추지 않은 트릴(짧은 3음 트릴 등)은 첫 묶음 손을 첫 음의 박 안 위치로 (3.0.5, 지퍼 GEARS OF FATE:
                //  32분 3음씩 끊어 치는 곳을 박·박 직전에서 시작하면 오른손, 0.25·반박에서 시작하면 왼손 쓸기)
                int wh = BeatWindowHand(notes[units[tr.A].Start], main);
                long gs = FloorDiv(TrillStep(notes[units[tr.A].Start], tr, 0), size);
                List<int> kw = TrillKeys(layout, tr, (int)(((gs % 4) + 4) % 4), size, main, o);
                if (wh >= 0 && kw.Count > 0 && layout.Hand[kw[0]] != wh && layout.Inner[wh].Count > 0) flipIdx = step;
            }
            if (handAt != null)
            {
                long s0 = TrillStep(notes[units[tr.A].Start], tr, 0);
                long g0 = FloorDiv(s0, size);
                List<int> k0 = TrillKeys(layout, tr, (int)((((g0 + flipIdx) % 4) + 4) % 4), size, main, o);
                int p0 = (int)(s0 - g0 * size);
                double t0 = units[tr.A].Time;
                if (p0 < k0.Count)
                {
                    int h0 = layout.Hand[k0[p0]];
                    bool busy = t0 - handAt[h0] < o.HandSecOf(h0) - 1e-9, otherFree = t0 - handAt[1 - h0] >= o.HandSecOf(1 - h0) - 1e-9;
                    // 한 묶음짜리 트릴(쓸기 한 번)이 이어지면 손가락이 다 쉰 손으로 (3.0.15, 사용자 "777 REMIX 4947번째 타일부터 이어지는 6키질주구간을
                    //  4키기반인데 한손으로 처리": 3음 묶음마다 박 칸 손(0.83박 = 오른손)이라 오른손이 92ms마다 약중검을 되풀이했다 → 오 약중검 → 왼 약중검)
                    if (!busy && tr.Level > 0 && tr.B - tr.A + 1 <= size && t0 - handAt[h0] < o.FingerSecOf(h0) - 1e-9
                        && t0 - handAt[1 - h0] >= o.FingerSecOf(1 - h0) - 1e-9) busy = true;
                    if (busy && otherFree && layout.Inner[1 - h0].Count > 0)
                    {
                        // 16키(4음)는 한 손이 두 묶음을 이어 쓸어서(오·오·왼·왼) 두 묶음을 밀어야 손이 바뀐다
                        if (tr.Level > 0) flipIdx = (flipIdx + step) % 4;
                        else if (size == 4) flipPos = 2;
                        // 2키기반 3키(주손 2 → 부손 1): 첫 음만 비어 있는 손 검지로 치고 그다음 음부터 주손 머리 (3.0.8, PP67 GEARS OF FATE 25초.
                        //  예전엔 앞 동타를 친 손이 롤 머리를 못 쳐서 음마다 반대 손으로 밀리며 트릴 전체가 왼 중 → 왼 검 → 오 검으로 어긋났다)
                        else if (size == 3 && o.TwoKeyRuns && !tr.OnBeat) leadHand = 1 - h0;
                    }
                }
            }
            int tier = size * (tr.Level == 0 ? 1 : tr.Level == 1 ? 2 : 4);
            string name = "트릴 " + size + "음 " + tier + "키";
            int sec = TrillBase + tr.A;
            var keysOf = new Dictionary<int, List<int>>();
            int prevHand = -1, runId = -1;
            plan.Trills++;
            for (int k = tr.A; k <= tr.B; k++)
            {
                Note note = notes[units[k].Start];
                // 박에 맞춘 자리: 박 칸 번호 → 묶음 번호와 묶음 안 자리 (박을 모르면 트릴 첫 음부터 센다)
                long s = TrillStep(note, tr, k - tr.A - (leadHand >= 0 ? 1 : 0));
                long grp = FloorDiv(s, size);
                int pos = (int)(((s - grp * size + flipPos) % size + size) % size);
                int idx = (int)(((grp + flipIdx) % 4 + 4) % 4);
                List<int> keys;
                if (leadHand >= 0 && k == tr.A) keys = HandSeq(layout, leadHand, 1, o.Style);
                else if (!keysOf.TryGetValue(idx, out keys))
                {
                    keys = TrillKeys(layout, tr, idx, size, main, o);
                    // 한 묶음짜리 3음 12키 트릴은 그 손 약 → 중 → 검 (3.0.21: 손 차례를 한 칸 밀면 반대 손 소약중이라 검지가 빠졌다)
                    if (tr.Level == 2 && size == 3 && tr.B - tr.A + 1 <= size && keys.Count > 0) keys = HandSeq(layout, layout.Hand[keys[0]], 3, o.Style);
                    keysOf[idx] = keys;
                }
                if (leadHand >= 0 && k == tr.A) pos = 0;
                int want = pos < keys.Count ? keys[pos] : -1;
                var pref = new List<int>();
                if (want >= 0) pref.Add(want);
                int h = want >= 0 ? layout.Hand[want] : main;
                foreach (int s2 in keys) if (!pref.Contains(s2) && layout.Hand[s2] == h) pref.Add(s2);
                foreach (int s2 in layout.ByPriority[h]) if (!pref.Contains(s2)) pref.Add(s2);
                foreach (int s2 in layout.ByPriority[1 - h]) if (!pref.Contains(s2)) pref.Add(s2);
                int slot = st.Pick(pref, note, plan, false);
                Propose(note, slot, layout);
                int hand = layout.Hand[slot];
                note.Tier = tier;
                note.Section = sec;
                note.Burst = true;
                note.Trill = true;
                note.Wiper = size == 4 && tr.Level >= 1;   // 4음 트릴 8키·16키만 와이퍼 (사용자 규칙 3.0.1)
                note.Label = name + " · " + Patterns.HandName(hand) + " " + Patterns.RoleName(layout.Roles[slot]);
                // 같은 손이 이어 치는 음은 롤 (손속 제한 없이 같은 손)
                if (hand == prevHand)
                {
                    Note prev = notes[units[k - 1].Start];
                    if (runId < 0) { runId = TrillRollBase + units[k - 1].Start; prev.RollId = runId; }
                    note.RollId = runId;
                    note.RollTail = true;
                }
                else runId = -1;
                prevHand = hand;
            }
            plan.MaxTier = Math.Max(plan.MaxTier, tier);
        }

        static long TrillStep(Note note, TrillRun tr, int k)
        {
            // 16비트 4음 트릴은 4구간 흐름처럼 박 직전 16분이 주손 머리 (3.0.5, 지퍼 GEARS OF FATE)
            return tr.OnBeat ? (long)Math.Round(note.Beat * tr.Class / 4.0) + (tr.Size == 4 && tr.Class == 16 ? ZonePhaseOf(note) : 0) : k;
        }

        // 트릴 묶음 하나의 키 = 질주 3연타 / 4연타의 그 빠르기 키
        static List<int> TrillKeys(Layout layout, TrillRun tr, int idx, int size, int main, FingerOptions o)
        {
            string unused;
            return BurstKeys(layout, new Burst { Level = tr.Level, Index = idx }, size, main, o.Style, o.TwoKeyRuns, out unused);
        }

        static long FloorDiv(long a, long b)
        {
            long q = a / b;
            if (a % b != 0 && (a < 0) != (b < 0)) q--;
            return q;
        }

        // ---- 2키기반 / 4키기반 (사용자 규칙 3.0) ----

        // 동작(홑음·동타) 사이 간격이 타일 BPM으로 FourKeyBpm보다 빠른 곳만 4키기반.
        //  2키기반 설정: 1200을 넘으면 4키기반 (그 아래는 어떻게든 손속을 끌어올려 2키기반)
        //  4키기반 설정: 800 이상이면 4키기반, 4키 사이에 낀 구간은 450까지 4키 (3.0.4)
        // 빠른 간격 양쪽 동작을 4키기반으로 하고, 4키기반 사이에 혼자 낀 동작도 4키기반으로 메운다.
        // 질주가 이어지는 동안은 기준의 3/4(4키기반 설정이면 600)까지 느려져도 4키기반을 유지한다 (3.0.2, GEARS OF FATE 61~66초:
        // 723 BPM 셋잇단 사이사이에 4키가 끼는 질주를 2키 ↔ 4키로 자꾸 바꾸지 않게. 밖안은 키 수 전환이 어렵다)
        static bool[] FourKeySpots(List<Unit> units, Layout layout, FingerOptions o, double split)
        {
            int c = units.Count;
            var four = new bool[c];
            for (int k = 1; k < c; k++)
                if (o.FourKeyGap(units[k].Time - units[k - 1].Time)) four[k] = four[k - 1] = true;
            double keep = 60.0 / Math.Min(o.FourKeyBpm, o.FourKeyKeepBpm > 0 ? o.FourKeyKeepBpm : o.FourKeyBpm);
            for (int k = 1; k < c; k++)       // 앞으로 늘리기
                if (!four[k] && four[k - 1] && units[k].Time - units[k - 1].Time <= keep + 1e-9) four[k] = true;
            for (int k = c - 2; k >= 0; k--)  // 뒤로 늘리기
                if (!four[k] && four[k + 1] && units[k + 1].Time - units[k].Time <= keep + 1e-9) four[k] = true;
            for (int k = 1; k + 1 < c; k++)
                if (!four[k] && four[k - 1] && four[k + 1] && units[k + 1].Time - units[k - 1].Time < split) four[k] = true;
            // 4키기반 설정: 앞뒤가 4키인 구간은 동작 간격이 모두 FourKeyFillBpm보다 빠르면 4키 그대로 (3.0.4,
            // GEARS OF FATE 69~73초·179~183초: 4키 사이 3~4초 동안 홑음 → 좁은 짝이 482 BPM. 4키기반으로 치던 손이 잠깐 2키로 바꾸지 않게)
            if (o.FourKeyFillBpm > 0)
            {
                double fill = 60.0 / o.FourKeyFillBpm;
                int k = 0;
                while (k < c)
                {
                    if (four[k]) { k++; continue; }
                    int s = k;
                    while (k < c && !four[k]) k++;            // [s, k) = 2키 구간
                    if (s == 0 || k >= c) continue;           // 앞뒤 모두 4키여야 함
                    bool ok = true;
                    for (int j = s; j <= k && ok; j++) ok = units[j].Time - units[j - 1].Time <= fill + 1e-9;
                    if (ok) for (int j = s; j < k; j++) four[j] = true;
                }
            }
            return four;
        }

        // 2키기반 설정 (3.0.14, 사용자 "2키기반일 때는 손속을 넘지 않는 이상 오른손 동타 + 왼손 1키 이런 식으로", "최대한 손속 끌어쓰면서"):
        //  간격 하나가 아니라 이어지는 빠르기로 4키기반을 정한다: 4간격 평균이 FourKeyBpm(1200)보다 빠르거나, 동작마다 손을 번갈아 칠 때
        //  같은 손이 돌아오는 간격(k → k+2)이 그 손가락 회복의 절반(2키기반 규칙)이나 한 손 간격보다 짧은 곳만 4키기반 흐름.
        //  (예전: 간격 하나라도 1200을 넘으면 4키 → First Town 23초 29ms 짝이 앞뒤가 느린데도 4키기반 밖안이 됐다. 같은 손은 88ms라 2키로 충분)
        //  질주·트릴·폭타는 예전처럼 간격(FourKeySpots)으로 찾는다
        static bool[] TwoKeySpots(List<Unit> units, FingerOptions o, double split)
        {
            int c = units.Count;
            var four = new bool[c];
            for (int k = 0; k + 2 < c; k++)
            {
                double span = units[k + 2].Time - units[k].Time;
                int size = Math.Max(2, Math.Max(units[k].Count, units[k + 2].Count));
                double need = Math.Max(o.HandSec, 0.5 * Rec(size, o));
                if (span < need - 1e-9) four[k] = four[k + 1] = four[k + 2] = true;
            }
            // 손 간격의 절반보다 붙은 두 음은 손 동작 하나로 묶이므로(Strikes의 촘촘한 구간) 4키 흐름으로 (예전처럼). First Town 29ms 짝은 2키
            double dense = (o.HandSecOf(0) + o.HandSecOf(1)) / 4;
            for (int k = 0; k + 1 < c; k++)
                if (units[k + 1].Time - units[k].Time < dense - 1e-6) four[k] = four[k + 1] = true;
            double gap = 60.0 / o.FourKeyBpm;
            for (int k = 0; k + 4 < c; k++)
                if ((units[k + 4].Time - units[k].Time) / 4 < gap - 1e-9)
                    for (int q = k; q <= k + 4; q++) four[q] = true;
            for (int k = 1; k + 1 < c; k++)
                if (!four[k] && four[k - 1] && four[k + 1] && units[k + 1].Time - units[k - 1].Time < split) four[k] = true;
            return four;
        }

        // 그 크기 동작을 2키기반으로 칠 때 쓰는 손가락 중 가장 느린 손가락의 회복
        static double Rec(int size, FingerOptions o)
        {
            if (size <= 2) return o.RecoveryOf(Role.Middle);
            if (size == 3) return o.RecoveryOf(Role.Ring);
            return o.RecoveryOf(Role.Pinky);
        }

        static bool BigNeighbor(List<Unit> units, int u, double w)
        {
            if (u > 0 && units[u - 1].Count >= 5 && units[u].Time - units[u - 1].Time < w) return true;
            if (u + 1 < units.Count && units[u + 1].Count >= 5 && units[u + 1].Time - units[u].Time < w) return true;
            return false;
        }

        // ---- 4키기반 구간: 4구간 흐름 ----

        // 손마다 두 동작 롤: 주손 머리 → 주손 꼬리 → 부손 머리 → 부손 꼬리. 동타도 한 자리를 차지한다.
        //  머리 자리: 홑음 = 바깥 손가락(밖안이면 중지), 2동타 = 약지+중지, 3동타 = 소지+약지+중지
        //  꼬리 자리: 홑음 = 안쪽 손가락(밖안이면 검지), 2동타 = 검지+엄지
        //  → 16비트 4구간, 동타+1키 롤(약중 → 검), 3동타+1키 롤(소약중 → 검), 빠른 2동타(약중 / 검엄)가 한 흐름에서 나온다.
        //  16비트 박 위에 있으면 박에 맞춘다(한 박 = 4구간). 아니면 앞 동작의 반대 손부터 차례로 (동타+1키는 머리 자리에서).
        //  큰 동타(5~8)가 이어지면 동타마다 손을 바꾸고 한 손에 다 담는다.
        //  꼬리는 머리와 한 동작(롤)이라 손속 제한 없이 같은 손 (RollTail).
        //  4키로도 손가락이 회복할 수 없을 만큼 빠르면(간격 < 회복/4) 예전처럼 키 수를 늘린다(사람 손 밖, 동시입력이 묶는다).
        static void Zone(List<Note> notes, List<Unit> units, int a, int b, bool[] roll, Layout layout, FingerOptions o, State st, Plan plan,
            int main, int sec, ref int lastHand, double[] handAt, double[] handChordAt, int[] shapeTurn)
        {
            int count = b - a + 1;
            // 4구간이면 같은 손가락이 4동작마다 돌아온다. 그 간격(중앙값)이 손가락 회복보다 짧으면 사람 손 밖의 빠르기
            var spans = new List<double>();
            for (int k = a; k + 4 <= b; k++) spans.Add(units[k + 4].Time - units[k].Time);
            spans.Sort();
            double span4 = spans.Count > 0 ? spans[spans.Count / 2] : double.PositiveInfinity;
            List<int> cyc = Cycle(layout, 4, main, o.Style);
            // 2키기반 설정은 4구간(손마다 2음)으로 칠 수 있는 데까지: 같은 손가락은 회복의 절반, 손은 3간격 뒤에 다시 (3.0.14 "손속 안넘으면 그걸 우선으로")
            double fastAt = o.TwoKeyRuns ? Math.Max(0.5 * o.RecoveryOf(Role.Middle), 4.0 / 3.0 * o.HandSec) : o.FingerSec;
            if (cyc.Count < 4 || span4 < fastAt - 1e-9)
            {
                var gaps = new List<double>();
                for (int k = a + 1; k <= b; k++) gaps.Add(units[k].Time - units[k - 1].Time);
                gaps.Sort();
                double g = gaps.Count > 0 ? gaps[gaps.Count / 2] : double.PositiveInfinity;
                FastZone(notes, units, a, b, g, layout, o, st, plan, main, sec, ref lastHand, handAt);
                return;
            }

            // 16비트 박 위에 있나 (한 박 4칸에 맞는 동작이 90% 이상)
            int onGrid = 0;
            bool beats = true;
            for (int k = a; k <= b; k++)
            {
                double bt = notes[units[k].Start].Beat;
                if (double.IsNaN(bt)) { beats = false; break; }
                if (Math.Abs(bt * 4 - Math.Round(bt * 4)) < 0.08) onGrid++;
            }
            bool aligned = beats && count >= 3 && onGrid >= 0.9 * count;
            string head = aligned ? "16비트 4구간" : TierLabel(4, o.Style);

            // 시작 손: 앞 동작의 손이 막 움직였으면(손가락 회복 안쪽) 그 반대 손부터. 박에 맞출 때는 두 손 역할을 바꾼다.
            int firstPos = aligned ? Mod4((long)Math.Round(notes[units[a].Start].Beat * 4) + ZonePhaseOf(notes[units[a].Start])) : 0;
            int shift = 0;
            // 박에 맞춘 구간은 박 칸이 손을 정한다 (3.0.5): 구간 전체를 뒤집지 않고, 막 친 손이면 음마다 아래에서 반대 손으로
            if (!aligned && lastHand >= 0 && units[a].Time - handAt[lastHand] < o.FingerSec && layout.Hand[cyc[firstPos]] == lastHand) shift = 2;
            int seqPos = (firstPos + shift) % 4;

            long prevA = long.MinValue;
            int chain3 = -1;   // 빠른 3동타 줄에서 몇 번째 동타인지 (9키·12키 돌리기)
            bool chordRoll = false;
            int prevHand = lastHand, prevK = -1;
            bool prevHead = false;
            // 머리 자리에서 미리 정한 꼬리 모양 (머리+꼬리 한 손 묶음을 손가락 우선순위로 나눔, 사용자 규칙 3.0)
            List<int> pendingTail = null;
            int pendingTailUnit = -1, pendingTailHand = -1;
            string pendingTailName = null;
            int[] sweepEnd = SweepRuns(notes, units, a, b, o);
            // 2키기반 설정은 검엄 동타가 없어 동타 여러개 짝(중약 → 검엄)도 안 쓴다 (3.0.14 사용자 "독립적인 엄+검 동타처리는 없어")
            int[] pairRun = o.TwoKeyRuns ? new int[b - a + 1].Select(x => -1).ToArray() : FastChordPairs(notes, units, a, b, roll, layout, o);
            int pairPhase = 0;
            for (int k = a; k <= b; k++)
            {
                Unit unit = units[k];
                int m = unit.Count;
                double t = unit.Time;
                chordRoll = false;
                bool pairShape = false;
                // 밖안 쓸기 묶음 (3.0.5, 지퍼 GEARS OF FATE 86~88초 "오 소약 동타 → 중 → 검"): 앞뒤보다 촘촘하게 몰린 3~4동작(손가락 3~4개)은
                // 한 손이 바깥 → 안쪽으로 한 번에 쓸어 친다. 손은 첫 동작의 박 안 위치 (박 직전·박 = 오른손, 0.25·반박 = 왼손)
                if (sweepEnd[k - a] > k && pendingTailUnit != k)
                {
                    int e = sweepEnd[k - a];
                    int total = 0;
                    for (int q = k; q <= e; q++) total += units[q].Count;
                    int sh = BeatWindowHand(notes[unit.Start], main);
                    // 2키기반 쓸기는 박 위치와 상관없이 주손 머리 (3.0.8, PP67: 질주·쓸기 머리는 거의 늘 오른손 롤, 끝은 부손이라 다음 질주도 주손).
                    //  주손이 막 쳤으면 아래에서 반대 손
                    if (o.TwoKeyRuns && layout.Inner[main].Count > 0) sh = main;
                    if (sh < 0 || layout.Inner[sh].Count == 0) sh = prevHand >= 0 && layout.Inner[1 - prevHand].Count > 0 ? 1 - prevHand : main;
                    if (t - handAt[sh] < o.HandSecOf(sh) - 1e-9 && t - handAt[1 - sh] >= o.HandSecOf(1 - sh) - 1e-9 && layout.Inner[1 - sh].Count > 0) sh = 1 - sh;
                    List<int> sw = OneHand(layout, sh, total, o.Style);
                    // 2키기반 질주 (3.0.8, PP67 GEARS OF FATE 2키기반 86~95초): 한 손으로 다 쓸지 않고 주손이 동타 + 홑음 하나(약중 → 검)나
                    //  홑음 둘(중 → 검)까지, 나머지 홑음은 부손이 밖안으로 (오 약중 → 오 검 → 왼 검, 오 중 → 오 검 → 왼 중 → 왼 검)
                    int split = -1;
                    List<int> sw2 = null;
                    if (o.TwoKeyRuns && layout.Inner[1 - sh].Count > 0)
                    {
                        int headN = unit.Count > 1 ? unit.Count + 1 : 2, rest = total - headN;
                        double tRest = double.NaN;
                        for (int q = k, c = 0; q <= e && double.IsNaN(tRest); q++) { if (c >= headN) tRest = units[q].Time; c += units[q].Count; }
                        if (rest >= 1 && rest <= 2 && !double.IsNaN(tRest) && tRest - handAt[1 - sh] >= o.HandSecOf(1 - sh) - 1e-9)
                        {
                            sw = OneHand(layout, sh, headN, o.Style);
                            sw2 = HandSeq(layout, 1 - sh, rest, o.Style);
                            split = headN;
                        }
                    }
                    int id = notes[unit.Start].RollId >= 0 ? notes[unit.Start].RollId : StreamRollBase + unit.Start;
                    int id2 = -1;
                    int idx = 0;
                    for (int q = k; q <= e; q++)
                    {
                        Unit uq = units[q];
                        for (int r = 0; r < uq.Count; r++)
                        {
                            Note note = notes[uq.Start + r];
                            bool second = split >= 0 && idx >= split;
                            int hq = second ? 1 - sh : sh;
                            List<int> mine = second ? sw2 : sw;
                            int mi = second ? idx - split : idx;
                            var pref = new List<int>();
                            if (mi < mine.Count) pref.Add(mine[mi]);
                            idx++;
                            // 정한 손가락이 막혔으면 쓸기에 안 쓰는 그 손 키(엄지·손날) 먼저, 뒤에 칠 손가락은 맨 뒤
                            foreach (int s2 in layout.ByPriority[hq]) if (!pref.Contains(s2) && !mine.Contains(s2)) pref.Add(s2);
                            foreach (int s2 in layout.ByPriority[hq]) if (!pref.Contains(s2)) pref.Add(s2);
                            foreach (int s2 in layout.Inner[1 - hq]) if (!pref.Contains(s2)) pref.Add(s2);
                            int slot = st.Pick(pref, note, plan, false, uq.Count == 1);
                            Propose(note, slot, layout);
                            note.Tier = split >= 0 ? total : 4;
                            note.Section = sec;
                            // 음마다 실제로 누른 손가락 이름 (손 묶음 모양은 소약중검 / 약중검)
                            note.Label = note.IsHold ? "홀드" : (split >= 0 ? "2키기반 쓸기 " : "밖안 쓸기 ") + total + " · " + Patterns.HandName(layout.Hand[slot]) + " " + Patterns.RoleName(layout.Roles[slot]);
                            if (!second)
                            {
                                note.RollId = id;
                                note.RollTail = q > k;
                            }
                            else if (sw2.Count > 1)
                            {
                                // 부손 두 음(중 → 검)은 그 손의 롤
                                if (id2 < 0) id2 = StreamRollBase + uq.Start;
                                note.RollId = id2;
                                note.RollTail = mi > 0;
                            }
                            handAt[layout.Hand[slot]] = Math.Max(handAt[layout.Hand[slot]], uq.Time);
                        }
                        if (uq.Count > 1) { plan.Chords++; handChordAt[sh] = uq.Time; }
                    }
                    plan.Rolls++;
                    if (aligned) prevA = Math.Max(prevA, (long)Math.Round(notes[units[e].Start].Beat * 4));
                    int endHand = split >= 0 ? 1 - sh : sh;
                    int swPos = layout.Hand[cyc[0]] == endHand ? 1 : 3;   // 다음 동작은 반대 손 머리부터
                    prevK = e; prevHead = false; prevHand = endHand;
                    seqPos = (swPos + 1) % 4;
                    k = e;
                    continue;
                }
                int pos;
                long curA = long.MinValue;
                if (aligned)
                {
                    long A = (long)Math.Round(notes[unit.Start].Beat * 4);
                    if (A <= prevA) A = prevA + 1;   // 16비트보다 촘촘한 음은 다음 칸으로
                    prevA = A;
                    curA = A;
                    // 16분 칸에서 벗어난 음(셋잇단 등)은 반올림한 칸이 아니라 차례대로 (3.0.5: 박 위상을 바꾸니 Phantigma 103초 1/12박 음이
                    //  막 친 손으로 가서 한 키를 20ms 만에 다시 눌렀다)
                    double bx = notes[unit.Start].Beat * 4;
                    pos = Math.Abs(bx - Math.Round(bx)) < 0.08 || k == a ? Mod4(A + ZonePhaseOf(notes[unit.Start]) + shift) : seqPos;
                    // 동타+1키(이어지든 혼자든)는 그 손 머리 자리에서 시작 (정박 동타 = 오른손 롤, 사용자 규칙 약중 → 검)
                    if (m >= 2 && (roll[k] || ChordHead(units, k, b, o)) && pos % 2 == 1) pos -= 1;
                }
                else
                {
                    pos = seqPos;
                    // 박 안 위치로 손 (3.0.5): 차례로 온 자리가 그 칸의 손이 아니면 그 손 머리부터
                    int wh = BeatWindowHand(notes[unit.Start], main);
                    if (wh >= 0 && layout.Hand[cyc[pos]] != wh) pos = layout.Hand[cyc[0]] == wh ? 0 : 2;
                    if (m >= 2 && (roll[k] || ChordHead(units, k, b, o)) && pos % 2 == 1) pos = wh >= 0 ? pos - 1 : (pos + 1) % 4;   // 동타+1키는 머리 자리에서 시작
                }
                // 앞 머리가 이 동작을 꼬리로 정했으면 그 손 꼬리 자리 (롤은 박 칸보다 우선)
                if (pendingTailUnit == k && pendingTailHand >= 0) pos = layout.Hand[cyc[0]] == pendingTailHand ? 1 : 3;
                int hand = layout.Hand[cyc[pos]];
                bool isHead = pos % 2 == 0;
                bool big = m >= 5 && m <= 8 && BigNeighbor(units, k, o.FingerSec);
                string shape;
                List<int> slots;
                if (big)
                {
                    // 큰 동타가 이어지면 동타마다 손을 바꾼다 (한 손에 네 손가락 + 엄지 + 손날)
                    if (prevHand >= 0 && layout.ByPriority[1 - prevHand].Count >= m) hand = 1 - prevHand;
                    slots = layout.ByPriority[hand].Count >= m ? OneHand(layout, hand, m, o.Style) : ChordSlots(layout, hand, m, o.Style);
                    shape = "큰 동타 " + m + " · " + Patterns.HandName(hand) + " 한 손";
                    pos = layout.Hand[cyc[0]] == hand ? 1 : 3;   // 다음 동작은 반대 손 머리
                    isHead = false;
                }
                else if (m >= 2 && ChordChain(units, k, a, b) && pendingTailUnit == k && pendingTailHand >= 0 && pendingTail != null && pendingTail.Count == m)
                {
                    // 앞 2동타 머리의 꼬리 동타: 같은 손 롤 (2+2 = 약중 → 검엄, 3.0.5 지퍼 GEARS OF FATE 41·301초)
                    hand = pendingTailHand;
                    slots = pendingTail;
                    shape = pendingTailName;
                    pos = layout.Hand[cyc[0]] == hand ? 1 : 3;
                    isHead = false;
                    chain3 = -1;
                    handChordAt[hand] = t;
                }
                else if (m >= 2 && ChordChain(units, k, a, b))
                {
                    // 동타가 0.4초 안에 이어지면 동타마다 손을 번갈아 (사용자 규칙: 4 4). 2동타 기본은 검지+중지,
                    // 같은 손이 회복 전에 다시 동타를 치면 중지+약지 / 검지+엄지 짝을 번갈아.
                    // 바로 앞 동작(동타든 홑음이든)의 반대 손. 그 손이 손속상 아직 못 치면 반대 손
                    if (prevK >= 0 && t - units[prevK].Time < ChordAlternateSec && prevHand >= 0) hand = 1 - prevHand;
                    else if (lastHand >= 0 && prevK < 0 && t - handAt[lastHand] < o.FingerSec) hand = 1 - lastHand;
                    // 양손 동타: 정박(박의 앞자리) 오른손, 엇박 왼손 (사용자 규칙 2.9.2)
                    int bh = ChainHand(notes, units, k, a, b, main, layout, o, handAt);
                    if (bh >= 0) hand = bh;
                    // 16분 동타 짝 머리는 박 칸 손 (3.0.6): 그 손이 한 손 간격(손속)만 쉬었으면 그 손.
                    // (바로 앞 32비트 짝처럼 뒤 단계가 손을 바꾸는 음 때문에 손 차례가 박 칸과 반대로 밀리지 않게, CAT ROTATION 75초)
                    //  바로 앞 동작이 이미 그 손이면 짝을 짓지 않는다 (한 손이 세 동작을 잇달아 치게 됨 → 예전처럼 동타마다 번갈아)
                    bool winPair = false;
                    if (m == 2 && WindowChordPair(notes, units, k, b, roll, o))
                    {
                        int wh = BeatWindowHand(notes[unit.Start], main);
                        winPair = wh >= 0 && layout.Inner[wh].Count > 0 && t - handAt[wh] >= o.HandSecOf(wh) - 1e-9
                            && !(prevK >= 0 && prevHand == wh && t - units[prevK].Time < o.FingerSec);
                        if (winPair) hand = wh;
                    }
                    if (t - handAt[hand] < o.HandSecOf(hand) - 1e-9 && t - handAt[1 - hand] >= o.HandSecOf(1 - hand) - 1e-9 && layout.Inner[1 - hand].Count > 0)
                        hand = 1 - hand;
                    string nm;
                    // 3동타가 빠르게 이어지면 손을 번갈아 검중약 (3.0.8, 사용자 "3동타를 검+엄지 2키 또는 중약소로 처리하는 거 고치고"):
                    //  같은 손가락은 회복의 절반까지 당겨 쓴다. 손을 번갈아도 약지가 그 절반도 못 쉬는 초고속 줄만 예전처럼
                    //  24비트는 9키, 그 밖은 12키로 돌린다 (9키: 오 소약중 → 오 검·엄지2 → 왼 약중검 / 12키: 오 소약중 → 오 검·엄지2 → 왼 소약중 → 왼 검·엄지2)
                    double g3 = double.PositiveInfinity;
                    if (k > a && units[k - 1].Count == 3) g3 = Math.Min(g3, t - units[k - 1].Time);
                    if (k < b && units[k + 1].Count == 3) g3 = Math.Min(g3, units[k + 1].Time - t);
                    // 빠른 2동타 줄 = 손마다 두 동타씩 (3.0.11, 사용자 "동타 여러개 처리하는 타법 중약+검엄의 누르는 순서는
                    //  오른손 중약 검엄 왼손 중약 검엄"): 오 중약 → 오 검엄 → 왼 중약 → 왼 검엄을 되풀이. 예전엔 동타마다 손을 번갈아
                    //  손마다 중약 ↔ 검엄 (왼 검중 → 오 검중 → 왼 중약 → 오 중약 …). 같은 손 두 번째 동타는 롤 한 번 (chordRoll)
                    List<int> pairSlots = null;
                    if (m == 2 && pairRun[k - a] >= 0 && pendingTailUnit != k)
                    {
                        int pr = pairRun[k - a];
                        if (pr == 0) pairPhase = t - handAt[main] >= o.HandSecOf(main) - 1e-9 || layout.Inner[1 - main].Count == 0 ? 0 : 2;
                        int idx = pr + pairPhase;
                        int ph = (idx / 2) % 2 == 0 ? main : 1 - main;
                        Role[] rs = idx % 2 == 0 ? new[] { Role.Middle, Role.Ring } : new[] { Role.Index, Role.Thumb1 };
                        int s0 = layout.SlotOf[ph, (int)rs[0]], s1 = layout.SlotOf[ph, (int)rs[1]];
                        if (s0 >= 0 && s1 >= 0)
                        {
                            hand = ph;
                            pairSlots = new List<int> { s0, s1 };   // 안쪽 먼저 (중 → 약, 검 → 엄)
                            pairShape = true;
                        }
                    }
                    if (pairShape)
                    {
                        chain3 = -1;
                        slots = pairSlots;
                        nm = ShapeName(layout, slots);
                        handChordAt[hand] = t;
                        shapeTurn[hand] = 0;
                        shape = "동타 여러개 · " + nm;
                        chordRoll = prevK >= 0 && prevHand == hand && units[prevK].Count == 2 && pairRun[prevK - a] >= 0 && t - units[prevK].Time < o.FingerSec;
                    }
                    else if (m == 3 && 2 * g3 < 0.5 * o.RecoveryOf(Role.Ring))
                    {
                        chain3 = prevK >= 0 && units[prevK].Count == 3 && t - units[prevK].Time < ChordAlternateSec ? chain3 + 1 : 0;
                        double db = k < b && units[k + 1].Count == 3 ? notes[units[k + 1].Start].Beat - notes[unit.Start].Beat
                            : k > a ? notes[unit.Start].Beat - notes[units[k - 1].Start].Beat : double.NaN;
                        bool nine = Patterns.Snap(db) == 24;
                        Role[] lowR = { Role.Pinky, Role.Ring, Role.Middle }, highR = { Role.Index, Role.Thumb1, Role.Thumb2 }, offR = { Role.Ring, Role.Middle, Role.Index };
                        int gi = chain3 % (nine ? 3 : 4);
                        hand = gi < 2 ? main : 1 - main;
                        Role[] roles = nine ? (gi == 0 ? lowR : gi == 1 ? highR : offR) : (gi % 2 == 0 ? lowR : highR);
                        slots = Ordered(layout, hand, roles, o.Style);
                        if (slots.Count < 3) slots = ChordSlots(layout, hand, m, o.Style);
                        nm = (nine ? "9키 " : "12키 ") + string.Join("+", roles.Select(r => Patterns.RoleName(r)).ToArray());
                        handChordAt[hand] = t;
                        shape = "3동타 " + nm;
                        // 같은 손의 두 번째 동타(오 소약중 → 오 검·엄지2)는 롤 한 번: 손속 제한 없이 같은 손
                        chordRoll = (gi == 1 || gi == 3) && prevK >= 0 && prevHand == hand && units[prevK].Count == 3;
                    }
                    else
                    {
                        chain3 = -1;
                        slots = ChordShape(layout, hand, m, false, t, handChordAt, shapeTurn, o, out nm);
                        if (nm != null) shapeTurn[hand]++; else shapeTurn[hand] = 0;
                        handChordAt[hand] = t;
                        shape = nm != null ? "빠른 동타 · " + nm : "동타 " + m;
                    }
                    pos = layout.Hand[cyc[0]] == hand ? 0 : 2;   // 다음 홑음은 이 손 꼬리(롤) 자리부터
                    isHead = true;
                    // 바로 뒤 홑음이 이 손 꼬리(롤)면 동타는 롤 머리 모양 (2동타 약중 → 검, 3동타 소약중 → 검).
                    // 이어지는 동타 모양(중검)을 그대로 쓰면 꼬리 검지와 겹친다 (3.0.2, GEARS OF FATE 65.48초)
                    if (chain3 < 0 && m <= 3 && !pairShape)
                    {
                        int tm = k < b && sweepEnd[k + 1 - a] >= 0 ? 0 : TailSize(notes, units, k, b, aligned, curA, shift, pos, hand, cyc, roll, layout, o, winPair);
                        List<int> hp, tp;
                        if (tm == 1 || (tm == 2 && m == 2))
                        {
                            GroupShape(layout, hand, m, tm, out hp, out tp);
                            if (hp != null)
                            {
                                slots = hp;
                                shape = ShapeName(layout, hp) + " 동타";
                                pendingTail = tp; pendingTailUnit = k + 1; pendingTailHand = hand;
                                pendingTailName = ShapeName(layout, tp);
                            }
                        }
                    }
                }
                else
                {
                    // 롤 꼬리 자리(같은 손 머리 바로 뒤)는 손을 바꾸지 않는다 (동타+1키 롤의 검지)
                    bool rollTail = !isHead && prevK >= 0 && prevHead && prevHand == hand && t - units[prevK].Time < o.FingerSec;
                    // 그 손이 막 움직여서 손속상 못 치고 반대 손은 칠 수 있으면 반대 손 (빠르면 양손)
                    if (!rollTail && t - handAt[hand] < o.HandSecOf(hand) - 1e-9 && t - handAt[1 - hand] >= o.HandSecOf(1 - hand) - 1e-9
                        && layout.Inner[1 - hand].Count > 0)
                    {
                        hand = 1 - hand;
                        pos = (pos + 2) % 4;
                    }
                    // 바로 뒤가 이 손의 새 동작(동타 줄·롤 머리·쓸기·트릴)이면 이 홑음은 반대 손 (3.0.5, 지퍼 GEARS OF FATE 27·39·40초:
                    //  반박 → 0.75 = 왼 중 → 검, 박 = 오 동타/쓸기. 박 직전 음을 오른손이 치면 박 동타를 왼손으로 넘기게 된다)
                    if (isHead && m == 1 && !rollTail && pendingTailUnit != k)
                    {
                        int nh = NextGroupHand(notes, units, k, a, b, sweepEnd, roll, o, main);
                        if (nh == hand && layout.Inner[1 - hand].Count > 0 && t - handAt[1 - hand] >= o.HandSecOf(1 - hand) - 1e-9)
                        {
                            hand = 1 - hand;
                            pos = layout.Hand[cyc[0]] == hand ? 0 : 2;
                        }
                    }
                    // 머리: 바로 뒤 동작이 이 손 꼬리(롤)면 머리+꼬리를 한 손 묶음으로 보고 손가락 우선순위로 나눈다
                    //  (1+1 = 중 → 검, 2+1 = 약중 → 검, 3+1 = 소약중 → 검, 1+2 = 약 → 중검, 2+2 = 소약 → 중검).
                    //  꼬리가 없으면 머리 혼자 우선순위대로 (홑음 검지, 2동타 중검).
                    int tailM = isHead && !(k < b && sweepEnd[k + 1 - a] >= 0) ? TailSize(notes, units, k, b, aligned, curA, shift, pos, hand, cyc, roll, layout, o) : 0;
                    List<int> headPart = null, tailPart = null;
                    if (isHead && tailM > 0) GroupShape(layout, hand, m, tailM, out headPart, out tailPart);
                    if (headPart != null)
                    {
                        slots = headPart;
                        shape = ShapeName(layout, headPart) + (m > 1 ? " 동타" : "");
                    }
                    else if (!isHead && pendingTailUnit == k && pendingTailHand == hand && pendingTail != null && pendingTail.Count == m)
                    {
                        slots = pendingTail;
                        shape = pendingTailName;
                    }
                    else if (isHead && m <= 4 && (k >= b || units[k + 1].Time - t >= o.FingerSec))
                    {
                        // 바로 이어지는 동작이 없는 머리는 혼자 우선순위대로 (홑음 검지, 2동타 중검, 3동타 약중검)
                        slots = OneHand(layout, hand, m, o.Style);
                        shape = ShapeName(layout, slots) + (m > 1 ? " 동타" : "");
                    }
                    else slots = PosShape(layout, hand, isHead, m, o.Style, out shape);
                    // 손가락 회복: 이 손이 덜 쉬었고, 반대 손은 손속상 칠 수 있고 같은 자리 모양이 쉬었으면 반대 손
                    if (!rollTail && !st.AllRested(slots, t) && t - handAt[1 - hand] >= o.HandSecOf(1 - hand) - 1e-9 && layout.Inner[1 - hand].Count > 0)
                    {
                        string shape2;
                        List<int> other, otherTail = null;
                        if (headPart != null)
                        {
                            List<int> oh;
                            GroupShape(layout, 1 - hand, m, tailM, out oh, out otherTail);
                            other = oh;
                            shape2 = oh != null ? ShapeName(layout, oh) + (m > 1 ? " 동타" : "") : null;
                        }
                        else other = PosShape(layout, 1 - hand, isHead, m, o.Style, out shape2);
                        if (other != null && st.AllRested(other, t))
                        {
                            hand = 1 - hand; slots = other; shape = shape2; pos = (pos + 2) % 4;
                            if (headPart != null) tailPart = otherTail;
                        }
                    }
                    if (tailPart != null)
                    {
                        pendingTail = tailPart;
                        pendingTailUnit = k + 1;
                        pendingTailHand = hand;
                        pendingTailName = ShapeName(layout, tailPart) + (tailPart.Count > 1 ? " 동타" : "");
                    }
                }

                // 꼬리: 바로 앞 동작이 같은 손 머리였고 한 손가락 간격보다 가까우면 롤 (손속 제한 없이 같은 손)
                bool tail = !isHead && !big && m <= 2 && prevK >= 0 && units[prevK].Count <= 3 && prevHead && prevHand == hand
                    && t - units[prevK].Time < o.FingerSec && !AnyHold(notes, units[prevK]) && !AnyHold(notes, unit);
                for (int q = 0; q < m; q++)
                {
                    Note note = notes[unit.Start + q];
                    var pref = new List<int>();
                    for (int r = 0; r < slots.Count; r++) pref.Add(slots[(q + r) % slots.Count]);
                    // 검지로 정한 홑음(꼬리·혼자인 머리)은 검지가 최우선 (사용자 규칙 3.0.1): 눌 수만 있으면(회복의 절반) 검지,
                    // 막혔을 때만 우선순위대로 중지 → 약지 → 소지
                    bool indexFirst = m == 1 && layout.Roles[slots[0]] == Role.Index;
                    // 머리 홑음(중지)의 손가락이 막혔으면 더 바깥 손가락(약지 → 소지)부터, 꼬리 손가락(검지)은 맨 뒤 (바로 뒤 꼬리가 쓴다)
                    // 엄지·손날은 홑음에 쓰지 않는다 (사용자 규칙 3.0: 손가락과 함께만)
                    if (m == 1 && isHead && !indexFirst)
                    {
                        List<int> pairH = HandSeq(layout, hand, 2, o.Style);
                        int partner = pairH.Count == 2 ? pairH[1] : -1;
                        for (int f = 2; f < layout.Inner[hand].Count; f++) if (!pref.Contains(layout.Inner[hand][f])) pref.Add(layout.Inner[hand][f]);
                        if (partner >= 0 && !pref.Contains(partner)) pref.Add(partner);
                    }
                    foreach (int s in (m == 1 ? layout.Inner[hand] : layout.ByPriority[hand])) if (!pref.Contains(s)) pref.Add(s);
                    foreach (int s in layout.Inner[1 - hand]) if (!pref.Contains(s)) pref.Add(s);
                    // 동타는 정한 모양 그대로, 롤의 꼬리 홑음은 규칙대로 검지 (회복은 손을 고를 때 봤다)
                    // 정한 손가락(머리 중지·꼬리 검지)은 다시 누를 수만 있으면(회복의 절반) 그대로 쓴다 (3.0.2: 머리 중지가 덜 쉬었다고 약지로 바꾸던 것)
                    int slot = st.Pick(pref, note, plan, false, m == 1);
                    Propose(note, slot, layout);
                    note.Tier = 4;
                    note.Section = sec;
                    // 홑음은 실제로 고른 손가락 이름 (정한 손가락이 막혀 다른 손가락을 썼으면 그 이름)
                    string shown = m == 1 ? Patterns.RoleName(layout.Roles[slot]) : shape;
                    note.Label = note.IsHold ? "홀드" : head + " · " + Patterns.HandName(m == 1 ? layout.Hand[slot] : hand) + " " + shown;
                    handAt[layout.Hand[slot]] = Math.Max(handAt[layout.Hand[slot]], t);
                }
                if (m > 1) plan.Chords++;
                if (chordRoll && !AnyHold(notes, units[prevK]) && !AnyHold(notes, unit))
                {
                    Unit hu = units[prevK];
                    int id = notes[hu.Start].RollId >= 0 ? notes[hu.Start].RollId : StreamRollBase + hu.Start;
                    for (int q = 0; q < hu.Count; q++) notes[hu.Start + q].RollId = id;
                    for (int q = 0; q < m; q++) { notes[unit.Start + q].RollId = id; notes[unit.Start + q].RollTail = true; }
                }
                if (tail)
                {
                    Unit hu = units[prevK];
                    int id = notes[hu.Start].RollId >= 0 ? notes[hu.Start].RollId : StreamRollBase + hu.Start;
                    for (int q = 0; q < hu.Count; q++) notes[hu.Start + q].RollId = id;
                    for (int q = 0; q < m; q++) { notes[unit.Start + q].RollId = id; notes[unit.Start + q].RollTail = true; }
                    // 동타 → 1키 롤은 이름을 따로 붙인다 (동타+1키 / 3동타+1키 롤)
                    if (m == 1 && (hu.Count == 2 || hu.Count == 3))
                    {
                        plan.Rolls++;
                        var headSlots = new List<int>();
                        for (int q = 0; q < hu.Count; q++) if (notes[hu.Start + q].Proposed >= 0) headSlots.Add(notes[hu.Start + q].Proposed);
                        string label = (hu.Count == 2 ? "동타+1키 롤 · " : "3동타+1키 롤 · ") + Patterns.HandName(hand) + " "
                            + ShapeName(layout, headSlots) + " → " + Patterns.RoleName(layout.Roles[notes[unit.Start].Slot >= 0 ? notes[unit.Start].Slot : notes[unit.Start].Proposed]);
                        for (int q = 0; q < hu.Count; q++) if (!notes[hu.Start + q].IsHold) notes[hu.Start + q].Label = label;
                        notes[unit.Start].Label = label;
                    }
                }
                prevK = k;
                prevHead = isHead;
                prevHand = hand;
                seqPos = (pos + 1) % 4;
            }
            InnerAfterOuter(notes, units, a, b, layout, o);
            plan.MaxTier = Math.Max(plan.MaxTier, 4);
            lastHand = prevHand;
        }

        // 같은 손이 홑음 둘을 이어 치는데 검 → 중(안밖)이면 중 → 검(밖안)으로 (3.0.21, 사용자 He He He 1201~ "5키동타질주":
        //  박 동타+1키 롤(오 약중 → 검) 뒤 반박·0.75 두 음이 왼 검 → 왼 중이던 것. 박 칸으로 반박은 부손 꼬리, 0.75는 다음 박 롤 때문에
        //  부손으로 넘겨 머리가 돼 순서가 뒤집혔다). 앞뒤로 같은 손 음이 한 손가락 간격 안에 붙어 있으면(쓸기·롤) 그대로
        static void InnerAfterOuter(List<Note> notes, List<Unit> units, int a, int b, Layout layout, FingerOptions o)
        {
            for (int k = a + 1; k <= b; k++)
            {
                if (units[k - 1].Count != 1 || units[k].Count != 1) continue;
                Note x = notes[units[k - 1].Start], y = notes[units[k].Start];
                if (x.Proposed < 0 || y.Proposed < 0 || x.IsHold || y.IsHold || x.RollTail || y.RollTail || x.RollId >= 0 || y.RollId >= 0) continue;
                int h = layout.Hand[x.Proposed];
                if (layout.Hand[y.Proposed] != h || y.Time - x.Time >= o.FingerSec) continue;
                if (layout.Roles[x.Proposed] != Role.Index || layout.Roles[y.Proposed] != Role.Middle) continue;
                if (k - 2 >= a && SameHandNear(notes, units[k - 2], h, layout, x.Time - o.FingerSec)) continue;
                if (k + 1 <= b && SameHandNear(notes, units[k + 1], h, layout, double.NegativeInfinity) && units[k + 1].Time - y.Time < o.FingerSec) continue;
                int sx = x.Proposed; x.Proposed = y.Proposed; y.Proposed = sx;
                string lx = x.Label; x.Label = y.Label; y.Label = lx;
            }
        }

        static bool SameHandNear(List<Note> notes, Unit u, int h, Layout layout, double after)
        {
            for (int q = u.Start; q < u.Start + u.Count; q++)
                if (notes[q].Proposed >= 0 && layout.Hand[notes[q].Proposed] == h && notes[q].Time > after) return true;
            return false;
        }

        static int Mod4(long v) { return (int)(((v % 4) + 4) % 4); }

        // 밖안 쓸기 묶음 찾기 (3.0.5, 지퍼 GEARS OF FATE): 같은 간격으로 이어지는 3~4동작, 손가락 3~4개(첫 동작만 동타),
        // 앞뒤 간격이 묶음 간격의 1.5배 이상, 묶음 간격은 손가락 간격의 0.6배 안. 묶음 첫 동작 자리에 끝 동작 번호, 아니면 -1
        static int[] SweepRuns(List<Note> notes, List<Unit> units, int a, int b, FingerOptions o)
        {
            var end = new int[b - a + 1];
            for (int i = 0; i < end.Length; i++) end[i] = -1;
            for (int k = a; k + 2 <= b;)
            {
                double g = units[k + 1].Time - units[k].Time;
                int e = k + 1, total = units[k].Count + units[k + 1].Count;
                while (e + 1 <= b && Math.Abs((units[e + 1].Time - units[e].Time) / g - 1) <= 0.15 && total + units[e + 1].Count <= 4) { e++; total += units[e].Count; }
                bool ok = g > 1e-6 && g < o.FingerSec * 0.6 && e - k + 1 >= 3 && total >= 3 && total <= 4;
                // 구간 첫 동작이면 앞은 다른 손 동작(트릴·질주)이라 앞 간격은 보지 않는다 (지퍼 87초: 왼 32분 트릴 → 오 소약 동타 → 중 → 검)
                double before = k > a ? units[k].Time - units[k - 1].Time : double.PositiveInfinity;
                double after = e + 1 < units.Count ? units[e + 1].Time - units[e].Time : double.PositiveInfinity;
                ok &= before >= 1.5 * g - 1e-6 && after >= 1.5 * g - 1e-6;
                for (int q = k; q <= e && ok; q++)
                {
                    if (AnyHold(notes, units[q])) ok = false;
                    if (q > k && units[q].Count > 1) ok = false;
                    if (q > k && Math.Abs((units[q].Time - units[q - 1].Time) / g - 1) > 0.15) ok = false;
                }
                if (ok) { end[k - a] = e; k = e + 1; }
                else k++;
            }
            return end;
        }

        // 앞이나 뒤 동작도 0.4초 안의 동타면 동타가 이어지는 곳
        // 빠른 2동타 줄 (3.0.11): 2동타가 같은 간격(±10%)으로 3개 넘게 이어지고, 동타마다 손을 번갈아도 같은 손이 중지 회복 전에
        //  돌아오는(2 × 간격 < 중지 회복) 줄. 손마다 두 동타씩이면 한 손가락이 4동타마다 돌아온다 (동타마다 번갈면 중지가 2동타마다
        //  돌아와 더 빡빡하다). 4 × 간격이 약지 회복의 절반도 안 되는 사람 손 밖 빠르기만 뺀다 (같은 손 두 번째 동타는 롤이라 손속 제한 없음). 동타+1키 롤 머리는 빼고, 16분 칸 줄은 박 칸 짝(지퍼 2+2, 3.0.6)이 이미
        //  오 0.75·박 → 왼 0.25·반박으로 친다. 값 = 줄 안 차례 (아니면 -1)
        static int[] FastChordPairs(List<Note> notes, List<Unit> units, int a, int b, bool[] roll, Layout layout, FingerOptions o)
        {
            var r = new int[b - a + 1];
            for (int i = 0; i < r.Length; i++) r[i] = -1;
            double ring = o.RecoveryOf(Role.Ring);
            for (int k = a; k <= b;)
            {
                int e = k;
                if (units[k].Count == 2 && !roll[k] && !ChordHead(units, k, b, o))
                {
                    double g = double.NaN;
                    while (e + 1 <= b && units[e + 1].Count == 2 && !roll[e + 1] && !ChordHead(units, e + 1, b, o))
                    {
                        double ng = units[e + 1].Time - units[e].Time;
                        if (4 * ng < 0.5 * ring - 1e-9 || 2 * ng >= o.RecoveryOf(Role.Middle) - 1e-9) break;
                        if (!double.IsNaN(g) && Math.Abs(ng / g - 1) > 0.1) break;
                        if (Patterns.Snap(notes[units[e + 1].Start].Beat - notes[units[e].Start].Beat) == 16) break;   // 16분 칸은 박 칸 짝
                        g = ng;
                        e++;
                    }
                }
                if (e - k + 1 >= 3)
                    for (int q = k; q <= e; q++) r[q - a] = q - k;
                k = e + 1;
            }
            return r;
        }

        static bool ChordChain(List<Unit> units, int k, int a, int b)
        {
            if (k > a && units[k - 1].Count >= 2 && units[k].Time - units[k - 1].Time < ChordAlternateSec) return true;
            if (k < b && units[k + 1].Count >= 2 && units[k + 1].Time - units[k].Time < ChordAlternateSec) return true;
            return false;
        }

        // 16분 동타 줄의 박 칸 짝 (3.0.6): k, k+1이 2동타이고 박 안 같은 손 칸이며, 뒤 동타가 롤 머리가 아니고,
        //  짝 뒤에 이어지는 동타가 혼자 남지 않을 때 (다음 짝 머리이거나 동타+1키 롤 머리이거나, 혼자 남아도 그 뒤에 동타가 안 이어짐).
        //  혼자 남으면 손 차례가 박 칸과 반대로 밀려 그 뒤 구간 전체가 어긋난다 (CAT ROTATION 18초: 동타 3개 → 동타+1키 롤 줄)
        static bool WindowChordPair(List<Note> notes, List<Unit> units, int k, int b, bool[] roll, FingerOptions o)
        {
            if (k + 1 > b || units[k].Count != 2 || units[k + 1].Count != 2 || roll[k + 1]) return false;
            if (ChordHead(units, k + 1, b, o) || !SixteenthChordPair(notes, units, k)) return false;
            int n = k + 2;
            double gp = units[k + 1].Time - units[k].Time;
            if (n > b || units[n].Count < 2 || units[n].Time - units[k + 1].Time > gp * 1.05 + 1e-6) return true;
            if (roll[n] || ChordHead(units, n, b, o)) return true;
            if (WindowChordPair(notes, units, n, b, roll, o)) return true;
            // n이 혼자 남아도 바로 뒤에 동타(동타 줄·롤 머리)가 이어지지 않으면 줄 끝이라 괜찮다
            int n1 = n + 1;
            return n1 > b || units[n1].Count < 2 || units[n1].Time - units[n].Time > gp * 1.05 + 1e-6;
        }

        // 16분 칸에 붙은 두 동타가 박 안 같은 손 칸(BeatWindowHand)에 드나
        static bool SixteenthChordPair(List<Note> notes, List<Unit> units, int k)
        {
            if (k + 1 >= units.Count) return false;
            double b0 = notes[units[k].Start].Beat, b1 = notes[units[k + 1].Start].Beat;
            if (double.IsNaN(b0) || double.IsNaN(b1) || double.IsInfinity(b0) || double.IsInfinity(b1)) return false;
            if (Math.Abs(b1 - b0 - 0.25) > 0.03) return false;
            double x = b0 * 4;
            if (Math.Abs(x - Math.Round(x)) > 0.15) return false;
            return BeatWindowHand(notes[units[k].Start], 1) == BeatWindowHand(notes[units[k + 1].Start], 1);
        }

        // 동타+1키 롤 머리가 될 동타 (2·3동타 바로 뒤 한 손가락 간격 안에 홑음)
        static bool ChordHead(List<Unit> units, int k, int b, FingerOptions o)
        {
            return units[k].Count >= 2 && units[k].Count <= 3 && k + 1 <= b && units[k + 1].Count == 1 && units[k + 1].Time - units[k].Time < o.FingerSec;
        }

        // 바로 뒤 동작이 새 손 동작(동타 줄·동타+1키 롤 머리·밖안 쓸기·구간 뒤 트릴/질주)의 시작이면 그 손 (박 안 위치), 아니면 -1
        static int NextGroupHand(List<Note> notes, List<Unit> units, int k, int a, int b, int[] sweepEnd, bool[] roll, FingerOptions o, int main)
        {
            int nx = k + 1;
            if (nx >= units.Count || units[nx].Time - units[k].Time >= o.FingerSec) return -1;
            bool group = nx > b                                   // 구간 바로 뒤 = 트릴·질주 시작
                || sweepEnd[nx - a] > nx
                || (units[nx].Count >= 2 && units[nx].Count <= 4 && (ChordChain(units, nx, a, b) || roll[nx] || ChordHead(units, nx, b, o)));
            return group ? BeatWindowHand(notes[units[nx].Start], main) : -1;
        }

        static bool AnyHold(List<Note> notes, Unit u)
        {
            for (int q = 0; q < u.Count; q++) if (notes[u.Start + q].IsHold) return true;
            return false;
        }

        // 머리 바로 뒤 동작이 이 손의 꼬리(롤)가 될지 미리 본다. 되면 꼬리 동작의 음 수(1~2), 아니면 0.
        // (Zone에서 꼬리로 치는 조건과 같게: 같은 손 다음 자리, 한 손가락 간격 안, 홀드 없음, 동타가 이어지는 곳은 동타 규칙)
        static int TailSize(List<Note> notes, List<Unit> units, int k, int b, bool aligned, long curA, int shift, int pos, int hand,
            List<int> cyc, bool[] roll, Layout layout, FingerOptions o, bool windowPair = false)
        {
            if (k >= b) return 0;
            Unit cur = units[k], nx = units[k + 1];
            if (cur.Count > 3 || nx.Count > 2) return 0;
            if (nx.Time - cur.Time >= o.FingerSec) return 0;
            if (AnyHold(notes, cur) || AnyHold(notes, nx)) return 0;
            if (nx.Count >= 2 && (roll[k + 1] || ChordChain(units, k + 1, k, b)))
            {
                // 2동타 바로 뒤 16분 2동타는 같은 손 꼬리 (2+2 = 약중 → 검엄 롤, 3.0.5 지퍼 GEARS OF FATE).
                // 다음 동타가 동타+1키 롤 머리이거나, 짝 간격이 그 뒤 간격보다 넓거나 손가락 간격의 0.6배를 넘으면 동타마다 손을 번갈아
                if (cur.Count != 2 || nx.Count != 2 || roll[k + 1]) return 0;
                double gp = nx.Time - cur.Time;
                if (gp > o.FingerSec * 0.6) return 0;
                if (k + 2 <= b && units[k + 2].Time - nx.Time < gp - 1e-6) return 0;
                // 동타가 줄줄이 이어지는 곳(앞이나 뒤도 같은 간격 동타):
                //  16분으로 붙은 두 동타가 박 안 같은 손 칸(0.75·1.0 = 주손, 0.25·0.5 = 부손)이면 한 손 약중 → 검엄 짝
                //  (3.0.6, 사용자 "지퍼처럼 2+2로", 지퍼 GEARS OF FATE 76~77초 2동타 32개가 모두 이 짝).
                //  (windowPair: Zone 동타 줄 갈래가 WindowChordPair와 손을 보고 정함)
                //  박을 모르거나 16분 칸이 아니면 예전처럼 동타마다 손을 번갈아. 뒤 동타가 동타+1키 롤 머리면 짝 둘만 이어지는 것으로 본다
                if (!windowPair)
                {
                    if (k > 0 && units[k - 1].Count >= 2 && cur.Time - units[k - 1].Time <= gp * 1.05 + 1e-6) return 0;
                    if (k + 2 <= b && units[k + 2].Count >= 2 && !roll[k + 2] && !ChordHead(units, k + 2, b, o) && units[k + 2].Time - nx.Time <= gp * 1.05 + 1e-6) return 0;
                }
            }
            int nextPos;
            if (aligned)
            {
                long an = (long)Math.Round(notes[nx.Start].Beat * 4);
                if (an <= curA) an = curA + 1;
                if (an != curA + 1) return 0;
                if (cur.Count >= 2) return nx.Count;   // 동타 머리 바로 다음 16분은 그 손 꼬리 (동타+1키 롤은 박 칸보다 우선, 사용자 규칙)
                nextPos = Mod4(an + ZonePhaseOf(notes[nx.Start]) + shift);
            }
            else
            {
                nextPos = (pos + 1) % 4;
                if (cur.Count >= 2) return nx.Count;
                int wn = BeatWindowHand(notes[nx.Start], layout.Hand[cyc[0]]);
                if (wn >= 0 && wn != hand) return 0;   // 다음 홑음이 다른 손 칸이면 롤이 아님 (3.0.5)
            }
            if (nextPos % 2 != 1 || layout.Hand[cyc[nextPos]] != hand) return 0;
            return nx.Count;
        }

        // 머리+꼬리 한 손 묶음.
        //  사용자가 알려 준 모양은 그대로: 1+1 중 → 검 (16비트 4구간), 2+1 약중 → 검 (동타+1키), 3+1 소약중 → 검 (3동타+1키),
        //  2+2 약중 → 검엄 (32비트 동타 4구간).
        //  그 밖(아직 안 배운 모양)은 우선순위(검 > 중 > 약 > 소 > 엄지 > 손날)로 손가락을 고르고 밖→안 순서로 놓아
        //  바깥 mHead개를 머리, 안쪽 mTail개를 꼬리로 (사용자 규칙 3.0, 고수 밖안 영상의 1+2 = "약 → 중검")
        static void GroupShape(Layout layout, int hand, int mHead, int mTail, out List<int> head, out List<int> tail)
        {
            head = tail = null;
            if (mHead == 2 && mTail == 2)
            {
                int r = layout.SlotOf[hand, (int)Role.Ring], mi = layout.SlotOf[hand, (int)Role.Middle];
                int ix = layout.SlotOf[hand, (int)Role.Index], th = layout.SlotOf[hand, (int)Role.Thumb1];
                if (r >= 0 && mi >= 0 && ix >= 0 && th >= 0)
                {
                    head = new List<int> { r, mi };
                    tail = new List<int> { ix, th };
                    return;
                }
            }
            List<int> all = OneHand(layout, hand, mHead + mTail, RollStyle.OutIn);
            if (all.Count < mHead + mTail) return;
            head = all.GetRange(0, mHead);
            tail = all.GetRange(mHead, mTail);
        }

        static string ShapeName(Layout layout, List<int> slots)
        {
            var names = new List<string>();
            foreach (int s in slots) names.Add(Patterns.RoleName(layout.Roles[s]));
            return string.Join("+", names.ToArray());
        }

        // 4구간 자리의 모양 (바로 뒤 꼬리를 미리 못 정한 경우). 머리: 홑음 바깥 손가락 / 2동타 약지+중지 / 3동타 검지+중지+약지 (3.0.8).
        // 꼬리: 홑음 안쪽 손가락 / 2동타 검지+엄지 (사용자 규칙). 4동타부터는 동타 모양 그대로 (5 = +엄지 한 손, 6부터 양손).
        static List<int> PosShape(Layout layout, int hand, bool isHead, int m, RollStyle style, out string name)
        {
            name = null;
            List<int> pair = HandSeq(layout, hand, 2, style);
            if (m == 1 && pair.Count == 2)
            {
                int s = pair[isHead ? 0 : 1];
                name = Patterns.RoleName(layout.Roles[s]);
                return new List<int> { s };
            }
            Role[] roles = null;
            if (m == 2) roles = isHead ? new[] { Role.Ring, Role.Middle } : new[] { Role.Index, Role.Thumb1 };
            // 3동타 머리는 꼬리가 정해지지 않았으면 검중약 (3.0.8, 사용자 "3동타를 중약소로 처리하는 거 고치고").
            //  꼬리(검지)가 바로 뒤에 오는 3동타+1키 롤의 소약중 → 검은 GroupShape가 따로 정한다 (사용자 규칙 그대로)
            else if (m == 3 && isHead) roles = new[] { Role.Index, Role.Middle, Role.Ring };
            if (roles != null)
            {
                var r = new List<int>();
                var names = new List<string>();
                foreach (Role role in roles)
                {
                    int s = layout.SlotOf[hand, (int)role];
                    if (s < 0) { r = null; break; }
                    r.Add(s);
                    names.Add(Patterns.RoleName(role));
                }
                if (r != null) { name = string.Join("+", names.ToArray()) + " 동타"; return r; }
            }
            name = "동타 " + m;
            return ChordSlots(layout, hand, m, style);
        }

        // 4키로도 손가락이 못 따라가는 빠르기 (사람 손 밖): 예전처럼 키 수를 늘려 차례로, 동타는 손을 번갈아
        static void FastZone(List<Note> notes, List<Unit> units, int a, int b, double g, Layout layout, FingerOptions o, State st, Plan plan,
            int main, int sec, ref int lastHand, double[] handAt)
        {
            int tier = Math.Max(2, Clamp(o.TierForGap(g), MaxTier(layout)));
            // 2키기반 설정은 손속 안에서 가장 적은 키: 손마다 k/2음 덩어리로 번갈아, 같은 손은 (k/2+1)간격 뒤, 같은 키는 k간격 뒤에 회복의 절반
            if (o.TwoKeyRuns)
            {
                int cls = a + 1 <= b ? Patterns.Snap(notes[units[a + 1].Start].Beat - notes[units[a].Start].Beat) : 0;
                int[] ladder = cls > 0 && cls % 3 == 0 ? new[] { 6, 12 } : new[] { 8, 16 };
                foreach (int k in ladder)
                {
                    if (k > MaxTier(layout)) break;
                    Role slow = k <= 6 ? Role.Ring : k <= 12 ? Role.Pinky : Role.Palm1;
                    if ((k / 2 + 1) * g >= o.HandSec - 1e-9 && k * g >= 0.5 * o.RecoveryOf(slow) - 1e-9) { tier = k; break; }
                }
            }
            List<int> cyc = Cycle(layout, tier, main, o.Style);
            if (cyc.Count == 0) cyc = Cycle(layout, 2, main, o.Style);
            int p = lastHand >= 0 && cyc.Count >= 2 && layout.Hand[cyc[0]] == lastHand ? cyc.Count / 2 : 0;
            string label = TierLabel(tier, o.Style);
            int prevHand = -1, runId = -1;
            Note prevNote = null;
            for (int k = a; k <= b; k++)
            {
                Unit unit = units[k];
                int hand = lastHand >= 0 && layout.Inner[1 - lastHand].Count > 0 ? 1 - lastHand : main;
                List<int> slots = unit.Count == 1 ? Rotate(cyc, p++) : ChordSlots(layout, hand, unit.Count, o.Style);
                var usedHere = new List<int>();
                for (int q = 0; q < unit.Count; q++)
                {
                    Note note = notes[unit.Start + q];
                    var pref = new List<int>();
                    for (int r = 0; r < slots.Count; r++) pref.Add(slots[(q + r) % slots.Count]);
                    // 한 동타 안에서 이미 쓴 키는 뒤로 (3.0.16: 덜 쉰 손날을 반대 손 키로 옮기다 그 손 음이 같은 키를 두 번 누르던 것,
                    //  CROWN 70.4초 16동타가 94ms마다 → 오 6 · 왼 10 ×2회. 지퍼는 16키를 한꺼번에)
                    if (unit.Count > 1)
                    {
                        var fresh = new List<int>();
                        foreach (int s in pref) if (!usedHere.Contains(s)) fresh.Add(s);
                        foreach (int s in pref) if (usedHere.Contains(s)) fresh.Add(s);
                        pref = fresh;
                    }
                    // 홑음은 돌림 순서 그대로 (한 손이 밖→안으로 쓸고 반대 손): 회복을 기다리느라 순서를 바꾸지 않는다.
                    // 두 손을 다 쓰는 큰 동타(한 손 키보다 많음)는 정한 모양 그대로 (회복 때문에 반대 손으로 옮기면 그 손이 넘친다)
                    bool bigTwoHands = unit.Count > layout.ByPriority[hand].Count;
                    int slot = st.Pick(pref, note, plan, unit.Count > 1 && !bigTwoHands, unit.Count == 1);
                    usedHere.Add(slot);
                    Propose(note, slot, layout);
                    note.Tier = tier;
                    note.Section = sec;
                    note.Label = note.IsHold ? "홀드" : unit.Count > 1 ? "동타 " + unit.Count : label;
                    handAt[layout.Hand[slot]] = Math.Max(handAt[layout.Hand[slot]], unit.Time);
                    lastHand = layout.Hand[slot];
                }
                if (unit.Count > 1) plan.Chords++;
                // 같은 손이 이어 치는 홑음은 롤 (손속 제한 없이 같은 손, 질주와 같게)
                Note cur = notes[unit.Start];
                if (unit.Count == 1 && prevNote != null && cur.Hand == prevHand && !cur.IsHold && !prevNote.IsHold && cur.Time - prevNote.Time < o.FingerSec)
                {
                    if (runId < 0) { runId = prevNote.RollId >= 0 ? prevNote.RollId : StreamRollBase + units[k - 1].Start; prevNote.RollId = runId; }
                    cur.RollId = runId;
                    cur.RollTail = true;
                }
                else runId = -1;
                prevHand = unit.Count == 1 ? cur.Hand : -1;
                prevNote = unit.Count == 1 ? cur : null;
            }
            plan.MaxTier = Math.Max(plan.MaxTier, tier);
        }

        // ---- 동타+1키 롤 ----

        // 빠른 동타+1키 찾기 (사용자 규칙).
        //  - 짝: 2동타 또는 3동타 바로 뒤의 1키가 한 손가락 최소 간격(FingerSec)보다 빨리 오고, 그 1키가 다음 동작보다 앞 동타에 가깝다.
        //  - 2키기반으로 못 치는 속도(4키기반 구간)일 때만. 2키기반으로 칠 수 있으면 동타 한 손, 1키 반대 손으로 나눈다.
        //  - 짝이 0.4초 안에 두 번 이상 이어질 때만 (사이에 1키 하나까지). 홀드는 빼고.
        // 반환: 짝의 동타 묶음 번호면 true (다음 묶음이 그 1키)
        static bool[] FindRolls(List<Unit> units, List<Note> notes, FingerOptions o, bool[] four)
        {
            int c = units.Count;
            var pair = new bool[c];
            for (int u = 0; u + 1 < c; u++)
            {
                Unit ch = units[u], one = units[u + 1];
                if ((ch.Count != 2 && ch.Count != 3) || one.Count != 1) continue;
                if (!four[u] && !four[u + 1]) continue;
                bool hold = notes[one.Start].IsHold;
                for (int k = 0; k < ch.Count; k++) hold |= notes[ch.Start + k].IsHold;
                if (hold) continue;
                double g = one.Time - notes[ch.Start + ch.Count - 1].Time;
                if (!(g < o.FingerSec)) continue;
                if (u + 2 < c && g > units[u + 2].Time - one.Time + 1e-9) continue;
                pair[u] = true;
            }
            var roll = new bool[c];
            for (int u = 0; u < c; u++)
            {
                if (!pair[u]) continue;
                roll[u] = Linked(units, pair, u - 2, u) || Linked(units, pair, u - 3, u)
                    || Linked(units, pair, u, u + 2) || Linked(units, pair, u, u + 3);
            }
            return roll;
        }

        // 10키 질주 찾기 (3.0.21, 사용자 He He He 426~466 "엄지포함 10키질주고 엄지는 꺾이는 부분마다"): 일직선 세 칸 → U턴 두 칸(꺾이는 타일이
        //  둘 이어져 다음 두 음이 빨리 옴)이 5음마다 되풀이되는 홑음 줄. 묶음 = 일직선 세 음 + 꺾이는 두 음(끝이 둘째 꺾임), 3묶음 넘게,
        //  묶음 길이가 비슷하고(12%) 같은 손이 두 묶음 뒤에 돌아와도 손가락이 회복되는 4키기반 빠르기. 양손에 엄지가 있어야 한다.
        //  마지막 묶음 뒤에 같은 간격 일직선 음이 1~3개 더 있으면 다음 손이 검지부터 밖안으로 (3음 약중검, 2음 중검) 이어 친다.
        //  반환: 줄마다 [첫 묶음 시작, 묶음 끝들..., 뒤에 붙인 일직선 끝(없으면 마지막 묶음 끝)]
        static List<int[]> FindTenKeyRuns(List<Unit> units, List<Note> notes, Layout layout, FingerOptions o, bool[] fast)
        {
            var list = new List<int[]>();
            int c = units.Count;
            if (layout.SlotOf[0, (int)Role.Thumb1] < 0 || layout.SlotOf[1, (int)Role.Thumb1] < 0) return list;
            for (int h = 0; h < 2; h++) for (int r = 0; r < 4; r++) if (layout.SlotOf[h, r] < 0) return list;
            Func<int, bool> single = k => k >= 0 && k < c && units[k].Count == 1 && !notes[units[k].Start].IsHold;
            // 꺾이는 타일: 다음 음이 꺾여서(일직선이 아님) 들어온다 = 다음 간격이 일직선 간격보다 짧다
            Func<int, bool> corner = k => k + 1 < c && single(k) && single(k + 1) && Angled(notes[units[k + 1].Start]) && notes[units[k + 1].Start].Angle < 179;
            Func<int, bool> groupEnd = k => k >= 4 && corner(k) && corner(k - 1) && !corner(k - 2) && !corner(k - 3) && !corner(k - 4)
                && single(k - 4) && single(k - 3) && single(k - 2);
            for (int k = 4; k < c;)
            {
                if (!groupEnd(k)) { k++; continue; }
                var ends = new List<int> { k };
                while (ends[ends.Count - 1] + 5 < c && groupEnd(ends[ends.Count - 1] + 5))
                {
                    int e0 = ends[ends.Count - 1], e1 = e0 + 5;
                    double s0 = units[e0].Time - units[e0 - 4].Time, s1 = units[e1].Time - units[e1 - 4].Time;
                    if (Math.Abs(s1 / s0 - 1) > 0.12) break;
                    ends.Add(e1);
                }
                bool ok = ends.Count >= 3;
                // 4키(같은 손가락이 4음마다)로는 손가락이 못 쉬는 빠르기만: 4음 길이 중앙값이 한 손가락 회복보다 짧다 (He He He 426~466 89~104ms).
                //  그보다 느리면 예전 규칙(4키 흐름·트릴) — 1000 BPM 줄까지 10키가 되던 것
                if (ok)
                {
                    var span4 = new List<double>();
                    for (int u = ends[0] - 4; u + 4 <= ends[ends.Count - 1]; u++) span4.Add(units[u + 4].Time - units[u].Time);
                    span4.Sort();
                    if (span4.Count == 0 || span4[span4.Count / 2] >= o.FingerSec - 1e-9) ok = false;
                }
                for (int q = 0; q < ends.Count && ok; q++)
                {
                    int e = ends[q];
                    bool hot = false;
                    for (int u = e - 4; u <= e; u++) hot |= fast[u];
                    // 꺾인 두 음이 일직선 음보다 빨리 와야 U턴
                    double straight = units[e - 2].Time - units[e - 3].Time, bend = units[e + 1 < c ? e + 1 : e].Time - units[e].Time;
                    if (!hot || !(bend < 0.75 * straight)) ok = false;
                    // 같은 손이 두 묶음 뒤 같은 손가락: 한 손가락 회복
                    if (q + 2 < ends.Count && units[ends[q + 2] - 4].Time - units[e - 4].Time < o.FingerSec - 1e-9) ok = false;
                }
                if (ok)
                {
                    int last = ends[ends.Count - 1], tail = last;
                    double sg = units[last - 2].Time - units[last - 3].Time;
                    while (tail + 1 < c && tail - last < 3 && single(tail + 1) && !corner(tail + 1)
                        && Math.Abs((units[tail + 1].Time - units[tail].Time - (tail == last ? units[last - 4].Time - units[last - 5 >= 0 ? last - 5 : last - 4].Time : sg)) / sg) <= 0.12)
                        tail++;
                    var arr = new int[ends.Count + 2];
                    arr[0] = ends[0] - 4;
                    for (int q = 0; q < ends.Count; q++) arr[q + 1] = ends[q];
                    arr[ends.Count + 1] = tail;
                    list.Add(arr);
                    k = tail + 1;
                }
                else k++;
            }
            return list;
        }

        // 10키 질주 (3.0.21): 묶음마다 손을 번갈아 소 → 약 → 중(일직선) → 검(첫 꺾임) → 엄(둘째 꺾임). 첫 묶음 손은 막 친 손의 반대, 아니면 주손
        static void AssignTenKey(List<Note> notes, List<Unit> units, int[] ends, Layout layout, FingerOptions o, State st, Plan plan, int main,
            int lastHand, double[] handAt)
        {
            Role[] roles = { Role.Pinky, Role.Ring, Role.Middle, Role.Index, Role.Thumb1 };
            double t0 = units[ends[0]].Time;
            int hand = lastHand >= 0 && t0 - handAt[lastHand] < o.FingerSecOf(lastHand) ? 1 - lastHand : main;
            int lastEnd = ends[ends.Length - 2], tailEnd = ends[ends.Length - 1];
            for (int q = 1; q < ends.Length; q++)
            {
                // 묶음 끝마다 5음, 마지막 칸은 뒤에 붙인 일직선 음(소약중)
                int e = q < ends.Length - 1 ? ends[q] : tailEnd;
                int count = q < ends.Length - 1 ? 5 : tailEnd - lastEnd;
                if (count <= 0) break;
                int first = q < ends.Length - 1 ? e - 4 : lastEnd + 1;
                int id = TenRollBase + units[first].Start;
                // 뒤에 붙인 일직선은 검지부터 빈틈없이 (사용자 규칙 3.0.12): 3음 약 → 중 → 검
                Role[] rs = count == 5 ? roles : count == 3 ? new[] { Role.Ring, Role.Middle, Role.Index } : count == 2 ? new[] { Role.Middle, Role.Index } : new[] { Role.Index };
                for (int r = 0; r < count; r++)
                {
                    Note note = notes[units[first + r].Start];
                    int s = layout.SlotOf[hand, (int)rs[r]];
                    var pref = new List<int> { s };
                    foreach (int s2 in layout.ByPriority[hand]) if (!pref.Contains(s2)) pref.Add(s2);
                    int slot = st.Pick(pref, note, plan, false);
                    Propose(note, slot, layout);
                    note.Tier = 10;
                    note.Section = TenBase + units[ends[0]].Start;
                    note.Burst = true;
                    note.RollId = id;
                    note.RollTail = r > 0;
                    note.Label = "10키 질주 · " + Patterns.HandName(hand) + " " + Patterns.RoleName(layout.Roles[slot]);
                    handAt[hand] = Math.Max(handAt[hand], note.Time);
                }
                plan.Rolls++;
                hand = 1 - hand;
            }
            plan.MaxTier = Math.Max(plan.MaxTier, 10);
        }

        // 짝 a(동타 a, 1키 a+1) 다음에 짝 b가 0.4초 안에 이어지는지. 사이에는 1키 하나까지.
        static bool Linked(List<Unit> units, bool[] pair, int a, int b)
        {
            if (a < 0 || b >= units.Count || !pair[a] || !pair[b]) return false;
            if (b == a + 3 && units[a + 2].Count != 1) return false;
            if (b != a + 2 && b != a + 3) return false;
            return units[b].Time - units[a + 1].Time < ChordAlternateSec;
        }

        // ---- 동타 모양 ----

        static List<int> ChordShape(Layout layout, int hand, int m, bool big, double t, double[] handChordAt, int[] shapeTurn,
            FingerOptions o, out string name, double recFactor = 1.0)
        {
            name = null;
            if (big && layout.ByPriority[hand].Count >= m) return OneHand(layout, hand, m, o.Style);
            // 2동타 기본은 검지+중지. 같은 손 동타가 손가락이 회복되기 전에 돌아올 만큼 빠르면(손속을 넘으면)
            // 중지+약지 / 검지+엄지 짝을 번갈아 (사용자 규칙)
            if (m == 2 && t - handChordAt[hand] < o.RecoveryOf(Role.Middle, hand) * recFactor)
            {
                List<int> s = o.TwoKeyRuns ? TwoKeyStacked(layout, hand, shapeTurn[hand], out name) : StackedSlots(layout, hand, shapeTurn[hand], o.Style, out name);
                if (s != null) return s;
            }
            return ChordSlots(layout, hand, m, o.Style);
        }

        static void Propose(Note note, int slot, Layout layout)
        {
            note.Proposed = slot;
            note.Hand = slot >= 0 ? layout.Hand[slot] : -1;
        }

        // 키 상태: 홀드로 누르고 있는 키와 마지막으로 누른 시간
        sealed class State
        {
            readonly Layout layout;
            readonly FingerOptions o;
            readonly double[] heldUntil, lastDown;
            public State(Layout l, FingerOptions opt)
            {
                layout = l;
                o = opt;
                heldUntil = new double[l.Count];
                lastDown = new double[l.Count];
                for (int i = 0; i < l.Count; i++) { heldUntil[i] = double.NegativeInfinity; lastDown[i] = double.NegativeInfinity; }
            }

            // 누를 수 있는 키: 홀드로 누르고 있지 않고, 그 손가락 회복 시간의 절반은 지났다 (한 손가락이 말도 안 되게 연달아 누르지 않게)
            bool Free(int s, double t)
            {
                return heldUntil[s] + MinRepress <= t && t - lastDown[s] >= Math.Max(MinRepress, 0.5 * o.RecoveryOf(layout.Roles[s], layout.Hand[s]));
            }

            bool Ok(int s, bool fingersOnly) { return !fingersOnly || (int)layout.Roles[s] < 4; }

            // 그 손가락이 회복됐는지 (사람 손가락 모델의 회복 시간)
            public bool Rested(int s, double t)
            {
                return Free(s, t) && t - lastDown[s] >= o.RecoveryOf(layout.Roles[s], layout.Hand[s]) - 1e-9;
            }

            // 회복의 절반은 지나 누를 수 있는지 (2키기반 규칙)
            public bool IsFree(int s, double t) { return Free(s, t); }
            public bool AllFree(List<int> slots, double t)
            {
                foreach (int s in slots) if (!Free(s, t)) return false;
                return true;
            }

            public bool AllRested(List<int> slots, double t)
            {
                foreach (int s in slots) if (!Rested(s, t)) return false;
                return true;
            }

            // 선호 순서에서 회복된 키 → 눌 수 있는 키 → 가장 오래 쉰 키 (rest=false면 회복은 보지 않는다)
            public int Pick(List<int> pref, Note note, Plan plan) { return Pick(pref, note, plan, true); }

            // fingersOnly: 혼자 치는 홑음이라 엄지·손날은 쓰지 않는다 (사용자 규칙 3.0: 엄지·손날은 손가락과 함께만)
            public int Pick(List<int> pref, Note note, Plan plan, bool rest, bool fingersOnly = false)
            {
                double t = note.Time;
                int slot = -1;
                if (rest) foreach (int s in pref) if (Ok(s, fingersOnly) && Rested(s, t)) { slot = s; break; }
                if (slot < 0) foreach (int s in pref) if (Ok(s, fingersOnly) && Free(s, t)) { slot = s; break; }
                if (slot < 0)
                {
                    double best = double.PositiveInfinity;
                    for (int s = 0; s < layout.Count; s++)
                        if (Ok(s, fingersOnly) && Free(s, t) && lastDown[s] < best) { best = lastDown[s]; slot = s; }
                }
                if (slot < 0)
                {
                    // 정말 없으면 가장 먼저 풀리는 키 (타임라인에서 앞 입력을 짧게 끊는다)
                    double best = double.PositiveInfinity;
                    for (int s = 0; s < layout.Count; s++)
                        if (Ok(s, fingersOnly) && Math.Max(heldUntil[s], lastDown[s]) < best) { best = Math.Max(heldUntil[s], lastDown[s]); slot = s; }
                }
                if (slot < 0) slot = pref.Count > 0 ? pref[0] : 0;
                lastDown[slot] = t;
                if (note.IsHold) heldUntil[slot] = note.Release;
                return slot;
            }
        }

        static int MaxTier(Layout l)
        {
            int fingers = l.Inner[0].Count + l.Inner[1].Count;
            int thumbs = (l.Thumb[0] >= 0 ? 1 : 0) + (l.Thumb[1] >= 0 ? 1 : 0);
            if (fingers >= 8 && thumbs > 0) return 10;
            int best = 1;
            foreach (int t in Tiers) if (t <= fingers) best = t;
            if (fingers == 3) best = 2;
            return Math.Max(1, best);
        }

        static int Clamp(int tier, int maxTier)
        {
            if (tier <= maxTier) return tier;
            int best = 1;
            foreach (int t in Tiers) if (t <= maxTier) best = t;
            return best;
        }

        // 3.0부터 밖안만: 손 안은 늘 바깥 → 안쪽
        static bool InOut(int hand, RollStyle style) { return false; }

        // 손 h의 안쪽 f개 손가락을 롤 방식 순서로
        internal static List<int> HandSeq(Layout l, int h, int f, RollStyle style)
        {
            var list = new List<int>();
            for (int i = 0; i < Math.Min(f, l.Inner[h].Count); i++) list.Add(l.Inner[h][i]);
            if (!InOut(h, style)) list.Reverse();
            return list;
        }

        public static List<int> Cycle(Layout l, int tier, int main, RollStyle style)
        {
            int off = 1 - main;
            var cycle = new List<int>();
            if (tier <= 1)
            {
                cycle.Add(l.Inner[main][0]);
                return cycle;
            }
            int f = Math.Min(tier, 8) / 2;
            // 8키를 넘으면 손마다 엄지 하나를 더한다. 엄지는 손가락 롤 안에서 검지 바로 앞 (고수 영상: 소 약 중 엄지 검)
            if (tier > 8 && f == 4)
            {
                cycle.AddRange(OneHand(l, main, f + (l.Thumb[main] >= 0 ? 1 : 0), style));
                cycle.AddRange(OneHand(l, off, f + (l.Thumb[off] >= 0 ? 1 : 0), style));
                return cycle;
            }
            cycle.AddRange(HandSeq(l, main, f, style));
            cycle.AddRange(HandSeq(l, off, f, style));
            return cycle;
        }

        static List<int> Rotate(List<int> cycle, int p)
        {
            var r = new List<int>(cycle.Count);
            for (int i = 0; i < cycle.Count; i++) r.Add(cycle[((p + i) % cycle.Count + cycle.Count) % cycle.Count]);
            return r;
        }

        // 동타 모양 (지퍼 키뷰어 분석): 2~4동타는 한 손, 5동타는 엄지가 있으면 한 손,
        // 그보다 크면 주손(지금 차례인 손)이 반올림한 절반, 나머지는 반대 손. 6=3+3, 8=4+4, 9=5(엄지)+4.
        // 한 손에 4개를 넘게 담을 때는 엄지 → 손날 순으로 넓힌다 (16키면 손당 8개까지).
        static List<int> ChordSlots(Layout l, int hand, int m, RollStyle style)
        {
            int other = 1 - hand;
            var slots = new List<int>();
            bool oneHand = m <= Math.Min(4, l.Inner[hand].Count) || (m == 5 && l.Inner[hand].Count >= 4 && l.Thumbs[hand].Count > 0);
            if (oneHand || l.ByPriority[other].Count == 0)
            {
                slots.AddRange(OneHand(l, hand, m, style));
            }
            else
            {
                int a = (m + 1) / 2;
                slots.AddRange(OneHand(l, hand, a, style));
                slots.AddRange(OneHand(l, other, m - a, style));
            }
            // 16키로도 모자라면 남은 키로 채운다 (그래도 모자라면 동시입력의 재입력이 처리)
            for (int s = 0; slots.Count < m && s < l.Count; s++) if (!slots.Contains(s)) slots.Add(s);
            return slots;
        }

        // 동타가 이 간격 안에 이어지면 손을 번갈아 친다
        const double ChordAlternateSec = 0.4;

        // 빠른 2동타 모양 (사용자 규칙, 3.0.1에서 다시 확인): 같은 손이 손속을 넘겨 다시 동타를 칠 때만
        // 중지+약지 / 검지+엄지 짝을 번갈아. 밖안이면 약지+중지 순서.
        static readonly Role[][] stackedPairs = { new[] { Role.Middle, Role.Ring }, new[] { Role.Index, Role.Thumb1 } };

        // ---- 고BPM 반 박 칸 (3.0.17, 지퍼 QuomodocunquizE CROWN, 사용자 "이건 bpm차이라서 고bpm일때 저패턴이면 이렇게 하는걸로 하자") ----
        //  곡 BPM 300 이상(16분 1200 이상)의 4키 흐름에서 반 박 칸마다 한 손이 그 칸 음을 한 번에 밖안으로 쓴다:
        //  정박 칸(0~0.5) = 주손(오른손), 반박 칸(0.5~1) = 부손. 칸 음 수만큼 그 손 키 (2음 중검 · 3음 약중검 · 4음 소약중검 · 5음 +엄지 · 6음 +엄지2 …).
        //  지퍼(왼손 주손, 좌우 바꿔 봄): 4음 덩어리 정박 오 119/120 · 반박 왼 21/22, 정박 4동타 + 0.25 2동타 = 한 손 6키, 박 앞 32분 3음 = 부손 약중검,
        //  1280 BPM 16분 = 정박 오 중 → 0.25 오 검 → 반박 왼 중 → 0.75 왼 검. 비어 있지 않은 칸이 3개 넘게 이어지고, 칸 시작이 1/8박 칸에 맞는 줄만
        //  (셋잇단은 그대로). 칸에 8음 넘게 있으면 그 칸은 그대로. 비트 짝·홀드·폭타 음과 곡 BPM 395 넘는 곳은 그대로
        const int HighCellRollBase = 9000000;
        const double HighBarrageReuseSec = 0.090;
        static List<int> CellShape(List<Note> notes, int a, int b, Layout layout, int hand)
        {
            var sizes = new List<int>();
            for (int i = a; i <= b;)
            {
                int j = i;
                while (j + 1 <= b && notes[i].Chord >= 0 && notes[j + 1].Chord == notes[i].Chord) j++;
                sizes.Add(j - i + 1);
                i = j + 1;
            }
            bool chordy = false;
            foreach (int z in sizes) if (z > 1) chordy = true;
            if (!chordy || sizes.Count != 2) return null;
            Role[][] shape = null;
            int x = sizes[0], y = sizes[1];
            if (x == 2 && y == 2) shape = new[] { new[] { Role.Middle, Role.Ring }, new[] { Role.Index, Role.Thumb1 } };
            else if (x == 2 && y == 1) shape = new[] { new[] { Role.Ring, Role.Middle }, new[] { Role.Index } };
            else if (x == 3 && y == 1) shape = new[] { new[] { Role.Pinky, Role.Ring, Role.Middle }, new[] { Role.Index } };
            else if (x == 3 && y == 2) shape = new[] { new[] { Role.Pinky, Role.Ring, Role.Middle }, new[] { Role.Index, Role.Thumb1 } };
            else if (x == 4 && y == 2) shape = new[] { new[] { Role.Pinky, Role.Ring, Role.Middle, Role.Thumb2 }, new[] { Role.Index, Role.Thumb1 } };
            else if (x == 1 && y == 2) shape = new[] { new[] { Role.Ring }, new[] { Role.Middle, Role.Index } };
            if (shape == null) return null;
            var r = new List<int>();
            foreach (Role[] g in shape)
                foreach (Role role in g)
                {
                    int s = layout.SlotOf[hand, (int)role];
                    if (s < 0) return null;   // 키 제한 등으로 그 손가락이 없으면 쓸기
                    r.Add(s);
                }
            return r;
        }

        internal static void HighBeatCells(List<Note> notes, Layout layout, FingerOptions o, Plan plan)
        {
            int n = notes.Count;
            int main = layout.Inner[o.MainHand].Count > 0 ? o.MainHand : 1 - o.MainHand;
            if (layout.Inner[1 - main].Count == 0) return;
            // 같은 손이 한 박마다 돌아오므로 한 박이 손가락 회복의 1.25배(약 150ms, 곡 BPM 395)보다 짧으면 쓰지 않는다
            //  (그보다 빠른 곳은 동타 여러개 오 오 왼 왼 · 3음 묶음 번갈기 · 폭타 같은 예전 규칙). 폭타 음은 폭타 규칙 그대로
            Func<int, bool> cand = i => HighBeat(notes[i]) && !double.IsNaN(notes[i].Beat) && notes[i].BeatSec >= 1.25 * o.FingerSec - 1e-9
                && notes[i].Tier >= 4 && !notes[i].IsHold && notes[i].Group < 0 && !notes[i].Barrage;
            Func<int, long> cell = i => (long)Math.Floor((notes[i].Beat + 0.01) * 2);
            int a = 0;
            while (a < n)
            {
                if (!cand(a)) { a++; continue; }
                int b = a;
                while (b + 1 < n && cand(b + 1) && cell(b + 1) - cell(b) <= 1 && cell(b + 1) >= cell(b)) b++;
                // [a, b]: 칸이 끊기지 않고 이어지는 후보 음들 → 칸으로 나눈다
                var cells = new List<int[]>();
                for (int i = a; i <= b;)
                {
                    int j = i;
                    while (j + 1 <= b && cell(j + 1) == cell(i)) j++;
                    cells.Add(new[] { i, j });
                    i = j + 1;
                }
                // 칸 첫 음이 1/8박 칸에 맞는 비율 (셋잇단이면 반박 칸 첫 음이 0.67박이라 빠진다. 사이에 끼는 불규칙한 음은 괜찮다:
                //  CROWN 35.36·35.40초 0.58·0.79박 음도 지퍼는 반박 칸 손)
                int starts = cells.Count, onGrid = 0;
                foreach (int[] c in cells)
                {
                    double x = notes[c[0]].Beat * 8;
                    if (Math.Abs(x - Math.Round(x)) < 0.12) onGrid++;
                }
                if (cells.Count >= 3 && onGrid >= 0.65 * starts)
                {
                    foreach (int[] c in cells)
                    {
                        int m = c[1] - c[0] + 1;
                        int hand = cell(c[0]) % 2 == 0 ? main : 1 - main;
                        if (m > 8 || m > layout.ByPriority[hand].Count) continue;   // 폭타 칸은 폭타 규칙
                        // 칸 안이 동타면 배운 모양 (3.0.18, 사용자 "약소 중검은 안밖 타법, 밖안에서는 중약+검엄": 2+2 중약 → 검엄 · 2+1 약중 → 검 ·
                        //  3+1 소약중 → 검 · 3+2 소약중 → 검엄 · 4+2 소약중엄2 → 검엄 · 1+2 약 → 중검). 홑음뿐이면 그 손 밖안 쓸기
                        List<int> slots = CellShape(notes, c[0], c[1], layout, hand) ?? OneHand(layout, hand, m, o.Style);
                        if (slots.Count < m) continue;
                        bool same = true;
                        for (int q = 0; q < m && same; q++) same = notes[c[0] + q].Proposed == slots[q];
                        int id = HighCellRollBase + c[0];
                        for (int q = 0; q < m; q++)
                        {
                            Note note = notes[c[0] + q];
                            Propose(note, slots[q], layout);
                            note.RollId = id;
                            note.RollTail = q > 0;
                            note.Tier = Math.Max(4, note.Tier);
                            note.Wiper = note.Barrage && m >= 4;
                            note.Label = "반 박 쓸기 " + m + "음 · " + Patterns.HandName(hand) + " " + Patterns.RoleName(layout.Roles[slots[q]]);
                        }
                        if (!same) plan.HighCells += m;
                    }
                }
                a = b + 1;
            }
        }

        // 한 손이 쓸고 난 바로 뒤 동타는 반대 손 (3.0.14, 사용자 "8키로 와이퍼 한후 동타나올때 한손 6키로 처리하는데 이건 반대손 동타로 처리하게 해줘",
        //  Sentinel 6.3초: 왼손이 32비트 8키 짝 약 → 중 → 검 → 엄을 쓸고 32ms 뒤 동타 검중까지 왼손). 짝은 손을 정한 뒤에 다시 정해서
        //  그 뒤 동타의 손이 짝을 몰랐다. 같은 손이 짝·질주·트릴·폭타로 2음 넘게 이어 친 바로 뒤(한 손가락 회복 안)에 그 손으로 정한 2~4동타는,
        //  반대 손이 한 손 간격을 쉬었고 바로 뒤에도 한 손 간격 안에 반대 손 음이 없으며 같은 손가락들이 회복의 절반을 쉬었으면 반대 손 같은 손가락으로
        internal static void ChordAfterSweep(List<Note> notes, Layout layout, FingerOptions o, Plan plan)
        {
            int n = notes.Count;
            for (int i = 1; i < n;)
            {
                int j = i + 1;
                if (notes[i].Chord >= 0) while (j < n && notes[j].Chord == notes[i].Chord) j++;
                int m = j - i, h = notes[i].Hand;
                bool ok = notes[i].Chord >= 0 && m >= 2 && m <= 4 && h >= 0;
                for (int k = i; k < j && ok; k++)
                    ok = notes[k].Hand == h && notes[k].Proposed >= 0 && !notes[k].IsHold && notes[k].Group < 0 && !notes[k].Burst && !notes[k].Trill && !notes[k].Barrage
                        && notes[k].RollId < 0;   // 롤 머리 동타(밖안 쓸기 소약 → 중 → 검 등)는 꼬리와 한 동작이라 옮기지 않는다
                if (ok)
                {
                    int run = 0;
                    bool sweep = false;
                    for (int k = i - 1; k >= 0 && notes[k].Hand == h; k--)
                    {
                        run++;
                        sweep |= notes[k].Group >= 0 || notes[k].Burst || notes[k].Trill || notes[k].Barrage || notes[k].Wiper;
                    }
                    double t = notes[i].Time;
                    ok = run >= 2 && sweep && t - notes[i - 1].Time < o.FingerSec;
                    if (ok)
                    {
                        double otherBefore = double.NegativeInfinity, otherAfter = double.PositiveInfinity;
                        for (int k = i - 1; k >= 0 && t - notes[k].Time < 1.0; k--) if (notes[k].Hand == 1 - h) { otherBefore = notes[k].Time; break; }
                        for (int k = j; k < n && notes[k].Time - t < 1.0; k++) if (notes[k].Hand == 1 - h) { otherAfter = notes[k].Time; break; }
                        double hs = o.HandSecOf(1 - h);
                        ok = t - otherBefore >= hs - 1e-9 && otherAfter - notes[j - 1].Time >= hs - 1e-9;
                    }
                    var to = new int[m];
                    for (int k = i; k < j && ok; k++)
                    {
                        Role r = layout.Roles[notes[k].Proposed];
                        int s2 = layout.SlotOf[1 - h, (int)r];
                        if (s2 < 0) { ok = false; break; }
                        to[k - i] = s2;
                        for (int q = i - 1; q >= 0 && t - notes[q].Time < 0.5 * o.RecoveryOf(r, 1 - h); q--)
                            if (notes[q].Proposed == s2) { ok = false; break; }
                    }
                    if (ok)
                        for (int k = i; k < j; k++) { Propose(notes[k], to[k - i], layout); plan.ChordMoves++; }
                }
                i = j;
            }
        }

        // 2키기반 설정 (3.0.14, 사용자 "엄지는 검지와 같은 순간에만, 독립적인 엄+검 동타처리는 없어"): 같은 손이 회복의 절반 안에 다시
        //  2동타를 치면 검지+중지 / 약지+소지를 번갈아 (엄지 없음). 동타 안은 안쪽부터
        static List<int> TwoKeyStacked(Layout l, int hand, int turn, out string name)
        {
            name = null;
            Role[] roles = turn % 2 == 0 ? new[] { Role.Ring, Role.Pinky } : new[] { Role.Index, Role.Middle };
            var slots = new List<int>();
            foreach (Role r in roles) { int s = l.SlotOf[hand, (int)r]; if (s < 0) return null; slots.Add(s); }
            name = Patterns.RoleName(roles[0]) + "+" + Patterns.RoleName(roles[1]);
            return slots;
        }

        static List<int> StackedSlots(Layout l, int hand, int turn, RollStyle style, out string name)
        {
            name = null;
            Role[] roles = stackedPairs[turn % 2];
            if (roles[0] == Role.Middle) roles = new[] { Role.Ring, Role.Middle };
            var slots = new List<int>();
            var names = new List<string>();
            foreach (Role r in roles)
            {
                int s = l.SlotOf[hand, (int)r];
                if (s < 0) return null;
                slots.Add(s);
                names.Add(Patterns.RoleName(r));
            }
            name = string.Join("+", names.ToArray());
            return slots;
        }

        internal static List<int> OneHand(Layout l, int h, int m, RollStyle style)
        {
            List<int> r = l.HandSet(h, m);   // 7키 = 손가락 4 + 엄지 + 손날 둘 (3.0.15)
            bool inOut = InOut(h, style);
            // 누르는 순서: 롤 방식. 엄지는 검지 바로 바깥에서 검지와 짝을 이룬다 (Rolling Practice: 엄지를 살짝 먼저)
            r.Sort((a, b) =>
            {
                int c = Layout.SpatialRank(l.Roles[a]).CompareTo(Layout.SpatialRank(l.Roles[b]));
                return inOut ? c : -c;
            });
            return r;
        }

        static string TierLabel(int tier, RollStyle style)
        {
            const string s = "밖안";
            switch (tier)
            {
                case 1: return "1키";
                case 2: return "2키 교대";
                case 10: return "8키+엄지 " + s;
                default: return tier + "키 " + s;
            }
        }
    }
}
