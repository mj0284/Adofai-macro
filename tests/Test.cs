using System;
using System.Collections.Generic;
using System.Linq;
using TabeopMacro.Core;

static class Test
{
    static int fails = 0;
    static Layout L;
    static void Check(bool c, string m) { if (!c) { fails++; if (fails < 40) Console.WriteLine("  FAIL: " + m); } }

    const string L16 = "Tab 1 2 E", R16 = "P = Backspace \\", LT = "Space C", RT = ", .", LP = "A Z", RP = "Enter Delete";

    static Layout Make(int maxKeys)
    {
        string err;
        var l = Layout.Parse(L16, R16, LT, RT, LP, RP, maxKeys, out err);
        if (l == null) throw new Exception(err);
        return l;
    }

    static TileData[] Stream(double bpm, int n)
    {
        var t = new TileData[n];
        for (int i = 0; i < n; i++) t[i] = new TileData { EntryTime = (i - 1) * 60.0 / bpm, HoldLength = -1, TapsNeeded = 1 };
        return t;
    }

    static string Seq(Plan p, int from, int count)
    {
        var parts = new List<string>();
        foreach (var s in p.Strikes.Skip(from).Take(count))
            parts.Add(s.Notes.Count == 1 ? L.Label[p.Notes[s.Notes[0]].Slot] : "[" + string.Join(" ", s.Notes.Select(i => L.Label[p.Notes[i].Slot])) + "]");
        return string.Join(" ", parts);
    }

    // 불변식: 키 상태, 입력 수, 손 속도 제한, 판정 오차
    static void Validate(Plan p, int expectedNotes, FingerOptions o, string name)
    {
        Check(p.Notes.Count == expectedNotes, name + " notes " + p.Notes.Count + " != " + expectedNotes);
        var down = new bool[L.Count];
        int downs = 0; double last = double.NegativeInfinity;
        foreach (var e in p.Events)
        {
            Check(e.Time >= last - 1e-12, name + " unsorted"); last = e.Time;
            if (e.Down) { Check(!down[e.Slot], name + " down while down " + L.Label[e.Slot] + " t=" + e.Time.ToString("F5")); down[e.Slot] = true; downs++; }
            else { Check(down[e.Slot], name + " up while up"); down[e.Slot] = false; }
        }
        Check(downs == expectedNotes, name + " downs " + downs);
        Check(down.All(d => !d), name + " stuck key");
        foreach (var n in p.Notes) Check(n.Slot >= 0, name + " unassigned");

        double E = o.EffectiveErrorSec;
        foreach (var s in p.Strikes)
        {
            // 비트 패턴 짝은 짝 간격의 절반까지 (24비트 15°, 32비트 11.25°)
            double allow = s.Group >= 0 ? Math.Max(E, (s.Last - s.First) / 2) : E;
            foreach (int i in s.Notes)
            {
                var n = p.Notes[i];
                Check(Math.Abs(n.Press - n.Time) <= allow + 0.00105, name + " error " + ((n.Press - n.Time) * 1000).ToString("F2") + "ms");
            }
        }
        for (int h = 0; h < 2; h++)
        {
            var times = p.Strikes.Where(s => s.Hand == h && !s.CapBroken).Select(s => s.Time).OrderBy(x => x).ToList();
            for (int i = 1; i < times.Count; i++) Check(times[i] - times[i - 1] >= o.HandSecOf(h) - 1e-9, name + " hand " + h + " cap " + ((times[i] - times[i - 1]) * 1000).ToString("F2") + "ms");
        }
        // 키 하나는 같은 손 키여야 한다
        foreach (var s in p.Strikes) foreach (int i in s.Notes) if (p.Repairs == 0) Check(L.Hand[p.Notes[i].Slot] == s.Hand, name + " wrong hand");
    }

    static string Keys(Plan p)
    {
        bool thumb = p.Notes.Any(n => L.Roles[n.Slot] == Role.Thumb1 || L.Roles[n.Slot] == Role.Thumb2);
        bool palm = p.Notes.Any(n => L.Roles[n.Slot] == Role.Palm1 || L.Roles[n.Slot] == Role.Palm2);
        int used = p.Notes.Select(n => n.Slot).Distinct().Count();
        return used + "키" + (thumb ? "+엄지" : "") + (palm ? "+손날" : "");
    }

    // 곡 BPM songBpm에서 N비트 연타 (한 마디 = 4박에 N음)
    static TileData[] Beats(double songBpm, int N, int count)
    {
        double gap = 240.0 / (songBpm * N);
        var t = new TileData[count + 1];
        for (int i = 0; i <= count; i++) t[i] = new TileData { EntryTime = (i - 1) * gap, HoldLength = -1, TapsNeeded = 1, Bpm = songBpm };
        return t;
    }

    static string Motions(Plan p, int from, int count)
    {
        var parts = new List<string>();
        foreach (var s in p.Strikes.Skip(from).Take(count))
            parts.Add((s.Hand == 0 ? "왼" : "오") + "[" + string.Join(" ", s.Notes.Select(i => L.Label[p.Notes[i].Slot])) + "]");
        return string.Join(" ", parts);
    }

    // 4·6·8키 구간 레인 정렬 검사
    //  - 같은 묶음(Note.Sync)은 모두 같은 시각에 뗀다 · 같은 손 · 서로 다른 키 · 정렬 대상(4·6·8키 탭)만
    //  - 떼는 시각 ≥ 묶음의 마지막 누름 + 1ms, 사이에 홀드를 떼는 순간이 끼지 않음
    //  - 한 타격(동시에 누른 키들)은 같은 묶음이거나 모두 묶음 밖
    //  - perHand > 0 이면 (규칙적인 곡) 마지막 묶음을 빼고 손마다 묶음 크기가 정확히 그 값
    static void CheckSync(Plan p, string name, bool print, double minCover, int perLeft = 0, int perRight = 0)
    {
        var down = new Dictionary<int, double>(); var up = new Dictionary<int, double>();
        foreach (var e in p.Events) { if (e.Down) down[e.Note] = e.Time; else up[e.Note] = e.Time; }
        var holdEnds = Enumerable.Range(0, p.Notes.Count).Where(i => p.Notes[i].IsHold).Select(i => up[i]).ToList();
        Func<int, bool> cand = i => !p.Notes[i].IsHold && (p.Notes[i].Tier == 4 || p.Notes[i].Tier == 6 || p.Notes[i].Tier == 8)
            && p.Strikes[p.Notes[i].Strike].Rounds == 1;
        var groups = Enumerable.Range(0, p.Notes.Count).Where(i => p.Notes[i].Sync >= 0).GroupBy(i => p.Notes[i].Sync)
            .Select(g => g.OrderBy(i => down[i]).ThenBy(i => i).ToList()).OrderBy(g => down[g[0]]).ToList();
        int bad = 0;
        foreach (var g in groups)
        {
            double u0 = up[g[0]], last = g.Max(i => down[i]);
            bool ok = g.Count >= 2 && g.All(i => up[i] == u0 && cand(i));
            ok &= g.Select(i => L.Hand[p.Notes[i].Slot]).Distinct().Count() == 1;
            ok &= g.Select(i => p.Notes[i].Slot).Distinct().Count() == g.Count;
            ok &= u0 >= last + 0.001 - 1e-9;
            ok &= !holdEnds.Any(t => t > last && t < u0 + 1e-9);
            if (!ok) { bad++; if (bad <= 3) Console.WriteLine("    잘못된 묶음: " + string.Join("  ", g.Select(i => L.Label[p.Notes[i].Slot] + " " + (down[i] * 1000).ToString("F1") + "→" + (up[i] * 1000).ToString("F1")))); }
        }
        // 레인이 끊겨 보이는지: 묶음 키를 다시 누르기까지 남은 시간의 40% 이상 비어 있음
        var nextDown = new Dictionary<int, double>();
        foreach (var bySlot in Enumerable.Range(0, p.Notes.Count).GroupBy(i => p.Notes[i].Slot))
        {
            var l = bySlot.OrderBy(i => down[i]).ToList();
            for (int k = 0; k < l.Count; k++) nextDown[l[k]] = k + 1 < l.Count ? down[l[k + 1]] : double.PositiveInfinity;
        }
        int merged = 0;
        foreach (var g in groups)
        {
            double last = g.Max(i => down[i]), nx = g.Min(i => nextDown[i]);
            if (!double.IsPositiveInfinity(nx) && nx - up[g[0]] < (nx - last) * 0.4 - 1e-6) merged++;
        }
        Check(merged == 0, name + ": 다음 누름과 붙어 버린 묶음 " + merged);
        int split = p.Strikes.Count(st => st.Notes.Select(i => p.Notes[i].Sync).Distinct().Count() > 1);
        Check(bad == 0, name + ": 잘못된 묶음 " + bad);
        Check(split == 0, name + ": 동시에 누른 키가 다른 묶음으로 갈라짐 " + split);
        if (perLeft > 0 || perRight > 0)
            for (int h = 0; h < 2; h++)
            {
                var sizes = groups.Where(g => L.Hand[p.Notes[g[0]].Slot] == h).Select(g => g.Count).ToList();
                int want = h == 0 ? perLeft : perRight;
                if (sizes.Count > 1) Check(sizes.Take(sizes.Count - 1).All(c => c == want), name + ": " + (h == 0 ? "왼손" : "오른손") + " 묶음 크기 " + string.Join(",", sizes.Distinct()) + " (기대 " + want + ")");
            }
        int total = Enumerable.Range(0, p.Notes.Count).Count(cand), covered = groups.Sum(g => g.Count);
        double cover = total == 0 ? 1 : covered / (double)total;
        Check(cover >= minCover, name + ": 정렬된 비율 " + cover.ToString("P0"));
        Console.WriteLine("  " + name + ": 손 묶음 " + groups.Count + "개 · 정렬 대상 " + total + "타 중 " + covered + "타 정렬 (" + cover.ToString("P0") + ")");
        if (print)
            foreach (var g in groups.Take(4))
                Console.WriteLine("    " + (L.Hand[p.Notes[g[0]].Slot] == 0 ? "왼손 " : "오른손") + " " + string.Join("  ", g.Select(i => L.Label[p.Notes[i].Slot] + " " + (down[i] * 1000).ToString("F0") + "→" + (up[i] * 1000).ToString("F0"))));
    }

    static string Natural(Plan p, int count)
    {
        var down = new Dictionary<int, double>(); var up = new Dictionary<int, double>();
        foreach (var e in p.Events) { if (e.Down) down[e.Note] = e.Time; else up[e.Note] = e.Time; }
        return string.Join("  ", Enumerable.Range(0, Math.Min(count, p.Notes.Count)).Select(i => L.Label[p.Notes[i].Slot] + " " + (down[i] * 1000).ToString("F0") + "→" + (up[i] * 1000).ToString("F0")));
    }

    static void BeatTests(FingerOptions o)
    {
        Console.WriteLine("\n[레인 정렬: 4·6·8키 구간은 손마다 누르는 시각은 달라도 떼는 시각은 같게 (누름ms→뗌ms)]");
        {
            var p = Planner.Build(Stream(900, 41), 1.0, false, L, o); Validate(p, 40, o, "sync900"); CheckSync(p, "4키 900 BPM (롤)", true, 0.95, 2, 2);
            var off = new FingerOptions { SyncRelease = false };
            var q = Planner.Build(Stream(900, 41), 1.0, false, L, off); Validate(q, 40, off, "nosync");
            Check(q.SyncedGroups == 0 && q.Notes.All(n => n.Sync < 0), "정렬 끔인데 묶음이 생김");
            Console.WriteLine("    (정렬 끔: " + Natural(q, 4) + ")");
            p = Planner.Build(Stream(1500, 61), 1.0, false, L, o); Validate(p, 60, o, "sync1500"); CheckSync(p, "4키 1500 BPM (손 교대)", true, 0.95, 2, 2);
            p = Planner.Build(Stream(2240, 81), 1.0, false, L, o); Validate(p, 80, o, "sync2240"); CheckSync(p, "6키 2240 BPM", true, 0.95, 3, 3);
            p = Planner.Build(Beats(200, 24, 48), 1.0, false, L, o); Validate(p, 48, o, "sync24"); CheckSync(p, "24비트 6키 (곡 200)", true, 0.95, 2, 4);
            p = Planner.Build(Beats(200, 32, 64), 1.0, false, L, o); Validate(p, 64, o, "sync32"); CheckSync(p, "32비트 8키 (곡 200)", true, 0.95, 4, 4);
            var po = new FingerOptions { PairExact = true };
            p = Planner.Build(Beats(200, 32, 64), 1.0, false, L, po); Validate(p, 64, po, "sync32exact"); CheckSync(p, "32비트 8키 짝 정확", false, 0.95, 4, 4);
            p = Planner.Build(Beats(400, 24, 96), 1.0, false, L, o); Validate(p, 96, o, "sync24fast"); CheckSync(p, "24비트 곡 400 (12키라 대상 아님)", false, 0);
            var r = new Random(3); var tl = new List<TileData>(); double tt = -0.1;
            for (int i = 0; i < 3000; i++) { tt += new[] { 0.06, 0.045, 0.03, 0.075, 0.02 }[r.Next(5)]; tl.Add(new TileData { EntryTime = tt, HoldLength = r.Next(40) == 0 ? 1 : -1, TapsNeeded = 1 }); }
            p = Planner.Build(tl.ToArray(), 1.0, false, L, o); Validate(p, p.Notes.Count, o, "syncRandom"); CheckSync(p, "랜덤 3000타일 (홀드 섞임)", false, 0.6);
            var o8 = new FingerOptions { LeftBpm = 800, RightBpm = 1120 };
            p = Planner.Build(tl.ToArray(), 1.0, false, L, o8); Validate(p, p.Notes.Count, o8, "syncRandomAsym"); CheckSync(p, "랜덤 3000타일 (왼손 800)", false, 0.6);
        }

        Console.WriteLine("\n[비트 패턴 (사용자 규칙), 16키 배치, 손속 오른손·왼손 1120]");
        var cases = new[] { (24, 150.0), (24, 200), (24, 300), (24, 400), (24, 700), (24, 900), (32, 150), (32, 250), (32, 300), (32, 500), (32, 700), (48, 150), (48, 300), (64, 150), (64, 250) };
        foreach (var c in cases)
        {
            int N = c.Item1; double bpm = c.Item2;
            int count = N * 4;
            var p = Planner.Build(Beats(bpm, N, count), 1.0, false, L, o);
            Validate(p, count, o, N + "bit" + bpm);
            int start = p.Strikes.FindIndex(s => p.Notes[s.Notes[0]].Beat >= 1 - 1e-9);
            string label = p.Notes[p.Strikes[Math.Max(0, start)].Notes[0]].Label;
            Console.WriteLine(string.Format("  {0}비트 곡 {1} BPM (타일 {2}): {3,-34} | {4}  · 최대 오차 {5:F1}ms",
                N, bpm, bpm * N / 4, label, Motions(p, Math.Max(0, start), N / 2 > 8 ? 8 : Math.Max(3, N / 8 * 2)), p.MaxErrorMs));
        }

        // 동타 규칙: 2동타 기본 검지+중지, 같은 손이 0.13초 안에 다시 동타면 중지+약지 / 검지+엄지. 동타는 손을 번갈아 (오 4 왼 4)
        foreach (var c in new[] { (2, 0.1, "2동타 0.1초마다 (보통)"), (2, 0.05, "2동타 0.05초마다 (매우 빠름)"), (4, 0.15, "4동타 0.15초마다"), (4, 0.19, "4동타 0.19초마다 (구간 끊김)") })
        {
            int m = c.Item1, cnt = 8;
            var tl = new List<TileData> { new TileData { EntryTime = -0.2, HoldLength = -1, TapsNeeded = 1 } };
            for (int b = 0; b < cnt; b++) for (int k = 0; k < m; k++) tl.Add(new TileData { EntryTime = b * c.Item2 + k * 0.001, HoldLength = -1, TapsNeeded = 1 });
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, m * cnt, o, "chord" + m + "_" + c.Item2);
            var hands = p.Strikes.Select(s => s.Hand).ToList();
            Check(Enumerable.Range(1, hands.Count - 1).All(i => hands[i] != hands[i - 1]), c.Item3 + ": 손이 번갈아야 함");
            var roles = p.Strikes.Select(s => string.Join("", s.Notes.Select(i => L.Roles[p.Notes[i].Slot]).OrderBy(r => r).Select(r => "IMRPTt"[(int)r]))).ToList();
            if (m == 4) Check(roles.All(r => r == "IMRP"), c.Item3 + ": 한 손 검지·중지·약지·소지여야 함 " + string.Join(",", roles.Distinct()));
            if (m == 2 && c.Item2 >= 0.1) Check(roles.All(r => r == "IM"), c.Item3 + ": 검지+중지여야 함 " + string.Join(",", roles.Distinct()));
            if (m == 2 && c.Item2 < 0.1) Check(roles.Skip(2).All(r => r == "MR" || r == "IT"), c.Item3 + ": 중지+약지 / 검지+엄지여야 함 " + string.Join(",", roles.Distinct()));
            Console.WriteLine("  " + c.Item3 + ": " + Motions(p, 0, 6) + "   (" + p.Notes[m * 3].Label + ")");
        }

        Console.WriteLine("\n[손마다 다른 손속]");
        foreach (var hs in new[] { (800.0, 1120.0), (600.0, 1120.0), (1120.0, 700.0), (1500.0, 900.0) })
        {
            var o3 = new FingerOptions { LeftBpm = hs.Item1, RightBpm = hs.Item2 };
            int broken = 0; string line = "";
            foreach (double bpm in new[] { 1500.0, 2240, 3000, 5000, 12000, 40000 })
            {
                var p = Planner.Build(Stream(bpm, 301), 1.0, false, L, o3);
                Validate(p, 300, o3, "asym" + hs + bpm);
                broken += p.CapBroken;
                line += " " + bpm + ":" + p.MaxErrorMs.ToString("F0") + "ms";
            }
            Console.WriteLine(string.Format("  왼손 {0} / 오른손 {1} (오차 기준 {2:F1}ms): 손속 초과 {3} |{4}", hs.Item1, hs.Item2, o3.EffectiveErrorSec * 1000, broken, line));
        }

        Console.WriteLine("\n[사람 손가락 모델: 누름 시간 (ms)]");
        {
            var p = Planner.Build(Beats(150, 24, 48), 1.0, false, L, o);
            var held = new Dictionary<string, double>();
            var downAt = new Dictionary<int, double>();
            foreach (var e in p.Events)
            {
                if (e.Down) downAt[e.Slot] = e.Time;
                else { string role = Patterns.RoleName(L.Roles[e.Slot]); if (!held.ContainsKey(role)) held[role] = (e.Time - downAt[e.Slot]) * 1000; }
            }
            Console.WriteLine("  " + string.Join(", ", held.Select(kv => kv.Key + " " + kv.Value.ToString("F0"))));
        }

        Console.WriteLine("\n[짝을 정확한 시각으로 (PairExact)]");
        {
            var o4 = new FingerOptions { PairExact = true };
            var p = Planner.Build(Beats(150, 24, 48), 1.0, false, L, o4);
            Validate(p, 48, o4, "exact");
            Console.WriteLine("  최대 오차 " + p.MaxErrorMs.ToString("F1") + "ms · " + Motions(p, 0, 3));
        }
    }

    static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var o = new FingerOptions();
        L = Make(16);
        Console.WriteLine("배치: " + string.Join(" ", L.Label) + "  (손 간격 " + (o.HandSec * 1000).ToString("F1") + "ms, 오차 " + (o.EffectiveErrorSec * 1000).ToString("F1") + "ms)");

        Console.WriteLine("\n[BPM별 고른 연타, 16키 배치, 손당 1120 BPM]");
        foreach (double bpm in new[] { 150.0, 300, 600, 900, 1120, 1500, 2240, 3000, 5000, 10000, 20000, 50000, 100000, 1000000 })
        {
            int n = (int)Math.Min(Math.Max(41, bpm * 3 / 60), 60001);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var p = Planner.Build(Stream(bpm, n), 1.0, false, L, o);
            sw.Stop();
            Validate(p, n - 1, o, "stream" + bpm);
            int mid = p.Strikes.Count / 2;
            Console.WriteLine(string.Format("{0,8} BPM: 타격 {1,6} 최대묶음 {2,4} 재입력 ×{3,-3} 오차 {4,5:F1}ms {5,-10} {6,-28} | {7}  ({8}ms)",
                bpm, p.Strikes.Count, p.MaxStrike, p.MaxRounds, p.MaxErrorMs, Keys(p), p.Notes[p.Strikes[mid].Notes[0]].Label, Seq(p, mid, bpm >= 20000 ? 2 : 6), sw.ElapsedMilliseconds));
        }

        Console.WriteLine("\n[8키만 (엄지·손날 끔)]");
        L = Make(8);
        foreach (double bpm in new[] { 2240.0, 5000, 20000 })
        {
            int n = (int)Math.Min(bpm * 3 / 60, 60001);
            var p = Planner.Build(Stream(bpm, n), 1.0, false, L, o);
            Validate(p, n - 1, o, "8key" + bpm);
            Console.WriteLine(string.Format("{0,8} BPM: 최대묶음 {1} 재입력 ×{2} 오차 {3:F1}ms {4} | {5}", bpm, p.MaxStrike, p.MaxRounds, p.MaxErrorMs, Keys(p), Seq(p, p.Strikes.Count / 2, 4)));
        }
        L = Make(16);

        Console.WriteLine("\n[롤 방식, 800 BPM (손 제한 안쪽)]");
        foreach (RollStyle st in Enum.GetValues(typeof(RollStyle)))
        {
            o.Style = st;
            var p = Planner.Build(Stream(800, 13), 1.0, false, L, o);
            Validate(p, 12, o, "style" + st);
            Console.WriteLine("  " + st + ": " + Seq(p, 0, 8));
        }
        o.Style = RollStyle.InOut;

        Console.WriteLine("\n[동타 (0.12초마다, 4ms 간격)]");
        foreach (int m in new[] { 2, 3, 4, 5, 6, 8, 9, 12, 16 })
        {
            var tl = new List<TileData> { new TileData { EntryTime = -0.2, HoldLength = -1, TapsNeeded = 1 } };
            for (int b = 0; b < 6; b++) for (int k = 0; k < m; k++) tl.Add(new TileData { EntryTime = b * 0.12 + k * 0.004, HoldLength = -1, TapsNeeded = 1 });
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, 6 * m, o, "chord" + m);
            Console.WriteLine(string.Format("  {0,2}동타: {1}   ({2})", m, Seq(p, 0, 4), p.Notes[0].Label));
        }

        Console.WriteLine("\n[질주: 400 BPM 기반 + 추가박자]");
        {
            var tl = new List<TileData> { new TileData { EntryTime = -0.15, HoldLength = -1, TapsNeeded = 1 } };
            for (int b = 0; b < 16; b++) { tl.Add(new TileData { EntryTime = b * 0.15, HoldLength = -1, TapsNeeded = 1 }); if (b % 4 == 1) tl.Add(new TileData { EntryTime = b * 0.15 + 0.05, HoldLength = -1, TapsNeeded = 1 }); }
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, tl.Count - 1, o, "gallop");
            Console.WriteLine("  " + Seq(p, 0, 14));
        }

        Console.WriteLine("\n[홀드·미드스핀·다중탭]");
        {
            var t = Stream(200, 12);
            t[3].HoldLength = 2;
            t[6].MidSpin = true;
            t[7].EntryTime = t[6].EntryTime;
            t[9].TapsNeeded = 3;
            var p = Planner.Build(t, 1.0, false, L, o);
            Validate(p, 11, o, "hold");
            Console.WriteLine("  " + string.Join(" ", p.Notes.Select(n => n.Tile + ":" + L.Label[n.Slot] + (n.IsHold ? "(홀드)" : ""))));
            var hp = p.Notes.First(n => n.IsHold);
            Check(Math.Abs(hp.Release - t[4].EntryTime) < 1e-9, "hold release time");
            var ev = p.Events.First(e => !e.Down && p.Notes[e.Note].IsHold);
            Check(Math.Abs(ev.Time - t[4].EntryTime) < 1e-9, "hold up event exact");
            Check(Planner.Build(t, 1.0, true, L, o).Notes.Count == 9, "hitOnce count");
        }

        Console.WriteLine("\n[고BPM 안의 홀드]");
        {
            var t = Stream(8000, 400);
            for (int i = 20; i < 400; i += 37) t[i].HoldLength = 3;
            var p = Planner.Build(t, 1.0, false, L, o);
            Validate(p, p.Notes.Count, o, "densehold");
            Console.WriteLine("  " + p.Summary);
        }

        Console.WriteLine("\n[피치]");
        {
            var p = Planner.Build(Stream(600, 5), 1.5, false, L, o);
            Check(Math.Abs(p.Notes[1].Time - p.Notes[0].Time - 0.1 / 1.5) < 1e-9, "pitch");
        }

        Console.WriteLine("\n[손 하나만 있는 배치]");
        {
            string err;
            var save = L;
            L = Layout.Parse("", "J K L ;", "", "", "", "", 0, out err);
            var p = Planner.Build(Stream(3000, 61), 1.0, false, L, o);
            Validate(p, 60, o, "onehand");
            Console.WriteLine("  " + p.Summary);
            L = save;
        }

        Console.WriteLine("\n[랜덤 5000타일]");
        {
            var rnd = new Random(7); var tl = new List<TileData>(); double tt = -0.3;
            for (int i = 0; i < 5000; i++)
            {
                double g = new[] { 0.3, 0.15, 0.1, 0.05, 0.03, 0.006, 0.2, 0.002, 0.012 }[rnd.Next(9)];
                tt += g;
                var td = new TileData { EntryTime = tt, HoldLength = -1, TapsNeeded = 1 };
                if (rnd.Next(60) == 0) td.HoldLength = 1;
                if (rnd.Next(80) == 0) td.MidSpin = true;
                if (rnd.Next(150) == 0) td.TapsNeeded = 2 + rnd.Next(3);
                tl.Add(td);
            }
            var arr = tl.ToArray();
            for (int i = 1; i < arr.Length; i++) if (arr[i - 1].MidSpin) arr[i].EntryTime = arr[i - 1].EntryTime;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var p = Planner.Build(arr, 1.0, false, L, o);
            sw.Stop();
            Validate(p, p.Notes.Count, o, "random");
            Console.WriteLine("  " + p.Summary + " / " + sw.ElapsedMilliseconds + "ms");
        }

        Console.WriteLine("\n[손 속도 바꿔 보기: 손당 600 BPM]");
        {
            var o2 = new FingerOptions { LeftBpm = 600, RightBpm = 600 };
            var p = Planner.Build(Stream(3000, 101), 1.0, false, L, o2);
            Validate(p, 100, o2, "hand600");
            Console.WriteLine("  오차 기준 " + (o2.EffectiveErrorSec * 1000).ToString("F1") + "ms → " + p.Summary);
        }

        BeatTests(o);
        Console.WriteLine(fails == 0 ? "\nALL OK" : "\n" + fails + " FAILS");
    }
}
