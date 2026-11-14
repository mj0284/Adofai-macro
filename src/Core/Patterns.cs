using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    // 비트 패턴 타법 (사용자 규칙)
    //  - 24비트 → 6키: 주손 약지+중지로 동타 한 번 → 주손 검지+엄지로 동타 한 번 → 부손 중지+검지로 한 번. 한 박 6음 = 짝 3개.
    //  - 32비트 → 8키 (겹친 동타 규칙): 양손 모두 중지+약지로 2개, 검지+엄지로 2개. 한 박 8음 = 짝 4개.
    //  - 6키가 손속을 넘으면 12키: 손마다 엄지로 2개 + 나머지 네 손가락(약지+소지, 중지+검지), 양손 번갈아.
    //  - 8키가 손속을 넘으면 16키: 손마다 모든 손가락 + 엄지 2키 + 손날 2키, 양손 번갈아.
    //  - 48비트는 12키, 64비트 이상은 16키부터. 16키로도 손속을 넘으면 패턴을 쓰지 않고 일반 동시입력이 묶는다.
    // 짝 두 음은 한 순간에 함께 누른다(동타). 24비트 짝의 오차는 15°(Perfect ±30° 안), 32비트는 11.25°(XPerfect 안).
    // 박자 위치는 게임의 entryBeat(타일 BPM 기준)로 맞춰서 짝이 박 경계에서 시작한다.
    public static class Patterns
    {
        public struct Motion
        {
            public bool Main;
            public Role A, B;
            public Motion(bool main, Role a, Role b) { Main = main; A = a; B = b; }
        }

        public static readonly Motion[] Six =
        {
            new Motion(true, Role.Ring, Role.Middle),
            new Motion(true, Role.Index, Role.Thumb1),
            new Motion(false, Role.Middle, Role.Index),
        };

        public static readonly Motion[] Eight =
        {
            new Motion(true, Role.Middle, Role.Ring),
            new Motion(true, Role.Index, Role.Thumb1),
            new Motion(false, Role.Middle, Role.Ring),
            new Motion(false, Role.Index, Role.Thumb1),
        };

        public static readonly Motion[] Twelve =
        {
            new Motion(true, Role.Ring, Role.Pinky),
            new Motion(false, Role.Ring, Role.Pinky),
            new Motion(true, Role.Middle, Role.Index),
            new Motion(false, Role.Middle, Role.Index),
            new Motion(true, Role.Thumb1, Role.Thumb2),
            new Motion(false, Role.Thumb1, Role.Thumb2),
        };

        public static readonly Motion[] Sixteen =
        {
            new Motion(true, Role.Palm1, Role.Palm2),
            new Motion(false, Role.Palm1, Role.Palm2),
            new Motion(true, Role.Ring, Role.Pinky),
            new Motion(false, Role.Ring, Role.Pinky),
            new Motion(true, Role.Middle, Role.Index),
            new Motion(false, Role.Middle, Role.Index),
            new Motion(true, Role.Thumb1, Role.Thumb2),
            new Motion(false, Role.Thumb1, Role.Thumb2),
        };

        public static Motion[] Table(int keys)
        {
            switch (keys)
            {
                case 6: return Six;
                case 8: return Eight;
                case 12: return Twelve;
                default: return Sixteen;
            }
        }

        public static void Plan(List<Note> notes, Layout layout, FingerOptions o, Plan plan)
        {
            if (!o.BeatPatterns || notes.Count < 4) return;
            int main = layout.Inner[o.MainHand].Count > 0 ? o.MainHand : 1 - o.MainHand;
            if (layout.ByPriority[1 - main].Count == 0) return;

            int n = notes.Count;
            var cls = new int[n];
            for (int i = 1; i < n; i++) cls[i] = Snap(notes[i].Beat - notes[i - 1].Beat);

            int group = 0;
            for (int i = 1; i < n;)
            {
                int c = cls[i];
                if (c < 24) { i++; continue; }
                double g0 = notes[i].Time - notes[i - 1].Time;
                int j = i;
                while (j + 1 < n && cls[j + 1] == c && Similar(notes[j + 1].Time - notes[j].Time, g0)) j++;
                PlanRun(notes, i - 1, j, c, layout, o, plan, main, ref group);
                i = j + 1;
            }
        }

        // 박자 간격 → N비트 (4/Δbeat). 표준 분할이 아니면 0
        public static int Snap(double dbeat)
        {
            if (!(dbeat > 1e-6)) return 0;
            double n = 4 / dbeat;
            foreach (int c in new[] { 4, 8, 12, 16, 24, 32, 48, 64, 96, 128, 192, 256 })
                if (Math.Abs(n / c - 1) <= 0.04) return c;
            return 0;
        }

        static bool Similar(double g, double g0) { return g0 > 0 && Math.Abs(g / g0 - 1) <= 0.1; }

        static void PlanRun(List<Note> notes, int a, int b, int beatClass, Layout layout, FingerOptions o, Plan plan, int main, ref int group)
        {
            if (b - a + 1 < 4) return;
            var gaps = new List<double>();
            for (int k = a + 1; k <= b; k++) gaps.Add(notes[k].Time - notes[k - 1].Time);
            gaps.Sort();
            double g = gaps[gaps.Count / 2];
            // 느린 24비트는 짝으로 묶지 않는다 (홑음으로도 2키 교대 안쪽이면 그냥 친다)
            if (g >= o.MinGapFor(2)) return;

            int perBeat = beatClass / 4;
            int keys = beatClass == 24 ? 6 : beatClass == 32 ? 8 : beatClass == 48 ? 12 : 16;
            bool escalated = false;
            while (!Feasible(Table(keys), g, layout, o, main))
            {
                if (keys == 6) keys = 12;
                else if (keys == 8) keys = 16;
                else return; // 16키로도 손속을 넘으면 일반 동시입력에 맡긴다
                escalated = true;
            }

            Motion[] motions = Table(keys);
            int cycle = motions.Length * 2;
            // 비트 패턴 구간은 따로 번호를 매긴다 (Fingering 구간 번호와 겹치지 않게)
            for (int k = a; k <= b; k++) { notes[k].Tier = keys; notes[k].Section = 1000000 + a; }
            string head = beatClass + "비트 " + keys + "키" + (escalated ? "(손속 초과)" : "");
            string key = beatClass + "비트 " + keys + "키";
            int used;
            plan.PatternUse.TryGetValue(key, out used);

            for (int k = a; k <= b;)
            {
                Note note = notes[k];
                long step = (long)Math.Round(note.Beat * perBeat);
                int pos = (int)(((step % cycle) + cycle) % cycle);
                Motion m = motions[pos / 2];
                int hand = m.Main ? main : 1 - main;
                bool pairStart = pos % 2 == 0 && k + 1 <= b && !note.IsHold && !notes[k + 1].IsHold
                    && (long)Math.Round(notes[k + 1].Beat * perBeat) == step + 1;

                if (pairStart)
                {
                    Set(notes[k], layout, hand, m.A, group, head, m);
                    Set(notes[k + 1], layout, hand, m.B, group, head, m);
                    group++;
                    plan.PatternPairs++;
                    used++;
                    k += 2;
                }
                else
                {
                    if (!note.IsHold) Set(note, layout, hand, pos % 2 == 0 ? m.A : m.B, -1, head, m);
                    k++;
                }
            }
            plan.PatternUse[key] = used;
            if (escalated) plan.Escalated++;
        }

        static void Set(Note note, Layout layout, int hand, Role role, int group, string head, Motion m)
        {
            int slot = layout.SlotOf[hand, (int)role];
            if (slot < 0) return;
            note.Hand = hand;
            note.Proposed = slot;
            note.Group = group;
            note.Label = head + " · " + HandName(hand) + " " + PairName(m);
        }

        public static string PairName(Motion m)
        {
            bool thumbs = (m.A == Role.Thumb1 || m.A == Role.Thumb2) && (m.B == Role.Thumb1 || m.B == Role.Thumb2);
            bool palms = (m.A == Role.Palm1 || m.A == Role.Palm2) && (m.B == Role.Palm1 || m.B == Role.Palm2);
            if (thumbs) return "엄지 2키";
            if (palms) return "손날 2키";
            return RoleName(m.A) + "+" + RoleName(m.B);
        }

        // 손속(같은 손 동작 간격)과 손가락 회복을 지킬 수 있는지, 필요한 키가 다 있는지
        public static bool Feasible(Motion[] motions, double g, Layout layout, FingerOptions o, int main)
        {
            int c = motions.Length;
            for (int h = 0; h < 2; h++)
            {
                var at = new List<int>();
                for (int i = 0; i < c; i++)
                {
                    int hand = motions[i].Main ? main : 1 - main;
                    if (hand != h) continue;
                    at.Add(i);
                    if (layout.SlotOf[hand, (int)motions[i].A] < 0 || layout.SlotOf[hand, (int)motions[i].B] < 0) return false;
                    // 같은 키는 한 주기에 한 번: 주기 길이가 손가락 회복보다 짧으면 안 된다
                    if (c * 2 * g < Math.Max(o.RecoveryOf(motions[i].A), o.RecoveryOf(motions[i].B)) - 1e-9) return false;
                }
                if (at.Count == 0) continue;
                int minSpacing = int.MaxValue;
                for (int i = 0; i < at.Count; i++)
                {
                    int next = i + 1 < at.Count ? at[i + 1] : at[0] + c;
                    minSpacing = Math.Min(minSpacing, (next - at[i]) * 2);
                }
                if (minSpacing * g < o.HandSecOf(h) - 1e-9) return false;
            }
            return true;
        }

        public static string HandName(int hand) { return hand == 0 ? "왼손" : "오른손"; }

        public static string RoleName(Role r)
        {
            switch (r)
            {
                case Role.Index: return "검지";
                case Role.Middle: return "중지";
                case Role.Ring: return "약지";
                case Role.Pinky: return "소지";
                case Role.Thumb1: return "엄지";
                case Role.Thumb2: return "엄지2";
                case Role.Palm1: return "손날";
                default: return "손날2";
            }
        }
    }
}
