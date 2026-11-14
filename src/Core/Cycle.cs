using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    // 순환 입력 방식 (사용자의 파이썬 매크로 "완성본"에서 가져온 방식).
    //  - 타일마다 키 하나를 그 타일 시각에 그대로 누른다. 손속 제한·동시입력 묶기·비트 짝이 없어 판정 오차가 0이다.
    //  - 빠르기(입력 간격의 BPM)에 따라 쓰는 키 수가 2 → 4 → 8 → 16으로 늘고, 그 키들을 순서대로 돌려 가며 누른다.
    //    셋잇단 박자(6·12·24·48비트)면 3 → 6 → 12키 (사용자 규칙 2.9: 3키 박자는 3·6·12키).
    //  - 순서 (사용자 규칙 2.9): 손마다 차례로, 주손(오른손) 먼저. 손 안은 롤 방식 순서 (안밖 = 안→밖, 밖안 = 밖→안).
    //    손마다 한꺼번에 떼서(레인 정렬) 키뷰어 레인이 계단 모양이 된다.
    //    3키 = 부손(왼손) 1 + 주손(오른손) 2, 6키 = 주손 3 + 부손 3, 12키 = 오 소약중 → 왼 소약중 → 오 검·엄지2 → 왼 검·엄지2.
    //  - 일직선 질주 묶음(3~8연타)은 타법 방식과 같은 질주 규칙 (Fingering.CycleBursts).
    //  - 홀드로 누르고 있는 키는 건너뛴다.
    public static class Cycle
    {
        static readonly int[] tripleClasses = { 6, 12, 24, 48, 96 };

        public static void Assign(List<Note> notes, Layout layout, FingerOptions o, Plan plan)
        {
            plan.Cycle = true;
            int n = notes.Count;
            bool[] burst = Fingering.CycleBursts(notes, layout, o, plan);
            var orders = new Dictionary<int, List<int>>();
            var busyUntil = new double[layout.Count];
            var lastDown = new double[layout.Count];
            for (int s = 0; s < busyUntil.Length; s++) { busyUntil[s] = double.NegativeInfinity; lastDown[s] = double.NegativeInfinity; }
            // 질주 묶음이 키마다 누르는 시각 (곧 묶음이 쓸 키는 피한다)
            var burstUse = new List<double>[layout.Count];
            for (int s = 0; s < layout.Count; s++) burstUse[s] = new List<double>();
            for (int i = 0; i < n; i++) if (burst[i] && notes[i].Proposed >= 0) burstUse[notes[i].Proposed].Add(notes[i].Time);

            int counter = 0, section = -1, lastCode = -1, lastHand = -1;
            for (int i = 0; i < n; i++)
            {
                Note note = notes[i];
                int slot, keys;
                if (burst[i] && note.Proposed >= 0)
                {
                    // 질주 묶음: Fingering이 정한 키 그대로 (Tier·Section·이름도 정해져 있다)
                    slot = note.Proposed;
                    keys = note.Tier;
                    lastCode = -1;
                }
                else
                {
                    // 앞·뒤 입력과의 간격 중 짧은 쪽으로 빠르기를 본다 (연타의 첫 음과 끝 음도 같은 키 수가 되게)
                    double gap = double.PositiveInfinity;
                    int near = -1;
                    if (i > 0) { gap = note.Time - notes[i - 1].Time; near = i - 1; }
                    if (i + 1 < n && notes[i + 1].Time - note.Time < gap) { gap = notes[i + 1].Time - note.Time; near = i + 1; }
                    double bpm = gap <= 1e-9 ? double.PositiveInfinity : 60.0 / gap * (1 + 1e-9); // 경계값이 반올림 오차로 내려가지 않게

                    keys = KeysFor(bpm, o);
                    bool triple = keys > 2 && near >= 0 && Array.IndexOf(tripleClasses, Patterns.Snap(Math.Abs(notes[near].Beat - note.Beat))) >= 0;
                    int code = keys * 2 + (triple ? 1 : 0);
                    List<int> order;
                    if (!orders.TryGetValue(code, out order)) orders[code] = order = triple ? TripleOrder(layout, o, keys) : Order(layout, o, keys);
                    keys = order.Count;
                    if (code != lastCode)
                    {
                        // 새 구간은 주손부터. 단 바로 앞(0.4초 안) 음을 친 손이면 그 반대 손부터 (질주 묶음 뒤 등)
                        section++; lastCode = code; counter = 0;
                        if (lastHand >= 0 && i > 0 && note.Time - notes[i - 1].Time < 0.4 && layout.Hand[order[0]] == lastHand)
                            for (int k = 0; k < order.Count; k++) if (layout.Hand[order[k]] != lastHand) { counter = k; break; }
                    }

                    // 홀드 중인 키, 한 손가락 최소 간격의 절반(65ms) 안에 눌렀거나 곧 질주 묶음이 쓸 키는 건너뛴다.
                    // 그런 키뿐이면(사람 손 밖 빠르기) 20ms 안만 피하고, 그래도 없으면 홀드만 피해서 순서대로.
                    slot = -1;
                    for (int pass = 0; pass < 3 && slot < 0; pass++)
                        for (int k = 0; k < order.Count; k++)
                        {
                            int cand = order[(counter + k) % order.Count];
                            if (busyUntil[cand] > note.Time + 1e-9) continue;
                            double floor = pass == 0 ? 0.5 * o.FingerSec : pass == 1 ? 0.02 : 0;
                            if (floor > 0 && (note.Time - lastDown[cand] < floor || BurstSoon(burstUse[cand], note.Time, floor))) continue;
                            slot = cand; counter += k; break;
                        }
                    if (slot < 0) slot = order[counter % order.Count];
                    counter++;
                    note.Tier = keys;
                    note.Section = section;
                    note.Burst = keys >= 3;   // 3키 이상은 손마다 한꺼번에 뗀다 (레인 정렬)
                    note.Label = "순환 " + keys + "키" + (triple ? "(셋잇단)" : "") + " · " + layout.Label[slot];
                }
                if (note.IsHold) busyUntil[slot] = note.Release;
                lastDown[slot] = note.Time;

                note.Slot = note.Proposed = slot;
                note.Hand = layout.Hand[slot];
                lastHand = note.Hand;
                note.Press = note.Time;
                note.Round = 0;
                note.Strike = plan.Strikes.Count;
                if (note.IsHold) plan.Holds++;
                if (keys > plan.MaxTier) plan.MaxTier = keys;

                var st = new Strike { Hand = note.Hand, Time = note.Time, First = note.Time, Last = note.Time, MinTime = note.Time, Exact = true, Rounds = 1 };
                st.Notes.Add(i);
                Role r = layout.Roles[slot];
                st.UsesThumb = r == Role.Thumb1 || r == Role.Thumb2;
                st.UsesPalm = r == Role.Palm1 || r == Role.Palm2;
                plan.Strikes.Add(st);
            }
        }

        // 이 키를 질주 묶음이 t 뒤 floor 안에 누르나
        static bool BurstSoon(List<double> uses, double t, double floor)
        {
            foreach (double u in uses) if (u > t + 1e-9 && u - t < floor) return true;
            return false;
        }

        // 이 빠르기에서 돌려 쓰는 키 수
        public static int KeysFor(double bpm, FingerOptions o)
        {
            if (bpm >= o.Cycle16Bpm) return 16;
            if (bpm >= o.Cycle8Bpm) return 8;
            if (bpm >= o.Cycle4Bpm) return 4;
            return 2;
        }

        // keys개를 손마다 반씩: 주손 키를 롤 방식 순서로 다 친 뒤 부손. 배치에 키가 모자라면 있는 만큼만.
        static List<int> Order(Layout layout, FingerOptions o, int keys)
        {
            int main = o.MainHand == 0 ? 0 : 1, other = 1 - main;
            int per = Math.Max(1, keys / 2);
            var order = new List<int>(keys);
            order.AddRange(Fingering.OneHand(layout, main, Math.Min(per, layout.ByPriority[main].Count), o.Style));
            order.AddRange(Fingering.OneHand(layout, other, Math.Min(per, layout.ByPriority[other].Count), o.Style));
            if (order.Count == 0) for (int s = 0; s < layout.Count; s++) order.Add(s);
            return order;
        }

        // 셋잇단 박자: 4 → 3키(부손 1 + 주손 2), 8 → 6키(주손 3 + 부손 3), 16 → 12키(오 소약중 → 왼 소약중 → 오 검·엄지2 → 왼 검·엄지2)
        static List<int> TripleOrder(Layout layout, FingerOptions o, int keys)
        {
            int main = o.MainHand == 0 ? 0 : 1, other = 1 - main;
            var order = new List<int>();
            if (keys <= 4)
            {
                // 1 2: 부손(왼손) 1 → 주손(오른손) 2
                order.AddRange(Fingering.HandSeq(layout, other, 1, o.Style));
                order.AddRange(Fingering.HandSeq(layout, main, 2, o.Style));
            }
            else if (keys <= 8)
            {
                order.AddRange(Fingering.HandSeq(layout, main, 3, o.Style));
                order.AddRange(Fingering.HandSeq(layout, other, 3, o.Style));
            }
            else
            {
                Role[] low = { Role.Pinky, Role.Ring, Role.Middle }, high = { Role.Index, Role.Thumb1, Role.Thumb2 };
                order.AddRange(Fingering.Ordered(layout, main, low, o.Style));
                order.AddRange(Fingering.Ordered(layout, other, low, o.Style));
                order.AddRange(Fingering.Ordered(layout, main, high, o.Style));
                order.AddRange(Fingering.Ordered(layout, other, high, o.Style));
            }
            if (order.Count == 0) return Order(layout, o, keys);
            return order;
        }
    }
}
