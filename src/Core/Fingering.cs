using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    // 커뮤니티 타법 규칙으로 입력마다 키를 고른다.
    //  1. 동타: 12ms 이내로 붙은 입력(전체 폭 35ms 이내)은 한 덩어리. 2~4동타는 한 손에 담고 손을 번갈아 간다.
    //     5동타는 엄지가 있으면 한 손, 아니면 3+2. 6은 3+3, 8은 4+4, 9부터 엄지 추가.
    //  2. 구간: 한 손가락이 여유 있게 다시 칠 수 있는 간격(ComfortSec) 이상 쉬면 구간을 끊는다.
    //     혼자 떨어진 입력은 주손 검지(1키).
    //  3. 구간 안에서는 대표 간격(중앙값)으로 손가락 수를 정한다: 2키 → 4키 → 6키 → 8키 → 8키+엄지.
    //     첫 입력은 주손(정박 주손 / 엇박 부손). 순서는 롤 방식(안밖·밖안·계단·역계단)을 따른다.
    //  4. 대표 간격보다 훨씬 빨리 끼어드는 입력은 추가박자: 기본 순환을 깨지 않고 직전 손의 다음 손가락으로 친다
    //     (2키기반·4키기반에서 추가박자를 3키 이상으로 처리하는 방식).
    //  5. 누르고 있는 홀드 키와 막 누른 키(8ms 이내)는 피한다.
    // 여기서 고른 키와 손은 '제안'이다. 손 속도 제한과 동시입력은 Strikes가 마지막에 정한다.
    public static class Fingering
    {
        static readonly int[] Tiers = { 1, 2, 4, 6, 8, 10 };
        const double MinRepress = 0.008;

        sealed class Unit { public int Start, Count; public double Time; }

        public static void Assign(List<Note> notes, Layout layout, FingerOptions o, Plan plan)
        {
            int n = notes.Count;
            if (n == 0) return;
            int main = layout.Inner[o.MainHand].Count > 0 ? o.MainHand : 1 - o.MainHand;
            var st = new State(layout);

            // 1. 동타 묶기
            var units = new List<Unit>();
            for (int i = 0; i < n;)
            {
                int j = i + 1;
                while (j < n && notes[j].Time - notes[j - 1].Time <= o.ChordGapSec && notes[j].Time - notes[i].Time <= o.ChordSpanSec) j++;
                units.Add(new Unit { Start = i, Count = j - i, Time = notes[i].Time });
                i = j;
            }

            double split = o.SplitSec;
            int maxTier = MaxTier(layout);
            // 동타끼리는 구간을 넘어서도 손을 번갈아 (오 4 → 왼 4 → 오 4 …)
            int lastChordHand = -1;
            double lastChordAt = double.NegativeInfinity;
            var handChordAt = new[] { double.NegativeInfinity, double.NegativeInfinity };
            var shapeTurn = new int[2];

            // 2. 구간 나누기
            for (int a = 0; a < units.Count;)
            {
                int b = a + 1;
                while (b < units.Count && units[b].Time - units[b - 1].Time < split) b++;

                int tier = 1;
                double median = double.PositiveInfinity;
                if (b - a >= 2)
                {
                    var gaps = new List<double>(b - a - 1);
                    for (int u = a + 1; u < b; u++) gaps.Add(units[u].Time - units[u - 1].Time);
                    gaps.Sort();
                    median = gaps[gaps.Count / 2];
                    tier = Math.Max(2, Clamp(o.TierForGap(median), maxTier));
                    tier = Math.Min(tier, TierFor(b - a, maxTier));
                }
                plan.MaxTier = Math.Max(plan.MaxTier, tier);

                for (int u = a; u < b; u++)
                    for (int k = 0; k < units[u].Count; k++) { notes[units[u].Start + k].Tier = tier; notes[units[u].Start + k].Section = a; }

                List<int> cycle = Cycle(layout, tier, main, o.Style);
                string tierLabel = TierLabel(tier, o.Style);
                int p = 0, prevSlot = -1;

                for (int u = a; u < b; u++)
                {
                    Unit unit = units[u];
                    double gapPrev = u == a ? double.PositiveInfinity : unit.Time - units[u - 1].Time;
                    bool extra = tier >= 2 && gapPrev < median * 0.6 && prevSlot >= 0;

                    if (unit.Count > 1) for (int k = 0; k < unit.Count; k++) notes[unit.Start + k].Chord = u;
                    if (unit.Count == 1)
                    {
                        Note note = notes[unit.Start];
                        List<int> pref;
                        if (extra) pref = NextInHand(layout, prevSlot, o.Style);
                        else { pref = Rotate(cycle, p); p++; }
                        int slot = st.Pick(pref, note, plan);
                        Propose(note, slot, layout);
                        note.Label = note.IsHold ? "홀드" : extra ? tierLabel + " +추가박자" : tierLabel;
                        prevSlot = slot;
                    }
                    else
                    {
                        plan.Chords++;
                        int hand = cycle.Count > 0 ? layout.Hand[cycle[p % cycle.Count]] : main;
                        if (lastChordHand >= 0 && unit.Time - lastChordAt < ChordAlternateSec && layout.Inner[1 - lastChordHand].Count > 0)
                            hand = 1 - lastChordHand;
                        // 2동타 기본은 검지+중지. 같은 손 동타가 손가락이 회복되기 전에 돌아올 만큼 빠르면
                        // 중지+약지 → 검지+엄지 짝을 번갈아 (사용자 규칙)
                        bool fast = unit.Count == 2 && unit.Time - handChordAt[hand] < o.RecoveryOf(Role.Middle);
                        if (!fast) shapeTurn[hand] = 0;
                        string shapeName = null;
                        List<int> slots = fast ? StackedSlots(layout, hand, unit.Count, shapeTurn, out shapeName) : null;
                        if (slots == null) { slots = ChordSlots(layout, hand, unit.Count, o.Style); shapeName = null; }
                        lastChordHand = hand; lastChordAt = unit.Time; handChordAt[hand] = unit.Time;
                        for (int k = 0; k < unit.Count; k++)
                        {
                            Note note = notes[unit.Start + k];
                            var pref = new List<int>(slots.Count);
                            for (int q = 0; q < slots.Count; q++) pref.Add(slots[(k + q) % slots.Count]);
                            int slot = st.Pick(pref, note, plan);
                            Propose(note, slot, layout);
                            note.Label = note.IsHold ? "홀드" : shapeName != null ? "빠른 동타 " + unit.Count + " · " + Patterns.HandName(hand) + " " + shapeName : "동타 " + unit.Count;
                            prevSlot = slot;
                        }
                        // 동타 다음은 반대 손부터
                        if (cycle.Count > 0)
                        {
                            int guard = 0;
                            do { p++; guard++; } while (guard <= cycle.Count && layout.Hand[cycle[p % cycle.Count]] == hand);
                        }
                    }
                }
                a = b;
            }

            foreach (Note note in notes) if (note.IsHold) plan.Holds++;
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
            readonly double[] heldUntil, lastDown;
            public State(Layout l)
            {
                layout = l;
                heldUntil = new double[l.Count];
                lastDown = new double[l.Count];
                for (int i = 0; i < l.Count; i++) { heldUntil[i] = double.NegativeInfinity; lastDown[i] = double.NegativeInfinity; }
            }

            bool Free(int s, double t)
            {
                return heldUntil[s] + MinRepress <= t && t - lastDown[s] >= MinRepress;
            }

            public int Pick(List<int> pref, Note note, Plan plan)
            {
                double t = note.Time;
                int slot = -1;
                foreach (int s in pref) if (Free(s, t)) { slot = s; break; }
                if (slot < 0)
                {
                    // 선호 키가 다 막혔으면 가장 오래 쉰 키
                    double best = double.PositiveInfinity;
                    for (int s = 0; s < layout.Count; s++)
                        if (Free(s, t) && lastDown[s] < best) { best = lastDown[s]; slot = s; }
                }
                if (slot < 0)
                {
                    // 정말 없으면 가장 먼저 풀리는 키 (타임라인에서 앞 입력을 짧게 끊는다)
                    double best = double.PositiveInfinity;
                    for (int s = 0; s < layout.Count; s++)
                        if (Math.Max(heldUntil[s], lastDown[s]) < best) { best = Math.Max(heldUntil[s], lastDown[s]); slot = s; }
                }
                if (pref.Count > 0 && slot != pref[0]) { /* 대체 키 사용: 정상 */ }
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

        static int TierFor(double need, int maxTier)
        {
            foreach (int t in Tiers) if (t >= need - 1e-9 && t <= maxTier) return t;
            return maxTier;
        }

        static int TierFor(int count, int maxTier) { return TierFor((double)count, maxTier); }

        static int Clamp(int tier, int maxTier)
        {
            if (tier <= maxTier) return tier;
            int best = 1;
            foreach (int t in Tiers) if (t <= maxTier) best = t;
            return best;
        }

        static bool InOut(int hand, RollStyle style)
        {
            switch (style)
            {
                case RollStyle.InOut: return true;
                case RollStyle.OutIn: return false;
                case RollStyle.Stair: return hand == 1;          // → 방향: 오른손은 검지부터, 왼손은 소지부터
                default: return hand == 0;                        // ← 방향
            }
        }

        // 손 h의 안쪽 f개 손가락을 롤 방식 순서로
        static List<int> HandSeq(Layout l, int h, int f, RollStyle style)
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
            cycle.AddRange(HandSeq(l, main, f, style));
            if (tier > 8 && l.Thumb[main] >= 0) cycle.Add(l.Thumb[main]);
            cycle.AddRange(HandSeq(l, off, f, style));
            if (tier > 8 && l.Thumb[off] >= 0) cycle.Add(l.Thumb[off]);
            return cycle;
        }

        static List<int> Rotate(List<int> cycle, int p)
        {
            var r = new List<int>(cycle.Count);
            for (int i = 0; i < cycle.Count; i++) r.Add(cycle[(p + i) % cycle.Count]);
            return r;
        }

        // 추가박자: 직전 키와 같은 손의 다음 손가락, 그다음 반대 손
        static List<int> NextInHand(Layout l, int prev, RollStyle style)
        {
            int h = l.Hand[prev];
            var r = new List<int>();
            List<int> seq = HandSeq(l, h, 4, style);
            int idx = seq.IndexOf(prev);
            for (int i = 1; i <= seq.Count; i++) if (seq.Count > 0) r.Add(seq[((idx < 0 ? -1 : idx) + i + seq.Count) % seq.Count]);
            if (l.Thumb[h] >= 0) r.Add(l.Thumb[h]);
            r.AddRange(HandSeq(l, 1 - h, 4, style));
            r.Remove(prev);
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

        // 빠른 2동타 모양 (사용자 규칙): 중지+약지 / 검지+엄지 짝을 손마다 번갈아. 3·4동타는 한 손 손가락 그대로(검지부터).
        static readonly Role[][] stackedPairs = { new[] { Role.Middle, Role.Ring }, new[] { Role.Index, Role.Thumb1 } };

        static List<int> StackedSlots(Layout l, int hand, int m, int[] turn, out string name)
        {
            name = null;
            Role[] roles;
            if (m == 2) { roles = stackedPairs[turn[hand] % 2]; turn[hand]++; }
            else return null;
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

        static List<int> OneHand(Layout l, int h, int m, RollStyle style)
        {
            var r = new List<int>();
            List<int> pool = l.ByPriority[h];
            for (int i = 0; i < Math.Min(m, pool.Count); i++) r.Add(pool[i]);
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
            string s = style == RollStyle.InOut ? "안밖" : style == RollStyle.OutIn ? "밖안" : style == RollStyle.Stair ? "계단" : "역계단";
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
