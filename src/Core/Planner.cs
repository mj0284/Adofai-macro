using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    public static class Planner
    {
        public static Plan Build(TileData[] tiles, double pitch, bool multitapHitOnce, Layout layout, FingerOptions o)
        {
            var plan = new Plan();
            plan.Notes = PressBuilder.Build(tiles, pitch, multitapHitOnce);
            if (o.Mode == InputMode.Cycle)
            {
                // 순환 방식: 타일마다 키 하나를 타일 시각 그대로 (손속 제한·동시입력·비트 짝 없음)
                Cycle.Assign(plan.Notes, layout, o, plan);
                plan.Events = BuildEvents(plan, layout, o);
                Summarize(plan);
                return plan;
            }
            Fingering.Assign(plan.Notes, layout, o, plan);   // 타법 규칙으로 손·키 제안
            Patterns.Plan(plan.Notes, layout, o, plan);      // 24·32·48·64비트 짝 타법 (사용자 규칙)
            Strikes.Schedule(plan.Notes, layout, o, plan);   // 손속 제한 + 동시입력 묶기
            Strikes.AssignKeys(plan.Notes, layout, o, plan); // 묶음마다 실제 키
            plan.Events = BuildEvents(plan, layout, o);
            Summarize(plan);
            return plan;
        }

        static void Summarize(Plan plan)
        {
            foreach (Strike s in plan.Strikes)
            {
                if (s.Notes.Count > 1 && !s.Chord) plan.Simul++;
                plan.MaxStrike = Math.Max(plan.MaxStrike, s.Notes.Count);
                plan.MaxRounds = Math.Max(plan.MaxRounds, s.Rounds);
                if (s.UsesThumb) plan.ThumbStrikes++;
                if (s.UsesPalm) plan.PalmStrikes++;
            }
            foreach (Note n in plan.Notes) plan.MaxErrorMs = Math.Max(plan.MaxErrorMs, Math.Abs(n.Press - n.Time) * 1000);

            var parts = new List<string>
            {
                "입력 " + plan.Notes.Count,
                "홀드 " + plan.Holds,
                "동타 " + plan.Chords,
            };
            if (plan.Cycle) parts.Insert(0, "순환 방식(최대 " + plan.MaxTier + "키)");
            if (plan.Rolls > 0) parts.Add("동타+1키 롤 " + plan.Rolls);
            if (plan.Bursts > 0) parts.Add("질주 묶음 " + plan.Bursts);
            if (plan.Trills > 0) parts.Add("트릴 " + plan.Trills);
            if (plan.PatternPairs > 0)
            {
                var use = new List<string>();
                foreach (var kv in plan.PatternUse) use.Add(kv.Key + " " + kv.Value);
                parts.Add("비트 짝 " + plan.PatternPairs + "개(" + string.Join(", ", use.ToArray()) + ")");
            }
            if (plan.Simul > 0) parts.Add("한 손 묶음 " + plan.Simul + "번(최대 " + plan.MaxStrike + "키" + (plan.MaxRounds > 1 ? ", 재입력 ×" + plan.MaxRounds : "") + ")");
            if (plan.ThumbStrikes + plan.PalmStrikes > 0) parts.Add("엄지 " + plan.ThumbStrikes + " · 손날 " + plan.PalmStrikes);
            if (plan.SyncedGroups > 0) parts.Add("레인 정렬 " + plan.SyncedGroups + "묶음");
            parts.Add("최대 오차 " + plan.MaxErrorMs.ToString("0.0") + "ms");
            if (plan.CapBroken > 0) parts.Add("손 속도 초과 " + plan.CapBroken);
            if (plan.Repairs > 0) parts.Add("키 부족 " + plan.Repairs);
            plan.Summary = string.Join(" · ", parts.ToArray());
        }

        sealed class Use
        {
            public double Down, Up;
            public bool FixedUp;   // 홀드 떼기, 재입력 중간 떼기는 시각을 바꾸지 않는다
            public bool Hold;
            public bool Single;    // 재입력 없이 한 번만 누르는 탭 (손 묶음 정렬 대상)
            public int Note, Slot;
            public double NextDown = double.PositiveInfinity; // 같은 키를 다음에 누르는 시각
        }

        // 타격마다 누름/뗌 시각을 정한다. 같은 키를 다시 누르기 전에 반드시 뗀다.
        public static KeyEvent[] BuildEvents(Plan plan, Layout layout, FingerOptions o)
        {
            int slotCount = layout.Count;
            List<Note> notes = plan.Notes;
            double off = o.OffsetSec;
            var uses = new List<Use>[slotCount];
            for (int s = 0; s < slotCount; s++) uses[s] = new List<Use>();
            var useOf = new Use[notes.Count];

            // 누르는 시각: 각자 타일 시각. 앞 음과 SimulGapSec 이하로 붙은 초고속 동타만 손에 상관없이 한 순간(가운데)에 같이.
            // 그렇게 붙은 덩어리가 동타 폭(ChordSpanSec)보다 길면 동타가 아니라 초고속 연타라 각자 제 시각.
            var together = new double[notes.Count];
            for (int i = 0; i < notes.Count;)
            {
                int j = i + 1;
                while (j < notes.Count && notes[j].Time - notes[j - 1].Time <= o.SimulGapSec + 1e-9) j++;
                // 한 순간에 누르면 양 끝이 폭의 절반만큼 어긋나므로 폭은 33ms까지 (XPerfect ±16.67ms 안)
                bool chord = j - i > 1 && !plan.Cycle && notes[j - 1].Time - notes[i].Time <= Math.Min(o.ChordSpanSec, 0.033) + 1e-9;
                if (chord)
                {
                    // 같은 키가 두 번 들어 있으면 한 순간에 누를 수 없다 → 각자 제 시각
                    var keys = new HashSet<int>();
                    for (int k = i; k < j && chord; k++) if (notes[k].Slot >= 0 && !keys.Add(notes[k].Slot)) chord = false;
                }
                double mid = (notes[i].Time + notes[j - 1].Time) / 2;
                for (int k = i; k < j; k++) together[k] = chord ? mid : notes[k].Time;
                i = j;
            }

            foreach (Strike st in plan.Strikes)
            {
                double T = st.Time + off;
                int rounds = Math.Max(1, st.Rounds);
                // 재입력 간격: 타격 시각을 가운데 두고 전체 2ms 안에 나눈다 (오차는 최대 +1ms)
                double delta = rounds > 1 ? Math.Min(0.0003, 0.002 / (rounds - 1)) : 0;
                double[] roundTime = null;
                if (rounds > 1 && o.RepressSec > delta)
                {
                    // 채터 방지 모드는 같은 키를 임계값 안에 다시 누르면 버린다 → 재입력을 그보다 넓게 벌린다.
                    // 한 타격이 그 손 간격의 0.8배를 넘지는 않게 한다 (넘으면 좁히고, 채터 경고가 남는다).
                    double sep = Math.Min(o.RepressSec, o.HandSecOf(st.Hand) * 0.8 / (rounds - 1));
                    // 회차마다 그 회차 음들의 한가운데 시각에 누르고 싶다. 회차 사이를 sep 이상 띄우면서
                    // 가장 큰 어긋남이 가장 작아지게 놓는다 (d = 가운데 − 회차×sep 를 단조 증가로 맞춤).
                    var lo = new double[rounds]; var hi = new double[rounds];
                    for (int r = 0; r < rounds; r++) { lo[r] = double.PositiveInfinity; hi[r] = double.NegativeInfinity; }
                    foreach (int idx in st.Notes)
                    {
                        int r = Math.Min(rounds - 1, Math.Max(0, notes[idx].Round));
                        if (notes[idx].Time < lo[r]) lo[r] = notes[idx].Time;
                        if (notes[idx].Time > hi[r]) hi[r] = notes[idx].Time;
                    }
                    var d = new double[rounds]; var pm = new double[rounds]; var sm = new double[rounds];
                    for (int r = 0; r < rounds; r++) d[r] = (double.IsInfinity(lo[r]) ? st.Time : (lo[r] + hi[r]) / 2) - r * sep;
                    for (int r = 0; r < rounds; r++) pm[r] = r == 0 ? d[0] : Math.Max(pm[r - 1], d[r]);
                    for (int r = rounds - 1; r >= 0; r--) sm[r] = r == rounds - 1 ? d[r] : Math.Min(sm[r + 1], d[r]);
                    roundTime = new double[rounds];
                    for (int r = 0; r < rounds; r++) roundTime[r] = r * sep + (pm[r] + sm[r]) / 2 + off;
                    delta = sep;
                }
                double first = T - (rounds - 1) * delta / 2;

                // 사용자 규칙: 한 순간에 같이 누르는 건 눈으로 구분이 안 될 만큼 촘촘한 동타(앞 음과 SimulGapSec 이하)뿐.
                // 나머지는 한 손 동작으로 묶였어도(손 묶음·비트 짝) 각자 자기 타일 시각에 누른다.
                // (재입력이 있는 타격은 채터 방지 간격 때문에 위의 회차 시각을 쓴다)
                bool own = rounds == 1;

                // 와이퍼: 안밖·밖안 롤은 처음 누른 키를 마지막에 뗀다 (계단 계열은 제외)
                bool wiper = o.Style == RollStyle.InOut || o.Style == RollStyle.OutIn;
                int lastRoundCount = 0;
                foreach (int idx in st.Notes) if (notes[idx].Round == rounds - 1) lastRoundCount++;
                int pos = 0;

                var members = new List<int>(st.Notes);
                members.Sort((a, b) =>
                {
                    int c = notes[a].Round.CompareTo(notes[b].Round);
                    return c != 0 ? c : a.CompareTo(b);
                });

                foreach (int idx in members)
                {
                    Note note = notes[idx];
                    if (note.Slot < 0) continue;
                    double down = own ? together[idx] + off
                        : roundTime != null ? roundTime[Math.Min(rounds - 1, Math.Max(0, note.Round))]
                        : first + note.Round * delta;
                    note.Press = down - off;
                    var u = new Use { Down = down, Note = idx, Slot = note.Slot, Single = rounds == 1 };
                    useOf[idx] = u;
                    if (note.Round < rounds - 1)
                    {
                        u.Up = down + delta / 2;
                        u.FixedUp = true;
                    }
                    else if (note.IsHold)
                    {
                        u.Up = note.Release + off;
                        u.FixedUp = true;
                        u.Hold = true;
                    }
                    else
                    {
                        // 사람 손가락 모델: 손가락마다 누르고 있는 시간이 다르다
                        u.Up = down + o.HoldOf(layout.Roles[note.Slot]) + (wiper ? (lastRoundCount - 1 - pos) * 0.0002 : 0);
                        pos++;
                    }
                    uses[note.Slot].Add(u);
                }
            }

            for (int s = 0; s < slotCount; s++)
            {
                List<Use> list = uses[s];
                list.Sort((a, b) => a.Down.CompareTo(b.Down));
                for (int k = 0; k + 1 < list.Count; k++)
                {
                    list[k].NextDown = list[k + 1].Down;
                    double again = (list[k + 1].Down - list[k].Down) * 1000;
                    if (again < plan.MinRepressMs) plan.MinRepressMs = again;
                }
            }
            if (o.SyncRelease) SyncReleases(plan, useOf, layout, o);

            var events = new List<KeyEvent>(notes.Count * 2);
            for (int s = 0; s < slotCount; s++)
            {
                List<Use> list = uses[s];
                for (int k = 0; k < list.Count; k++)
                {
                    Use u = list[k];
                    double next = k + 1 < list.Count ? list[k + 1].Down : double.PositiveInfinity;
                    if (u.Up > next - 0.0003)
                    {
                        if (u.Hold) plan.Repairs++;
                        double gap = next - u.Down;
                        u.Up = gap < 0.0008 ? u.Down + gap / 2 : next - 0.0003;
                    }
                    if (u.Up <= u.Down) u.Up = u.Down + Math.Min(0.0001, (next - u.Down) / 2);

                    events.Add(new KeyEvent { Time = u.Down, Slot = s, Down = true, Note = u.Note });
                    events.Add(new KeyEvent { Time = u.Up, Slot = s, Down = false, Note = u.Note });
                }
            }

            events.Sort((a, b) =>
            {
                int c = a.Time.CompareTo(b.Time);
                if (c != 0) return c;
                if (a.Down != b.Down) return a.Down ? 1 : -1; // 같은 시각이면 떼기 먼저
                // 같은 순간에 누르는 키는 엄지를 살짝 먼저 (Rolling Practice)
                int la = Lead(layout.Roles[a.Slot]), lb = Lead(layout.Roles[b.Slot]);
                if (a.Down && la != lb) return la.CompareTo(lb);
                return a.Note.CompareTo(b.Note);
            });
            return events.ToArray();
        }

        // 4·6·8키 구간의 손 묶음: 한 손이 한 주기 안에 누른 키들(같은 키가 다시 나오기 전까지)은
        // 누르는 시각은 달라도 떼는 시각을 같게 한다 → 키뷰어 레인의 끝이 한 줄로 맞는다.
        // 떼는 시각 = 묶음 안에서 가장 늦게 자연스럽게 떼는 시각, 단 묶음의 어떤 키도 다시 누르기 전.
        // 묶음은 타격 단위로 만든다 (한 순간에 함께 누른 키는 늘 같은 묶음). 이럴 때 묶음을 끊는다:
        //  - 그 손이 묶음에 이미 있는 키를 다시 누를 때 (한 주기 끝)
        //  - 구간이 바뀔 때, 홀드가 나올 때 (양손 모두)
        //  - 그 손이 정렬 대상이 아닌 타격(재입력, 다른 키 수 구간)을 하거나 오래 쉴 때
        static void SyncReleases(Plan plan, Use[] useOf, Layout layout, FingerOptions o)
        {
            List<Note> notes = plan.Notes;
            int count = plan.Strikes.Count;
            var first = new double[count];
            var order = new List<int>(count);
            for (int s = 0; s < count; s++)
            {
                double f = double.PositiveInfinity;
                foreach (int i in plan.Strikes[s].Notes) if (useOf[i] != null && useOf[i].Down < f) f = useOf[i].Down;
                first[s] = f;
                if (!double.IsPositiveInfinity(f)) order.Add(s);
            }
            order.Sort((a, b) =>
            {
                int c = first[a].CompareTo(first[b]);
                return c != 0 ? c : a.CompareTo(b);
            });

            var holdEnds = new List<double>();
            foreach (Use u in useOf) if (u != null && u.Hold) holdEnds.Add(u.Up);
            holdEnds.Sort();

            var open = new[] { new List<int>(), new List<int>() };
            var handLast = new[] { double.NegativeInfinity, double.NegativeInfinity };
            int section = int.MinValue;
            var cand = new List<int>();
            foreach (int s in order)
            {
                Strike st = plan.Strikes[s];
                int h = st.Hand;
                cand.Clear();
                bool other = false, hold = false;
                int sec = int.MinValue;
                double lastOfStrike = double.NegativeInfinity;
                foreach (int i in st.Notes)
                {
                    Note n = notes[i];
                    Use u = useOf[i];
                    if (u == null) continue;
                    if (u.Down > lastOfStrike) lastOfStrike = u.Down;
                    if (n.IsHold) hold = true;
                    if (sec == int.MinValue) sec = n.Section;
                    else if (n.Section != sec) { other = true; sec = Math.Max(sec, n.Section); }
                    // 질주 묶음은 키 수와 상관없이 손마다 한꺼번에 뗀다 (레인 길이가 밖→안으로 짧아지게)
                    bool ok = u.Single && !n.IsHold && (n.Tier == 4 || n.Tier == 6 || n.Tier == 8 || n.Burst) && layout.Hand[n.Slot] == h;
                    if (ok) cand.Add(i); else other = true;
                }

                if (hold || sec != section)
                {
                    for (int k = 0; k < 2; k++) { Close(open[k], plan, useOf, layout, o, holdEnds); open[k].Clear(); }
                    section = sec;
                }

                List<int> g = open[h];
                if (other || cand.Count == 0)
                {
                    Close(g, plan, useOf, layout, o, holdEnds);
                    g.Clear();
                }
                else
                {
                    bool repeat = false;
                    foreach (int i in cand)
                        foreach (int j in g)
                            if (notes[j].Slot == notes[i].Slot) { repeat = true; break; }
                    if (g.Count > 0 && (repeat || first[s] - handLast[h] > o.SplitSec))
                    {
                        Close(g, plan, useOf, layout, o, holdEnds);
                        g.Clear();
                    }
                    g.AddRange(cand);
                }
                if (lastOfStrike > handLast[h]) handLast[h] = lastOfStrike;
            }
            for (int k = 0; k < 2; k++) Close(open[k], plan, useOf, layout, o, holdEnds);
        }

        static void Close(List<int> group, Plan plan, Use[] useOf, Layout layout, FingerOptions o, List<double> holdEnds)
        {
            if (group.Count < 2) return;
            double natural = double.NegativeInfinity, lastDown = double.NegativeInfinity, next = double.PositiveInfinity;
            foreach (int i in group)
            {
                Use u = useOf[i];
                natural = Math.Max(natural, u.Down + o.HoldOf(layout.Roles[u.Slot]));
                lastDown = Math.Max(lastDown, u.Down);
                next = Math.Min(next, u.NextDown);
            }
            double up = natural;
            if (!double.IsPositiveInfinity(next))
            {
                // 묶음의 키를 다시 누르기 전까지 남은 시간의 40%는 비워 둔다 → 레인이 이어져 한 줄로 보이지 않는다
                up = Math.Min(up, lastDown + (next - lastDown) * 0.6);
                up = Math.Min(up, next - 0.0005);
            }
            // 홀드를 떼는 순간을 넘겨서 누르고 있지 않는다 (떼기가 다음 타일 입력이라 다른 키가 눌려 있으면 안 됨)
            int lo = 0, hi = holdEnds.Count;
            while (lo < hi) { int mid = (lo + hi) / 2; if (holdEnds[mid] <= lastDown) lo = mid + 1; else hi = mid; }
            if (lo < holdEnds.Count) up = Math.Min(up, holdEnds[lo] - 0.0005);

            if (up < lastDown + 0.001) return; // 다음 누름이 너무 가까우면 맞추지 않는다
            int id = plan.SyncedGroups++;
            foreach (int i in group)
            {
                useOf[i].Up = up;
                useOf[i].FixedUp = true;
                plan.Notes[i].Sync = id;
            }
        }

        static int Lead(Role r)
        {
            switch (r)
            {
                case Role.Thumb1: case Role.Thumb2: return 0;
                case Role.Index: return 1;
                case Role.Middle: return 2;
                case Role.Ring: return 3;
                case Role.Pinky: return 4;
                default: return 5;
            }
        }
    }
}
