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
            // 동타+1키 롤의 1키는 앞 동타와 한 동작이라 그 사이만 손속 검사를 빼고, 1키 다음 동작은 1키부터 손속만큼 떨어져야 한다
            var ss = p.Strikes.Where(s => s.Hand == h && !s.CapBroken).OrderBy(s => s.Time).ToList();
            for (int i = 1; i < ss.Count; i++)
                if (!ss[i].RollTail)
                    Check(ss[i].Time - ss[i - 1].Time >= o.HandSecOf(h) - 1e-9, name + " hand " + h + " cap " + ((ss[i].Time - ss[i - 1].Time) * 1000).ToString("F2") + "ms");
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
        Func<int, bool> cand = i => !p.Notes[i].IsHold && (p.Notes[i].Tier == 4 || p.Notes[i].Tier == 6 || p.Notes[i].Tier == 8 || p.Notes[i].Burst)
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
        // Beats()는 각도가 있는 타일(24비트 30°, 32비트 22.5°)이라 트릴이 된다. 짝 타법은 트릴 규칙을 끄고 따로 검사한다 (트릴은 TrillTests)
        var pat = new FingerOptions { Trills = false };
        Console.WriteLine("\n[레인 정렬: 4·6·8키 구간은 손마다 누르는 시각은 달라도 떼는 시각은 같게 (누름ms→뗌ms)]");
        {
            var p = Planner.Build(Stream(900, 41), 1.0, false, L, o); Validate(p, 40, o, "sync900"); CheckSync(p, "4키 900 BPM (롤)", true, 0.95, 2, 2);
            var off = new FingerOptions { SyncRelease = false };
            var q = Planner.Build(Stream(900, 41), 1.0, false, L, off); Validate(q, 40, off, "nosync");
            Check(q.SyncedGroups == 0 && q.Notes.All(n => n.Sync < 0), "정렬 끔인데 묶음이 생김");
            Console.WriteLine("    (정렬 끔: " + Natural(q, 4) + ")");
            p = Planner.Build(Stream(1500, 61), 1.0, false, L, o); Validate(p, 60, o, "sync1500"); CheckSync(p, "4키 1500 BPM (손 교대)", true, 0.95, 2, 2);
            p = Planner.Build(Stream(2240, 81), 1.0, false, L, o); Validate(p, 80, o, "sync2240"); CheckSync(p, "6키 2240 BPM", true, 0.95, 3, 3);
            p = Planner.Build(Beats(200, 24, 48), 1.0, false, L, pat); Validate(p, 48, pat, "sync24"); CheckSync(p, "24비트 6키 (곡 200)", true, 0.95, 2, 4);
            p = Planner.Build(Beats(200, 32, 64), 1.0, false, L, pat); Validate(p, 64, pat, "sync32"); CheckSync(p, "32비트 8키 (곡 200)", true, 0.95, 4, 4);
            var po = new FingerOptions { PairExact = true, Trills = false };
            p = Planner.Build(Beats(200, 32, 64), 1.0, false, L, po); Validate(p, 64, po, "sync32exact"); CheckSync(p, "32비트 8키 짝 정확", false, 0.95, 4, 4);
            p = Planner.Build(Beats(400, 24, 96), 1.0, false, L, pat); Validate(p, 96, pat, "sync24fast"); CheckSync(p, "24비트 곡 400 (12키라 대상 아님)", false, 0);
            var r = new Random(3); var tl = new List<TileData>(); double tt = -0.1;
            for (int i = 0; i < 3000; i++) { tt += new[] { 0.06, 0.045, 0.03, 0.075, 0.02 }[r.Next(5)]; tl.Add(new TileData { EntryTime = tt, HoldLength = r.Next(40) == 0 ? 1 : -1, TapsNeeded = 1 }); }
            p = Planner.Build(tl.ToArray(), 1.0, false, L, o); Validate(p, p.Notes.Count, o, "syncRandom"); CheckSync(p, "랜덤 3000타일 (홀드 섞임)", false, 0.6);
            var o8 = new FingerOptions { LeftBpm = 800, RightBpm = 1120 };
            p = Planner.Build(tl.ToArray(), 1.0, false, L, o8); Validate(p, p.Notes.Count, o8, "syncRandomAsym"); CheckSync(p, "랜덤 3000타일 (왼손 800)", false, 0.6);
        }

        Console.WriteLine("\n[비트 패턴 (사용자 규칙), 16키 배치, 손속 오른손·왼손 1120]");
        // Tuple.Create: 윈도우 내장 csc(C# 5)로도 컴파일되게 튜플 문법을 쓰지 않는다
        var cases = new[] { Tuple.Create(24, 150.0), Tuple.Create(24, 200.0), Tuple.Create(24, 300.0), Tuple.Create(24, 400.0), Tuple.Create(24, 700.0), Tuple.Create(24, 900.0), Tuple.Create(32, 150.0), Tuple.Create(32, 250.0), Tuple.Create(32, 300.0), Tuple.Create(32, 500.0), Tuple.Create(32, 700.0), Tuple.Create(48, 150.0), Tuple.Create(48, 300.0), Tuple.Create(64, 150.0), Tuple.Create(64, 250.0) };
        foreach (var c in cases)
        {
            int N = c.Item1; double bpm = c.Item2;
            int count = N * 4;
            var p = Planner.Build(Beats(bpm, N, count), 1.0, false, L, pat);
            Validate(p, count, pat, N + "bit" + bpm);
            int start = p.Strikes.FindIndex(s => p.Notes[s.Notes[0]].Beat >= 1 - 1e-9);
            string label = p.Notes[p.Strikes[Math.Max(0, start)].Notes[0]].Label;
            Console.WriteLine(string.Format("  {0}비트 곡 {1} BPM (타일 {2}): {3,-34} | {4}  · 최대 오차 {5:F1}ms",
                N, bpm, bpm * N / 4, label, Motions(p, Math.Max(0, start), N / 2 > 8 ? 8 : Math.Max(3, N / 8 * 2)), p.MaxErrorMs));
        }

        // 동타 규칙: 2동타 기본 검지+중지, 같은 손이 0.13초 안에 다시 동타면 중지+약지 / 검지+엄지. 동타는 손을 번갈아 (오 4 왼 4)
        foreach (var c in new[] { Tuple.Create(2, 0.1, "2동타 0.1초마다 (보통)"), Tuple.Create(2, 0.05, "2동타 0.05초마다 (매우 빠름)"), Tuple.Create(4, 0.15, "4동타 0.15초마다"), Tuple.Create(4, 0.19, "4동타 0.19초마다 (구간 끊김)") })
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
        foreach (var hs in new[] { Tuple.Create(800.0, 1120.0), Tuple.Create(600.0, 1120.0), Tuple.Create(1120.0, 700.0), Tuple.Create(1500.0, 900.0) })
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
            var p = Planner.Build(Beats(150, 24, 48), 1.0, false, L, pat);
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
            var o4 = new FingerOptions { PairExact = true, Trills = false };
            var p = Planner.Build(Beats(150, 24, 48), 1.0, false, L, o4);
            Validate(p, 48, o4, "exact");
            Console.WriteLine("  최대 오차 " + p.MaxErrorMs.ToString("F1") + "ms · " + Motions(p, 0, 3));
        }
    }

    // 순환 방식 불변식: 키 상태, 입력 수, 모든 입력이 타일 시각 그대로(오차 0), 홀드를 끊지 않음
    static void ValidateCycle(Plan p, int expectedNotes, string name)
    {
        Check(p.Cycle, name + " 순환 계획이 아님");
        Check(p.Notes.Count == expectedNotes, name + " notes " + p.Notes.Count + " != " + expectedNotes);
        var down = new bool[L.Count];
        int downs = 0; double last = double.NegativeInfinity;
        var downAt = new Dictionary<int, double>(); var upAt = new Dictionary<int, double>();
        foreach (var e in p.Events)
        {
            Check(e.Time >= last - 1e-12, name + " unsorted"); last = e.Time;
            if (e.Down) { Check(!down[e.Slot], name + " down while down " + L.Label[e.Slot] + " t=" + e.Time.ToString("F5")); down[e.Slot] = true; downs++; downAt[e.Note] = e.Time; }
            else { Check(down[e.Slot], name + " up while up"); down[e.Slot] = false; upAt[e.Note] = e.Time; }
        }
        Check(downs == expectedNotes, name + " downs " + downs);
        Check(down.All(d => !d), name + " stuck key");
        Check(p.Repairs == 0, name + " 홀드가 끊김 " + p.Repairs);
        Check(p.Simul == 0 && p.MaxStrike <= 1, name + " 동시입력으로 묶임");
        for (int i = 0; i < p.Notes.Count; i++)
        {
            var n = p.Notes[i];
            Check(n.Slot >= 0, name + " unassigned");
            Check(Math.Abs(n.Press - n.Time) < 1e-12 && Math.Abs(downAt[i] - n.Time) < 1e-12, name + " 타일 시각과 다름 " + ((n.Press - n.Time) * 1000).ToString("F3") + "ms");
            Check(upAt[i] > downAt[i], name + " 떼기가 누르기보다 이름");
            if (n.IsHold) Check(Math.Abs(upAt[i] - n.Release) < 1e-12, name + " 홀드 떼는 시각");
        }
    }

    static TileData Tap(double t) { return new TileData { EntryTime = t, HoldLength = -1, TapsNeeded = 1 }; }

    // 한 손가락 최소 간격은 손속에 비례 (사용자 규칙 2.9.1): 그 손 간격 × FingerRatio
    static void FingerRatioTests()
    {
        Console.WriteLine("\n[한 손가락 최소 간격 = 손 간격 × 배수 (손속에 비례)]");
        var a = new FingerOptions { LeftBpm = 1000, RightBpm = 1000, FingerRatio = 130.0 / 60 };
        Check(Math.Abs(a.FingerSec - 0.130) < 1e-9, "손속 1000 × 2.17 = 130ms 가 아님: " + a.FingerSec);
        var b = new FingerOptions { LeftBpm = 800, RightBpm = 1200, FingerRatio = 2.4 };
        Check(Math.Abs(b.FingerSecOf(0) - 0.180) < 1e-9 && Math.Abs(b.FingerSecOf(1) - 0.120) < 1e-9, "손마다 다른 손속: 왼 " + b.FingerSecOf(0) + " 오 " + b.FingerSecOf(1));
        Check(Math.Abs(b.FingerSec - 0.180) < 1e-9, "손을 모를 때는 느린 손 기준: " + b.FingerSec);
        Check(Math.Abs(b.RecoveryOf(Role.Ring, 1) - 0.120 * 1.15) < 1e-9, "약지 회복 배수");
        Console.WriteLine("  손속 1000·배수 2.17 → " + (a.FingerSec * 1000).ToString("F0") + "ms / 왼 800·오 1200·배수 2.4 → 왼 "
            + (b.FingerSecOf(0) * 1000).ToString("F0") + "ms 오 " + (b.FingerSecOf(1) * 1000).ToString("F0") + "ms");

        // 손속을 낮추면 손가락 간격이 길어져 2키기반 한계도 내려간다: 70ms 연타는 손속 1120이면 2키, 700이면 4키기반
        foreach (double hb in new[] { 1120.0, 700.0 })
        {
            var o = new FingerOptions { LeftBpm = hb, RightBpm = hb, FingerRatio = 2.43, Style = RollStyle.OutIn };
            var p = Planner.Build(Stream(60 / 0.070, 41), 1.0, false, L, o);
            Validate(p, 40, o, "ratio " + hb);
            bool twoKey = p.Notes.All(x => x.Tier <= 2);
            Check(twoKey == (hb == 1120), "손속 " + hb + ": 70ms 연타가 " + (twoKey ? "2키기반" : "4키기반") + " (손가락 " + (o.FingerSec * 1000).ToString("F0") + "ms)");
            Console.WriteLine("  손속 " + hb + " → 손가락 " + (o.FingerSec * 1000).ToString("F0") + "ms, 70ms 연타: " + (twoKey ? "2키기반 " : "4키기반 ") + Seq(p, 0, 8));
        }
    }

    // n연타 묶음을 count번: 묶음 안 간격 g, 묶음 끝에서 다음 묶음까지 rest
    static TileData[] BurstTiles(int n, double g, double rest, int count)
    {
        var tl = new List<TileData> { Tap(-0.5) };
        double t = 0;
        for (int b = 0; b < count; b++) { for (int k = 0; k < n; k++) tl.Add(Tap(t + k * g)); t += (n - 1) * g + rest; }
        return tl.ToArray();
    }

    static string BurstKeysOf(Plan p, int n, int b) { return string.Join(" ", Enumerable.Range(b * n, n).Select(i => L.Label[p.Notes[i].Slot])); }

    // 일직선 질주 (사용자 규칙, 2.9)
    static void BurstTests()
    {
        Console.WriteLine("\n[일직선 질주: 묶음 크기·빠르기로 키 수, 손마다 밖→안, 오른손 먼저]");
        var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000 };
        Action<int, double, double, int, string[]> check = (n, g, rest, count, expect) =>
        {
            var p = Planner.Build(BurstTiles(n, g, rest, count), 1.0, false, L, o);
            string name = n + "연타 " + (g * 1000).ToString("F1") + "ms/" + (rest * 1000).ToString("F0") + "ms";
            Validate(p, n * count, o, name);
            Check(p.Bursts == count, name + " 묶음 " + p.Bursts + " != " + count);
            for (int b = 0; b < count; b++)
            {
                string got = BurstKeysOf(p, n, b), want = expect[b % expect.Length];
                Check(got == want, name + " 묶음 " + b + ": " + got + " (기대 " + want + ")");
            }
            Check(p.MaxErrorMs < 0.01, name + " 오차 " + p.MaxErrorMs);
            Console.WriteLine(string.Format("  {0,-22} {1}  ({2})", name, string.Join(" | ", Enumerable.Range(0, Math.Min(count, 4)).Select(b => BurstKeysOf(p, n, b))), p.Notes[0].Label));
        };
        // 3연타: 느리면 1 2, 빠르면 3 3, 매우 빠르면 12키
        check(3, 0.0476, 0.095, 6, new[] { "E = P" });   // 1 2 = 왼 검지 → 오 중지·검지 (사용자 답)
        check(3, 0.0286, 0.057, 6, new[] { "BS = P", "1 2 E" });
        check(3, 0.0154, 0.031, 8, new[] { "\\ BS =", "Tab 1 2", ". , P", "C Spc E" });
        // 4연타: 4키 → 8키
        check(4, 0.0382, 0.115, 4, new[] { "= P 2 E" });
        check(4, 0.0191, 0.057, 4, new[] { "\\ BS = P", "Tab 1 2 E" });
        // 5·6·7·8연타: 오른손 먼저, 손마다 밖→안
        check(5, 0.0573, 0.115, 3, new[] { "BS = P 2 E" });
        check(6, 0.0573, 0.115, 3, new[] { "BS = P 1 2 E" });
        check(7, 0.0382, 0.115, 3, new[] { "\\ BS = P 1 2 E" });
        check(8, 0.0382, 0.115, 3, new[] { "\\ BS = P Tab 1 2 E" });

        // 레인 모양: 8연타에서 손마다 한꺼번에 떼고, 밖에서 먼저 누른 키일수록 레인이 길다
        {
            var p = Planner.Build(BurstTiles(8, 0.0382, 0.115, 2), 1.0, false, L, o);
            var down = new Dictionary<int, double>(); var up = new Dictionary<int, double>();
            foreach (var e in p.Events) { if (e.Down) down[e.Note] = e.Time; else up[e.Note] = e.Time; }
            foreach (var hand in new[] { new[] { 0, 1, 2, 3 }, new[] { 4, 5, 6, 7 } })
            {
                Check(hand.Select(i => up[i]).Distinct().Count() == 1, "8연타 손마다 같은 시각에 떼야 함");
                var len = hand.Select(i => up[i] - down[i]).ToList();
                Check(Enumerable.Range(1, 3).All(i => len[i] < len[i - 1]), "8연타 레인이 밖→안으로 짧아져야 함");
            }
        }

        // 3동타가 빠르게 이어지면: 24비트 9키 (오 소약중 → 오 검·엄지2 → 왼 약중검), 32비트 12키
        foreach (int cls in new[] { 24, 32 })
        {
            double song = 200, g = 240.0 / (song * cls);
            var tl = new List<TileData> { new TileData { EntryTime = -0.5, HoldLength = -1, TapsNeeded = 1, Bpm = song, SongBpm = song } };
            for (int c = 0; c < 12; c++) for (int k = 0; k < 3; k++) tl.Add(new TileData { EntryTime = c * g + k * 0.001, HoldLength = -1, TapsNeeded = 1, Bpm = song, SongBpm = song });
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, 36, o, "chord3 " + cls);
            var sets = Enumerable.Range(0, 12).Select(c => string.Join(" ", Enumerable.Range(3 * c, 3).Select(i => L.Label[p.Notes[i].Slot]).OrderBy(x => x))).ToList();
            string[] want = cls == 24
                ? new[] { "= BS \\", ", . P", "1 2 E" }
                : new[] { "= BS \\", ", . P", "1 2 Tab", "C E Spc" };
            for (int c = 0; c < 12; c++)
            {
                string w = string.Join(" ", want[c % want.Length].Split(' ').OrderBy(x => x));
                Check(sets[c] == w, cls + "비트 3동타 " + c + ": " + sets[c] + " (기대 " + w + ")");
            }
            Console.WriteLine("  3동타 " + cls + "비트 (" + (g * 1000).ToString("F1") + "ms): " + string.Join(" | ", sets.Take(want.Length + 1)));
        }
    }

    // 사용자 규칙 (2.8.1): 한 순간에 같이 누르는 건 눈으로 구분이 안 되는 초고속 동타(앞 음과 5ms 이하)뿐.
    // 나머지(9.5ms 동타, 비트 짝, 손속을 넘어 한 손 동작으로 묶인 음)는 각자 자기 타일 시각에.
    static void SimulTests()
    {
        Console.WriteLine("\n[같이 누르는 건 초고속 동타만, 나머지는 각자 타일 시각]");
        var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000 };
        Func<Plan, int, double> down = (p, i) => p.Events.First(e => e.Down && e.Note == i).Time;

        // 2동타 9.5ms 간격 (CAT ROTATION의 동타): 같은 손 검지+중지지만 누르는 시각은 9.5ms 차이 그대로
        {
            var tl = new List<TileData> { Tap(-0.3) };
            for (int b = 0; b < 6; b++) { tl.Add(Tap(b * 0.2)); tl.Add(Tap(b * 0.2 + 0.0095)); }
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, 12, o, "chord9.5");
            Check(p.MaxErrorMs < 0.01, "9.5ms 동타 오차 " + p.MaxErrorMs);
            Check(Math.Abs(down(p, 1) - down(p, 0) - 0.0095) < 1e-6, "9.5ms 동타가 같이 눌림");
            Check(L.Hand[p.Notes[0].Slot] == L.Hand[p.Notes[1].Slot], "9.5ms 동타는 한 손 모양");
        }
        // 6동타 1.6ms 간격 (Phantigma): 한 순간에 같이
        {
            var tl = new List<TileData> { Tap(-0.3) };
            for (int b = 0; b < 4; b++) for (int k = 0; k < 6; k++) tl.Add(Tap(b * 0.3 + k * 0.0016));
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, 24, o, "chord1.6");
            for (int b = 0; b < 4; b++)
                Check(Enumerable.Range(6 * b, 6).Select(i => down(p, i)).Distinct().Count() == 1, "1.6ms 6동타 " + b + "가 한 순간이 아님");
            Console.WriteLine("  6동타(1.6ms 간격): 한 순간 · 최대 오차 " + p.MaxErrorMs.ToString("F1") + "ms");
        }
        // 24비트 짝 (곡 210·262 BPM): 키 모양은 짝, 누르는 시각은 각 타일 → 오차 0
        var pat = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, Trills = false };
        foreach (double bpm in new[] { 210.0, 262.0 })
        {
            var p = Planner.Build(Beats(bpm, 24, 96), 1.0, false, L, pat);
            Validate(p, 96, pat, "24bit exact " + bpm);
            Check(p.PatternPairs > 0, "24비트 " + bpm + " 짝이 없음");
            Check(p.MaxErrorMs < 0.01, "24비트 " + bpm + " 짝 오차 " + p.MaxErrorMs.ToString("F2") + "ms");
            Console.WriteLine("  24비트 곡 " + bpm + " BPM: 짝 " + p.PatternPairs + "개 · 최대 오차 " + p.MaxErrorMs.ToString("F1") + "ms");
        }
        // 손속을 넘어 한 손 동작으로 묶이는 연타(3000 BPM): 묶여도 누르는 시각은 각자 → 오차 0
        {
            var p = Planner.Build(Stream(3000, 201), 1.0, false, L, o);
            Validate(p, 200, o, "simul3000");
            Check(p.MaxErrorMs < 0.01, "3000 BPM 오차 " + p.MaxErrorMs.ToString("F2") + "ms");
            Console.WriteLine("  3000 BPM 연타: " + p.Summary);
        }
    }

    // 동타(9.5ms 간격) → g 뒤 1키 → gap2 뒤 다음 동타 … 를 count짝
    static TileData[] ChordSingles(double g, double gap2, int count)
    {
        var tl = new List<TileData> { Tap(-0.3) };
        double t = 0;
        for (int k = 0; k < count; k++) { tl.Add(Tap(t)); tl.Add(Tap(t + 0.0095)); tl.Add(Tap(t + 0.0095 + g)); t += 0.0095 + g + gap2; }
        return tl.ToArray();
    }

    // 밖안 타법 (사용자 규칙, 2.7)
    static void OutInTests()
    {
        Console.WriteLine("\n[빠른 동타+1키 롤 (4키기반 속도): 한 손 약지+중지 → 검지, 짝마다 손 번갈아]");
        foreach (var c in new[] { Tuple.Create(0.0573, 0.0573, 1120.0), Tuple.Create(0.0573, 0.0573, 700.0), Tuple.Create(0.0154, 0.0617, 1120.0) })
        {
            string name = "roll " + (c.Item1 * 1000).ToString("F1") + "/" + (c.Item2 * 1000).ToString("F1") + "ms 손속 " + c.Item3;
            var o = new FingerOptions { LeftBpm = c.Item3, RightBpm = c.Item3, Style = RollStyle.OutIn };
            var p = Planner.Build(ChordSingles(c.Item1, c.Item2, 8), 1.0, false, L, o);
            Validate(p, 24, o, name);
            Check(p.Rolls == 8, name + " 롤 " + p.Rolls + " != 8");
            int prevHand = -1;
            for (int k = 0; k < 8; k++)
            {
                Note a = p.Notes[3 * k], b = p.Notes[3 * k + 1], s = p.Notes[3 * k + 2];
                int h = L.Hand[a.Slot];
                var roles = new[] { L.Roles[a.Slot], L.Roles[b.Slot] }.OrderBy(r => r).ToArray();
                Check(L.Hand[b.Slot] == h && roles[0] == Role.Middle && roles[1] == Role.Ring, name + " 짝 " + k + " 동타가 한 손 약지+중지가 아님: " + L.Label[a.Slot] + " " + L.Label[b.Slot]);
                Check(L.Hand[s.Slot] == h && L.Roles[s.Slot] == Role.Index, name + " 짝 " + k + " 1키가 같은 손 검지가 아님: " + L.Label[s.Slot]);
                Check(Math.Abs(s.Press - s.Time) < 1e-9, name + " 짝 " + k + " 1키 오차 " + ((s.Press - s.Time) * 1000).ToString("F1") + "ms");
                if (prevHand >= 0) Check(h != prevHand, name + " 짝 " + k + " 손이 번갈아야 함");
                prevHand = h;
            }
            Check(L.Hand[p.Notes[0].Slot] == 1, name + " 첫 짝은 주손(오른손)");
            Console.WriteLine(string.Format("  {0,-28} {1}  · 최대 오차 {2:F1}ms", name, Motions(p, 0, 6), p.MaxErrorMs));
        }

        // 2키기반으로 칠 수 있는 동타+1키(동타 손가락이 다음 동타까지 회복)는 양손 분할: 동타 한 손 검지+중지, 1키 반대 손 검지
        foreach (var c in new[] { Tuple.Create(0.0573, 0.1145, 1000.0), Tuple.Create(0.1, 0.12, 700.0) })
        {
            string name = "split " + (c.Item1 * 1000).ToString("F1") + "/" + (c.Item2 * 1000).ToString("F1") + "ms";
            var o = new FingerOptions { LeftBpm = c.Item3, RightBpm = c.Item3, Style = RollStyle.OutIn };
            var p = Planner.Build(ChordSingles(c.Item1, c.Item2, 8), 1.0, false, L, o);
            Validate(p, 24, o, name);
            Check(p.Rolls == 0, name + " 롤이 아니어야 함 " + p.Rolls);
            for (int k = 0; k < 8; k++)
            {
                Note a = p.Notes[3 * k], b = p.Notes[3 * k + 1], s = p.Notes[3 * k + 2];
                var roles = new[] { L.Roles[a.Slot], L.Roles[b.Slot] }.OrderBy(r => r).ToArray();
                Check(L.Hand[a.Slot] == L.Hand[b.Slot] && roles[0] == Role.Index && roles[1] == Role.Middle, name + " 짝 " + k + " 동타 검지+중지 " + L.Label[a.Slot] + " " + L.Label[b.Slot]);
                Check(L.Hand[s.Slot] != L.Hand[a.Slot] && L.Roles[s.Slot] == Role.Index, name + " 짝 " + k + " 1키는 반대 손 검지 " + L.Label[s.Slot]);
            }
            CheckRest(p, o, name);
            Console.WriteLine(string.Format("  {0,-28} {1}  · 최대 오차 {2:F1}ms", name, Motions(p, 0, 6), p.MaxErrorMs));
        }

        // 3동타+1키: 4키기반 속도면 한 손 소지+약지+중지 → 검지 롤, 2키기반으로 되면 양손 분할 (사용자 답, CAT ROTATION 42~44초 모양)
        foreach (var c in new[] { Tuple.Create(0.0477, 0.0573, true), Tuple.Create(0.0477, 0.1145, false) })
        {
            string name = "3동타+1키 " + (c.Item1 * 1000).ToString("F1") + "/" + (c.Item2 * 1000).ToString("F1") + "ms";
            var tl = new List<TileData> { Tap(-0.3) };
            double t = 0;
            for (int k = 0; k < 8; k++) { tl.Add(Tap(t)); tl.Add(Tap(t + 0.0048)); tl.Add(Tap(t + 0.0095)); tl.Add(Tap(t + 0.0095 + c.Item1)); t += 0.0095 + c.Item1 + c.Item2; }
            var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000 };
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, 32, o, name);
            Check((p.Rolls == 8) == c.Item3, name + " 롤 " + p.Rolls);
            int prevHand = -1;
            for (int k = 0; k < 8; k++)
            {
                var ch = Enumerable.Range(4 * k, 3).Select(i => p.Notes[i]).ToList();
                Note s = p.Notes[4 * k + 3];
                int h = L.Hand[ch[0].Slot];
                var roles = ch.Select(x => L.Roles[x.Slot]).OrderBy(r => r).ToArray();
                Check(ch.All(x => L.Hand[x.Slot] == h), name + " 짝 " + k + " 3동타가 한 손이 아님");
                if (c.Item3)
                {
                    Check(roles.SequenceEqual(new[] { Role.Middle, Role.Ring, Role.Pinky }), name + " 짝 " + k + " 3동타 소지+약지+중지 " + string.Join(" ", ch.Select(x => L.Label[x.Slot])));
                    Check(L.Hand[s.Slot] == h && L.Roles[s.Slot] == Role.Index && Math.Abs(s.Press - s.Time) < 1e-9, name + " 짝 " + k + " 1키 같은 손 검지 제시간");
                    if (prevHand >= 0) Check(h != prevHand, name + " 짝 " + k + " 손 번갈아");
                }
                else
                {
                    Check(roles.SequenceEqual(new[] { Role.Index, Role.Middle, Role.Ring }), name + " 짝 " + k + " 3동타 검지+중지+약지 " + string.Join(" ", ch.Select(x => L.Label[x.Slot])));
                    Check(L.Hand[s.Slot] != h && L.Roles[s.Slot] == Role.Index, name + " 짝 " + k + " 1키 반대 손 검지");
                }
                prevHand = h;
            }
            CheckRest(p, o, name);
            Console.WriteLine(string.Format("  {0,-28} {1}  · 최대 오차 {2:F1}ms", name, Motions(p, 0, 4), p.MaxErrorMs));
        }

        // 짝 사이에 1키가 하나 끼어도 롤 (동타+1키, 1키, 동타+1키 …). 손속 700에서도 롤은 한 손 약중 → 검지, 1키는 제시간
        foreach (double hb in new[] { 1120.0, 700.0 })
        {
            var tl = new List<TileData> { Tap(-0.3) };
            double t = 0;
            for (int k = 0; k < 6; k++) { tl.Add(Tap(t)); tl.Add(Tap(t + 0.0095)); tl.Add(Tap(t + 0.038)); tl.Add(Tap(t + 0.0762)); t += 0.1145; }
            var o = new FingerOptions { LeftBpm = hb, RightBpm = hb, Style = RollStyle.OutIn };
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            string name = "roll+single 손속 " + hb;
            Validate(p, 24, o, name);
            Check(p.Rolls == 6, name + " 롤 " + p.Rolls + " != 6");
            for (int k = 0; k < 6; k++)
            {
                Note a = p.Notes[4 * k], b = p.Notes[4 * k + 1], s = p.Notes[4 * k + 2];
                int h = L.Hand[a.Slot];
                Check(L.Hand[b.Slot] == h && L.Hand[s.Slot] == h && L.Roles[s.Slot] == Role.Index, name + " 짝 " + k + " 롤 모양 " + L.Label[a.Slot] + " " + L.Label[b.Slot] + " → " + L.Label[s.Slot]);
                Check(Math.Abs(s.Press - s.Time) < 1e-9, name + " 짝 " + k + " 1키 오차 " + ((s.Press - s.Time) * 1000).ToString("F1") + "ms");
            }
            Console.WriteLine(string.Format("  {0,-28} {1}  · 최대 오차 {2:F1}ms", name, Motions(p, 0, 8), p.MaxErrorMs));
        }

        // 롤로 묶지 않는 경우: 1키가 느림(0.2초 뒤) / 동타+1키가 한 번뿐 / 1키가 다음 동타에 더 가까움
        {
            var o = new FingerOptions { Style = RollStyle.OutIn };
            var slow = Planner.Build(ChordSingles(0.2, 0.2, 6), 1.0, false, L, o);
            Validate(slow, 18, o, "roll slow");
            Check(slow.Rolls == 0, "느린 동타+1키는 롤이 아님 " + slow.Rolls);
            var once = Planner.Build(ChordSingles(0.0573, 0.5, 3), 1.0, false, L, o);
            Validate(once, 9, o, "roll once");
            Check(once.Rolls == 0, "0.4초 넘게 떨어진 동타+1키는 롤이 아님 " + once.Rolls);
            var lead = Planner.Build(ChordSingles(0.1, 0.0573, 6), 1.0, false, L, o);
            Validate(lead, 18, o, "roll lead");
            Check(lead.Rolls == 0, "1키가 다음 동타에 더 가까우면 롤이 아님 " + lead.Rolls);
        }

        Console.WriteLine("\n[밖안 32비트 짝 타법 (일직선·각도 모름 연타): 손마다 약지+중지 → 검지+엄지]");
        {
            var o = new FingerOptions { Style = RollStyle.OutIn, Trills = false };
            foreach (double bpm in new[] { 150.0, 200.0 })
            {
                var p = Planner.Build(Beats(bpm, 32, 128), 1.0, false, L, o);
                Validate(p, 128, o, "outin32 " + bpm);
                int start = p.Strikes.FindIndex(s => p.Notes[s.Notes[0]].Beat >= 1 - 1e-9);
                string m = Motions(p, start, 4);
                Check(m == "오[BS =] 오[P ,] 왼[1 2] 왼[E Spc]", "밖안 32비트 " + bpm + ": " + m);
                Console.WriteLine("  곡 " + bpm + " BPM: " + m + " | " + Motions(p, start + 4, 4));
            }
            // 안밖은 그대로 중지+약지
            var q = Planner.Build(Beats(200, 32, 128), 1.0, false, L, new FingerOptions { Style = RollStyle.InOut, Trills = false });
            int st = q.Strikes.FindIndex(s => q.Notes[s.Notes[0]].Beat >= 1 - 1e-9);
            Check(Motions(q, st, 4) == "오[= BS] 오[P ,] 왼[2 1] 왼[E Spc]", "안밖 32비트: " + Motions(q, st, 4));
        }

        Console.WriteLine("\n[빠른 추가박자: 한 손이 몰아치지 않음 (같은 손 연속은 두 손가락 롤뿐), 2키 교대는 검지]");
        foreach (RollStyle style in new[] { RollStyle.OutIn, RollStyle.InOut })
        {
            // 2키 교대(114.5ms) 사이에 57.3ms 추가박자 4개
            var tl = new List<TileData> { Tap(-0.3) };
            double t = 0;
            foreach (double g in new[] { 0, 0.1145, 0.1145, 0.1145, 0.1145, 0.0573, 0.0573, 0.0573, 0.0573, 0.1145, 0.1145, 0.1145, 0.1145 }) { t += g; tl.Add(Tap(t)); }
            var o = new FingerOptions { Style = style };
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, 13, o, "fastextra " + style);
            for (int i = 1; i < p.Notes.Count; i++)
                if (p.Notes[i].Time - p.Notes[i - 1].Time < 0.1 && L.Hand[p.Notes[i].Slot] == L.Hand[p.Notes[i - 1].Slot])
                    Check(p.Notes[i].RollTail && p.Notes[i].RollId == p.Notes[i - 1].RollId, style + " 빠른 추가박자 " + i + "가 롤이 아닌데 앞 음과 같은 손");
            // 앞뒤 2키 교대(114.5ms)는 양손 검지
            foreach (int i in new[] { 0, 1, 2, 11, 12 }) Check(L.Roles[p.Notes[i].Slot] == Role.Index && p.Notes[i].Tier == 2, style + " 2키 교대 " + i + "가 검지가 아님: " + L.Label[p.Notes[i].Slot] + " " + p.Notes[i].Label);
            CheckRest(p, o, "fastextra " + style);
            Console.WriteLine("  " + style + ": " + Seq(p, 0, 13));
        }

        Console.WriteLine("\n[2키기반이 기본: 양손 번갈아 검지 (2키로 손가락이 회복되는 빠르기)]");
        foreach (double gap in new[] { 0.3, 0.12, 0.08, 0.066 })
        {
            var o = new FingerOptions { Style = RollStyle.OutIn };
            var p = Planner.Build(Stream(60 / gap, 41), 1.0, false, L, o);
            Validate(p, 40, o, "2key " + gap);
            Check(p.Notes.All(x => L.Roles[x.Slot] == Role.Index), "2키기반 " + gap + ": 검지만 써야 함 " + Seq(p, 0, 8));
            if (gap >= o.SplitSec) Check(p.Notes.All(x => L.Hand[x.Slot] == 1 && x.Tier == 1), "혼자 떨어진 입력 " + gap + ": 주손 검지 1키");
            else Check(Enumerable.Range(1, 39).All(i => L.Hand[p.Notes[i].Slot] != L.Hand[p.Notes[i - 1].Slot]), "2키기반 " + gap + ": 손 번갈아");
            Check(L.Hand[p.Notes[0].Slot] == 1, "2키기반 " + gap + ": 첫 음은 주손");
            CheckRest(p, o, "2key " + gap);
            Console.WriteLine(string.Format("  {0,4:F0}ms ({1,4:F0} BPM): {2}", gap * 1000, 60 / gap, Seq(p, 0, 8)));
        }

        Console.WriteLine("\n[4키기반 16비트 4구간: 박마다 오 중지→검지, 왼 중지→검지 (속도 ×4 맵도 같음)]");
        foreach (double mul in new[] { 1.0, 4.0 })
        {
            // 곡 262 BPM 16비트 (57.3ms). mul = 타일 BPM 배수 (CAT ROTATION처럼 SetSpeed ×4)
            double song = 262, gap = 60 / song / 4;
            var t = new TileData[66];
            for (int i = 0; i < t.Length; i++) t[i] = new TileData { EntryTime = (i - 1) * gap, HoldLength = -1, TapsNeeded = 1, Bpm = song * mul, SongBpm = song };
            var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000 };
            var p = Planner.Build(t, 1.0, false, L, o);
            Validate(p, 65, o, "16bit x" + mul);
            string m = Motions(p, 0, 8);
            Check(m.StartsWith("오[=] 오[P] 왼[2] 왼[E] 오[=] 오[P] 왼[2] 왼[E]"), "16비트 4구간 x" + mul + ": " + m);
            Check(p.Notes.Skip(1).Where((x, i) => i % 2 == 0).All(x => x.RollTail), "16비트 4구간 x" + mul + ": 손마다 둘째 음은 롤 꼬리");
            Check(p.MaxErrorMs < 0.01, "16비트 4구간 x" + mul + ": 오차 " + p.MaxErrorMs);
            CheckRest(p, o, "16bit x" + mul);
            Console.WriteLine("  타일 BPM ×" + mul + ": " + m + " · 최대 오차 " + p.MaxErrorMs.ToString("F1") + "ms");
        }

        Console.WriteLine("\n[큰 동타(5~6)가 이어지면 동타마다 손을 바꿔 한 손에 (네 손가락 + 엄지)]");
        foreach (int m in new[] { 5, 6 })
        {
            var tl = new List<TileData> { Tap(-0.3) };
            for (int b = 0; b < 8; b++) for (int k = 0; k < m; k++) tl.Add(Tap(b * 0.0714 + k * 0.0016));
            var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000 };
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, 8 * m, o, "big" + m);
            var hands = p.Strikes.Select(s => s.Hand).ToList();
            Check(p.Strikes.Count == 8 && p.Strikes.All(s => s.Notes.Count == m), "큰 동타 " + m + ": 동타마다 한 타격 " + p.Strikes.Count);
            Check(Enumerable.Range(1, hands.Count - 1).All(i => hands[i] != hands[i - 1]), "큰 동타 " + m + ": 손 번갈아");
            Check(p.Strikes.All(s => s.Notes.All(i => L.Hand[p.Notes[i].Slot] == s.Hand)), "큰 동타 " + m + ": 한 손에");
            Console.WriteLine("  " + m + "동타 71ms마다: " + Motions(p, 0, 3));
        }
    }

    // 한 손가락이 회복(사람 손가락 모델) 전에 다시 누르는 일이 없어야 한다 (같은 타격 안의 재입력 제외)
    static void CheckRest(Plan p, FingerOptions o, string name)
    {
        var last = new Dictionary<int, double>();
        int bad = 0; string first = null;
        foreach (var e in p.Events)
        {
            if (!e.Down) continue;
            double prev;
            if (last.TryGetValue(e.Slot, out prev) && e.Time - prev < o.RecoveryOf(L.Roles[e.Slot]) - 1e-6)
            {
                bad++;
                if (first == null) first = L.Label[e.Slot] + " " + ((e.Time - prev) * 1000).ToString("F1") + "ms at " + e.Time.ToString("F3") + " " + p.Notes[e.Note].Label;
            }
            last[e.Slot] = e.Time;
        }
        Check(bad == 0, name + " 한 손가락 빠른 재입력 " + bad + "번 (처음: " + first + ")");
    }

    // 곡 song BPM에서 박 위치(0박부터) → 타일 (1번 타일 = 0박)
    static TileData[] AtBeats(double song, List<double> beats)
    {
        var tl = new List<TileData> { new TileData { EntryTime = -1, HoldLength = -1, TapsNeeded = 1, Bpm = song, SongBpm = song } };
        foreach (double b in beats) tl.Add(new TileData { EntryTime = b * 60 / song, HoldLength = -1, TapsNeeded = 1, Bpm = song, SongBpm = song });
        return tl.ToArray();
    }

    static bool OnBeat(double beat, double q) { double x = beat / q; return ((long)Math.Round(x)) % 2 == 0; }

    // 피포피포(Neko Hacker, 230 BPM) 모양 (사용자 신고 2.9.2). 사용자 설정: 손속 1000/1000, 손가락 배수 2.33(140ms), 밖안, 동타 간격 12ms
    static void PipoTests()
    {
        Console.WriteLine("\n[피포피포 230 BPM: 느린 동타+1키는 2키기반, 동타가 이어지면 정박 오른손 · 엇박 왼손]");
        var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FingerRatio = 2.33, ChordGapSec = 0.012, ChordSpanSec = 0.036 };
        const double song = 230;
        double beatSec = 60 / song;

        // 1. 8분마다 1/12박(21.7ms) 짝(P) 또는 홑음(S), _ = 쉼. 짝은 앞뒤 간격(108.7ms 이상)보다 훨씬 좁아서 타법상 동타:
        //    2키기반 = 짝은 한 손 검지+중지(누르는 시각은 각자), 홑음은 반대 손 검지, 동작마다 손 번갈아.
        //    동타가 이어지면 정박(정수 박) 오른손 · 엇박(반 박) 왼손 — 쉼표 뒤에서도
        foreach (string pat in new[] { "PSPPSPPPPSPPSPPP", "P_SPPPSP_PPS" })
        {
            var beats = new List<double> { 0 };
            var acts = new List<Tuple<char, double>>();
            for (int k = 0; k < pat.Length; k++)
            {
                double t = 1 + k * 0.5;
                if (pat[k] == '_') continue;
                beats.Add(t);
                if (pat[k] == 'P') beats.Add(t + 1.0 / 12);
                acts.Add(Tuple.Create(pat[k], t));
            }
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            string name = "피포피포 느린 동타+1키 " + pat;
            Validate(p, beats.Count, o, name);
            Check(p.Rolls == 0 && p.Notes.All(x => x.Tier <= 2), name + ": 2키기반이어야 함 (롤 " + p.Rolls + ", 최대 " + p.Notes.Max(x => x.Tier) + "키)");
            Check(p.MaxErrorMs < 0.01, name + " 오차 " + p.MaxErrorMs);
            int i = 1, prevHand = -1;
            double prevT = double.NegativeInfinity;
            for (int k = 0; k < acts.Count; k++)
            {
                char kind = acts[k].Item1;
                double t = acts[k].Item2;
                Note a = p.Notes[i];
                int h = L.Hand[a.Slot];
                if (kind == 'P')
                {
                    Note b = p.Notes[i + 1];
                    var roles = new[] { L.Roles[a.Slot], L.Roles[b.Slot] }.OrderBy(r => r).ToArray();
                    Check(a.Chord >= 0 && a.Chord == b.Chord, name + " " + t + "박 짝이 동타로 안 묶임");
                    Check(L.Hand[b.Slot] == h && roles[0] == Role.Index && roles[1] == Role.Middle, name + " " + t + "박 짝: 한 손 검지+중지가 아님 " + L.Label[a.Slot] + " " + L.Label[b.Slot]);
                    Check(Math.Abs(b.Press - a.Press - beatSec / 12) < 1e-6, name + " " + t + "박 짝: 누르는 시각이 각자가 아님");
                    bool chain = (k > 0 && acts[k - 1].Item1 == 'P' && t - acts[k - 1].Item2 < 0.6) || (k + 1 < acts.Count && acts[k + 1].Item1 == 'P' && acts[k + 1].Item2 - t < 0.6);
                    if (chain) Check(h == (OnBeat(t, 0.5) ? 1 : 0), name + " " + t + "박 동타: " + (OnBeat(t, 0.5) ? "정박은 오른손" : "엇박은 왼손") + "이어야 함");
                    i += 2;
                }
                else
                {
                    Check(L.Roles[a.Slot] == Role.Index, name + " " + t + "박 홑음은 검지 " + L.Label[a.Slot]);
                    i++;
                }
                if (t - prevT < 0.6) Check(h != prevHand, name + " " + t + "박: 동작마다 손 번갈아");
                prevHand = h;
                prevT = t;
            }
            CheckRest(p, o, name);
            Console.WriteLine("  " + pat + ": " + Motions(p, 1, 12));
        }

        // 짝이 25ms보다 넓으면(27ms) 동타가 아니다 / 짝이 16분 흐름에 붙어 있으면(앞 간격 65ms < 짝×4) 동타가 아니다
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 6; k++) { beats.Add(1 + k * 0.5); beats.Add(1 + k * 0.5 + 0.027 / beatSec); }
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "pair27");
            Check(p.Notes.All(x => x.Chord < 0), "27ms 짝은 동타가 아님");
            beats = new List<double> { 0 };
            for (int k = 0; k < 8; k++) beats.Add(1 + k * 0.25);
            beats.Add(3.0 + 1.0 / 12);
            for (int k = 1; k < 5; k++) beats.Add(3.0 + k * 0.25);
            p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "pairInStream");
            Check(p.Notes.All(x => x.Chord < 0), "16분 흐름에 붙은 21.7ms 짝은 동타가 아님");
        }

        // 2. 빠른 동타+1키 (피포피포 12.3~15초): 1/24박(10.9ms) 동타 + 16분 홑음 → 지금처럼 롤 (약지+중지 → 검지), 짝마다 손 번갈아, 정박 오른손
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 8; k++) { double t = 2 + k * 0.5; beats.Add(t); beats.Add(t + 1.0 / 24); beats.Add(t + 0.25); }
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            string name = "피포피포 빠른 동타+1키";
            Validate(p, beats.Count, o, name);
            Check(p.Rolls == 8, name + " 롤 " + p.Rolls + " != 8");
            for (int k = 0; k < 8; k++)
            {
                Note a = p.Notes[1 + 3 * k], b = p.Notes[2 + 3 * k], s = p.Notes[3 + 3 * k];
                int h = L.Hand[a.Slot];
                var roles = new[] { L.Roles[a.Slot], L.Roles[b.Slot] }.OrderBy(r => r).ToArray();
                Check(L.Hand[b.Slot] == h && roles[0] == Role.Middle && roles[1] == Role.Ring, name + " 짝 " + k + " 약지+중지가 아님");
                Check(L.Hand[s.Slot] == h && L.Roles[s.Slot] == Role.Index && Math.Abs(s.Press - s.Time) < 1e-9, name + " 짝 " + k + " 1키는 같은 손 검지 제시간");
                Check(h == (k % 2 == 0 ? 1 : 0), name + " 짝 " + k + ": " + (k % 2 == 0 ? "정박 오른손" : "엇박 왼손"));
            }
            CheckRest(p, o, name);
            Console.WriteLine("  빠른 동타+1키: " + Motions(p, 1, 8));
        }

        // 3. 16분 동타 연속 (4키기반 구간의 동타 이어짐): 반 박 칸의 앞자리(x.0, x.5) 오른손, 뒷자리(x.25, x.75) 왼손
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 10; k++) { double t = 2 + k * 0.25; beats.Add(t); beats.Add(t + 1.0 / 24); }
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            string name = "피포피포 16분 동타 연속";
            Validate(p, beats.Count, o, name);
            for (int k = 0; k < 10; k++)
            {
                Note a = p.Notes[1 + 2 * k], b = p.Notes[2 + 2 * k];
                Check(L.Hand[a.Slot] == L.Hand[b.Slot], name + " " + k + " 동타가 한 손이 아님");
                Check(L.Hand[a.Slot] == (k % 2 == 0 ? 1 : 0), name + " " + k + ": " + (k % 2 == 0 ? "앞자리 오른손" : "뒷자리 왼손"));
            }
            CheckRest(p, o, name);
            Console.WriteLine("  16분 동타 연속: " + Motions(p, 1, 6));
        }

        // 4. 피포피포 4.30초: 느린 동타+1키(2키기반) 바로 뒤 16분 5연타 → 질주 5연타는 그대로 오 약중검 → 왼 중검
        //    (사용자 확인 2026-11-14: "4키 + 추가는 오른손 약지, 이어지면 오3 왼2 반복", 6·7·8연타도 그대로)
        {
            string pat = "PSPPSPPPPSPPSPPPPSPPSPPPPSPPSPP";   // 1.0 ~ 16.0박
            var beats = new List<double> { 0 };
            for (int k = 0; k < pat.Length; k++) { double t = 1 + k * 0.5; beats.Add(t); if (pat[k] == 'P') beats.Add(t + 1.0 / 12); }
            int first = beats.Count;   // 5연타 첫 음의 노트 번호 (0박 홑음이 노트 0)
            for (int k = 0; k < 5; k++) beats.Add(16.5 + k * 0.25);
            beats.Add(18.5); beats.Add(18.5 + 1.0 / 12); beats.Add(19.0);
            var tiles = AtBeats(song, beats);
            // 5연타는 일직선 질주: 속도 ×4로 16분이 180°가 되게 (꺾인 45°면 트릴)
            for (int i = first; i < first + 5; i++) tiles[i].Bpm = song * 4;
            var p = Planner.Build(tiles, 1.0, false, L, o);
            string name = "피포피포 4.30초 5연타";
            Validate(p, beats.Count, o, name);
            Check(Math.Abs(p.Notes[first].Time - 4.304) < 0.001, name + " 시각 " + p.Notes[first].Time.ToString("F3"));
            Check(p.Bursts == 1, name + " 질주 묶음 " + p.Bursts);
            string keys = string.Join(" ", Enumerable.Range(first, 5).Select(i => L.Label[p.Notes[i].Slot]));
            Check(keys == "BS = P 2 E", name + ": " + keys + " (기대 BS = P 2 E = 오 약중검 → 왼 중검)");
            Check(p.Notes.Take(first).All(x => x.Tier <= 2), name + ": 앞 구간은 2키기반");
            CheckRest(p, o, name);
            Console.WriteLine("  4.30초 5연타: " + Motions(p, p.Notes[first - 2].Strike, 5));
        }
    }

    // 박 위치에서 묶음 크기 size씩 자른 키 순서 (트릴 묶음 검사용)
    static List<string> GroupKeys(Plan p, int from, int count, int size)
    {
        var r = new List<string>();
        for (int g = 0; g * size < count; g++)
            r.Add(string.Join(" ", Enumerable.Range(from + g * size, Math.Min(size, count - g * size)).Select(i => L.Label[p.Notes[i].Slot])));
        return r;
    }

    // 각도 트릴 (사용자 규칙 2.9.2): 꺾인 각도로 공이 도는 빠른 홑음 연타는 박 나눔으로 3음/4음씩 묶어
    // 질주처럼 3·6·12 / 4·8·16키. 일직선(180°)은 질주, 동타는 동타 규칙. 사용자 설정(손속 1000, 배수 2.33, 밖안)
    static void TrillTests()
    {
        Console.WriteLine("\n[각도 트릴: 3음 = 3·6·12키, 4음 = 4·8·16키 (질주처럼 한 키씩, 박에 맞춰 묶음)]");
        var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FingerRatio = 2.33, ChordGapSec = 0.012, ChordSpanSec = 0.036 };

        // 230 BPM, 2박부터 4박 동안 박당 per음 (AtBeats는 기본 속도라 박당 4음 = 45°, 6음 = 30°, 8음 = 22.5° …)
        var cases = new[]
        {
            Tuple.Create(230.0, 4, 4, new[] { "= P 2 E" }),
            Tuple.Create(230.0, 6, 6, new[] { "BS = P", "1 2 E" }),
            Tuple.Create(230.0, 8, 8, new[] { "\\ BS = P", "Tab 1 2 E" }),
            Tuple.Create(230.0, 12, 12, new[] { "\\ BS =", "Tab 1 2", ". , P", "C Spc E" }),
            Tuple.Create(230.0, 16, 16, new string[0]),
            Tuple.Create(180.0, 6, 3, new[] { "E = P" }),   // 느린 셋잇단(55.6ms): 3키 = 왼 검지 → 오 중지·검지
        };
        foreach (var c in cases)
        {
            double song = c.Item1; int per = c.Item2, tier = c.Item3;
            int size = per % 3 == 0 ? 3 : 4;
            var beats = new List<double> { 0 };
            for (int k = 0; k < per * 4; k++) beats.Add(2 + k / (double)per);
            beats.Add(8);
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            string name = "트릴 " + song + " BPM 박당 " + per + "음";
            Validate(p, beats.Count, o, name);
            var run = Enumerable.Range(1, per * 4).Select(i => p.Notes[i]).ToList();
            Check(p.Trills == 1 && run.All(x => x.Trill && x.Tier == tier), name + ": 트릴 " + tier + "키여야 함 (" + run[0].Label + ")");
            Check(p.PatternPairs == 0 && p.Bursts == 0, name + ": 짝 타법·질주가 섞임");
            Check(p.MaxErrorMs < 0.01, name + " 오차 " + p.MaxErrorMs);
            Check(run.Select(x => x.Slot).Distinct().Count() == tier, name + ": 쓰는 키 " + run.Select(x => x.Slot).Distinct().Count() + " != " + tier);
            var groups = GroupKeys(p, 1, per * 4, size);
            for (int g = 0; g < groups.Count && c.Item4.Length > 0; g++)
                Check(groups[g] == c.Item4[g % c.Item4.Length], name + " 묶음 " + g + ": " + groups[g] + " (기대 " + c.Item4[g % c.Item4.Length] + ")");
            // 묶음 안은 한 손씩(3키는 왼1 오2), 6키부터는 묶음마다 손을 바꾼다. 첫 묶음(정박)은 오른손부터 (3키는 부손 1 → 주손 2)
            if (tier >= 6)
                for (int g = 0; g * size < run.Count; g++)
                {
                    var hands = run.Skip(g * size).Take(size).Select(x => L.Hand[x.Slot]).Distinct().ToList();
                    Check(hands.Count == 1 && hands[0] == (g % 2 == 0 ? 1 : 0), name + " 묶음 " + g + " 손");
                }
            CheckRest(p, o, name);
            Console.WriteLine(string.Format("  {0,-26} {1}", name + " (" + (60 / song / per * 1000).ToString("F1") + "ms)", string.Join(" | ", groups.Take(4))) + "  (" + run[0].Label + ")");
        }

        // 질주 ↔ 트릴: 같은 16분 5연타(앞뒤 쉼)라도 일직선(속도 ×4, 180°)이면 질주 5연타, 꺾이면(45°) 트릴 4음 4키
        {
            const double song = 230;
            var beats = new List<double> { 0 };
            for (int k = 0; k < 5; k++) beats.Add(2 + k * 0.25);
            beats.Add(4);
            var bent = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            var straightTiles = AtBeats(song, beats);
            for (int i = 1; i <= 5; i++) straightTiles[i].Bpm = song * 4;
            var straight = Planner.Build(straightTiles, 1.0, false, L, o);
            Validate(bent, beats.Count, o, "trill5 bent");
            Validate(straight, beats.Count, o, "trill5 straight");
            string kb = string.Join(" ", Enumerable.Range(1, 5).Select(i => L.Label[bent.Notes[i].Slot]));
            string ks = string.Join(" ", Enumerable.Range(1, 5).Select(i => L.Label[straight.Notes[i].Slot]));
            Check(bent.Trills == 1 && bent.Bursts == 0 && kb == "= P 2 E =", "꺾인 5연타는 트릴 4음 4키: " + kb);
            Check(straight.Bursts == 1 && straight.Trills == 0 && ks == "BS = P 2 E", "일직선 5연타는 질주: " + ks);
            Console.WriteLine("  16분 5연타: 꺾임(45°) 트릴 " + kb + " / 일직선(180°) 질주 " + ks);
        }

        // 트릴 중간의 동타는 동타 규칙 그대로 (트릴이 끊긴다): 32분 트릴 사이 1/24박 동타
        {
            const double song = 230;
            var beats = new List<double> { 0 };
            for (int k = 0; k < 8; k++) beats.Add(2 + k * 0.125);
            beats.Add(3.0); beats.Add(3.0 + 1.0 / 24);
            for (int k = 1; k < 8; k++) beats.Add(3 + k * 0.125);
            beats.Add(5);
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "trill+chord");
            Note a = p.Notes[9], b = p.Notes[10];
            Check(a.Chord >= 0 && a.Chord == b.Chord && !a.Trill && !b.Trill && L.Hand[a.Slot] == L.Hand[b.Slot], "트릴 사이 동타는 동타 (한 손): " + a.Label);
            Check(Enumerable.Range(1, 8).All(i => p.Notes[i].Trill) && Enumerable.Range(11, 7).All(i => p.Notes[i].Trill), "동타 앞뒤는 트릴");
            Console.WriteLine("  트릴 사이 동타: " + Motions(p, p.Notes[7].Strike, 5));
        }

        // 순환 방식도 같은 트릴 규칙 (박당 16음 16.3ms = 3680 BPM → 4음 16키, 타일 시각 그대로)
        {
            const double song = 230;
            var beats = new List<double> { 0 };
            for (int k = 0; k < 64; k++) beats.Add(2 + k / 16.0);
            beats.Add(8);
            var oc = new FingerOptions { Mode = InputMode.Cycle, Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FingerRatio = 2.33 };
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, oc);
            ValidateCycle(p, beats.Count, "cycleTrill");
            var run = Enumerable.Range(1, 64).Select(i => p.Notes[i]).ToList();
            Check(run.All(x => x.Trill && x.Tier == 16) && run.Select(x => x.Slot).Distinct().Count() == 16, "순환 트릴 16키: " + run[0].Label);
        }

        // 랜덤 4000타일, 각도 있음 (곡 200 BPM 기본 속도: 간격 = 각도. 같은 간격이 이어지는 꺾인 연타·동타·홀드·미드스핀 섞임)
        foreach (bool cycle in new[] { false, true })
        {
            var rnd = new Random(5); var tl = new List<TileData>(); double tt = -0.3;
            double[] gaps = { 0.15, 0.075, 0.0375, 0.05, 0.025, 0.01875, 0.0125, 0.004, 0.3 };
            double gap = 0.075;
            for (int i = 0; i < 4000; i++)
            {
                if (rnd.Next(6) == 0) gap = gaps[rnd.Next(gaps.Length)];   // 같은 간격이 몇 개씩 이어진다
                tt += gap;
                var td = new TileData { EntryTime = tt, HoldLength = -1, TapsNeeded = 1, Bpm = 200, SongBpm = 200 };
                if (rnd.Next(70) == 0) td.HoldLength = 1;
                if (rnd.Next(90) == 0) td.MidSpin = true;
                if (rnd.Next(150) == 0) td.TapsNeeded = 2 + rnd.Next(3);
                tl.Add(td);
            }
            var arr = tl.ToArray();
            for (int i = 1; i < arr.Length; i++) if (arr[i - 1].MidSpin) arr[i].EntryTime = arr[i - 1].EntryTime;
            var oo = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FingerRatio = 2.33, Mode = cycle ? InputMode.Cycle : InputMode.Tabeop };
            var p = Planner.Build(arr, 1.0, false, L, oo);
            if (cycle) ValidateCycle(p, p.Notes.Count, "trillRandomCycle");
            else { Validate(p, p.Notes.Count, oo, "trillRandom"); CheckSync(p, "랜덤 4000타일 각도 있음", false, 0.5); }
            Check(p.Trills > 0, "랜덤 각도 타일에 트릴이 없음");
            Console.WriteLine("  랜덤 각도 (" + (cycle ? "순환" : "타법") + "): " + p.Summary);
        }
    }

    // 다른 모드(KeyboardChatterBlocker)의 키 제한: 허용 목록에 없는 키를 배치에서 찾아낸다
    static void LimiterTests()
    {
        Console.WriteLine("\n[키 제한 파일 읽기 (KeyboardChatterBlocker Setting.json)]");
        const string json = "{ \"inputInterval\": 10, \"lang\": \"English\", \"ignoredAsyncKeys\": [], \"ignoredKeys\": [], \"enableKeyLimiter\": true,\n"
            + " \"keyLimiterProfiles\": [ { \"name\": \"Other\", \"isSelected\": false, \"allowedAsyncKeys\": [ 65, 66 ], \"allowedKeys\": [ 97 ] },\n"
            + " { \"name\": \"JipperResourcePack\", \"isSelected\": true, \"allowedAsyncKeys\": [ 9, 49, 50, 51, 80, 187, 8, 220, 32, 67, 190, 20, 162, 161, 119, 112, 21, 25 ], \"allowedKeys\": [ 9, 49 ] } ] }";
        var f = LimiterFile.Parse(json);
        Check(f.Enabled && f.ChatterMs == 10 && f.Profile == "JipperResourcePack" && f.AllowedVk.Count == 18, "limiter parse " + f.Enabled + " " + f.ChatterMs + " " + f.Profile + " " + f.AllowedVk.Count);

        // 기본 16키 배치: E , Enter Delete A Z가 허용 목록에 없다
        var miss = f.Missing(Make(16));
        Check(string.Join(" ", miss.OrderBy(x => x)) == string.Join(" ", new[] { "E", ",", "Ent", "Del", "A", "Z" }.OrderBy(x => x)), "limiter missing: " + string.Join(" ", miss));

        // 허용 키로만 만든 16키 배치 (Ctrl·Shift·한영·한자·CapsLock 이름도 읽힌다): 빠진 키 없음
        string err;
        var ok = Layout.Parse("Tab 1 2 3", "P = Backspace \\", "Space C", "Hangul .", "CapsLock LCtrl", "Hanja RShift", 16, out err);
        Check(ok != null && ok.Count == 16, "limiter layout " + err);
        if (ok != null)
        {
            Check(f.Missing(ok).Count == 0, "limiter 허용 배치인데 빠진 키: " + string.Join(" ", f.Missing(ok)));
            Console.WriteLine("  허용 배치: " + string.Join(" ", ok.Label) + " · 기본 배치에서 빠진 키: " + string.Join(" ", miss));
        }

        // 키 제한이 꺼져 있거나 선택된 프로필이 없으면 경고하지 않는다
        Check(!LimiterFile.Parse(json.Replace("\"enableKeyLimiter\": true", "\"enableKeyLimiter\": false")).Enabled, "limiter off");
        Check(!LimiterFile.Parse(json.Replace("\"isSelected\": true", "\"isSelected\": false")).Enabled, "limiter no profile");
        Check(!LimiterFile.Parse("").Enabled && LimiterFile.Parse("not json").Missing(Make(16)).Count == 0, "limiter empty");

        // 같은 키를 다시 누르는 가장 짧은 간격: 2키 교대 600 BPM이면 같은 키는 200ms마다
        var p = Planner.Build(Stream(600, 41), 1.0, false, Make(16), new FingerOptions());
        Check(Math.Abs(p.MinRepressMs - 200) < 0.01, "MinRepressMs " + p.MinRepressMs);

        // 채터 임계값 10ms: 재입력(같은 키를 한 타격 안에서 다시 누름)을 11ms 이상 벌린다. 입력 수·키 상태는 그대로.
        foreach (double bpm in new[] { 20000.0, 30000 })
        {
            var save = L; L = Make(16);
            var free = Planner.Build(Stream(bpm, 401), 1.0, false, L, new FingerOptions());
            var o = new FingerOptions { RepressSec = 0.011 };
            var q = Planner.Build(Stream(bpm, 401), 1.0, false, L, o);
            Check(free.MaxRounds > 1 && free.MinRepressMs < 10, "repress 기준 계획에 재입력이 있어야 함 " + free.MaxRounds + " " + free.MinRepressMs);
            Check(q.MinRepressMs >= 11 - 1e-6, bpm + " BPM 재입력 간격 " + q.MinRepressMs.ToString("F2") + "ms < 11ms");
            var down = new bool[L.Count]; int downs = 0; bool bad = false;
            foreach (var e in q.Events) { if (e.Down) { if (down[e.Slot]) bad = true; down[e.Slot] = true; downs++; } else { if (!down[e.Slot]) bad = true; down[e.Slot] = false; } }
            Check(!bad && downs == 400 && down.All(d => !d), bpm + " BPM 재입력 벌린 계획의 키 상태");
            Console.WriteLine(string.Format("  {0} BPM 재입력 ×{1}: 같은 키 최소 간격 {2:F1}ms → {3:F1}ms, 최대 오차 {4:F1}ms → {5:F1}ms", bpm, q.MaxRounds, free.MinRepressMs, q.MinRepressMs, free.MaxErrorMs, q.MaxErrorMs));
            L = save;
        }
    }

    static void CycleTests()
    {
        Console.WriteLine("\n[순환 방식: 타일마다 키 하나를 타일 시각 그대로, 2000 / 4000 / 8000 BPM부터 4 / 8 / 16키]");
        var o = new FingerOptions { Mode = InputMode.Cycle };
        foreach (double bpm in new[] { 300.0, 1000, 1999, 2000, 3000, 4000, 6000, 8000, 20000, 100000, 1000000 })
        {
            var p = Planner.Build(Stream(bpm, 201), 1.0, false, L, o);
            ValidateCycle(p, 200, "cycle" + bpm);
            int want = bpm >= 8000 ? 16 : bpm >= 4000 ? 8 : bpm >= 2000 ? 4 : 2;
            int used = p.Notes.Select(n => n.Slot).Distinct().Count();
            Check(used == want, "cycle" + bpm + " 키 수 " + used + " != " + want);
            // 사용자 규칙 2.9: 손마다 차례로 (주손 먼저) — want/2개씩 같은 손, 그다음 반대 손
            int per = want / 2;
            Check(Enumerable.Range(0, 200).All(i => L.Hand[p.Notes[i].Slot] == ((i / per) % 2 == 0 ? 1 : 0)), "cycle" + bpm + " 손마다 " + per + "개씩 차례로가 아님");
            Check(p.Notes[0].Slot == L.SlotOf[1, 0], "cycle" + bpm + " 주손 검지부터 (안밖)");
            Console.WriteLine(string.Format("  {0,8} BPM: {1,-6} {2}", bpm, Keys(p), string.Join(" ", p.Notes.Take(Math.Min(want, 16)).Select(n => L.Label[n.Slot]))));
        }

        // 밖안이면 손 안은 밖→안 (8키: 오 소약중검 → 왼 소약중검)
        {
            var p = Planner.Build(Stream(5000, 41), 1.0, false, L, new FingerOptions { Mode = InputMode.Cycle, Style = RollStyle.OutIn });
            ValidateCycle(p, 40, "cycleOutIn");
            string seq = string.Join(" ", p.Notes.Take(8).Select(n => L.Label[n.Slot]));
            Check(seq == "\\ BS = P Tab 1 2 E", "순환 밖안 8키: " + seq);
            Console.WriteLine("  밖안 8키: " + seq);
        }

        // 셋잇단 박자(24비트)는 3·6·12키
        foreach (var c in new[] { Tuple.Create(200.0, 3, "E = P"), Tuple.Create(400.0, 6, "BS = P 1 2 E") })
        {
            double song = c.Item1, g = 240.0 / (song * 24);
            var t = new TileData[61];
            for (int i = 0; i < t.Length; i++) t[i] = new TileData { EntryTime = (i - 1) * g, HoldLength = -1, TapsNeeded = 1, Bpm = song, SongBpm = song };
            var oc = new FingerOptions { Mode = InputMode.Cycle, Style = RollStyle.OutIn, Cycle4Bpm = 1000, Cycle8Bpm = 2000, Cycle16Bpm = 4000 };
            var p = Planner.Build(t, 1.0, false, L, oc);
            ValidateCycle(p, 60, "cycleTriple" + song);
            string seq = string.Join(" ", p.Notes.Skip(3).Take(c.Item2).Select(n => L.Label[n.Slot]));
            Check(p.Notes.Skip(2).Take(50).All(n => n.Tier == c.Item2), "순환 셋잇단 " + song + ": " + c.Item2 + "키여야 함 (" + p.Notes[10].Label + ")");
            string seq12 = string.Join(" ", p.Notes.Skip(2).Take(12).Select(n => L.Label[n.Slot]));
            Check(seq12.Contains(c.Item3), "순환 셋잇단 " + song + " 순서: " + seq12 + " (기대 " + c.Item3 + " 반복)");
            Console.WriteLine("  셋잇단 24비트 곡 " + song + " (" + (g * 1000).ToString("F1") + "ms): " + c.Item2 + "키 " + string.Join(" ", p.Notes.Take(9).Select(n => L.Label[n.Slot])));
        }

        // 순환 방식도 질주 묶음 규칙 (3연타 3 3)
        {
            var p = Planner.Build(BurstTiles(3, 0.0286, 0.057, 6), 1.0, false, L, new FingerOptions { Mode = InputMode.Cycle, Style = RollStyle.OutIn });
            ValidateCycle(p, 18, "cycleBurst");
            Check(p.Bursts == 6 && BurstKeysOf(p, 3, 0) == "BS = P" && BurstKeysOf(p, 3, 1) == "1 2 E", "순환 질주 3연타: " + BurstKeysOf(p, 3, 0) + " | " + BurstKeysOf(p, 3, 1));
        }

        // 배치에 키가 모자라면 있는 만큼만 (8키 배치로 16키 속도)
        {
            var save = L; L = Make(8);
            var p = Planner.Build(Stream(20000, 201), 1.0, false, L, o);
            ValidateCycle(p, 200, "cycle8layout");
            Check(p.Notes.Select(n => n.Slot).Distinct().Count() == 8, "cycle8layout 키 수");
            L = save;
        }

        // 왼손 주손
        {
            var p = Planner.Build(Stream(600, 21), 1.0, false, L, new FingerOptions { Mode = InputMode.Cycle, MainHand = 0 });
            ValidateCycle(p, 20, "cycleLeft");
            Check(p.Notes[0].Slot == L.SlotOf[0, 0], "cycleLeft 왼손 검지부터");
        }

        // 동시(0ms)·다중탭: 같은 시각에 서로 다른 키
        {
            var t = Stream(600, 11);
            t[5].TapsNeeded = 3;
            var p = Planner.Build(t, 1.0, false, L, o);
            ValidateCycle(p, 12, "cycleMultitap");
            var same = p.Notes.Where(n => n.Tile == 5).Select(n => n.Slot).ToList();
            Check(same.Count == 3 && same.Distinct().Count() == 3, "cycleMultitap 서로 다른 키");
        }

        // 홀드: 누르고 있는 키는 건너뛴다 (2키 구간에서 홀드가 길어도 끊기지 않음)
        {
            var t = Stream(600, 41);
            t[10].HoldLength = 1;
            for (int i = 11; i < t.Length; i++) t[i].EntryTime += 1.0;   // 홀드 1초
            var p = Planner.Build(t, 1.0, false, L, o);
            ValidateCycle(p, p.Notes.Count, "cycleHold");
            Check(p.Holds == 1, "cycleHold 홀드 수");
        }

        // 랜덤 5000타일 (홀드·미드스핀·다중탭 섞임), 레인 정렬 켬/끔
        foreach (bool sync in new[] { true, false })
        {
            var rnd = new Random(11); var tl = new List<TileData>(); double tt = -0.3;
            for (int i = 0; i < 5000; i++)
            {
                tt += new[] { 0.3, 0.15, 0.1, 0.05, 0.03, 0.02, 0.01, 0.006, 0.2, 0.002, 0.012 }[rnd.Next(11)];
                var td = new TileData { EntryTime = tt, HoldLength = -1, TapsNeeded = 1 };
                if (rnd.Next(60) == 0) td.HoldLength = 1;
                if (rnd.Next(80) == 0) td.MidSpin = true;
                if (rnd.Next(150) == 0) td.TapsNeeded = 2 + rnd.Next(3);
                tl.Add(td);
            }
            var arr = tl.ToArray();
            for (int i = 1; i < arr.Length; i++) if (arr[i - 1].MidSpin) arr[i].EntryTime = arr[i - 1].EntryTime;
            var p = Planner.Build(arr, 1.0, false, L, new FingerOptions { Mode = InputMode.Cycle, SyncRelease = sync });
            ValidateCycle(p, p.Notes.Count, "cycleRandom" + sync);
            Console.WriteLine("  랜덤 (레인 정렬 " + (sync ? "켬" : "끔") + "): " + p.Summary);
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
        CycleTests();
        LimiterTests();
        OutInTests();
        SimulTests();
        BurstTests();
        FingerRatioTests();
        PipoTests();
        TrillTests();
        Console.WriteLine(fails == 0 ? "\nALL OK" : "\n" + fails + " FAILS");
    }
}
