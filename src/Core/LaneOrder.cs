using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    // 레인 차례 바로잡기 (3.0.26, 사용자 "12키때 엄지랑 중약+소검 동타때 중약레인이랑 16키때 엄지랑 레인이 반대로 되어있어 비슷한경우 다른곳도 있는지 보고"):
    //  1. 한 손 덩어리(25ms 안으로, 또는 반대 손이 끼지 않고 45ms 안으로 이어 누르는 같은 손 음)의 차례가 섞였거나(검 → 중 → 약 → 소 → 검 → 엄), 같은 키를 RepressFloor 안에 다시
    //     누르면 그 덩어리의 키를 다시 골라 밖안으로 (Rechunk). 쿼모도 372~377: 왼 검지를 31ms 만에 다시 눌러 채터 방지(40ms)에 걸려 죽었다
    //  2. 한 손 쓸기에 낀 동타(중약 → 검엄의 중약)는 쓸기처럼 밖 → 안 (Finish). 따로 떨어진 동타는 사용자 규칙대로 안 → 밖 (3.0.8)
    //  3. 엄지 둘은 엄지2 → 엄지1 차례 (Finish). 떼기는 거꾸로 엄지1 → 엄지2 → 검지 (지퍼 CROWN·2024·GEARS 모두 엄지2 먼저 누르고 엄지1 먼저 뗌)
    internal static class LaneOrder
    {
        const double ChunkGap = 0.0255, RunGap = 0.045;
        const int RollBase = 1 << 28;

        // 바꾼 덩어리 하나 (되돌릴 때 쓰는 원래 키·이름·롤)
        sealed class Change { public int[] Idx, Slots, Rolls; public string[] Labels; }

        public static void Rechunk(Plan plan, Layout layout, FingerOptions o)
        {
            List<Note> notes = plan.Notes;
            HashSet<int> gap0 = new HashSet<int>(Planner.GapPresses(plan, layout, o)), lone0 = Planner.LoneThumbSet(plan, layout);
            var done = new List<Change>();
            for (int h = 0; h < 2; h++)
            {
                var H = new List<int>();
                for (int i = 0; i < notes.Count; i++) if (notes[i].Slot >= 0 && layout.Hand[notes[i].Slot] == h) H.Add(i);
                H.Sort((a, b) => { int c = notes[a].Time.CompareTo(notes[b].Time); return c != 0 ? c : a.CompareTo(b); });
                var all = new List<int>(layout.ByPriority[h]);
                for (int a = 0; a < H.Count;)
                {
                    int b = a;
                    while (b + 1 < H.Count && b - a + 1 < all.Count && Joined(notes, layout, o, H, a, b)) b++;
                    Try(plan, layout, o, H, a, b, h, all, done);
                    a = b + 1;
                }
            }
            // 바꾼 뒤 검지부터 안 이어진 누름·혼자 남은 엄지가 새로 생기면 그 근처에서 바꾼 덩어리를 되돌린다
            for (int pass = 0; pass < 5 && done.Count > 0; pass++)
            {
                var bad = new List<int>();
                foreach (int i in Planner.GapPresses(plan, layout, o)) if (!gap0.Contains(i)) bad.Add(i);
                foreach (int i in Planner.LoneThumbSet(plan, layout)) if (!lone0.Contains(i)) bad.Add(i);
                if (bad.Count == 0) break;
                bool any = false;
                for (int c = done.Count - 1; c >= 0; c--)
                {
                    int[] g = done[c].Idx;
                    int hand = layout.Hand[notes[g[0]].Slot];
                    bool near = false;
                    foreach (int x in bad)
                        if (layout.Hand[notes[x].Slot] == hand && notes[x].Time >= notes[g[0]].Time - o.FingerSec - 0.01 && notes[x].Time <= notes[g[g.Length - 1]].Time + o.FingerSec + 0.01) { near = true; break; }
                    if (!near) continue;
                    for (int k = 0; k < g.Length; k++) { notes[g[k]].Slot = done[c].Slots[k]; notes[g[k]].Label = done[c].Labels[k]; notes[g[k]].RollId = done[c].Rolls[k]; }
                    done.RemoveAt(c);
                    any = true;
                }
                if (!any) break;
            }
            plan.LaneFixes += done.Count;
        }

        // H[b + 1]이 덩어리 a..b에 이어지는지. 이미 쓴 키가 쉬고 돌아오며 바깥 손가락으로 되돌아가면 새 바퀴
        static bool Joined(List<Note> notes, Layout layout, FingerOptions o, List<int> H, int a, int b)
        {
            Note x = notes[H[b]], y = notes[H[b + 1]];
            double gap = y.Time - x.Time;
            if (gap > RunGap) return false;
            if (gap > ChunkGap)
                for (int i = Math.Min(H[b], H[b + 1]) + 1; i < Math.Max(H[b], H[b + 1]); i++)
                    if (notes[i].Slot >= 0 && layout.Hand[notes[i].Slot] != layout.Hand[x.Slot] && notes[i].Time > x.Time + 0.001 && notes[i].Time < y.Time - 0.001) return false;
            int drop = Planner.SweepRank(layout.Roles[x.Slot]) - Planner.SweepRank(layout.Roles[y.Slot]);
            if (gap > ChunkGap && drop >= 3) return false;   // 중 → 검 다음 소 → 약 → 중 → 검: 새 쓸기
            if (drop >= 0)
                for (int k = a; k <= b; k++) if (notes[H[k]].Slot == y.Slot && y.Time - notes[H[k]].Time >= o.RepressFloor - 1e-9) return false;
            return true;
        }

        static void Try(Plan plan, Layout layout, FingerOptions o, List<int> H, int a, int b, int h, List<int> all, List<Change> done)
        {
            List<Note> notes = plan.Notes;
            int n = b - a + 1;
            for (int k = a; k <= b; k++)
            {
                Note x = notes[H[k]];
                if (x.IsHold || x.Round > 0 || (x.Strike >= 0 && plan.Strikes[x.Strike].Rounds > 1)) return;
            }
            double t0 = notes[H[a]].Time, t1 = notes[H[b]].Time;
            // 덩어리 밖 같은 손 누름 (앞뒤 0.2초), 홀드는 누르고 있는 동안
            var outs = new List<int>();
            for (int k = a - 1; k >= 0 && t0 - notes[H[k]].Time < 0.2; k--) outs.Add(H[k]);
            for (int k = b + 1; k < H.Count && notes[H[k]].Time - t1 < 0.2; k++) outs.Add(H[k]);
            for (int k = a - 1; k >= 0 && t0 - notes[H[k]].Time < 8; k--) if (notes[H[k]].IsHold && t0 - notes[H[k]].Time >= 0.2 && notes[H[k]].Release > t0 - 0.002) outs.Add(H[k]);

            var cur = new int[n];
            for (int k = 0; k < n; k++) cur[k] = notes[H[a + k]].Slot;
            bool chatter = false;
            for (int k = 0; k < n && !chatter; k++)
            {
                double t = notes[H[a + k]].Time;
                foreach (int j in outs) if (notes[j].Slot == cur[k] && Math.Abs(notes[j].Time - t) < o.RepressFloor - 1e-9) chatter = true;
                for (int q = 0; q < k; q++) if (cur[q] == cur[k] && t - notes[H[a + q]].Time < o.RepressFloor - 1e-9) chatter = true;
            }
            int down = 0, up = 0;   // 안 → 밖으로 / 밖 → 안으로 간 곳 (같이 누르는 5ms 안은 보지 않는다)
            for (int k = 1; k < n; k++)
            {
                if (notes[H[a + k]].Time - notes[H[a + k - 1]].Time <= o.SimulGapSec + 1e-9) continue;
                int d = Planner.SweepRank(layout.Roles[cur[k]]) - Planner.SweepRank(layout.Roles[cur[k - 1]]);
                if (d < 0) down++; else if (d > 0) up++;
            }
            bool chord = n > 1;   // 덩어리가 통째로 따로 떨어진 동타 하나 (안 → 밖이 맞다)
            for (int k = 0; k < n && chord; k++) { Note x = notes[H[a + k]]; if (x.Chord < 0 || x.Barrage || x.Chord != notes[H[a]].Chord) chord = false; }
            if (chord && up == 0) down = 0;
            // 검지 없이 엄지를 쓰는 덩어리 (소 → 약 → 중 → 엄지): 검지를 칠 수 있으면 검지로
            bool index = false, thumb = false;
            foreach (int s in cur) { if (layout.Roles[s] == Role.Index) index = true; if (layout.Roles[s] == Role.Thumb1 || layout.Roles[s] == Role.Thumb2) thumb = true; }
            if (!chatter && (n < 2 || (down == 0 && (index || !thumb)))) return;

            double best = Cost(plan, layout, o, H, a, n, h, cur, cur, outs, chord) - 5;
            int[] pick = null;
            int total = 1 << all.Count;
            for (int m = 1; m < total; m++)
            {
                int c = 0;
                for (int x = m; x != 0; x &= x - 1) c++;
                if (c != n) continue;
                var keys = new List<int>();
                for (int s = 0; s < all.Count; s++) if ((m & (1 << s)) != 0) keys.Add(all[s]);
                if (chord) keys.Sort((x, y) => Layout.SpatialRank(layout.Roles[x]).CompareTo(Layout.SpatialRank(layout.Roles[y])));
                else keys.Sort((x, y) => Planner.SweepRank(layout.Roles[x]).CompareTo(Planner.SweepRank(layout.Roles[y])));
                int[] ks = keys.ToArray();
                double v = Cost(plan, layout, o, H, a, n, h, ks, cur, outs, chord);
                if (v < best - 1e-9) { best = v; pick = ks; }
            }
            if (pick == null) return;
            var idx = new int[n];
            var lb = new string[n];
            for (int k = 0; k < n; k++)
            {
                Note x = notes[H[a + k]];
                idx[k] = H[a + k];
                lb[k] = x.Label;
                Relabel(x, layout.Roles[x.Slot], layout.Roles[pick[k]]);
                x.Slot = pick[k];
            }
            // 64비트 짝(중 엄지2 / 엄지 검지)을 밖안으로 다시 나누면 엄지 둘만 든 짝이 생긴다: 한 손이 이어 친 한 롤로 묶는다 (엄지는 손가락과 한 동작, 3.0)
            bool free = true;
            foreach (int i in idx) if (notes[i].RollId >= 0 && notes[i].Group < 0) free = false;
            var rolls = new int[n];
            for (int k = 0; k < n; k++) rolls[k] = notes[idx[k]].RollId;
            if (free && thumb) foreach (int i in idx) notes[i].RollId = RollBase + idx[0];
            done.Add(new Change { Idx = idx, Slots = cur, Labels = lb, Rolls = rolls });
        }

        // 타법 이름 끝의 손가락 이름을 바꾼 키로 ("폭타 12키 · 왼손 검지")
        static void Relabel(Note x, Role from, Role to)
        {
            if (from == to || x.Label == null) return;
            int at = x.Label.LastIndexOf(' ');
            string last = at >= 0 ? x.Label.Substring(at + 1) : "";
            if (last == Patterns.RoleName(from)) x.Label = x.Label.Substring(0, at + 1) + Patterns.RoleName(to);
        }

        static double Cost(Plan plan, Layout layout, FingerOptions o, List<int> H, int a, int n, int h, int[] ks, int[] cur, List<int> outs, bool chord)
        {
            List<Note> notes = plan.Notes;
            double cost = 0;
            int used = 0, thumbs = 0, palms = 0, fingers = 0;
            List<int> usual = layout.HandSet(h, n);
            for (int k = 0; k < n; k++)
            {
                Role r = layout.Roles[ks[k]];
                Note x = notes[H[a + k]];
                double t = x.Time, g = double.PositiveInfinity;
                foreach (int j in outs)
                {
                    if (notes[j].Slot != ks[k]) continue;
                    if (notes[j].IsHold && notes[j].Time <= t && t < notes[j].Release + 0.002) cost += 5000;
                    g = Math.Min(g, Math.Abs(notes[j].Time - t));
                }
                for (int q = 0; q < k; q++) if (ks[q] == ks[k]) g = Math.Min(g, t - notes[H[a + q]].Time);
                double half = 0.5 * o.RecoveryOf(r, h);
                if (g < o.RepressFloor - 1e-9) cost += 1000 + 10000 * (o.RepressFloor - g);
                else if (g < half - 1e-9) cost += 10 + 30 * (half - g) / half;
                int ri = (int)r;
                if (ri < 4) { used |= 1 << ri; fingers++; }
                else if (r == Role.Thumb1 || r == Role.Thumb2) thumbs++;
                else palms++;
                if (!usual.Contains(ks[k])) cost += 6;
                if (Array.IndexOf(cur, ks[k]) < 0) cost += 6;   // 원래 쓰던 키들을 되도록 그대로, 차례만
                if (ks[k] != cur[k]) cost += 0.5;
                // 타법이 검지로 정한 음은 검지 그대로 (사용자 규칙 3.0.1)
                if (!x.Barrage && r != Role.Index && x.Proposed >= 0 && layout.Roles[x.Proposed] == Role.Index) cost += 15;
                if (k > 0 && chord && Layout.SpatialRank(r) < Layout.SpatialRank(layout.Roles[ks[k - 1]])) cost += 40;   // 따로 떨어진 동타는 안 → 밖
                if (k > 0 && !chord)
                {
                    bool apart = t - notes[H[a + k - 1]].Time > o.SimulGapSec + 1e-9;
                    if (Planner.SweepRank(r) < Planner.SweepRank(layout.Roles[ks[k - 1]])) cost += apart ? 40 : 3;
                }
            }
            // 손가락은 검지부터 빈틈없이 (3.0.12): 덩어리 밖 한 손가락 회복 안에 친 손가락도 본다
            int seen = used;
            foreach (int j in outs)
            {
                int r = (int)layout.Roles[notes[j].Slot];
                if (r < 4 && notes[H[a]].Time - notes[j].Time <= o.FingerSec && notes[j].Time - notes[H[a + n - 1]].Time <= o.FingerSec) seen |= 1 << r;
            }
            for (int r = 1; r < 4; r++)
                if ((used & (1 << r)) != 0)
                    for (int q = 0; q < r; q++)
                    {
                        if ((seen & (1 << q)) == 0) cost += 80;
                        else if ((used & (1 << q)) == 0) cost += 2;
                    }
            cost += 14 * Math.Max(0, Math.Min(thumbs + palms, 4 - fingers));   // 손가락이 남는데 엄지·손날을 쓰지 않게
            if (thumbs > 0 && (used & 1) == 0) cost += 20;
            if (palms == 1) cost += 300;                      // 손날은 둘 다 (3.0.15)
            if (thumbs + palms > 0 && fingers == 0) cost += 500; // 엄지·손날은 혼자 쓰지 않는다 (3.0)
            return cost;
        }

        public static void Finish(Plan plan, Layout layout, FingerOptions o)
        {
            List<Note> notes = plan.Notes;
            foreach (List<int> mo in Planner.Motions(plan, layout))
            {
                if (mo.Count < 2) continue;
                var seq = new List<int>(mo);
                seq.Sort((x, y) => { int c = notes[x].Time.CompareTo(notes[y].Time); return c != 0 ? c : x.CompareTo(y); });
                // 동타 묶음(같은 타격 · 같은 동타)으로 나눈다
                var parts = new List<int[]>();
                for (int i = 0; i < seq.Count;)
                {
                    int j = i;
                    while (j + 1 < seq.Count && notes[seq[j + 1]].Chord >= 0 && notes[seq[j + 1]].Chord == notes[seq[i]].Chord && notes[seq[j + 1]].Strike == notes[seq[i]].Strike) j++;
                    parts.Add(new[] { i, j });
                    i = j + 1;
                }
                for (int p = 0; p < parts.Count; p++)
                {
                    int i = parts[p][0], j = parts[p][1];
                    if (j == i) continue;
                    bool ok = true;
                    for (int k = i; k <= j && ok; k++) { Note x = notes[seq[k]]; if (x.Tier < 4 || x.IsHold || x.Barrage || x.Round > 0 || plan.Strikes[x.Strike].Rounds > 1) ok = false; }
                    if (!ok) continue;
                    int lo, hi, lo2, hi2;
                    if (!Span(notes, layout, seq, i, j, out lo, out hi)) continue;
                    bool sweep = false;
                    if (p + 1 < parts.Count && notes[seq[parts[p + 1][0]]].Time - notes[seq[i]].Time <= o.FingerSec
                        && Span(notes, layout, seq, parts[p + 1][0], parts[p + 1][1], out lo2, out hi2) && hi2 < lo) sweep = true;   // 다음이 모두 더 안쪽
                    if (p > 0 && notes[seq[i]].Time - notes[seq[parts[p - 1][0]]].Time <= o.FingerSec
                        && Span(notes, layout, seq, parts[p - 1][0], parts[p - 1][1], out lo2, out hi2) && lo2 > hi) sweep = true;   // 앞이 모두 더 바깥
                    if (!sweep) continue;
                    var keys = new List<int>();
                    for (int k = i; k <= j; k++) keys.Add(notes[seq[k]].Slot);
                    var sorted = new List<int>(keys);
                    sorted.Sort((x, y) => Planner.SweepRank(layout.Roles[x]).CompareTo(Planner.SweepRank(layout.Roles[y])));
                    bool same = true;
                    for (int k = 0; k < keys.Count; k++) if (keys[k] != sorted[k]) same = false;
                    if (same || !Free(notes, o, seq, i, sorted)) continue;
                    for (int k = 0; k < keys.Count; k++) notes[seq[i + k]].Slot = sorted[k];
                    plan.LaneFixes++;
                }
                // 엄지 둘: 엄지2 → 엄지1 (안 → 밖 동타에서 엄지 뒤에 손가락이 또 오면 그대로)
                for (int i = 0; i + 1 < seq.Count; i++)
                {
                    Note x = notes[seq[i]], y = notes[seq[i + 1]];
                    if (layout.Roles[x.Slot] != Role.Thumb1 || layout.Roles[y.Slot] != Role.Thumb2) continue;
                    if (x.IsHold || y.IsHold || x.Round > 0 || y.Round > 0 || y.Time - x.Time > 0.045) continue;
                    if (i + 2 < seq.Count && notes[seq[i + 2]].Strike == y.Strike && (int)layout.Roles[notes[seq[i + 2]].Slot] < 4 && y.Chord >= 0 && notes[seq[i + 2]].Chord == y.Chord) continue;
                    if (!Free(notes, o, seq, i, new List<int> { y.Slot, x.Slot })) continue;
                    int s = x.Slot; x.Slot = y.Slot; y.Slot = s;
                    if (x.Label != null && y.Label != null && x.Label.EndsWith("엄지") && y.Label.EndsWith("엄지2")) { string l = x.Label; x.Label = y.Label; y.Label = l; }
                    plan.LaneFixes++;
                }
            }
        }

        // 자리 i..j 손가락(검 0 ~ 소 3)의 가장 안쪽·바깥쪽
        static bool Span(List<Note> notes, Layout layout, List<int> seq, int i, int j, out int lo, out int hi)
        {
            lo = int.MaxValue; hi = int.MinValue;
            for (int k = i; k <= j; k++) { int r = (int)layout.Roles[notes[seq[k]].Slot]; if (r < 4) { lo = Math.Min(lo, r); hi = Math.Max(hi, r); } }
            return hi >= 0;
        }

        // 자리 i부터 keys로 바꿔도 묶음 밖 같은 키 누름과 RepressFloor 안으로 새로 붙지 않는지
        static bool Free(List<Note> notes, FingerOptions o, List<int> seq, int i, List<int> keys)
        {
            var block = new HashSet<int>();
            for (int k = 0; k < keys.Count; k++) block.Add(seq[i + k]);
            for (int k = 0; k < keys.Count; k++)
            {
                int at = seq[i + k];
                double t = notes[at].Time, old = t;
                foreach (int b in block) if (notes[b].Slot == keys[k]) old = notes[b].Time;
                for (int dir = -1; dir <= 1; dir += 2)
                    for (int j = at + dir; j >= 0 && j < notes.Count && Math.Abs(notes[j].Time - t) < o.RepressFloor; j += dir)
                        if (!block.Contains(j) && notes[j].Slot == keys[k] && Math.Abs(notes[j].Time - t) < Math.Abs(notes[j].Time - old) - 1e-9) return false;
            }
            return true;
        }
    }
}
