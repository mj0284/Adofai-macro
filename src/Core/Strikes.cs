using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    // 손 타격 모델 (동시입력 시스템)
    //  - 사람은 음마다 손가락을 고르지 않고 "손 묶음"으로 친다(지퍼 키뷰어 분석). 한 손의 한 번 움직임 = 타격 하나.
    //  - 손마다 손속(기본 1120 BPM)이 있다 → 같은 손 타격 사이 최소 60/손속 초. 오른손·왼손 따로 정한다.
    //  - 그보다 촘촘한 입력은 한 타격(한 손 동작)에 묶는다. 묶음의 폭은 E 이내.
    //    누르는 시각은 Planner가 정한다: 앞 음과 SimulGapSec 이하로 붙은 초고속 동타만 한 순간에 같이, 나머지는 각자 타일 시각 (2.8.1).
    //    양손이 번갈아 묶으면 E ≥ 손 간격/4 로 어떤 BPM이든 빈틈없이 덮인다 → 칠 수 있는 BPM에 상한이 없다.
    //  - 묶음 크기가 손가락 수를 넘으면 엄지(12키), 손날(16키) 순서로 넓힌다. 그래도 모자라면
    //    같은 키를 그 순간 안에서 다시 누른다(재입력, 사람 손으로는 불가능한 기계 속도).
    //  - 느린 구간은 묶을 필요가 없어 Fingering이 고른 타법(1키·2키 교대·4키 롤 등)을 그대로 쓴다.
    public static class Strikes
    {
        const double Eps = 1e-7;
        const double MinRepress = 0.003;

        public static void Schedule(List<Note> notes, Layout layout, FingerOptions o, Plan plan)
        {
            double[] H = { o.HandSecOf(0), o.HandSecOf(1) };
            double E = o.EffectiveErrorSec;
            bool[] has = { layout.ByPriority[0].Count > 0, layout.ByPriority[1].Count > 0 };
            int main = has[o.MainHand] ? o.MainHand : 1 - o.MainHand;
            double[] lastT = { double.NegativeInfinity, double.NegativeInfinity };
            List<Strike> strikes = plan.Strikes;
            Strike cur = null;

            // 진짜 동타: 동타 묶음 첫 음이 앞 음과 동타 간격 이상 떨어져 있다 (초고속 연타가 잘린 묶음과 구분)
            var realChord = new bool[notes.Count];
            for (int i = 0, start = 0; i < notes.Count; i++)
            {
                if (notes[i].Chord < 0) continue;
                if (i == 0 || notes[i - 1].Chord != notes[i].Chord) start = i;
                realChord[i] = start == 0 || notes[start].Time - notes[start - 1].Time > o.ChordGapSec;
            }

            for (int i = 0; i < notes.Count; i++)
            {
                Note n = notes[i];
                double t = n.Time;
                int want = n.Hand >= 0 && has[n.Hand] ? n.Hand : main;
                int other = 1 - want;

                // 비트 패턴 짝: 정해진 손으로 두 음을 한 동작에 (동타)
                if (n.Group >= 0)
                {
                    bool groupStart = i == 0 || notes[i - 1].Group != n.Group;
                    if (!groupStart && cur != null && cur.Group == n.Group)
                    {
                        cur.Notes.Add(i);
                        cur.Last = Math.Max(cur.Last, t);
                        n.Strike = notes[cur.Notes[0]].Strike;
                        continue;
                    }
                    if (groupStart && has[want])
                    {
                        int j = i;
                        while (j + 1 < notes.Count && notes[j + 1].Group == n.Group) j++;
                        // 같은 손이 앞 짝에 이어 치는 짝(32비트 약중 → 검엄)은 롤이라 손속 제한 없이 바로 뒤
                        double mid = (t + notes[j].Time) / 2, avail = n.RollTail ? lastT[want] + 0.001 : lastT[want] + H[want];
                        double T = Math.Max(mid, avail);
                        double slack = Math.Max(0, E - (notes[j].Time - t) / 2);
                        if (T - mid <= slack + Eps)
                        {
                            cur = Open(want, t, T, avail, i, notes, strikes, lastT);
                            cur.Group = n.Group;
                            cur.Exact = o.PairExact;
                            cur.RollTail = n.RollTail;
                            continue;
                        }
                    }
                    // 손속에 걸려 짝을 못 지키면 이 짝은 일반 처리로 돌린다
                    for (int j = i; j < notes.Count && notes[j].Group == n.Group; j++) notes[j].Group = -1;
                }

                // 동타+1키 롤의 1키: 동타를 친 손이 제시간에 그대로 친다. 롤(약지+중지 → 검지)은 손이 한 번 움직이는 것이라
                // 동타와 1키 사이에는 손속 제한을 두지 않는다. 그 손의 다음 동작은 이 1키부터 손속만큼 뒤.
                // 꼬리가 동타(검지+엄지)면 둘째 음부터는 꼬리 타격에 붙인다
                if (n.RollTail && i > 0 && notes[i - 1].RollTail && notes[i - 1].RollId == n.RollId && n.Chord >= 0 && notes[i - 1].Chord == n.Chord
                    && cur != null && cur.RollTail && cur.Group < 0 && notes[i - 1].Strike == strikes.Count - 1)
                {
                    double tt;
                    if (JoinError(cur, t, E, false, out tt) <= E + Eps)
                    {
                        Join(cur, i, tt, notes, lastT);
                        continue;
                    }
                }
                if (n.RollTail && i > 0 && notes[i - 1].RollId == n.RollId && notes[i - 1].Strike >= 0)
                {
                    Strike head = strikes[notes[i - 1].Strike];
                    if (has[head.Hand] && t - head.Time >= 0.001 && head.Group < 0)
                    {
                        cur = Open(head.Hand, t, t, t, i, notes, strikes, lastT);
                        cur.RollTail = true;
                        continue;
                    }
                }

                // 동타+1키 롤의 시작: 계획한 손이 아직 못 치고(손속) 반대 손은 제시간에 칠 수 있으면 롤 전체(동타+1키)를 반대 손으로.
                // 동타만 옮기면 롤이 양손으로 갈라진다. 다음 롤은 이 손이 막 쳤으니 같은 방법으로 다시 반대 손이 된다.
                bool rollHead = n.RollId >= 0 && !n.RollTail && (i == 0 || notes[i - 1].RollId != n.RollId);
                if (rollHead && has[want] && has[other])
                {
                    // 떨기(3.0.16) 간격까지는 계획한 손이 친다 (3.0.17: 3ms 늦다고 롤을 옮기면 다음 롤도 줄줄이 반대 손이 됐다, CROWN 36.3초)
                    double lateW = Math.Max(0, lastT[want] + o.TrembleSecOf(want) - t), lateO = Math.Max(0, lastT[other] + o.TrembleSecOf(other) - t);
                    if (lateW > Eps && lateO + Eps < lateW)
                    {
                        MoveRoll(notes, i, layout, other);
                        want = other;
                        other = 1 - want;
                    }
                }

                // 촘촘한 구간(양손이 번갈아도 제시간에 못 치는 간격)인지
                bool dense = i > 0 && t - notes[i - 1].Time < (H[0] + H[1]) / 4 - 1e-6;
                // 손속이 손마다 다르면 촘촘한 구간에서 타격을 허용 오차 안에서 가장 이르게 눌러 느린 손을 빨리 풀어 준다
                bool early = dense && Math.Abs(H[0] - H[1]) > 1e-3;
                double tj = 0, errJ = double.PositiveInfinity;
                // 롤의 1키는 제시간에 친 롤의 끝이라 다른 음을 붙여 시각을 옮기지 않는다
                if (cur != null && cur.Group < 0 && !cur.RollTail) errJ = JoinError(cur, t, E, early, out tj);

                // 동타는 같은 손 타격에 붙인다 (2~4동타는 한 손)
                bool chordMate = cur != null && n.Chord >= 0 && notes[i - 1].Chord == n.Chord
                    && notes[i - 1].Strike == strikes.Count - 1 && cur.Hand == want;
                if (chordMate && errJ <= E + Eps)
                {
                    Join(cur, i, tj, notes, lastT);
                    continue;
                }
                // 두 손으로 나눈 큰 동타에서 이 손 몫 음이 반대 손 음들 뒤에 오면 같은 동타의 이 손 타격에 붙인다
                // (3.0.16: CROWN 70.4초 16동타의 오른손 손날 두 음이 왼손 타격에 붙어 왼 10음 ×2회가 되던 것)
                //  지금 타격 손에 계획된 이 동타 음만으로 그 손 키가 다 찰 때만 (작은 동타까지 옮기면 두 손이 다 늦게 끝나 다음 음이 손속을 넘는다, Laur 94.7초)
                int curPlanned = 0;
                if (n.Chord >= 0 && cur != null && cur.Hand != want)
                {
                    int c0 = i, c1 = i;
                    while (c0 > 0 && notes[c0 - 1].Chord == n.Chord) c0--;
                    while (c1 + 1 < notes.Count && notes[c1 + 1].Chord == n.Chord) c1++;
                    for (int q = c0; q <= c1; q++) if (notes[q].Hand == cur.Hand) curPlanned++;
                }
                if (n.Chord >= 0 && cur != null && cur.Hand != want && has[want] && curPlanned >= layout.ByPriority[cur.Hand].Count)
                {
                    bool joined = false;
                    for (int si = strikes.Count - 2; si >= 0 && si >= strikes.Count - 3 && !joined; si--)
                    {
                        Strike s2 = strikes[si];
                        if (s2.Hand != want || s2.Group >= 0 || s2.RollTail) continue;
                        if (notes[s2.Notes[s2.Notes.Count - 1]].Chord != n.Chord) break;
                        double tt;
                        if (JoinError(s2, t, E, false, out tt) <= E + Eps) { Join(s2, i, tt, notes, lastT); joined = true; }
                        break;
                    }
                    if (joined) continue;
                }

                // 동타 시작: 그 손이 오차 안에서 동타 전체를 칠 수 있으면 반대 손이 비어 있어도 그 손에 담는다.
                // 반대 손으로 첫 음만 가져가면 동타가 양손으로 갈라지고 다음 음을 칠 손이 없어진다.
                // 쉬지 않고 이어지는 초고속 연타도 동타 묶음으로 잘리므로, 앞 음과 동타 간격 이상 떨어진 진짜 동타만
                bool chordStart = n.Chord >= 0 && (i == 0 || (notes[i - 1].Chord != n.Chord && t - notes[i - 1].Time > o.ChordGapSec));
                if (chordStart && has[want])
                {
                    int j = i;
                    while (j + 1 < notes.Count && notes[j + 1].Chord == n.Chord && notes[j + 1].Hand == n.Hand) j++;
                    double last = notes[j].Time, avail = lastT[want] + H[want];
                    if (last - t <= 2 * E + Eps && Math.Max(avail, last - E) <= t + E + Eps)
                    {
                        cur = Open(want, t, Math.Max(t, avail), avail, i, notes, strikes, lastT);
                        continue;
                    }
                }

                double tw = has[want] ? Math.Max(t, lastT[want] + H[want]) : double.PositiveInfinity;
                double to = has[other] ? Math.Max(t, lastT[other] + H[other]) : double.PositiveInfinity;

                // 고르는 순서: 제시간에 칠 수 있는 손(타법이 고른 손 먼저) > 지금 타격에 붙이기(동시입력)
                // > 늦게 치는 새 타격. 늦은 타격을 먼저 쓰면 그 손이 손속만큼 묶여서 다음 음을 놓친다.
                // 촘촘한 구간에서는 지금 타격부터 채운다.
                // 비어 있는 손이 한 음만 가져가면 그 손이 손속만큼 묶여서 뒤에서 빈틈이 생긴다(손속이 손마다 다를 때 특히).
                int choice;
                double best;
                // (큰 동타를 양손으로 나눈 반대쪽 절반은 지금 타격에 붙이지 않는다: 6=3+3, 8=4+4)
                bool splitHalf = realChord[i] && cur != null && n.Hand >= 0 && n.Hand != cur.Hand;
                // 동타+1키 롤의 동타는 앞 타격에 붙이지 않는다 (롤은 그 손의 새 동작)
                if (dense && !splitHalf && !rollHead && errJ <= E + Eps) { choice = 2; best = errJ; }
                else if (tw - t <= Eps) { choice = 0; best = 0; }
                else if (to - t <= Eps) { choice = 1; best = 0; }
                else if (errJ <= E + Eps) { choice = 2; best = errJ; }
                else if (tw - t <= to - t + Eps) { choice = 0; best = tw - t; }
                else { choice = 1; best = to - t; }

                if (best > E + Eps && o.TrembleBpm > 0)
                {
                    // 떨기 (3.0.16): 기본 손속(1200)으로는 판정 밖이면 손을 떨어 1300까지 끌어올린다
                    double tw2 = has[want] ? Math.Max(t, lastT[want] + o.TrembleSecOf(want)) : double.PositiveInfinity;
                    double to2 = has[other] ? Math.Max(t, lastT[other] + o.TrembleSecOf(other)) : double.PositiveInfinity;
                    int h2 = tw2 - t <= to2 - t + Eps ? want : other;
                    double T2 = Math.Min(tw2, to2);
                    if (T2 - t <= E + Eps)
                    {
                        cur = Open(h2, t, T2, lastT[h2] + o.TrembleSecOf(h2), i, notes, strikes, lastT);
                        cur.Tremble = true;
                        plan.Trembles++;
                        continue;
                    }
                }
                if (best > E + Eps)
                {
                    // 제한을 지키면 판정 밖으로 나간다(한 손만 있는 배치 등). 정확한 시각에 덜 바쁜 손으로 친다.
                    int h = !has[other] || (has[want] && lastT[want] <= lastT[other]) ? want : other;
                    cur = Open(h, t, t, t, i, notes, strikes, lastT);
                    cur.CapBroken = true;
                    plan.CapBroken++;
                    continue;
                }

                if (choice == 2) Join(cur, i, tj, notes, lastT);
                else
                {
                    int h = choice == 0 ? want : other;
                    double T = choice == 0 ? tw : to;
                    cur = Open(h, t, T, lastT[h] + H[h], i, notes, strikes, lastT);
                }
            }
        }

        // 롤(i부터 같은 RollId인 동타 2 + 1키)을 손 hand로 옮긴다. 손가락 역할은 그대로 (약지·중지·검지).
        static void MoveRoll(List<Note> notes, int i, Layout layout, int hand)
        {
            int id = notes[i].RollId;
            for (int j = i; j < notes.Count && notes[j].RollId == id; j++)
            {
                Note x = notes[j];
                Role r = x.Proposed >= 0 ? layout.Roles[x.Proposed] : Role.Index;
                int s = layout.SlotOf[hand, (int)r];
                if (s >= 0) x.Proposed = s;
                x.Hand = hand;
                x.Label = x.Label.Replace(Patterns.HandName(1 - hand), Patterns.HandName(hand));
            }
        }

        // 지금 타격에 t를 붙였을 때 가장 큰 판정 오차. 못 붙이면 무한대.
        // 보통은 묶음 가운데에 누르고(오차 최소), 촘촘한 구간에서는 허용 오차 안에서 가장 이르게 눌러
        // 그 손이 빨리 다시 쓸 수 있게 한다.
        static double JoinError(Strike s, double t, double E, bool early, out double time)
        {
            time = s.Time;
            double first = s.First, last = Math.Max(s.Last, t);
            if (last - first > 2 * E + Eps) return double.PositiveInfinity;
            double lo = Math.Max(s.MinTime, last - E), hi = first + E;
            if (lo > hi + Eps) return double.PositiveInfinity;
            time = early ? Math.Min(lo, hi) : Math.Min(Math.Max((first + last) / 2, lo), hi);
            return Math.Max(Math.Abs(time - first), Math.Abs(last - time));
        }

        static void Join(Strike s, int i, double time, List<Note> notes, double[] lastT)
        {
            s.Notes.Add(i);
            s.Last = Math.Max(s.Last, notes[i].Time);
            s.Time = time;
            lastT[s.Hand] = time;
            notes[i].Strike = notes[s.Notes[0]].Strike;
        }

        static Strike Open(int hand, double t, double time, double minTime, int i, List<Note> notes, List<Strike> strikes, double[] lastT)
        {
            var s = new Strike { Hand = hand, First = t, Last = t, Time = time, MinTime = minTime };
            s.Notes.Add(i);
            notes[i].Strike = strikes.Count;
            strikes.Add(s);
            lastT[hand] = time;
            return s;
        }

        // ---- 키 고르기 ----

        public static void AssignKeys(List<Note> notes, Layout layout, FingerOptions o, Plan plan)
        {
            int n = layout.Count;
            var lastDown = new double[n];
            var heldUntil = new double[n];
            for (int k = 0; k < n; k++) { lastDown[k] = double.NegativeInfinity; heldUntil[k] = double.NegativeInfinity; }

            var order = new List<int>(plan.Strikes.Count);
            for (int k = 0; k < plan.Strikes.Count; k++) order.Add(k);
            order.Sort((a, b) =>
            {
                int c = plan.Strikes[a].Time.CompareTo(plan.Strikes[b].Time);
                return c != 0 ? c : a.CompareTo(b);
            });

            foreach (int si in order)
            {
                Strike s = plan.Strikes[si];
                double T = s.Time;
                int h = s.Hand;
                var members = new List<int>(s.Notes);
                // 홀드는 마지막 재입력 회차에 둬서 끝까지 누르고 있게 한다
                members.Sort((a, b) =>
                {
                    int c = notes[a].IsHold.CompareTo(notes[b].IsHold);
                    if (c != 0) return c;
                    c = notes[a].Time.CompareTo(notes[b].Time);
                    return c != 0 ? c : a.CompareTo(b);
                });

                List<int> usable = Usable(layout.ByPriority[h], T, lastDown, heldUntil);
                if (usable.Count == 0)
                {
                    // 그 손 키가 전부 홀드 중이면 반대 손에서 빌린다
                    usable = Usable(layout.ByPriority[1 - h], T, lastDown, heldUntil);
                    if (usable.Count == 0) usable = LeastBusy(layout, lastDown, heldUntil);
                    plan.Repairs++;
                }

                List<int> keys = Choose(members, usable, layout, o, T, lastDown, notes);
                int m = keys.Count;
                s.Rounds = (members.Count + m - 1) / m;
                // 동타는 안 → 밖 (검지 → 중지 → 약지 → 소지) 순서로 누른다 (3.0.8, 사용자 "중->검이던 순서를 검->중 순서로").
                //  손가락은 그대로, 먼저 오는 음에 안쪽 키. 동타+1키 롤·비트 짝·폭타·질주·트릴은 손 동작이 밖안이라 그대로
                if (s.Rounds == 1 && m == members.Count && InnerFirstChord(s, members, notes))
                    keys.Sort((a, b) => Layout.SpatialRank(layout.Roles[a]).CompareTo(Layout.SpatialRank(layout.Roles[b])));

                for (int j = 0; j < members.Count; j++)
                {
                    Note note = notes[members[j]];
                    note.Slot = keys[j % m];
                    note.Round = j / m;
                    Role r = layout.Roles[note.Slot];
                    if (r == Role.Thumb1 || r == Role.Thumb2) s.UsesThumb = true;
                    if (r == Role.Palm1 || r == Role.Palm2) s.UsesPalm = true;
                    lastDown[note.Slot] = T;
                    if (note.IsHold) heldUntil[note.Slot] = Math.Max(heldUntil[note.Slot], note.Release);
                }

                bool chord = members.Count > 1;
                for (int j = 1; j < s.Notes.Count && chord; j++)
                {
                    int a = s.Notes[j - 1], b = s.Notes[j];
                    if (notes[a].Chord < 0 || notes[a].Chord != notes[b].Chord) chord = false;
                }
                s.Chord = chord;
                Label(s, notes, o);
            }
        }

        // 안 → 밖으로 누를 동타: 한 타격의 음이 모두 같은 동타이고, 롤·짝·폭타·질주·트릴·홀드가 아님.
        //  3.0.11: 2동타 → 2동타 한 손 롤(16분 2+2, 빠른 2동타 줄)은 동타라 안 → 밖 (사용자 "오른손 중약 검엄 왼손 중약 검엄": 중 → 약, 검 → 엄).
        //  동타+1키 롤(약중 → 검)·3동타 줄(소약중 → 검엄엄)·비트 짝은 그대로 밖안
        internal static bool InnerFirstChord(Strike s, List<int> members, List<Note> notes)
        {
            if (members.Count < 2 || s.Group >= 0) return false;
            bool pairRoll = members.Count == 2 && ChordPairRoll(members, notes);
            if (s.RollTail && !pairRoll) return false;
            int chord = notes[members[0]].Chord;
            if (chord < 0) return false;
            foreach (int idx in members)
            {
                Note x = notes[idx];
                if (x.Chord != chord || (x.RollId >= 0 && !pairRoll) || x.Group >= 0 || x.IsHold || x.Barrage || x.Burst || x.Trill) return false;
            }
            return true;
        }

        // 이 2동타가 2동타 → 2동타 한 손 롤의 머리나 꼬리인지 (같은 RollId 머리 2음 + 꼬리 2음)
        static bool ChordPairRoll(List<int> members, List<Note> notes)
        {
            int rid = notes[members[0]].RollId;
            if (rid < 0) return false;
            int lo = int.MaxValue, hi = int.MinValue;
            foreach (int idx in members) { if (notes[idx].RollId != rid) return false; lo = Math.Min(lo, idx); hi = Math.Max(hi, idx); }
            int head = 0, tail = 0;
            for (int i = Math.Max(0, lo - 6); i <= Math.Min(notes.Count - 1, hi + 6); i++)
                if (notes[i].RollId == rid) { if (notes[i].RollTail) tail++; else head++; }
            return head == 2 && tail == 2;
        }

        static List<int> Usable(List<int> slots, double T, double[] lastDown, double[] heldUntil)
        {
            var r = new List<int>();
            foreach (int k in slots)
                if (heldUntil[k] + 0.001 <= T && T - lastDown[k] >= MinRepress) r.Add(k);
            return r;
        }

        static List<int> LeastBusy(Layout layout, double[] lastDown, double[] heldUntil)
        {
            int best = 0;
            for (int k = 1; k < layout.Count; k++)
                if (Math.Max(heldUntil[k], lastDown[k]) < Math.Max(heldUntil[best], lastDown[best])) best = k;
            return new List<int> { best };
        }

        // 묶음에 쓸 키를 고른다.
        //  - 한 음짜리 타격은 Fingering이 고른 키(타법 순환)를 그대로 쓴다.
        //  - 동타처럼 제안 키가 모두 이 손에 있고 서로 다르면 그 모양을 쓴다.
        //  - 나머지(손 속도 때문에 묶인 동시입력)는 쉰 손가락 → 쉰 엄지 → 쉰 손날 → 덜 쉰 키 순.
        //    엄지·손날은 손가락이 모자라거나 다시 칠 수 없을 때만 들어간다.
        static List<int> Choose(List<int> members, List<int> usable, Layout layout, FingerOptions o, double T, double[] lastDown, List<Note> notes)
        {
            int k = members.Count;
            var proposed = new List<int>();
            int sh = usable.Count > 0 ? layout.Hand[usable[0]] : -1;
            foreach (int idx in members)
            {
                int p = notes[idx].Proposed;
                // 손 속도 때문에 반대 손으로 옮겨진 음은 같은 손가락 역할로 (검지 → 검지, 사용자 규칙 3.0.1)
                if (p >= 0 && sh >= 0 && layout.Hand[p] != sh) p = layout.SlotOf[sh, (int)layout.Roles[p]];
                if (p < 0 || !usable.Contains(p) || proposed.Contains(p)) { proposed = null; break; }
                proposed.Add(p);
            }
            // 한 음인데 제안 키가 아직 덜 쉬었으면(같은 손가락 최소 간격 미만) 같은 손의 쉰 손가락으로 바꾼다
            // (동타+1키 롤의 검지는 사용자 규칙이라 그대로 둔다)
            // (롤의 머리·꼬리는 Fingering이 회복을 보고 정했다: 머리를 검지로 바꾸면 꼬리 검지와 겹친다)
            // 타법이 고른 손가락을 그대로 쓴다 (사용자 규칙 3.0.1: 검지로 정한 음을 중지·약지로 바꾸지 않는다).
            // 회복의 절반도 안 지나 정말 다시 누를 수 없을 때만 같은 손의 쉰 손가락으로 바꾼다
            double need = proposed != null && k == 1 ? 0.5 * o.RecoveryOf(layout.Roles[proposed[0]], layout.Hand[proposed[0]]) : 0;
            // 3.0.21: 반대 손으로 옮겨진 롤 음도 본다 (인페르노 3064·3065: 오른손 롤이 왼손으로 옮겨져 둘 다 왼 약지, 14.7ms 만에 같은 키 → 게임이 못 받아 죽음)
            bool movedHand = k == 1 && notes[members[0]].Proposed >= 0 && sh >= 0 && layout.Hand[notes[members[0]].Proposed] != sh;
            if (proposed != null && k == 1 && (notes[members[0]].RollId < 0 || movedHand) && T - lastDown[proposed[0]] < need)
            {
                foreach (int key in usable)
                    if ((int)layout.Roles[key] < 4 && T - lastDown[key] >= o.RecoveryOf(layout.Roles[key], layout.Hand[key])) { proposed = null; break; }
            }
            if (proposed != null && proposed.Count == k) return proposed;

            // 두 음 동시입력: 검지+중지가 쉬었으면 그걸로, 아니면 빠른 동타 짝(중지+약지 / 검지+엄지) 중 더 쉰 쪽
            if (k == 2 && usable.Count >= 2)
            {
                int hand = layout.Hand[usable[0]];
                List<int> pair = PairShape(layout, hand, usable, T, lastDown, o);
                if (pair != null) return pair;
            }

            var rested = new List<int>();
            var tired = new List<int>();
            foreach (int key in usable) (T - lastDown[key] >= o.RecoveryOf(layout.Roles[key], layout.Hand[key]) ? rested : tired).Add(key);
            rested.Sort((a, b) => ((int)layout.Roles[a]).CompareTo((int)layout.Roles[b]));
            tired.Sort((a, b) =>
            {
                int c = lastDown[a].CompareTo(lastDown[b]);
                return c != 0 ? c : ((int)layout.Roles[a]).CompareTo((int)layout.Roles[b]);
            });

            var keys = new List<int>();
            foreach (int key in rested) if (keys.Count < k) keys.Add(key);
            foreach (int key in tired) if (keys.Count < k) keys.Add(key);

            // 엄지·손날만 남았으면 하나는 손가락으로 (사용자 규칙 3.0: 엄지·손날은 손가락과 함께만)
            bool anyFinger = false;
            foreach (int key in keys) if ((int)layout.Roles[key] < 4) anyFinger = true;
            if (!anyFinger && keys.Count > 0)
            {
                int hh = layout.Hand[keys[0]];
                int bestF = -1;
                foreach (int f in layout.Inner[hh]) if (!keys.Contains(f) && (bestF < 0 || lastDown[f] < lastDown[bestF])) bestF = f;
                if (bestF >= 0) keys[keys.Count - 1] = bestF;
            }
            // 누르는 순서: 밖안 (바깥 손가락부터). 두 음 묶음은 검지부터 (원래 규칙)
            bool indexFirst = keys.Count == 2;
            keys.Sort((a, b) =>
            {
                int c = Layout.SpatialRank(layout.Roles[a]).CompareTo(Layout.SpatialRank(layout.Roles[b]));
                return indexFirst ? c : -c;
            });
            return keys;
        }

        // 겹친 동타 규칙 (사용자 규칙): 중지+약지 / 검지+엄지
        static readonly Role[][] pairShapes =
        {
            new[] { Role.Middle, Role.Ring },
            new[] { Role.Index, Role.Thumb1 },
        };

        // 겹친 동타 규칙: 그 손의 두 짝 중 더 오래 쉰 짝, 둘 다 쓸 수 있을 때만
        static List<int> PairShape(Layout layout, int hand, List<int> usable, double T, double[] lastDown, FingerOptions o)
        {
            int ia = layout.SlotOf[hand, (int)Role.Index], ib = layout.SlotOf[hand, (int)Role.Middle];
            if (ia >= 0 && ib >= 0 && usable.Contains(ia) && usable.Contains(ib)
                && T - lastDown[ia] >= o.RecoveryOf(Role.Index, hand) && T - lastDown[ib] >= o.RecoveryOf(Role.Middle, hand))
                return new List<int> { ia, ib };
            List<int> best = null;
            double bestRest = double.NegativeInfinity;
            foreach (Role[] shape in pairShapes)
            {
                int a = layout.SlotOf[hand, (int)shape[0]], b = layout.SlotOf[hand, (int)shape[1]];
                if (a < 0 || b < 0 || !usable.Contains(a) || !usable.Contains(b)) continue;
                double rest = Math.Min(T - lastDown[a] - o.RecoveryOf(shape[0], hand), T - lastDown[b] - o.RecoveryOf(shape[1], hand));
                if (rest > bestRest + 1e-9) { bestRest = rest; best = new List<int> { a, b }; }
            }
            return best;
        }

        static void Label(Strike s, List<Note> notes, FingerOptions o)
        {
            if (s.Group >= 0) return; // 비트 패턴 짝은 Patterns가 붙인 이름을 쓴다
            int k = s.Notes.Count;
            // 동타+1키 롤로 계획한 대로 쳤으면 Fingering이 붙인 이름을 쓴다
            bool rolled = true;
            foreach (int idx in s.Notes) if (notes[idx].RollId < 0 || notes[idx].Hand != s.Hand) rolled = false;
            if (rolled && (k == 1 || k == 2)) return;
            if (k == 1)
            {
                Note only = notes[s.Notes[0]];
                if (s.CapBroken) only.Label += " (손 속도 초과)";
                else if (s.Tremble) only.Label += " · 떨기";
                return;
            }
            // 동타가 아닌데 한 손 동작으로 묶인 음: 누르는 시각은 각자 그대로 (초고속 동타만 한 순간에 같이)
            string text = (s.Chord && s.Rounds == 1 ? "동타 " : s.Rounds > 1 ? "동시입력 " : "한 손 묶음 ") + k;
            if (s.UsesThumb) text += " +엄지";
            if (s.UsesPalm) text += " +손날";
            if (s.Rounds > 1) text += " ×" + s.Rounds + "회";
            foreach (int idx in s.Notes) notes[idx].Label = notes[idx].IsHold ? "홀드 (" + text + ")" : text;
        }
    }
}
