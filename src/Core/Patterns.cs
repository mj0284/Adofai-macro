using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    // 비트 패턴 타법 (사용자 규칙. 사용자가 알려 준 짝은 그대로, 3.0.1)
    //  - 24비트 → 6키: 주손 약지+중지 → 주손 검지+엄지 → 부손 중지+검지. 한 박 6음 = 짝 3개.
    //  - 32비트 → 8키 (밖안): 손마다 소지+약지 → 중지+검지 (손가락 8개, 3.0.15), 주손 먼저. 한 박 8음 = 짝 4개.
    //  - 6키가 손속을 넘으면 12키(엄지 2키 + 네 손가락): 손마다 소지+약지 / 중지+엄지2 / 엄지+검지, 양손 번갈아.
    //  - 8키가 손속을 넘으면 16키: 손마다 8키를 밖→안으로 쓸기 (소+손날2 → 약+손날1 → 중+엄지2 → 엄지+검), 주손 먼저.
    //  짝마다 손가락이 하나는 들어간다 (엄지·손날은 혼자 쓰지 않는다, 3.0).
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

        // 2키기반 설정의 4키 폭타 (3.0.14): 손마다 중지 → 검지, 주손 먼저
        public static readonly Motion[] Four =
        {
            new Motion(true, Role.Middle, Role.Index),
            new Motion(false, Role.Middle, Role.Index),
        };

        public static readonly Motion[] Six =
        {
            new Motion(true, Role.Ring, Role.Middle),
            new Motion(true, Role.Index, Role.Thumb1),
            new Motion(false, Role.Middle, Role.Index),
        };

        // 32비트 8키 (밖안): 손마다 소지+약지 → 중지+검지, 손가락 8개 (3.0.15 사용자 "BPM이 일정한 8키질주는 엄지말고 손가락 8개로 치게 해줘".
        //  3.0.1~3.0.14는 손마다 약지+중지 → 검지+엄지)
        public static readonly Motion[] EightOutIn =
        {
            new Motion(true, Role.Pinky, Role.Ring),
            new Motion(true, Role.Middle, Role.Index),
            new Motion(false, Role.Pinky, Role.Ring),
            new Motion(false, Role.Middle, Role.Index),
        };

        public static readonly Motion[] Twelve =
        {
            new Motion(true, Role.Pinky, Role.Ring),
            new Motion(false, Role.Pinky, Role.Ring),
            new Motion(true, Role.Middle, Role.Thumb2),
            new Motion(false, Role.Middle, Role.Thumb2),
            new Motion(true, Role.Thumb1, Role.Index),
            new Motion(false, Role.Thumb1, Role.Index),
        };

        // 16키: 손마다 8키를 밖 → 안으로 쓸기 (Fingering.Sweep8 순서를 두 개씩)
        public static readonly Motion[] Sixteen =
        {
            new Motion(true, Role.Pinky, Role.Palm2),
            new Motion(true, Role.Ring, Role.Palm1),
            new Motion(true, Role.Middle, Role.Thumb2),
            new Motion(true, Role.Thumb1, Role.Index),
            new Motion(false, Role.Pinky, Role.Palm2),
            new Motion(false, Role.Ring, Role.Palm1),
            new Motion(false, Role.Middle, Role.Thumb2),
            new Motion(false, Role.Thumb1, Role.Index),
        };

        public static Motion[] Table(int keys) { return Table(keys, RollStyle.OutIn); }

        public static Motion[] Table(int keys, RollStyle style)
        {
            switch (keys)
            {
                case 4: return Four;
                case 6: return Six;
                case 8: return EightOutIn;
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
                // 진짜 동타(타법이 묶은 동타)에 속한 음은 짝으로 다시 묶지 않는다 (동타가 반으로 갈라진다)
                // 일직선 질주 묶음(3~8연타)은 질주 규칙이 먼저다
                if (c < 24 || notes[i].Chord >= 0 || notes[i - 1].Chord >= 0 || notes[i].Burst || notes[i - 1].Burst) { i++; continue; }
                double g0 = notes[i].Time - notes[i - 1].Time;
                int j = i;
                while (j + 1 < n && cls[j + 1] == c && notes[j + 1].Chord < 0 && !notes[j + 1].Burst && Similar(notes[j + 1].Time - notes[j].Time, g0)) j++;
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
            // 2키기반으로 칠 빠르기면 짝으로 묶지 않는다 (사용자 규칙 3.0: 타일 BPM이 4키기반 기준을 넘는 곳만)
            if (!o.FourKeyGap(g)) return;

            int perBeat = beatClass / 4;
            int keys = beatClass == 24 ? 6 : beatClass == 32 ? 8 : beatClass == 48 ? 12 : 16;
            int tableKeys = keys;
            // 2키기반 설정은 손속 안에서 가장 적은 키 (3.0.14 사용자 "6키나 8키나 12키나 16키 사용하는 구간에서 3키나 4키 6키나 8키 폭타로 넘겼을때
            //  손속 안넘으면 그걸 우선으로 해"): 짝수 비트는 4키(손마다 중 → 검) → 8키 → 16키, 셋잇단 비트는 6키 → 12키.
            //  같은 손가락은 회복의 절반까지 (2키기반 규칙)
            double recF = 1.0;
            if (o.TwoKeyRuns)
            {
                bool triplet = beatClass % 3 == 0;
                keys = triplet ? 6 : 4;
                recF = 0.5;
            }
            // 3.0.21: 4키기반 설정에서 32비트 4음 바로 뒤(다음 32분 칸)에 동타가 오면 4키 (사용자 인페르노 230~233 "4키 후 동타로 처리"):
            //  주손 중 → 검, 부손 중 → 검, 그 뒤 동타. 예전엔 반 박 칸 자리라 부손 한 손이 소약중검 4키 쓸기
            long baseStep = 0;
            if (!o.TwoKeyRuns && beatClass == 32 && b - a + 1 == 4 && b + 1 < notes.Count && notes[b + 1].Chord >= 0
                && !double.IsNaN(notes[b + 1].Beat) && (long)Math.Round(notes[b + 1].Beat * perBeat) == (long)Math.Round(notes[b].Beat * perBeat) + 1)
            {
                keys = 4;
                baseStep = (long)Math.Round(notes[a].Beat * perBeat);
            }
            bool escalated = false;
            // 4키는 한 손이 두 음을 치고 세 간격 뒤에 다시 (손 간격)
            while (!Feasible(Table(keys, o.Style), g, layout, o, main, recF) || (keys == 4 && 3 * g < o.HandSec - 1e-9))
            {
                if (keys == 4) keys = 8;
                else if (keys == 6) keys = 12;
                else if (keys == 8) keys = 16;
                else return; // 16키로도 손속을 넘으면 일반 동시입력에 맡긴다
                escalated = keys > tableKeys;
            }

            Motion[] motions = Table(keys, o.Style);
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
                int pos = (int)((((step - baseStep) % cycle) + cycle) % cycle);
                Motion m = motions[pos / 2];
                int hand = m.Main ? main : 1 - main;
                bool pairStart = pos % 2 == 0 && k + 1 <= b && !note.IsHold && !notes[k + 1].IsHold
                    && (long)Math.Round(notes[k + 1].Beat * perBeat) == step + 1;

                if (pairStart)
                {
                    Set(notes[k], layout, hand, m.A, group, head, m);
                    Set(notes[k + 1], layout, hand, m.B, group, head, m);
                    // 바로 앞 짝을 같은 손이 쳤으면 이 짝은 그 롤의 이어짐 (약중 → 검엄): 손속 제한 없이 같은 손
                    Motion pm = motions[(pos / 2 + motions.Length - 1) % motions.Length];
                    bool cont = k >= 2 && notes[k - 1].Group == group - 1 && notes[k - 1].Hand == hand && pm.Main == m.Main
                        && notes[k].Time - notes[k - 1].Time < o.FingerSec;
                    notes[k].RollTail = notes[k + 1].RollTail = cont;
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
            // 비트 패턴이 동타+1키 롤보다 먼저다 (롤 표시를 지운다)
            note.RollId = -1;
            note.RollTail = false;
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
        public static bool Feasible(Motion[] motions, double g, Layout layout, FingerOptions o, int main, double recF = 1.0)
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
                    if (c * 2 * g < recF * Math.Max(o.RecoveryOf(motions[i].A, hand), o.RecoveryOf(motions[i].B, hand)) - 1e-9) return false;
                }
                if (at.Count == 0) continue;
                // 같은 손이 바로 이어 치는 두 동작(약중 → 검엄)은 롤 한 번이라 그 사이는 손속을 보지 않는다.
                // 롤이 끝나고 그 손이 다시 칠 때까지의 간격만 손속 이상이면 된다.
                int minSpacing = int.MaxValue;
                for (int i = 0; i < at.Count; i++)
                {
                    int next = i + 1 < at.Count ? at[i + 1] : at[0] + c;
                    if (next - at[i] == 1 && at.Count < c) continue;
                    minSpacing = Math.Min(minSpacing, (next - at[i]) * 2);
                }
                // 손속에 10% 여유가 있어야 짝 타법을 쓴다 (빠듯하면 박자 흔들림에 손속을 넘는다 → 동시입력에 맡긴다)
                if (minSpacing != int.MaxValue && minSpacing * g < o.HandSecOf(h) * 1.1 - 1e-9) return false;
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
