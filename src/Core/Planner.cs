using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    public static class Planner
    {
        public static Plan Build(TileData[] tiles, double pitch, bool multitapHitOnce, Layout layout, FingerOptions o)
        {
            var times = new double[tiles.Length];
            for (int i = 0; i < tiles.Length; i++) times[i] = tiles[i].EntryTime / pitch;
            List<Note> notes = PressBuilder.Build(tiles, pitch, multitapHitOnce);
            // 키 제한 (3.0.18): 음마다 쓸 수 있는 키 수. 제한이 바뀌는 바로 그 타일은 앞뒤 중 적은 쪽 (바뀌는 순간 무시되지 않게)
            var lim = new int[notes.Count];
            bool any = false;
            for (int i = 0; i < notes.Count; i++)
            {
                int t = notes[i].Tile;
                int here = LimitAt(tiles, t), before = t > 0 ? LimitAt(tiles, t - 1) : here;
                lim[i] = Math.Min(Math.Min(here, before), layout.Count);
                if (lim[i] < layout.Count) any = true;
            }
            if (!any) return Pipeline(notes, times, layout, o);
            return BuildLimited(notes, times, lim, layout, o);
        }

        static int LimitAt(TileData[] tiles, int t) { return t >= 0 && t < tiles.Length && tiles[t].KeyLimit > 0 ? tiles[t].KeyLimit : int.MaxValue; }

        // 계획 파이프라인 (음 목록 하나를 한 배치로)
        static Plan Pipeline(List<Note> notes, double[] tileTimes, Layout layout, FingerOptions o)
        {
            var plan = new Plan();
            plan.TileTimes = tileTimes;
            plan.Notes = notes;
            Fingering.Assign(plan.Notes, layout, o, plan);   // 타법 규칙으로 손·키 제안
            Patterns.Plan(plan.Notes, layout, o, plan);      // 24·32·48·64비트 짝 타법 (사용자 규칙)
            Fingering.ChordAfterSweep(plan.Notes, layout, o, plan); // 한 손이 쓸고 난 바로 뒤 동타는 반대 손 (사용자 규칙 3.0.14)
            Fingering.HighBeatCells(plan.Notes, layout, o, plan);   // 고BPM 반 박 칸 = 한 손 쓸기 (사용자 3.0.17, 지퍼 CROWN)
            MarkTwoKeyTremble(plan, o);
            Strikes.Schedule(plan.Notes, layout, o, plan);   // 손속 제한 + 동시입력 묶기
            Strikes.AssignKeys(plan.Notes, layout, o, plan); // 묶음마다 실제 키
            FixLoneThumbs(plan, layout, o);                  // 엄지·손날은 손가락 없이 혼자 쓰지 않는다 (사용자 규칙 3.0)
            FixSinglePalms(plan, layout, o);                 // 손날은 둘 다 쓰거나 안 쓴다, 한 손 7키 = 손가락 4 + 엄지 + 손날 둘 (사용자 규칙 3.0.15)
            ThumbAfterIndex(plan, layout, o, false);         // 엄지는 검지 바로 뒤에 (사용자 규칙 3.0.14)
            FixFingerGaps(plan, layout, o);                  // 손 동작의 손가락은 검지부터 빈틈없이 (사용자 규칙 3.0.12)
            ThumbAfterIndex(plan, layout, o, true);          // 검지부터 고치며 새로 생긴 검지 뒤로도 엄지를
            SweepOrder(plan, layout, o);                     // 한 손 롤·타격의 누르는 차례는 밖안 (3.0.21)
            LaneOrder.Rechunk(plan, layout, o);              // 차례가 섞였거나 같은 키를 너무 빨리 다시 누르는 덩어리 (3.0.26)
            FixSinglePalms(plan, layout, o);                 // 엄지 차례를 돌리며 동타에 손날 하나가 끼면 다시
            // 손날 고치기가 동타 첫 음의 손날을 엄지로 바꿔 엄지가 검지 앞에 오면 한 번 더 (3.0.22, 사용자 "엄지는 항상 검지보다 나중이야")
            plan.ThumbOrderLeft = 0;
            ThumbAfterIndex(plan, layout, o, true);
            LaneOrder.Rechunk(plan, layout, o);              // 손날·엄지를 고치며 다시 섞인 덩어리
            LaneOrder.Finish(plan, layout, o);               // 쓸기에 낀 동타는 밖 → 안, 엄지2 → 엄지1 (3.0.26)
            plan.Events = BuildEvents(plan, layout, o);
            Summarize(plan);
            CountBeyondKeys(plan, layout, o);
            return plan;
        }

        // 키 제한 구간마다 그 키 수의 배치로 따로 계획하고 이어 붙인다 (3.0.18). 슬롯은 원래 배치 번호로 바꾼다
        static readonly HashSet<string> DerivedCounts = new HashSet<string> { "Simul", "MaxStrike", "MaxRounds", "ThumbStrikes", "PalmStrikes", "BeyondCap", "BeyondRound", "BeyondRepress", "BeyondFirst", "ChatterLost", "ChatterFirst" };
        static Plan BuildLimited(List<Note> notes, double[] tileTimes, int[] lim, Layout full, FingerOptions o)
        {
            var merged = new Plan();
            merged.TileTimes = tileTimes;
            var events = new List<KeyEvent>();
            var info = new List<string>();
            var fields = typeof(Plan).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            int a = 0;
            while (a < notes.Count)
            {
                int b = a;
                while (b + 1 < notes.Count && lim[b + 1] == lim[a]) b++;
                Layout sl = full.Limited(lim[a]);
                Plan part = Pipeline(notes.GetRange(a, b - a + 1), tileTimes, sl, o);
                var map = new int[sl.Count];
                for (int s = 0; s < sl.Count; s++) map[s] = full.Vk.IndexOf(sl.Vk[s]);
                int noteOff = merged.Notes.Count, strikeOff = merged.Strikes.Count;
                foreach (Note x in part.Notes)
                {
                    if (x.Slot >= 0) x.Slot = map[x.Slot];
                    if (x.Proposed >= 0) x.Proposed = map[x.Proposed];
                    if (x.Strike >= 0) x.Strike += strikeOff;
                    merged.Notes.Add(x);
                }
                foreach (Strike st in part.Strikes)
                {
                    for (int q = 0; q < st.Notes.Count; q++) st.Notes[q] += noteOff;
                    merged.Strikes.Add(st);
                }
                foreach (KeyEvent e in part.Events)
                    events.Add(new KeyEvent { Time = e.Time, Slot = map[e.Slot], Down = e.Down, Note = e.Note >= 0 ? e.Note + noteOff : e.Note });
                foreach (var f in fields)
                {
                    if (f.FieldType != typeof(int) || DerivedCounts.Contains(f.Name)) continue;
                    int v = (int)f.GetValue(part), cur = (int)f.GetValue(merged);
                    f.SetValue(merged, f.Name == "MaxTier" ? Math.Max(cur, v) : cur + v);
                }
                foreach (var kv in part.PatternUse)
                {
                    int c;
                    merged.PatternUse.TryGetValue(kv.Key, out c);
                    merged.PatternUse[kv.Key] = c + kv.Value;
                }
                if (lim[a] < full.Count) info.Add(lim[a] + "키 " + Clock(notes[a].Time) + "~" + Clock(notes[b].Time));
                a = b + 1;
            }
            // 구간 경계: 앞 구간에서 아직 누르고 있는 키를 다음 구간이 다시 누르면 그 전에 뗀다
            events = SortEvents(events);
            var openAt = new Dictionary<int, int>();   // 슬롯 → 누르고 있는 Down 이벤트 위치
            for (int i = 0; i < events.Count; i++)
            {
                KeyEvent e = events[i];
                int d;
                if (e.Down)
                {
                    if (openAt.TryGetValue(e.Slot, out d))
                    {
                        // 그 누름의 Up을 찾아 이 누름 바로 앞으로
                        for (int j = i + 1; j < events.Count; j++)
                            if (events[j].Slot == e.Slot && !events[j].Down)
                            {
                                KeyEvent u = events[j];
                                u.Time = Math.Max(events[d].Time + 0.001, e.Time - 0.0005);
                                events.RemoveAt(j);
                                events.Insert(i, u);
                                i++;
                                break;
                            }
                    }
                    openAt[e.Slot] = i;
                }
                else openAt.Remove(e.Slot);
            }
            merged.Events = SortEvents(events).ToArray();
            // 같은 키 다시 누르는 가장 짧은 간격
            var lastDown = new Dictionary<int, double>();
            foreach (KeyEvent e in merged.Events)
            {
                if (!e.Down) continue;
                double t0;
                if (lastDown.TryGetValue(e.Slot, out t0)) merged.MinRepressMs = Math.Min(merged.MinRepressMs, (e.Time - t0) * 1000);
                lastDown[e.Slot] = e.Time;
            }
            Summarize(merged);
            merged.KeyLimitInfo = string.Join(" · ", info.ToArray());
            if (merged.KeyLimitInfo.Length > 0) merged.Summary += " · 키 제한 " + merged.KeyLimitInfo;
            CountBeyondKeys(merged, full, o);
            return merged;
        }

        static List<KeyEvent> SortEvents(List<KeyEvent> events)
        {
            var idx = new List<int>();
            for (int i = 0; i < events.Count; i++) idx.Add(i);
            idx.Sort((x, y) =>
            {
                int c = events[x].Time.CompareTo(events[y].Time);
                if (c != 0) return c;
                c = events[x].Down.CompareTo(events[y].Down);   // 같은 시각이면 떼기 먼저
                return c != 0 ? c : x.CompareTo(y);
            });
            var r = new List<KeyEvent>(events.Count);
            foreach (int i in idx) r.Add(events[i]);
            return r;
        }

        static string Clock(double t)
        {
            if (t < 0) t = 0;
            int m = (int)(t / 60);
            return m + ":" + (t - m * 60).ToString("00.0", System.Globalization.CultureInfo.InvariantCulture);
        }

        // 16키로도 사람 손속을 못 지키는 곳 (3.0.15, 사용자 "16키폭타로도 처리를 못하는 맵이면 더많은 키가 필요하다고 뜨고 맵이 안돌아가게 해줘"):
        //  손 속도 초과로 친 타격의 음, 한 타격 안에서 같은 키를 다시 누르는 음(동시입력 재입력), 같은 키를 그 손가락 회복의 절반 안에 다시 누르는 음
        static void CountBeyondKeys(Plan plan, Layout layout, FingerOptions o)
        {
            List<Note> notes = plan.Notes;
            var last = new double[layout.Count];
            for (int s = 0; s < layout.Count; s++) last[s] = double.NegativeInfinity;
            var order = new List<int>();
            for (int i = 0; i < notes.Count; i++) if (notes[i].Slot >= 0) order.Add(i);
            order.Sort((a, b) => { int c = notes[a].Press.CompareTo(notes[b].Press); return c != 0 ? c : a.CompareTo(b); });
            foreach (int i in order)
            {
                Note n = notes[i];
                bool cap = n.Strike >= 0 && plan.Strikes[n.Strike].CapBroken;
                bool round = n.Round > 0;
                double half = 0.5 * o.RecoveryOf(layout.Roles[n.Slot], layout.Hand[n.Slot]);
                double again = n.Press - last[n.Slot];
                bool fast = again < half - 1e-9;
                last[n.Slot] = n.Press;
                if (o.RepressSec > 0 && again < o.RepressSec + 0.001) { if (plan.ChatterFirst < 0) plan.ChatterFirst = i; plan.ChatterLost++; }
                if (cap) plan.BeyondCap++;
                if (round) plan.BeyondRound++;
                if (fast) plan.BeyondRepress++;
                if ((cap || round) && plan.BeyondFirst < 0) plan.BeyondFirst = i;
            }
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
            if (plan.Rolls > 0) parts.Add("동타+1키 롤 " + plan.Rolls);
            if (plan.Bursts > 0) parts.Add("질주 묶음 " + plan.Bursts);
            if (plan.Barrages > 0) parts.Add("폭타 " + plan.Barrages);
            if (plan.Trills > 0) parts.Add("트릴 " + plan.Trills);
            if (plan.PatternPairs > 0)
            {
                var use = new List<string>();
                foreach (var kv in plan.PatternUse) use.Add(kv.Key + " " + kv.Value);
                parts.Add("비트 짝 " + plan.PatternPairs + "개(" + string.Join(", ", use.ToArray()) + ")");
            }
            if (plan.Simul > 0) parts.Add("한 손 묶음 " + plan.Simul + "번(최대 " + plan.MaxStrike + "키" + (plan.MaxRounds > 1 ? ", 재입력 ×" + plan.MaxRounds : "") + ")");
            if (plan.ThumbStrikes + plan.PalmStrikes > 0) parts.Add("엄지 " + plan.ThumbStrikes + " · 손날 " + plan.PalmStrikes);
            if (plan.SyncedGroups > 0) parts.Add("레인 정렬 " + plan.SyncedGroups + "묶음" + (plan.WiperGroups > 0 ? " (와이퍼 " + plan.WiperGroups + ")" : ""));
            if (plan.LoneThumbFixes > 0) parts.Add("혼자 쓰던 엄지·손날 → 손가락 " + plan.LoneThumbFixes);
            if (plan.FingerGapFixes > 0) parts.Add("검지부터 이어 고침 " + plan.FingerGapFixes + (plan.FingerGapLeft > 0 ? " (홀드로 못 고침 " + plan.FingerGapLeft + ")" : ""));
            if (plan.PalmFixes > 0) parts.Add("손날 하나 → 고침 " + plan.PalmFixes + (plan.PalmLeft > 0 ? " (못 고침 " + plan.PalmLeft + ")" : ""));
            if (plan.ThumbReorders > 0) parts.Add("엄지를 검지 뒤로 " + plan.ThumbReorders + (plan.ThumbOrderLeft > 0 ? " (못 바꿈 " + plan.ThumbOrderLeft + ")" : ""));
            if (plan.SweepReorders > 0) parts.Add("누르는 차례 밖안으로 " + plan.SweepReorders);
            if (plan.LaneFixes > 0) parts.Add("레인 차례 고침 " + plan.LaneFixes);
            if (plan.ChordMoves > 0) parts.Add("쓸기 뒤 동타 반대 손 " + plan.ChordMoves + "음");
            if (plan.HighCells > 0) parts.Add("고BPM 반 박 쓸기 " + plan.HighCells + "음");
            parts.Add("최대 오차 " + plan.MaxErrorMs.ToString("0.0") + "ms");
            if (plan.Trembles + plan.TrembleTwoKey > 0) parts.Add("떨기 " + (plan.Trembles + plan.TrembleTwoKey) + (plan.TrembleTwoKey > 0 ? " (2키 교대 " + plan.TrembleTwoKey + ")" : ""));
            if (plan.CapBroken > 0) parts.Add("손 속도 초과 " + plan.CapBroken);
            if (plan.Repairs > 0) parts.Add("키 부족 " + plan.Repairs);
            plan.Summary = string.Join(" · ", parts.ToArray());
        }

        // 떨기 (3.0.16): 2키 구간(2키 교대·2키 동타)에서 반대 손 앞 음과의 간격이 기본 손속(1200)보다 빠르고 떨기(1300) 안이면 "떨기"로 적는다.
        //  2키기반 설정은 1300까지 2키로 친다 (사용자 "1300까진 떨기로 넘기는걸로 하자")
        static void MarkTwoKeyTremble(Plan plan, FingerOptions o)
        {
            if (!(o.TrembleBpm > 0)) return;
            double fast = Math.Max(o.HandSecOf(0), o.HandSecOf(1)), limit = 60.0 / o.TrembleBpm;
            List<Note> ns = plan.Notes;
            for (int i = 1; i < ns.Count; i++)
            {
                Note n = ns[i];
                if (n.Tier > 2 || n.Hand < 0 || n.IsHold) continue;
                int p = i - 1;
                while (p >= 0 && n.Time - ns[p].Time < 1e-6) p--;   // 같은 순간(동타)의 앞 음은 건너뛴다
                while (p > 0 && ns[p].Chord >= 0 && ns[p - 1].Chord == ns[p].Chord) p--;   // 앞이 동타면 그 첫 음부터 (한 동작)
                if (p < 0 || ns[p].Hand < 0 || ns[p].Hand == n.Hand || ns[p].Tier > 2) continue;
                double g = n.Time - ns[p].Time;
                if (g < fast - 1e-9 && g >= limit - 1e-6)
                {
                    if (n.Label != null && n.Label.IndexOf("떨기") < 0) n.Label += " · 떨기";
                    plan.TrembleTwoKey++;
                }
            }
        }

        sealed class Use
        {
            public double Down, Up;
            public bool FixedUp;   // 홀드 떼기, 재입력 중간 떼기는 시각을 바꾸지 않는다
            public bool Hold;
            public bool Single;    // 재입력 없이 한 번만 누르는 탭 (손 묶음 정렬 대상)
            public int Note, Slot;
            public double HoldLen;  // 혼자 뗄 때 누르고 있는 시간 (손가락·빠르기·4키기반·2동타 안쪽에 따라)
            public double NextDown = double.PositiveInfinity; // 같은 키를 다음에 누르는 시각
        }

        // 음마다 누르고 있는 시간 (3.0.5 지퍼 기준, FingerOptions.HoldFor): 400 BPM보다 빠른 2키·4키기반 음은 조금 길게,
        // 한 손 2동타는 안쪽(검지 쪽) 레인을 길게, 바깥 레인을 짧게
        static double[] HoldLengths(List<Note> notes, Layout layout, FingerOptions o)
        {
            int n = notes.Count;
            var len = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (notes[i].Slot < 0) continue;
                // 2키기반 설정의 3키·4키 질주·트릴(PP67, TwoKeyRuns)도 2키기반 타법 누름 (3.0.10)
                bool twoKeyRun = o.TwoKeyRuns && (notes[i].Burst || notes[i].Trill) && notes[i].Tier <= 4;
                bool fourKey = notes[i].Tier >= 4 && !twoKeyRun;
                // 2키 누름은 반대 손이 다음에 누르기까지의 간격으로 (3.0.13, 같은 순간 동타 짝은 건너뛴다, 1초 넘게 없으면 무한대)
                double alt = double.PositiveInfinity, t = notes[i].Time;
                if (!fourKey)
                {
                    int h = layout.Hand[notes[i].Slot];
                    for (int k = i + 1; k < n; k++)
                    {
                        double d = notes[k].Time - t;
                        if (d > 1.0) break;
                        if (notes[k].Slot >= 0 && layout.Hand[notes[k].Slot] != h && d > o.ChordGapSec + 1e-9) { alt = d; break; }
                    }
                }
                len[i] = o.HoldFor(layout.Roles[notes[i].Slot], alt, fourKey);
                // 폭타는 짧게 (3.0.7, 지퍼 Hello (BPM) 2024 4000~8000 BPM 레인 중앙값 50ms)
                if (notes[i].Barrage) len[i] = Math.Min(len[i], o.BarrageHoldSec);
            }
            // 한 손 2동타: 안쪽 키 × 1.35, 바깥 키 × 0.75 ("2동타는 안이 굵고 밖이 짧은 레인")
            for (int i = 0; i + 1 < n; i++)
            {
                Note a = notes[i], b = notes[i + 1];
                if (a.Chord < 0 || a.Chord != b.Chord || (i + 2 < n && notes[i + 2].Chord == a.Chord) || (i > 0 && notes[i - 1].Chord == a.Chord)) continue;
                if (a.Slot < 0 || b.Slot < 0 || layout.Hand[a.Slot] != layout.Hand[b.Slot] || a.Barrage || b.Barrage) continue;
                bool aInner = Layout.SpatialRank(layout.Roles[a.Slot]) < Layout.SpatialRank(layout.Roles[b.Slot]);
                len[aInner ? i : i + 1] *= 1.35;
                len[aInner ? i + 1 : i] *= 0.75;
            }
            // 한 손 3·4동타 (3.0.8, 사용자 "레인길이 안이 길고 밖에 짧도록"): 가장 안쪽 키 = 그 키 × 1.35 (2동타 안쪽과 같음),
            //  바깥으로 갈수록 줄여 가장 바깥은 안쪽 레인의 2/3 (2동타 검 112ms · 중 75ms 비율)
            for (int i = 0; i < n;)
            {
                int j = i + 1;
                if (notes[i].Chord >= 0) while (j < n && notes[j].Chord == notes[i].Chord) j++;
                for (int h = 0; h < 2 && j - i >= 3; h++)
                {
                    var mine = new List<int>();
                    for (int k = i; k < j; k++)
                        if (notes[k].Slot >= 0 && layout.Hand[notes[k].Slot] == h && !notes[k].Barrage && !notes[k].IsHold) mine.Add(k);
                    if (mine.Count < 3) continue;
                    mine.Sort((x, y) => Layout.SpatialRank(layout.Roles[notes[x].Slot]).CompareTo(Layout.SpatialRank(layout.Roles[notes[y].Slot])));
                    double inner = len[mine[0]] * 1.35;
                    for (int k = 0; k < mine.Count; k++) len[mine[k]] = inner * (1 - ChordOuterCut * k / (mine.Count - 1));
                }
                i = j;
            }
            return len;
        }

        // 한 손 2동타는 두 키를 같이 뗀다 (3.0.21, 사용자 "2동타처리할떄 떼는 시각 같은거도 고치고"): 손가락 둘(엄지·손날이 끼면 엄지 먼저 떼기 그대로)이
        //  한 동타면 늦은 쪽(안쪽) 시각에 같이. 안 → 밖으로 누르니(3.0.8) 안쪽 레인이 누른 간격만큼 길다 ("2동타는 안이 굵고 밖이 짧은 레인").
        //  예전엔 바깥 키를 0.75배로 먼저 떼서 인페르노 14.7ms 짝이 오 검 101ms · 중 67ms — 바깥이 19ms 먼저 끝났다.
        //  한 순간에 같이 누르는 동타(동시입력 간격 5ms 안)는 같이 떼면 레인 길이가 같아지니 예전처럼 안쪽 1.35배 · 바깥 0.75배
        static void PairChordUp(List<Note> notes, Use[] useOf, Layout layout, FingerOptions o, bool[] shot)
        {
            int n = notes.Count;
            for (int i = 0; i + 1 < n; i++)
            {
                Note a = notes[i], b = notes[i + 1];
                if (a.Chord < 0 || a.Chord != b.Chord || (i + 2 < n && notes[i + 2].Chord == a.Chord) || (i > 0 && notes[i - 1].Chord == a.Chord)) continue;
                if (a.Slot < 0 || b.Slot < 0 || layout.Hand[a.Slot] != layout.Hand[b.Slot] || a.Barrage || b.Barrage || a.IsHold || b.IsHold) continue;
                if ((int)layout.Roles[a.Slot] >= 4 || (int)layout.Roles[b.Slot] >= 4) continue;
                Use ua = useOf[i], ub = useOf[i + 1];
                if (ua == null || ub == null || ua.FixedUp || ub.FixedUp || shot[i] || shot[i + 1]) continue;
                if (Math.Abs(ua.Down - ub.Down) <= o.SimulGapSec + 1e-9) continue;
                double up = Math.Max(ua.Up, ub.Up);
                ua.Up = up;
                ub.Up = up;
            }
        }

        // 3·4동타 레인: 가장 바깥 키는 가장 안쪽 키 레인의 (1 - 이 값)
        const double ChordOuterCut = 1.0 / 3;

        // 타격마다 누름/뗌 시각을 정한다. 같은 키를 다시 누르기 전에 반드시 뗀다.
        public static KeyEvent[] BuildEvents(Plan plan, Layout layout, FingerOptions o)
        {
            int slotCount = layout.Count;
            List<Note> notes = plan.Notes;
            double off = o.OffsetSec;
            var uses = new List<Use>[slotCount];
            for (int s = 0; s < slotCount; s++) uses[s] = new List<Use>();
            var useOf = new Use[notes.Count];
            double[] holdLen = HoldLengths(notes, layout, o);

            // 누르는 시각: 각자 타일 시각. 앞 음과 SimulGapSec 이하로 붙은 초고속 동타만 손에 상관없이 한 순간(가운데)에 같이.
            // 그렇게 붙은 덩어리가 동타 폭(ChordSpanSec)보다 길면 동타가 아니라 초고속 연타라 각자 제 시각.
            var together = new double[notes.Count];
            var shotgun = new List<int[]>();   // 같이 누르는 5음 넘는 동타 (3.0.18: 같이 짧게 뗀다)
            for (int i = 0; i < notes.Count;)
            {
                int j = i + 1;
                while (j < notes.Count && notes[j].Time - notes[j - 1].Time <= o.SimulGapSec + 1e-9) j++;
                // 한 순간에 누르면 양 끝이 폭의 절반만큼 어긋나므로 폭은 33ms까지 (XPerfect ±16.67ms 안)
                bool chord = j - i > 1 && notes[j - 1].Time - notes[i].Time <= Math.Min(o.ChordSpanSec, 0.033) + 1e-9;
                if (chord)
                {
                    // 같은 키가 두 번 들어 있으면 한 순간에 누를 수 없다 → 각자 제 시각
                    var keys = new HashSet<int>();
                    for (int k = i; k < j && chord; k++) if (notes[k].Slot >= 0 && !keys.Add(notes[k].Slot)) chord = false;
                }
                double mid = (notes[i].Time + notes[j - 1].Time) / 2;
                for (int k = i; k < j; k++) together[k] = chord ? mid : notes[k].Time;
                if (chord && j - i >= ShotgunMinNotes) shotgun.Add(new[] { i, j });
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

                // 와이퍼: 밖안 롤은 처음 누른 키를 마지막에 뗀다
                const bool wiper = true;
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
                    var u = new Use { Down = down, Note = idx, Slot = note.Slot, Single = rounds == 1, HoldLen = holdLen[idx] };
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
                        // 사람 손가락 모델: 손가락마다 누르고 있는 시간이 다르다 (BPM·4키기반·2동타 안쪽에 따라, 3.0.2)
                        u.Up = down + holdLen[idx] + (wiper ? (lastRoundCount - 1 - pos) * 0.0002 : 0);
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
            // 각도가 아주 작은 큰 동타(한 순간에 같이 누르는 5음 넘는 동타: 16동타, 판티그마 5·6·10동타)는 같이 누르고 같이 짧게 뗀다
            //  (3.0.18, 사용자 "같은시각에 눌러서 같은시각에 떼게 하고 누르는 시간도 거의 샷건 치는것마냥 줄여줘", 지퍼 CROWN 70.4초 16동타 = 16키 1~2프레임.
            //   예전엔 안쪽이 긴 동타 레인이라 엄지가 길고 손날이 가장 짧아 레인이 거꾸로 보였다). 그 동타 음만 든 손 동작일 때만, 같은 시각 묶음에서는 뺀다
            var shot = new bool[notes.Count];
            var shotT = new double[notes.Count];
            foreach (int[] g in shotgun)
            {
                bool pure = true;
                for (int k = g[0]; k < g[1] && pure; k++)
                {
                    if (notes[k].IsHold || notes[k].Round > 0 || useOf[k] == null || notes[k].Strike < 0) { pure = false; break; }
                    foreach (int x in plan.Strikes[notes[k].Strike].Notes) if (x < g[0] || x >= g[1]) { pure = false; break; }
                }
                if (!pure) continue;
                for (int k = g[0]; k < g[1]; k++) { shot[k] = true; shotT[k] = together[g[0]] + off; }
            }
            if (o.SyncRelease) SyncReleases(plan, useOf, layout, o, shot);
            ThumbLanes(notes, uses, useOf, layout);
            ThumbBeforeIndexUp(notes, uses, useOf, layout);
            ThumbPairUp(notes, useOf, layout);
            PairChordUp(notes, useOf, layout, o, shot);
            // 각도가 아주 작은 큰 동타: 같이 누르고 같이 짧게 뗀다 (위에서 고른 음, 묶음 떼기·엄지 레인 뒤에 덮어쓴다)
            for (int k = 0; k < notes.Count; k++) if (shot[k]) useOf[k].Up = shotT[k] + ShotgunSec;

            var events = new List<KeyEvent>(notes.Count * 2);
            for (int s = 0; s < slotCount; s++)
            {
                List<Use> list = uses[s];
                for (int k = 0; k < list.Count; k++)
                {
                    Use u = list[k];
                    double next = k + 1 < list.Count ? list[k + 1].Down : double.PositiveInfinity;
                    // 같은 키를 다시 누르기 전에 뗀다. 사람 손가락은 떼고 다시 누르니 간격의 1/4(최대 10ms)만큼 미리 뗀다 (3.0.5, 레인이 길어져서)
                    // (손 묶음으로 맞춰 뗀 키는 Close가 이미 다음 누름 앞을 40% 비워 뒀다)
                    double lift = u.Hold || !u.Single || notes[u.Note].Sync >= 0 ? 0.0003 : Math.Max(0.0003, Math.Min(0.010, (next - u.Down) * 0.25));
                    if (u.Up > next - lift)
                    {
                        if (u.Hold) plan.Repairs++;
                        double gap = next - u.Down;
                        u.Up = gap < 0.0008 ? u.Down + gap / 2 : next - lift;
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

        // 손 묶음 떼기 (키뷰어 레인). 4·6·8키 구간·질주·짝: 한 손이 한 주기 안에 누른 키들(같은 키가 다시 나오기 전까지)은
        // 누르는 시각은 달라도 떼는 시각을 같게 한다 → 키뷰어 레인의 끝이 한 줄로 맞는다 (2.2, 3.0.1에서 사용자가 되돌림).
        // 떼는 시각 = 묶음 안에서 가장 늦게 자연스럽게 떼는 시각, 단 묶음의 어떤 키도 다시 누르기 전.
        // 4연타가 8키·16키로 늘어난 질주와 4음 트릴 8키·16키(Note.Wiper)만 와이퍼: 밖→안으로 누른 순서의 거꾸로 뗀다 (3.0 고수 밖안 영상).
        // 묶음은 타격 단위로 만든다 (한 순간에 함께 누른 키는 늘 같은 묶음). 이럴 때 묶음을 끊는다:
        //  - 그 손이 묶음에 이미 있는 키를 다시 누를 때 (한 주기 끝)
        //  - 구간이 바뀔 때, 홀드가 나올 때 (양손 모두)
        //  - 그 손이 정렬 대상이 아닌 타격(재입력, 다른 키 수 구간)을 하거나 오래 쉴 때
        const int ShotgunMinNotes = 5;
        const double ShotgunSec = 0.025;

        static void SyncReleases(Plan plan, Use[] useOf, Layout layout, FingerOptions o, bool[] shot)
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
            // BuildEvents가 실제로 떼는 시각: 같은 키를 다시 누르면 그 0.3ms 앞, 동시입력으로 당겨 눌러 뗌보다 늦게 누른 홀드는 누른 직후
            foreach (Use u in useOf)
                if (u != null && u.Hold)
                {
                    double e = Math.Min(u.Up, u.NextDown - 0.0003);
                    if (e <= u.Down) e = u.Down + Math.Min(0.0001, (u.NextDown - u.Down) / 2);
                    holdEnds.Add(e);
                }
            holdEnds.Sort();

            var open = new[] { new List<int>(), new List<int>() };
            var lastRank = new[] { int.MinValue, int.MinValue };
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
                    // 4·6·8키 구간(4키기반·질주+동타·짝)과 질주·트릴 (원래 규칙). 1·2키 구간, 12·16키 짝, 홀드, 재입력은 그대로
                    bool ok = u.Single && !n.IsHold && !shot[i] && (n.Tier == 4 || n.Tier == 6 || n.Tier == 8 || n.Burst) && layout.Hand[n.Slot] == h;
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
                    // 와이퍼 묶음과 같은 시각 묶음은 섞지 않는다. 한 타격에 둘이 섞이면(폭타 덩어리 경계가 동시입력으로 묶임) 같은 시각으로
                    bool wiper = true, anyWiper = false;
                    foreach (int i in cand) { wiper &= notes[i].Wiper; anyWiper |= notes[i].Wiper; }
                    if (anyWiper && !wiper) foreach (int i in cand) notes[i].Wiper = false;
                    bool kind = g.Count > 0 && notes[g[0]].Wiper != wiper;
                    // 와이퍼: 밖안 쓸기가 다시 바깥 손가락으로 돌아가면 새 바퀴 (한 바퀴 중간에서 묶음이 시작돼 레인이 꼬이지 않게)
                    int minRank = int.MaxValue, maxRank = int.MinValue;
                    foreach (int i in cand) { int r = SweepRank(layout.Roles[notes[i].Slot]); minRank = Math.Min(minRank, r); maxRank = Math.Max(maxRank, r); }
                    bool restart = wiper && g.Count > 0 && minRank < lastRank[h];
                    // 새 손 동작(롤·짝의 첫 음)이 시작되면 새 묶음: 묶음이 한 바퀴 중간(32비트 검엄)부터 시작돼
                    // 앞 바퀴 키를 오래 누르고 다음 바퀴 키를 금방 떼지 않게
                    bool motionHead = false;
                    if (g.Count > 0)
                        foreach (int i in cand)
                        {
                            Note n = notes[i];
                            if (n.RollTail) continue;
                            bool newRoll = n.RollId >= 0, newPair = n.Group >= 0;
                            foreach (int j in g)
                            {
                                if (n.RollId >= 0 && notes[j].RollId == n.RollId) newRoll = false;
                                if (n.Group >= 0 && notes[j].Group == n.Group) newPair = false;
                            }
                            if (newRoll || newPair) { motionHead = true; break; }
                        }
                    if (g.Count > 0 && (repeat || kind || restart || motionHead || first[s] - handLast[h] > o.SplitSec))
                    {
                        Close(g, plan, useOf, layout, o, holdEnds);
                        g.Clear();
                    }
                    g.AddRange(cand);
                    lastRank[h] = maxRank;
                }
                if (lastOfStrike > handLast[h]) handLast[h] = lastOfStrike;
            }
            for (int k = 0; k < 2; k++) Close(open[k], plan, useOf, layout, o, holdEnds);
        }

        // 가장 안쪽 엄지(엄지1: Space·한영) 레인은 같은 손 검지 레인보다 살짝 짧게 (3.0.9 사용자 요청, 10·12·16키).
        //  엄지는 쓸기에서 검지 바로 앞에 눌려 와이퍼·같은 시각 떼기로는 검지보다 길었다. 같은 손에서 가장 가까운(ThumbRefSec 안,
        //  같은 묶음이면 그 묶음) 검지 레인의 ThumbLaneRatio. 묶음(Sync)에는 남고 엄지만 묶음보다 조금 먼저 뗀다.
        //  가까운 검지가 없으면 엄지 혼자 누름 시간(HoldFor, 검지의 0.9배) 그대로. 홀드·재입력은 그대로
        const double ThumbLaneRatio = 0.9, ThumbRefSec = 0.15;

        static void ThumbLanes(List<Note> notes, List<Use>[] uses, Use[] useOf, Layout layout)
        {
            for (int i = 0; i < notes.Count; i++)
            {
                Use u = useOf[i];
                if (u == null || u.Hold || !u.Single) continue;
                // 엄지2는 묶음 안에서만 (3.0.14 "엄지는 검지보다 빨리 떼게": 검지보다 먼저 눌린 엄지2도 묶음 끝까지 남지 않게, 줄이기만)
                Role tr = layout.Roles[u.Slot];
                if (tr != Role.Thumb1 && !(tr == Role.Thumb2 && notes[i].Sync >= 0)) continue;
                int ix = layout.SlotOf[layout.Hand[u.Slot], (int)Role.Index];
                if (ix < 0) continue;
                Use best = null;
                foreach (Use w in uses[ix])
                {
                    if (w.Hold || !w.Single || Math.Abs(w.Down - u.Down) > ThumbRefSec) continue;
                    bool same = notes[i].Sync >= 0 && notes[w.Note].Sync == notes[i].Sync;
                    bool bestSame = best != null && notes[i].Sync >= 0 && notes[best.Note].Sync == notes[i].Sync;
                    if (best == null || (same && !bestSame) || (same == bestSame && Math.Abs(w.Down - u.Down) < Math.Abs(best.Down - u.Down))) best = w;
                }
                if (best == null || best.Up <= best.Down) continue;
                // 묶음 안 엄지는 같은 묶음 검지만 본다 (다른 묶음 검지로 맞추면 묶음보다 늦게 뗄 수 있다)
                if (notes[i].Sync >= 0 && notes[best.Note].Sync != notes[i].Sync) continue;
                double up = u.Down + ThumbLaneRatio * (best.Up - best.Down);
                if (notes[i].Sync >= 0 && up >= u.Up) continue;   // 묶음에선 줄이기만 (검지 뒤에 누른 엄지는 이미 짧다)
                u.Up = up;
                u.FixedUp = true;
            }
        }

        // 손날은 둘 다 쓰거나 안 쓴다 (3.0.15, 사용자 "한손7키를 치려면 손날 2키에 엄지 1키로 쳐야해 손날은 무조건 2키 손날 1키는 치지못하게"):
        //  한 손 동작(Motions)에 손날 키가 하나만 나오거나, 한 순간에 같이 누르는 동타에 손날이 하나만 끼면 고친다.
        //  그 묶음이 손가락 4 + 엄지 + 엄지2 + 손날 하나(7키)면 엄지2 → 다른 손날 (7키 = 엄지 하나 + 손날 둘),
        //  아니면 그 손날을 그 묶음에서 안 쓴 손가락·엄지(같은 키를 회복의 절반 안에 다시 누르지 않는 것)로. 못 고치면 그대로 (Plan.PalmLeft)
        static void FixSinglePalms(Plan plan, Layout layout, FingerOptions o)
        {
            List<Note> notes = plan.Notes;
            var bySlot = new List<int>[layout.Count];
            for (int s = 0; s < layout.Count; s++) bySlot[s] = new List<int>();
            for (int i = 0; i < notes.Count; i++) if (notes[i].Slot >= 0) bySlot[notes[i].Slot].Add(i);
            Func<int, bool> isPalm = s => layout.Roles[s] == Role.Palm1 || layout.Roles[s] == Role.Palm2;
            // 음 i를 키 s로 옮겨도 되나: 같은 타격이 그 키를 안 쓰고, 그 키를 회복의 절반 안에 누르는 다른 음이 없다
            Func<int, int, bool> canMove = (i, s) =>
            {
                Note n = notes[i];
                if (n.IsHold) return false;
                double half = 0.5 * o.RecoveryOf(layout.Roles[s], layout.Hand[s]);
                foreach (int j in bySlot[s])
                {
                    if (j == i) continue;
                    if ((n.Strike >= 0 && notes[j].Strike == n.Strike) || Math.Abs(notes[j].Time - n.Time) < half - 1e-9) return false;
                    if (notes[j].IsHold && notes[j].Time <= n.Time && n.Time < notes[j].Release + 0.002) return false;
                }
                return true;
            };
            Action<int, int> move = (i, s) => { bySlot[notes[i].Slot].Remove(i); notes[i].Slot = s; bySlot[s].Add(i); };
            var units = new List<List<int>>();
            foreach (List<int> mo in Motions(plan, layout))
            {
                units.Add(mo);
                // 한 순간에 같이 누르는 동타 (타격 안 음들이 동시입력 간격 안)
                var byStrike = new Dictionary<int, List<int>>();
                foreach (int i in mo) { if (notes[i].Strike < 0) continue; List<int> l; if (!byStrike.TryGetValue(notes[i].Strike, out l)) byStrike[notes[i].Strike] = l = new List<int>(); l.Add(i); }
                foreach (List<int> st in byStrike.Values)
                {
                    if (st.Count < 2 || st.Count == mo.Count) continue;
                    double t0 = double.PositiveInfinity, t1 = double.NegativeInfinity;
                    foreach (int i in st) { t0 = Math.Min(t0, notes[i].Time); t1 = Math.Max(t1, notes[i].Time); }
                    if (t1 - t0 <= o.SimulGapSec + 1e-9) units.Add(st);   // 한 순간에 같이 누르는 것만 (폭타 줄의 12ms 음은 동작 단위로 본다)
                }
            }
            // 동타를 고치면 그 동작이 다시 손날 하나가 될 수 있어 몇 번 되풀이한다. 남은 것은 Plan.PalmLeft
            Func<List<int>, int> onePalm = u =>
            {
                int x = -1;
                foreach (int i in u)
                {
                    int s = notes[i].Slot;
                    if (!isPalm(s)) continue;
                    if (x < 0) x = s; else if (x != s) return -1;
                }
                return x;
            };
            for (int pass = 0; pass < 3; pass++)
            {
                bool changed = false;
                foreach (List<int> u in units)
                {
                    int x = onePalm(u);
                    if (x < 0) continue;
                    var palms = new List<int>();
                    var used = new HashSet<int>();
                    foreach (int i in u) { used.Add(notes[i].Slot); if (notes[i].Slot == x) palms.Add(i); }
                    int h = layout.Hand[x], y = -1;
                    foreach (int s in layout.Palms[h]) if (s != x) y = s;
                    int th2 = layout.SlotOf[h, (int)Role.Thumb2];
                    // 7키 (손가락 4 + 엄지 + 엄지2 + 손날 하나): 엄지2 → 다른 손날
                    if (used.Count == 7 && y >= 0 && th2 >= 0 && used.Contains(th2) && !used.Contains(y))
                    {
                        var t2 = new List<int>();
                        foreach (int i in u) if (notes[i].Slot == th2) t2.Add(i);
                        bool ok = true;
                        foreach (int i in t2) ok &= canMove(i, y);
                        if (ok) { foreach (int i in t2) move(i, y); plan.PalmFixes += t2.Count; changed = true; continue; }
                    }
                    // 손날 → 이 묶음에서 안 쓴 손가락·엄지 (다 옮길 수 있을 때만)
                    var plan2 = new List<int>();
                    var taken = new HashSet<int>(used);
                    foreach (int i in palms)
                    {
                        int best = -1;
                        foreach (int s in layout.HandSet(h, 6)) if (!taken.Contains(s) && !isPalm(s) && canMove(i, s)) { best = s; break; }
                        if (best < 0) { plan2 = null; break; }
                        plan2.Add(best);
                        taken.Add(best);
                    }
                    if (plan2 == null) continue;
                    for (int k = 0; k < palms.Count; k++) move(palms[k], plan2[k]);
                    plan.PalmFixes += palms.Count;
                    changed = true;
                }
                if (!changed) break;
            }
            plan.PalmLeft = 0;
            foreach (List<int> u in units) if (onePalm(u) >= 0) plan.PalmLeft++;
            foreach (Strike st in plan.Strikes)
            {
                st.UsesThumb = st.UsesPalm = false;
                foreach (int i in st.Notes)
                {
                    Role r = layout.Roles[notes[i].Slot];
                    if (r == Role.Thumb1 || r == Role.Thumb2) st.UsesThumb = true;
                    if (r == Role.Palm1 || r == Role.Palm2) st.UsesPalm = true;
                }
            }
        }

        // 엄지 차례 돌리기 하나 (되돌릴 때 쓰는 원래 키·이름)
        sealed class ThumbMove { public List<int> Idx = new List<int>(); public List<int> Old = new List<int>(); public List<string> OldLabel = new List<string>(); public double T0, T1; public int Hand, Left; }

        // 엄지는 검지 뒤에 누른다 (3.0.14, 사용자 "엄지는 검지이후에 쳐서 검지보다 빨리 떼게 해줘"): 한 손 동작 안에서 엄지(엄지2) 누름이
        //  같은 타격·롤·짝의 검지 누름보다 먼저면(16키 쓸기 … 중 → 엄지2 → 엄지 → 검, 폭타 5음 … 중 → 엄지 → 검, 큰 동타의 엄지) 그 엄지부터 검지까지의
        //  자리에서 엄지만 빼서 검지 뒤로 (손가락·손날 차례는 그대로, 엄지 둘은 엄지2부터: … 중 → 검 → 엄지2 → 엄지, 3.0.26). 키 묶음은 그대로, 누르는 차례만.
        //  같은 타격·롤·짝 안에서만 옮겨서 엄지가 손가락 없는 동작에 혼자 남지 않는다. 같은 순간(동타) 안은 Lead가 검지 먼저.
        //  차례를 돌린 뒤 새로 혼자가 된 엄지·손날(두 번 모두)이나 새로 검지부터 안 이어진 누름(마지막 번)이 생기면 그 둘레의 돌리기를 되돌린다
        static void ThumbAfterIndex(Plan plan, Layout layout, FingerOptions o, bool final)
        {
            HashSet<int> lone0 = LoneThumbSet(plan, layout);
            HashSet<int> gap0 = final ? new HashSet<int>(GapPresses(plan, layout, o)) : null;
            List<ThumbMove> moves = ThumbAfterIndexCore(plan, layout, o, final);
            const double near = 0.3;
            for (int iter = 0; iter < 4 && moves.Count > 0; iter++)
            {
                var bad = new List<int>();
                foreach (int i in LoneThumbSet(plan, layout)) if (!lone0.Contains(i)) bad.Add(i);
                if (final) foreach (int i in GapPresses(plan, layout, o)) if (!gap0.Contains(i)) bad.Add(i);
                if (bad.Count == 0) break;
                bool any = false;
                for (int k = moves.Count - 1; k >= 0; k--)
                {
                    ThumbMove mv = moves[k];
                    bool hit = false;
                    foreach (int b in bad)
                    {
                        Note n = plan.Notes[b];
                        if (layout.Hand[n.Slot] == mv.Hand && n.Time >= mv.T0 - near && n.Time <= mv.T1 + near) { hit = true; break; }
                    }
                    if (!hit) continue;
                    for (int j = 0; j < mv.Idx.Count; j++) { plan.Notes[mv.Idx[j]].Slot = mv.Old[j]; plan.Notes[mv.Idx[j]].Label = mv.OldLabel[j]; }
                    plan.ThumbReorders--;
                    if (final) plan.ThumbOrderLeft += mv.Left;
                    moves.RemoveAt(k);
                    any = true;
                }
                if (!any) break;
            }
        }

        // 손가락(검·중·약·소)과 같은 손 같은 타격·롤·짝이 하나도 없는 엄지·손날 음 (tools/Sim.cs "혼자 눌린 엄지·손날"과 같은 기준)
        internal static HashSet<int> LoneThumbSet(Plan plan, Layout layout)
        {
            List<Note> notes = plan.Notes;
            var fingerIn = new HashSet<long>();
            Func<int, long, int, long> key = (type, id, h) => type * (1L << 40) + id * 2 + h;
            for (int i = 0; i < notes.Count; i++)
            {
                Note n = notes[i];
                if (n.Slot < 0 || (int)layout.Roles[n.Slot] >= 4) continue;
                int h = layout.Hand[n.Slot];
                if (n.Strike >= 0) fingerIn.Add(key(0, n.Strike, h));
                if (n.RollId >= 0) fingerIn.Add(key(1, n.RollId, h));
                if (n.Group >= 0) fingerIn.Add(key(2, n.Group, h));
            }
            var res = new HashSet<int>();
            for (int i = 0; i < notes.Count; i++)
            {
                Note n = notes[i];
                if (n.Slot < 0 || (int)layout.Roles[n.Slot] < 4) continue;
                int h = layout.Hand[n.Slot];
                bool ok = (n.Strike >= 0 && fingerIn.Contains(key(0, n.Strike, h))) || (n.RollId >= 0 && fingerIn.Contains(key(1, n.RollId, h)))
                    || (n.Group >= 0 && fingerIn.Contains(key(2, n.Group, h)));
                if (!ok) res.Add(i);
            }
            return res;
        }

        static List<ThumbMove> ThumbAfterIndexCore(Plan plan, Layout layout, FingerOptions o, bool final)
        {
            var moves = new List<ThumbMove>();
            List<Note> notes = plan.Notes;
            Func<int, bool> isThumb = s => layout.Roles[s] == Role.Thumb1 || layout.Roles[s] == Role.Thumb2;
            foreach (List<int> mo in Motions(plan, layout))
            {
                var seq = new List<int>(mo);
                // 누르는 차례 = 각 음의 타일 시각 (한 손 묶음은 음마다 제 시각에 누른다)
                seq.Sort((x, y) => { int c = notes[x].Time.CompareTo(notes[y].Time); return c != 0 ? c : x.CompareTo(y); });
                for (int q = 1; q < seq.Count; q++)
                {
                    Note ix = notes[seq[q]];
                    if (layout.Roles[ix.Slot] != Role.Index || ix.IsHold) continue;
                    // 자리들이 모두 검지와 한 타격 / 한 롤 / 한 짝이어야 한다 (차례를 돌린 뒤에도 엄지가 손가락 있는 동작에 남게,
                    //  손가락이 다른 짝으로 넘어가지 않게). 셋 중 끝까지 이어지는 것으로
                    int first = -1;
                    bool byStrike = ix.Strike >= 0, byRoll = ix.RollId >= 0, byGroup = ix.Group >= 0;
                    for (int p = q - 1; p >= 0; p--)
                    {
                        Note th = notes[seq[p]];
                        if (th.IsHold || ix.Time - th.Time > o.FingerSec || layout.Roles[th.Slot] == Role.Index) break;
                        byStrike &= th.Strike == ix.Strike;
                        byRoll &= th.RollId == ix.RollId;
                        byGroup &= th.Group == ix.Group;
                        if (!byStrike && !byRoll && !byGroup) break;
                        if (isThumb(th.Slot) && ix.Time - th.Time >= 0.002) first = p;
                    }
                    if (first < 0) continue;
                    // 같은 키를 다시 누르는 자리(동시입력 재입력 ×n회)가 끼면 차례를 바꾸지 않는다 (바퀴가 섞인다)
                    var seen = new HashSet<int>();
                    bool again = false;
                    for (int k = first; k <= q && !again; k++)
                    {
                        Note n = notes[seq[k]];
                        if (!seen.Add(n.Slot) || n.Round > 0 || (n.Strike >= 0 && plan.Strikes[n.Strike].Rounds > 1)) again = true;
                    }
                    if (again) { if (final) plan.ThumbOrderLeft += LeftThumbs(plan, layout, seq, first, q); continue; }
                    // 자리 first..q: [손가락·손날(차례 그대로), 검지, 엄지들(엄지2부터)]
                    var keys = new List<int>();
                    var labels = new List<string>();
                    var thumbs = new List<int>();
                    var thumbLabels = new List<string>();
                    for (int k = first; k < q; k++)
                    {
                        Note n = notes[seq[k]];
                        if (isThumb(n.Slot)) { thumbs.Add(n.Slot); thumbLabels.Add(n.Label); }
                        else { keys.Add(n.Slot); labels.Add(n.Label); }
                    }
                    keys.Add(ix.Slot);
                    labels.Add(ix.Label);
                    var order = new List<int>();
                    for (int k = 0; k < thumbs.Count; k++) order.Add(k);
                    order.Sort((x, y) => { int c = ((int)layout.Roles[thumbs[y]]).CompareTo((int)layout.Roles[thumbs[x]]); return c != 0 ? c : x.CompareTo(y); });
                    foreach (int k in order) { keys.Add(thumbs[k]); labels.Add(thumbLabels[k]); }
                    // 옮긴 키가 같은 키의 앞뒤 누름에 RepressFloor(40ms, 3.0.26 채터 방지. 3.0.22는 20ms)보다 더 붙으면 그대로 둔다 (그 전엔 회복의 절반 —
                    //  사용자 "엄지는 항상 검지보다 나중이야 … 게임에서 못받을 위험은 아마 없을텐데", CROWN 촘촘한 동타·16키 폭타에 15곳 남았다.
                    //  인페르노 3.0.20 죽음은 같은 키 14.7ms라 그보다 붙는 곳만 막는다)
                    var block = new HashSet<int>();
                    for (int k = first; k <= q; k++) block.Add(seq[k]);
                    bool tooClose = false;
                    for (int k = 0; k < keys.Count && !tooClose; k++)
                    {
                        int at = seq[first + k], slot = keys[k];
                        if (notes[at].Slot == slot) continue;
                        double half = o.RepressFloor;
                        double tNew = notes[at].Time, tOld = double.NaN;
                        foreach (int j in block) if (notes[j].Slot == slot) tOld = notes[j].Time;
                        for (int j = 0; j < notes.Count && !tooClose; j++)
                        {
                            if (block.Contains(j) || notes[j].Slot != slot || Math.Abs(notes[j].Time - tNew) > 2 * half) continue;
                            double gNew = Math.Abs(tNew - notes[j].Time), gOld = Math.Abs(tOld - notes[j].Time);
                            if (gNew < half && gNew < gOld - 1e-9) tooClose = true;
                        }
                    }
                    if (tooClose) { if (final) plan.ThumbOrderLeft += LeftThumbs(plan, layout, seq, first, q); continue; }
                    var mv = new ThumbMove { T0 = notes[seq[first]].Time, T1 = ix.Time, Hand = layout.Hand[ix.Slot], Left = LeftThumbs(plan, layout, seq, first, q) };
                    for (int k = 0; k < keys.Count; k++)
                    {
                        Note n = notes[seq[first + k]];
                        mv.Idx.Add(seq[first + k]); mv.Old.Add(n.Slot); mv.OldLabel.Add(n.Label);
                        n.Slot = keys[k];
                        n.Label = labels[k];
                    }
                    moves.Add(mv);
                    plan.ThumbReorders++;
                }
            }
            return moves;
        }

        // 자리 first..q-1에서 검지보다 2ms 넘게 먼저 누른 엄지 수 (마지막 번 고치기에서 그대로 둔 것만 Plan.ThumbOrderLeft로 센다)
        static int LeftThumbs(Plan plan, Layout layout, List<int> seq, int first, int q)
        {
            int c = 0;
            for (int k = first; k < q; k++)
            {
                Role r = layout.Roles[plan.Notes[seq[k]].Slot];
                if ((r == Role.Thumb1 || r == Role.Thumb2) && plan.Notes[seq[q]].Time - plan.Notes[seq[k]].Time >= 0.002) c++;
            }
            return c;
        }

        // 검지 뒤에 누른 엄지는 그 검지보다 먼저 뗀다 (3.0.14 사용자 "검지보다 빨리 떼게"): 같은 손에서 이 엄지보다 먼저(또는 같이) 눌러
        //  아직 누르고 있는 가장 가까운(ThumbRefSec 안) 검지보다 ThumbLeadUp 먼저. 홀드·재입력은 그대로
        const double ThumbLeadUp = 0.003;
        const double ThumbMinLane = 0.010;   // 이보다 짧아지면 맞추지 않는다 (검지가 엄지 누르자마자 떼지는 경우)
        static void ThumbBeforeIndexUp(List<Note> notes, List<Use>[] uses, Use[] useOf, Layout layout)
        {
            for (int i = 0; i < notes.Count; i++)
            {
                Use u = useOf[i];
                if (u == null || u.Hold || !u.Single) continue;
                Role r = layout.Roles[u.Slot];
                if (r != Role.Thumb1 && r != Role.Thumb2) continue;
                int ix = layout.SlotOf[layout.Hand[u.Slot], (int)Role.Index];
                if (ix < 0) continue;
                Use best = null;
                foreach (Use w in uses[ix])
                    if (w.Down <= u.Down + 1e-6 && u.Down - w.Down <= ThumbRefSec && w.Up > u.Down && (best == null || w.Down > best.Down)) best = w;
                if (best == null || u.Up <= EffUp(best) - ThumbLeadUp) continue;
                // 묶음 안 엄지는 같은 묶음 검지만 본다 (다른 묶음 검지가 곧 떼지면 엄지가 점처럼 짧아진다)
                if (notes[i].Sync >= 0 && notes[best.Note].Sync != notes[i].Sync) continue;
                double up = EffUp(best) - ThumbLeadUp;
                if (up < u.Down + ThumbMinLane || up >= u.Up) continue;
                u.Up = up;
                u.FixedUp = true;
            }
        }

        // 실제로 떼는 시각: 같은 키를 곧 다시 누르면 간격의 1/4(최대 10ms) 먼저 뗀다 (BuildEvents와 같게, 3.0.26)
        static double EffUp(Use u) { return Math.Min(u.Up, u.NextDown - Math.Max(0.0003, Math.Min(0.010, (u.NextDown - u.Down) * 0.25))); }

        // 엄지2 → 엄지1로 누르고 엄지1부터 뗀다 (3.0.26): 같은 손에서 45ms 안에 이어 누른 엄지1이 엄지2보다 늦게까지 남지 않게
        static void ThumbPairUp(List<Note> notes, Use[] useOf, Layout layout)
        {
            var last = new Use[2];
            for (int i = 0; i < notes.Count; i++)
            {
                Use u = useOf[i];
                if (u == null || u.Hold || !u.Single) continue;
                Role r = layout.Roles[u.Slot];
                int h = layout.Hand[u.Slot];
                if (r == Role.Thumb2) { last[h] = u; continue; }
                if (r != Role.Thumb1 || last[h] == null) continue;
                Use w = last[h];
                if (u.Down <= w.Down || u.Down - w.Down > 0.045 || w.Up <= u.Down) continue;
                double up = EffUp(w) - 0.002;
                if (u.Up <= up || up < u.Down + 0.008) continue;
                u.Up = up;
                u.FixedUp = true;
            }
        }

        // 한 손 롤(같은 RollId)·한 타격(동타 아닌 음들)의 누르는 차례를 밖안(소 · 손날2 · 약 · 손날1 · 중 · 검 · 엄지2 · 엄지)으로 (3.0.21, 사용자
        //  "12키 질주나 16키 5키 동타질주같은거 ... 레인일부가 누르는 순서나 떼는 시각 아니면 아예 키자체가 반대로 된거 처럼 레인이 나와").
        //  같은 키들을 음 차례대로 다시 나눌 뿐이라 쓰는 키는 그대로. 동타가 낀 묶음(동타는 안 → 밖, 3.0.8)·재입력·홀드는 그대로,
        //  바꾸면 그 키가 묶음 밖 같은 키 누름과 회복의 절반 안으로 붙으면 그대로.
        //  예: 검지부터 고치기(FixFingerGaps)가 왼 소약중 쓸기의 소지를 검지로 옮겨 검 → 약 → 중 (He He He 81초), 폭타 덩어리 검 → 중
        static void SweepOrder(Plan plan, Layout layout, FingerOptions o)
        {
            List<Note> notes = plan.Notes;
            var groups = new List<List<int>>();
            var byRoll = new Dictionary<int, List<int>>();
            for (int i = 0; i < notes.Count; i++)
            {
                if (notes[i].RollId < 0 || notes[i].Slot < 0) continue;
                List<int> g;
                if (!byRoll.TryGetValue(notes[i].RollId, out g)) byRoll[notes[i].RollId] = g = new List<int>();
                g.Add(i);
            }
            groups.AddRange(byRoll.Values);
            foreach (Strike s in plan.Strikes)
            {
                var g = new List<int>();
                foreach (int i in s.Notes) if (notes[i].RollId < 0 && notes[i].Slot >= 0) g.Add(i);
                if (g.Count >= 2) groups.Add(g);
            }
            var changed = new List<List<int>>();
            var oldSlots = new List<List<int>>();
            foreach (List<int> g in groups)
            {
                if (g.Count < 2) continue;
                bool ok = true;
                int h = layout.Hand[notes[g[0]].Slot];
                var used = new HashSet<int>();
                foreach (int i in g)
                {
                    Note x = notes[i];
                    if (x.Chord >= 0 || x.Round > 0 || x.IsHold || layout.Hand[x.Slot] != h || !used.Add(x.Slot)) { ok = false; break; }
                }
                if (!ok) continue;
                g.Sort((a, b) => { int c = notes[a].Time.CompareTo(notes[b].Time); return c != 0 ? c : a.CompareTo(b); });
                var slots = new List<int>();
                foreach (int i in g) slots.Add(notes[i].Slot);
                var sorted = new List<int>(slots);
                sorted.Sort((a, b) => SweepRank(layout.Roles[a]).CompareTo(SweepRank(layout.Roles[b])));
                bool same = true;
                for (int k = 0; k < slots.Count; k++) if (slots[k] != sorted[k]) same = false;
                if (same) continue;
                // 타법이 검지로 정한 음은 검지 그대로 (3.0.1 사용자 규칙)
                for (int k = 0; k < g.Count && ok; k++)
                {
                    int pr = notes[g[k]].Proposed;
                    bool toldIndex = (pr >= 0 && layout.Roles[pr] == Role.Index) || notes[g[k]].Label.EndsWith("검지");
                    if (toldIndex && layout.Roles[sorted[k]] != Role.Index) ok = false;
                }
                if (!ok) continue;
                // 묶음 밖 같은 키 누름과 회복의 절반
                var member = new HashSet<int>(g);
                for (int k = 0; k < g.Count && ok; k++)
                {
                    int s = sorted[k];
                    double t = notes[g[k]].Time, need = 0.5 * o.RecoveryOf(layout.Roles[s], layout.Hand[s]);
                    for (int j = g[k] - 1; j >= 0 && t - notes[j].Time < need; j--)
                        if (!member.Contains(j) && notes[j].Slot == s) { ok = false; break; }
                    for (int j = g[k] + 1; j < notes.Count && notes[j].Time - t < need && ok; j++)
                        if (!member.Contains(j) && notes[j].Slot == s) ok = false;
                }
                if (!ok) continue;
                // 바꾼 뒤 검지부터 안 이어진 누름이 늘면 그대로 (3.0.12 사용자 규칙)
                int before = LocalGaps(plan, layout, o, g);
                for (int k = 0; k < g.Count; k++) notes[g[k]].Slot = sorted[k];
                if (LocalGaps(plan, layout, o, g) > before) { for (int k = 0; k < g.Count; k++) notes[g[k]].Slot = slots[k]; continue; }
                changed.Add(g);
                oldSlots.Add(slots);
            }
            // 정확한 검사(GapPresses)로 검지부터 안 이어진 누름이 생기면 그 근처에서 바꾼 묶음을 되돌린다 (고치기 앞에는 0개)
            for (int pass = 0; pass < 4 && changed.Count > 0; pass++)
            {
                List<int> gaps = GapPresses(plan, layout, o);
                if (gaps.Count == 0) break;
                bool any = false;
                for (int c = changed.Count - 1; c >= 0; c--)
                {
                    List<int> g = changed[c];
                    bool near = false;
                    foreach (int f in gaps)
                    {
                        int hf = layout.Hand[notes[f].Slot];
                        foreach (int i in g) if (layout.Hand[notes[i].Slot] == hf && Math.Abs(notes[i].Time - notes[f].Time) <= o.FingerSec + 0.01) { near = true; break; }
                        if (near) break;
                    }
                    if (!near) continue;
                    for (int k = 0; k < g.Count; k++) notes[g[k]].Slot = oldSlots[c][k];
                    changed.RemoveAt(c); oldSlots.RemoveAt(c);
                    any = true;
                }
                if (!any) break;
            }
            plan.SweepReorders += changed.Count;
        }

        // 묶음 음마다 같은 손이 앞뒤 한 손가락 간격 안에 그보다 안쪽 손가락을 다 눌렀는지 (안 이어진 누름 수, GapPresses를 묶음 근처만 간단히)
        static int LocalGaps(Plan plan, Layout layout, FingerOptions o, List<int> g)
        {
            List<Note> notes = plan.Notes;
            int miss = 0;
            foreach (int i in g)
            {
                Note x = notes[i];
                int r = (int)layout.Roles[x.Slot], h = layout.Hand[x.Slot];
                if (r < 1 || r >= 4) continue;
                var seen = new bool[4];
                for (int j = i; j >= 0 && x.Time - notes[j].Time <= o.FingerSec + 1e-9; j--)
                    if (notes[j].Slot >= 0 && layout.Hand[notes[j].Slot] == h && (int)layout.Roles[notes[j].Slot] < 4) seen[(int)layout.Roles[notes[j].Slot]] = true;
                for (int j = i + 1; j < notes.Count && notes[j].Time - x.Time <= o.FingerSec + 1e-9; j++)
                    if (notes[j].Slot >= 0 && layout.Hand[notes[j].Slot] == h && (int)layout.Roles[notes[j].Slot] < 4) seen[(int)layout.Roles[notes[j].Slot]] = true;
                for (int f = 0; f < r; f++) if (!seen[f]) { miss++; break; }
            }
            return miss;
        }

        // 밖안 쓸기 누르는 차례의 자리 (와이퍼 새 바퀴 판단): 소 · 손날2 · 약 · 손날1 · 중 · 검 · 엄지2 · 엄지
        //  (Fingering.Sweep8에서 엄지를 검지 뒤로, 3.0.14 ThumbAfterIndex. 3.0.26 엄지 둘은 엄지2 먼저: 사용자 "엄지랑 레인이 반대로", 지퍼도 그렇다)
        static readonly Role[] PressSweep = { Role.Pinky, Role.Palm2, Role.Ring, Role.Palm1, Role.Middle, Role.Index, Role.Thumb2, Role.Thumb1 };
        internal static int SweepRank(Role r)
        {
            int i = Array.IndexOf(PressSweep, r);
            return i < 0 ? 0 : i;
        }

        // 와이퍼에서 가장 안쪽(마지막에 누른) 키를 누르고 있는 최소 시간
        const double WiperInnerHold = 0.012;

        static void Close(List<int> group, Plan plan, Use[] useOf, Layout layout, FingerOptions o, List<double> holdEnds)
        {
            if (group.Count < 2) return;
            bool wiper = true;
            double lastDown = double.NegativeInfinity, firstDown = double.PositiveInfinity, next = double.PositiveInfinity, natural = double.NegativeInfinity;
            foreach (int i in group)
            {
                Use u = useOf[i];
                lastDown = Math.Max(lastDown, u.Down);
                firstDown = Math.Min(firstDown, u.Down);
                next = Math.Min(next, u.NextDown);
                natural = Math.Max(natural, u.Down + u.HoldLen);
                wiper &= plan.Notes[i].Wiper;
            }
            double span = lastDown - firstDown;
            // 와이퍼 (고수 밖안 영상 16키·8키): 마지막(안쪽) 키는 누르고 50~67ms 뒤에 떼고, 앞서 누른 바깥 키일수록
            // 누른 간격의 절반만큼씩 늦게 뗀다 (8키 누름 0·17·50·67ms → 뗌 133·133·133·167ms).
            // 같은 시각 묶음: 묶음에서 가장 늦게 자연스럽게 떼는 시각에 다 같이 뗀다
            double h = useOf[group[group.Count - 1]].HoldLen, r = wiper ? WiperRatio : 0;
            foreach (int i in group) if (useOf[i].Down >= lastDown - 1e-9) h = useOf[i].HoldLen;   // 마지막(안쪽) 키의 누름 시간
            double up = wiper ? lastDown + h + span * r : natural;   // 와이퍼면 가장 바깥(먼저 누른) 키를 떼는 시각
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
            if (!wiper)
            {
                int sid = plan.SyncedGroups++;
                foreach (int i in group)
                {
                    useOf[i].Up = up;
                    useOf[i].FixedUp = true;
                    plan.Notes[i].Sync = sid;
                }
                return;
            }
            // 시간이 모자라면 안쪽 키 누름 시간(h)부터 줄이고(WiperInnerHold까지), 그래도 모자라면 간격 비율(r)을 줄인다
            double room = up - lastDown;
            if (room < h + span * r - 1e-9)
            {
                h = Math.Max(Math.Min(WiperInnerHold, room / 2), room - span * r);
                if (h + span * r > room) r = span > 1e-9 ? Math.Max(0, (room - h) / span) : 0;
            }
            int id = plan.SyncedGroups++;
            plan.WiperGroups++;
            foreach (int i in group)
            {
                // 누른 순서의 거꾸로: 늦게 누른 안쪽 키부터 뗀다
                useOf[i].Up = lastDown + h + (lastDown - useOf[i].Down) * r;
                useOf[i].FixedUp = true;
                plan.Notes[i].Sync = id;
            }
        }

        // 와이퍼: 바깥 키를 안쪽 키보다 (누른 시간 차이 × 이 비율)만큼 늦게 뗀다 (고수 영상 약 0.5)
        const double WiperRatio = 0.5;

        // 엄지·손날은 손가락 없이 혼자 쓰지 않는다 (사용자 규칙 3.0): 같은 손의 같은 동작(타격·롤·짝) 안에 손가락 키가 있어야 한다.
        // 없으면 그 음을 같은 손에서 가장 오래 쉰 손가락으로 바꾼다 (같은 타격 안의 다른 키와 겹치지 않게).
        static void FixLoneThumbs(Plan plan, Layout layout, FingerOptions o)
        {
            List<Note> notes = plan.Notes;
            var fingerIn = new Dictionary<string, bool>();
            Func<Note, List<string>> keysOf = n =>
            {
                var ks = new List<string>();
                if (n.Strike >= 0) ks.Add("s" + n.Strike);
                if (n.RollId >= 0) ks.Add("r" + n.RollId + "h" + layout.Hand[n.Slot]);
                if (n.Group >= 0) ks.Add("g" + n.Group + "h" + layout.Hand[n.Slot]);
                return ks;
            };
            foreach (Note n in notes)
            {
                if (n.Slot < 0 || (int)layout.Roles[n.Slot] >= 4) continue;
                foreach (string k in keysOf(n)) fingerIn[k] = true;
            }
            var lastDown = new double[layout.Count];
            for (int s = 0; s < layout.Count; s++) lastDown[s] = double.NegativeInfinity;
            var order = new List<int>();
            for (int i = 0; i < notes.Count; i++) order.Add(i);
            order.Sort((a, b) => { int c = notes[a].Time.CompareTo(notes[b].Time); return c != 0 ? c : a.CompareTo(b); });
            foreach (int i in order)
            {
                Note n = notes[i];
                if (n.Slot < 0) continue;
                if ((int)layout.Roles[n.Slot] >= 4)
                {
                    bool ok = false;
                    foreach (string k in keysOf(n)) if (fingerIn.ContainsKey(k)) { ok = true; break; }
                    if (!ok)
                    {
                        int h = layout.Hand[n.Slot];
                        var taken = new HashSet<int>();
                        if (n.Strike >= 0) foreach (int j in plan.Strikes[n.Strike].Notes) if (j != i && notes[j].Slot >= 0) taken.Add(notes[j].Slot);
                        // 손가락 우선순위대로 (검지 → 중지 → 약지 → 소지): 다시 누를 수 있으면(회복의 절반) 그 손가락, 없으면 가장 오래 쉰 손가락
                        int best = -1;
                        foreach (int s in layout.Inner[h])
                            if (!taken.Contains(s) && n.Time - lastDown[s] >= 0.5 * o.RecoveryOf(layout.Roles[s], h)) { best = s; break; }
                        if (best < 0)
                            foreach (int s in layout.Inner[h])
                                if (!taken.Contains(s) && (best < 0 || lastDown[s] < lastDown[best])) best = s;
                        if (best >= 0)
                        {
                            n.Slot = best;
                            plan.LoneThumbFixes++;
                            foreach (string k in keysOf(n)) fingerIn[k] = true;
                        }
                    }
                }
                lastDown[n.Slot] = n.Time;
            }
        }

        // ---- 손가락은 검지부터 이어서 (3.0.12, 사용자 "어떠한 경우라도 검지를 안치고 중지를 친다거나 검지 치고 중지를 안치고 약지를 친다거나 하는 걸 없애줘") ----
        // 한 손 동작 = 한 손이 반대 손에게 넘기기 전까지 이어 친 타격들 (오 중 → 오 검, 오 약중 → 오 검엄, 오 소약중 → 오 검엄엄 …).
        //  그 손가락(검·중·약·소)은 검지부터 빈틈없이: 검 / 검중 / 검중약 / 검중약소. 엄지·손날은 따지지 않는다.
        //  같은 순간(2ms 안)에 양손이 치면 두 손 동작 모두 이어진다 (양손 동타). 동작마다 노트 번호 목록을 돌려준다
        public static List<List<int>> Motions(Plan plan, Layout layout)
        {
            List<Note> notes = plan.Notes;
            var strikes = new List<int>();
            for (int i = 0; i < plan.Strikes.Count; i++) if (plan.Strikes[i].Notes.Count > 0) strikes.Add(i);
            strikes.Sort((x, y) => { int c = plan.Strikes[x].Time.CompareTo(plan.Strikes[y].Time); return c != 0 ? c : x.CompareTo(y); });
            var res = new List<List<int>>();
            var cur = new List<int>[2];
            var lastT = new[] { double.NegativeInfinity, double.NegativeInfinity };
            foreach (int si in strikes)
            {
                Strike s = plan.Strikes[si];
                int h = s.Hand < 0 ? 0 : s.Hand, o = 1 - h;
                // 반대 손이 이 손보다 나중에(2ms 넘게) 친 적이 있으면 이 손의 앞 동작은 끝났다
                if (cur[h] != null && lastT[o] > lastT[h] + 0.002) { res.Add(cur[h]); cur[h] = null; }
                if (cur[h] == null) cur[h] = new List<int>();
                foreach (int i in s.Notes) if (notes[i].Slot >= 0) cur[h].Add(i);
                lastT[h] = Math.Max(lastT[h], s.Time);
            }
            for (int h = 0; h < 2; h++) if (cur[h] != null) res.Add(cur[h]);
            res.RemoveAll(m => m.Count == 0);
            return res;
        }

        // 누름마다: 그 손이 그 순간 앞뒤로 한 손가락 회복(FingerSec) 안에 친 손가락 · 같은 손 동작(Motions)의 손가락 · 홀드로 누르고 있는
        //  손가락을 함께 본다. 이 누름 손가락보다 안쪽 손가락이 하나라도 빠졌으면(중인데 검이 없음 / 약인데 중이 없음) 가장 안쪽 빠진 손가락으로
        //  옮긴다 (그 손가락은 그 시간 안에 안 썼으니 한 손가락 빠른 재입력이 새로 생기지 않는다). 엄지·손날은 그대로.
        //  예: 4구간 머리 중지만 치고 꼬리를 반대 손이 가져감 → 검지, 혼자인 중약 동타 → 검중, 검 → 약 → 검중
        static void FixFingerGaps(Plan plan, Layout layout, FingerOptions o)
        {
            List<Note> notes = plan.Notes;
            var ctx = new GapContext(plan, layout, o);
            for (int pass = 0; pass < 4; pass++)
            {
                bool changed = false;
                foreach (int i in ctx.Order)
                {
                    int g = ctx.Missing(i);
                    if (g < 0) continue;
                    int h = layout.Hand[notes[i].Slot], target = layout.SlotOf[h, g];
                    if (target < 0 || ctx.Blocked(i, target)) continue;
                    int oldRole = (int)layout.Roles[notes[i].Slot];
                    ctx.Move(i, target);
                    // 타법 이름의 손가락도 바꾼다 (같은 타격 음들)
                    string from = Patterns.RoleName((Role)oldRole), to = Patterns.RoleName((Role)g);
                    if (notes[i].Strike >= 0)
                        foreach (int j in plan.Strikes[notes[i].Strike].Notes)
                        {
                            int at = notes[j].Label.IndexOf(from, StringComparison.Ordinal);
                            if (at >= 0) notes[j].Label = notes[j].Label.Substring(0, at) + to + notes[j].Label.Substring(at + from.Length);
                        }
                    plan.FingerGapFixes++;
                    changed = true;
                }
                if (!changed) break;
            }
            foreach (int i in ctx.Order) if (ctx.Missing(i) >= 0) plan.FingerGapLeft++;
        }

        // 검지부터 안 이어진 누름들 (테스트·Sim 검사용, FixFingerGaps와 같은 기준)
        public static List<int> GapPresses(Plan plan, Layout layout, FingerOptions o)
        {
            var ctx = new GapContext(plan, layout, o);
            var res = new List<int>();
            foreach (int i in ctx.Order) if (ctx.Missing(i) >= 0) res.Add(i);
            return res;
        }

        sealed class GapContext
        {
            readonly Plan plan;
            readonly Layout layout;
            readonly List<Note> notes;
            readonly double win;
            public readonly List<int> Order = new List<int>();          // 손가락 누름, 누르는 시각 순
            readonly List<int>[] byHand = { new List<int>(), new List<int>() };
            readonly double[][] handTimes = new double[2][];
            readonly int[] motionOf;
            readonly int[][] motionCount;                                  // 동작마다 손가락별 누름 수
            readonly List<int> holds = new List<int>();

            public GapContext(Plan p, Layout l, FingerOptions o)
            {
                plan = p; layout = l; notes = p.Notes; win = o.FingerSec;
                for (int i = 0; i < notes.Count; i++)
                {
                    if (notes[i].Slot < 0) continue;
                    if (notes[i].IsHold) holds.Add(i);
                    if ((int)l.Roles[notes[i].Slot] < 4) Order.Add(i);
                }
                Order.Sort((x, y) => { int c = T(x).CompareTo(T(y)); return c != 0 ? c : x.CompareTo(y); });
                foreach (int i in Order) byHand[l.Hand[notes[i].Slot]].Add(i);
                for (int h = 0; h < 2; h++) { handTimes[h] = new double[byHand[h].Count]; for (int k = 0; k < byHand[h].Count; k++) handTimes[h][k] = T(byHand[h][k]); }
                List<List<int>> motions = Motions(p, l);
                motionOf = new int[notes.Count];
                for (int i = 0; i < motionOf.Length; i++) motionOf[i] = -1;
                motionCount = new int[motions.Count][];
                for (int m = 0; m < motions.Count; m++)
                {
                    motionCount[m] = new int[4];
                    foreach (int i in motions[m]) { motionOf[i] = m; int r = (int)l.Roles[notes[i].Slot]; if (r < 4) motionCount[m][r]++; }
                }
            }

            // 누르는 시각: 타격 시각 (Press는 BuildEvents가 정하므로 그 전에는 타격 시각을 쓴다)
            double T(int i) { Note n = notes[i]; return n.Strike >= 0 && n.Strike < plan.Strikes.Count ? plan.Strikes[n.Strike].Time : n.Time; }

            int Lower(double[] a, double x) { int lo = 0, hi = a.Length; while (lo < hi) { int mid = (lo + hi) / 2; if (a[mid] < x) lo = mid + 1; else hi = mid; } return lo; }

            // 이 누름 둘레의 같은 손 손가락 (회복 창 · 같은 동작 · 홀드)
            int Mask(int i)
            {
                Note n = notes[i];
                int h = layout.Hand[n.Slot], mask = 0;
                double t = T(i);
                List<int> hl = byHand[h];
                for (int k = Lower(handTimes[h], t - win - 1e-9); k < hl.Count && handTimes[h][k] <= t + win + 1e-9; k++)
                    mask |= 1 << (int)layout.Roles[notes[hl[k]].Slot];
                int m = motionOf[i];
                if (m >= 0) for (int r = 0; r < 4; r++) if (motionCount[m][r] > 0) mask |= 1 << r;
                foreach (int j in holds)
                {
                    Note x = notes[j];
                    int r = (int)layout.Roles[x.Slot];
                    if (j != i && r < 4 && layout.Hand[x.Slot] == h && T(j) < t - 1e-6 && t < x.Release - 1e-6) mask |= 1 << r;
                }
                return mask & 15;
            }

            // 이 누름 손가락보다 안쪽인데 빠진 가장 안쪽 손가락 (없으면 -1)
            public int Missing(int i)
            {
                int f = (int)layout.Roles[notes[i].Slot];
                if (f <= 0 || f >= 4) return -1;
                int mask = Mask(i);
                for (int g = 0; g < f; g++) if ((mask & (1 << g)) == 0) return g;
                return -1;
            }

            // 그 키로 옮길 수 없음: 같은 타격이 이미 그 키를 쓰거나, 그 순간 홀드로 누르고 있음
            public bool Blocked(int i, int target)
            {
                Note n = notes[i];
                if (n.Strike >= 0) foreach (int j in plan.Strikes[n.Strike].Notes) if (j != i && notes[j].Slot == target) return true;
                foreach (int j in holds)
                    if (j != i && notes[j].Slot == target && T(j) < T(i) + 1e-4 && T(i) < notes[j].Release + 0.002) return true;
                return false;
            }

            public void Move(int i, int target)
            {
                int m = motionOf[i], before = (int)layout.Roles[notes[i].Slot], after = (int)layout.Roles[target];
                if (m >= 0) { motionCount[m][before]--; motionCount[m][after]++; }
                notes[i].Slot = target;
            }
        }

        // 같은 순간에 누르는 키 차례: 검지 → 엄지 → 엄지2 → 중지 … (3.0.14 사용자 "엄지는 검지 이후에 쳐서 검지보다 빨리 떼게", 예전엔 엄지를 살짝 먼저)
        static int Lead(Role r)
        {
            switch (r)
            {
                case Role.Index: return 0;
                case Role.Thumb1: case Role.Thumb2: return 1;
                case Role.Middle: return 2;
                case Role.Ring: return 3;
                case Role.Pinky: return 4;
                default: return 5;
            }
        }
    }
}
