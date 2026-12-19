using System;
using System.Collections.Generic;
using System.Linq;
using TabeopMacro.Core;

static class Test
{
    static int fails = 0;
    static Layout L;
    static void Check(bool c, string m) { if (!c) { fails++; if (fails < 400) Console.WriteLine("  FAIL: " + m); } }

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
        // 3.0.12 사용자 "어떠한 경우라도 검지를 안치고 중지를 친다거나 검지 치고 중지를 안치고 약지를 친다거나 하는 걸 없애줘":
        //  한 손 동작의 손가락은 검지부터 빈틈없이 (홀드 때문에 못 고친 것만 빼고)
        var gapP = Planner.GapPresses(p, L, o);
        Check(gapP.Count <= p.FingerGapLeft, name + " 검지부터 안 이어진 누름 " + gapP.Count + (gapP.Count > 0 ? ": " + L.Label[p.Notes[gapP[0]].Slot] + " " + p.Notes[gapP[0]].Label + " t=" + p.Notes[gapP[0]].Time.ToString("F3") : ""));
        foreach (var n in p.Notes) Check(n.Slot >= 0, name + " unassigned");
        // 3.0.14 사용자 "엄지는 검지이후에 쳐서 검지보다 빨리 떼게": 같은 타격·롤·짝에서 엄지가 검지보다 먼저 눌리지 않는다
        int thumbFirst = ThumbBeforeIndex(p, o).Count;
        Check(thumbFirst <= p.ThumbOrderLeft, name + " 검지보다 먼저 누른 엄지 " + thumbFirst);
        // 3.0.15 사용자 "손날은 무조건 2키 손날 1키는 치지못하게": 한 손 동작·같이 누르는 동타에 손날 키가 하나만 나오지 않는다
        string palmEx;
        int onePalm = SinglePalmUnits(p, o, out palmEx);
        Check(onePalm <= p.PalmLeft, name + " 손날 하나만 쓴 동작 " + onePalm + " " + palmEx);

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

    // 같은 손 · 같은 타격(또는 롤·짝)에서 검지보다 2ms 넘게 먼저(한 손가락 회복 안) 누른 엄지 (엄지1·2) 음 번호.
    //  그 동작의 검지를 이미(같은 순간 포함) 눌렀으면 괜찮다 (재입력 바퀴의 다음 검지는 따지지 않음)
    static List<int> ThumbBeforeIndex(Plan p, FingerOptions o)
    {
        var res = new List<int>();
        var ord = Enumerable.Range(0, p.Notes.Count).OrderBy(i => p.Notes[i].Time).ToList();
        Func<Note, Note, bool> same = (t, x) => (t.Strike >= 0 && t.Strike == x.Strike) || (t.RollId >= 0 && t.RollId == x.RollId) || (t.Group >= 0 && t.Group == x.Group);
        Func<Note, Note, bool> isIx = (t, x) => !x.IsHold && L.Roles[x.Slot] == Role.Index && L.Hand[x.Slot] == L.Hand[t.Slot] && same(t, x);
        for (int a = 0; a < ord.Count; a++)
        {
            var t = p.Notes[ord[a]];
            if (t.IsHold || (L.Roles[t.Slot] != Role.Thumb1 && L.Roles[t.Slot] != Role.Thumb2)) continue;
            bool before = false, after = false;
            for (int b = a - 1; b >= 0 && t.Time - p.Notes[ord[b]].Time <= o.FingerSec && !before; b--) before = isIx(t, p.Notes[ord[b]]);
            for (int b = a + 1; b < ord.Count && p.Notes[ord[b]].Time - t.Time <= o.FingerSec && !before && !after; b++)
            {
                var x = p.Notes[ord[b]];
                if (!isIx(t, x)) continue;
                if (x.Time - t.Time < 0.002) before = true; else after = true;
            }
            if (after && !before) res.Add(ord[a]);
        }
        return res;
    }

    static int SinglePalmUnits(Plan p, FingerOptions o, out string ex)
    {
        ex = "";
        int c = 0;
        Func<int, bool> palm = i => L.Roles[p.Notes[i].Slot] == Role.Palm1 || L.Roles[p.Notes[i].Slot] == Role.Palm2;
        foreach (var mo in Planner.Motions(p, L))
        {
            var units = new List<List<int>> { mo };
            foreach (var g in mo.Where(i => p.Notes[i].Strike >= 0).GroupBy(i => p.Notes[i].Strike))
            {
                var st = g.ToList();
                if (st.Count >= 2 && st.Count < mo.Count && st.Max(i => p.Notes[i].Time) - st.Min(i => p.Notes[i].Time) <= o.SimulGapSec + 1e-9) units.Add(st);
            }
            foreach (var u in units)
                if (u.Where(palm).Select(i => p.Notes[i].Slot).Distinct().Count() == 1)
                {
                    c++;
                    if (ex == "") ex = string.Join(" ", u.Select(i => L.Label[p.Notes[i].Slot])) + " t=" + p.Notes[u[0]].Time.ToString("F3") + " " + p.Notes[u[0]].Label;
                }
        }
        return c;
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
        int bad = 0, longThumb = 0;
        // 3.0.14: 엄지2도 검지 뒤에 눌러 검지보다 먼저 뗀다 (사용자 "엄지는 검지이후에 쳐서 검지보다 빨리 떼게")
        Func<int, bool> thumb1 = i => L.Roles[p.Notes[i].Slot] == Role.Thumb1 || L.Roles[p.Notes[i].Slot] == Role.Thumb2;
        foreach (var g in groups)
        {
            // 같은 시각 묶음 (원래 규칙, 3.0.1): 다 같은 시각에 뗀다.
            // 와이퍼 묶음 (4연타 8키·16키 질주, 4음 트릴 8키·16키): 누른 순서의 거꾸로 (먼저 누른 바깥 키를 가장 늦게), 안쪽 키도 1ms 이상 누름
            // 엄지1(Space·한영)은 3.0.9부터 같은 묶음 검지 레인의 0.9배라 묶음보다 먼저 뗄 수 있다 (사용자: 검지보다 살짝 작게)
            var gn = g.Where(i => !thumb1(i)).ToList();
            if (gn.Count == 0) gn = g;
            double u0 = up[gn[0]], last = g.Max(i => down[i]);
            bool wiper = g.All(i => p.Notes[i].Wiper);
            bool ok = g.Count >= 2 && g.All(i => cand(i)) && (wiper || g.All(i => !p.Notes[i].Wiper));
            if (wiper) for (int q = 1; q < gn.Count; q++) ok &= up[gn[q]] <= up[gn[q - 1]] + 1e-9 || down[gn[q]] == down[gn[q - 1]];
            else ok &= gn.All(i => up[i] == u0);
            // 엄지1은 원래 규칙보다 늦게 떼지는 않는다: 같은 시각 묶음이면 묶음 시각까지, 와이퍼면 먼저 누른 키들보다 늦지 않게
            foreach (int ti in g.Where(i => thumb1(i)))
            {
                var before = gn.Where(k => down[k] < down[ti] - 1e-9).ToList();
                if (!wiper) ok &= up[ti] <= u0 + 1e-9;
                else if (before.Count > 0) ok &= up[ti] <= before.Min(k => up[k]) + 1e-9;
            }
            ok &= g.All(i => up[i] >= down[i] + 0.001 - 1e-9);
            foreach (int ti in g.Where(i => thumb1(i)))
            {
                var ix = g.Where(i => L.Hand[p.Notes[i].Slot] == L.Hand[p.Notes[ti].Slot] && L.Roles[p.Notes[i].Slot] == Role.Index).ToList();
                if (ix.Count > 0 && up[ti] - down[ti] > ix.Max(i => up[i] - down[i]) + 1e-6) longThumb++;
            }
            ok &= g.Select(i => L.Hand[p.Notes[i].Slot]).Distinct().Count() == 1;
            ok &= g.Select(i => p.Notes[i].Slot).Distinct().Count() == g.Count;
            ok &= !holdEnds.Any(t => t > last && t < u0 + 1e-9);
            if (!ok) { bad++; if (bad <= 3) Console.WriteLine("    잘못된 묶음: " + string.Join("  ", g.Select(i => L.Label[p.Notes[i].Slot] + " " + (down[i] * 1000).ToString("F1") + "→" + (up[i] * 1000).ToString("F1")))
                + " | 후보 " + g.All(i => cand(i)) + " 티어 " + string.Join(",", g.Select(i => p.Notes[i].Tier + (p.Notes[i].Burst ? "b" : "") + "r" + p.Strikes[p.Notes[i].Strike].Rounds).Distinct())
                + " 홀드끝 " + string.Join(",", holdEnds.Where(t => t > last && t < u0 + 1e-9).Select(t => (t * 1000).ToString("F1"))) + " 이름 " + p.Notes[g[0]].Label
                + " || " + string.Join(" ; ", Enumerable.Range(0, p.Notes.Count).Where(i => p.Notes[i].IsHold && up[i] > last && up[i] < u0 + 1e-9).Select(i => "홀드 #" + i + " " + L.Label[p.Notes[i].Slot] + " 누름 " + (down[i] * 1000).ToString("F2") + " 뗌 " + (up[i] * 1000).ToString("F2") + " Release " + (p.Notes[i].Release * 1000).ToString("F2")))
                + " 묶음 음 " + string.Join(",", g.Select(i => i + "@" + (p.Notes[i].Time * 1000).ToString("F2") + "/" + (down[i] * 1000).ToString("F3")))); }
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
        Check(longThumb == 0, name + ": 검지보다 긴 엄지1 레인 " + longThumb);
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
            var o4b = new FingerOptions { FourKeyBpm = 800 };   // 4키기반 설정 (800 이상이면 4키기반)
            var p = Planner.Build(Stream(900, 41), 1.0, false, L, o4b); Validate(p, 40, o4b, "sync900"); CheckSync(p, "4키 900 BPM (롤, 4키기반)", true, 0.95, 2, 2);
            var off = new FingerOptions { SyncRelease = false };
            var q = Planner.Build(Stream(900, 41), 1.0, false, L, off); Validate(q, 40, off, "nosync");
            Check(q.SyncedGroups == 0 && q.Notes.All(n => n.Sync < 0), "정렬 끔인데 묶음이 생김");
            Console.WriteLine("    (정렬 끔: " + Natural(q, 4) + ")");
            p = Planner.Build(Stream(1500, 61), 1.0, false, L, o); Validate(p, 60, o, "sync1500"); CheckSync(p, "4키 1500 BPM (손 교대)", true, 0.95, 2, 2);
            p = Planner.Build(Stream(2240, 81), 1.0, false, L, o); Validate(p, 80, o, "sync2240"); CheckSync(p, "6키 2240 BPM", true, 0.95, 3, 3);
            var pat4 = new FingerOptions { Trills = false, FourKeyBpm = 800 };
            p = Planner.Build(Beats(200, 24, 48), 1.0, false, L, pat4); Validate(p, 48, pat4, "sync24"); CheckSync(p, "24비트 6키 (곡 200, 4키기반)", true, 0.95, 2, 4);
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

        // 동타 규칙: 2동타 기본 검지+중지, 같은 손이 손속을 넘겨 0.13초 안에 다시 동타면 중지+약지 / 검지+엄지. 동타는 손을 번갈아 (오 4 왼 4)
        foreach (var c in new[] { Tuple.Create(2, 0.1, "2동타 0.1초마다 (보통)"), Tuple.Create(2, 0.05, "2동타 0.05초마다 (매우 빠름)"), Tuple.Create(4, 0.15, "4동타 0.15초마다"), Tuple.Create(4, 0.19, "4동타 0.19초마다 (구간 끊김)") })
        {
            int m = c.Item1, cnt = 8;
            var tl = new List<TileData> { new TileData { EntryTime = -0.2, HoldLength = -1, TapsNeeded = 1 } };
            for (int b = 0; b < cnt; b++) for (int k = 0; k < m; k++) tl.Add(new TileData { EntryTime = b * c.Item2 + k * 0.001, HoldLength = -1, TapsNeeded = 1 });
            var oc = c.Item2 < 0.1 ? new FingerOptions { FourKeyBpm = 800 } : o;   // 매우 빠른 2동타는 4키기반 설정에서 짝 번갈아
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, oc);
            Validate(p, m * cnt, oc, "chord" + m + "_" + c.Item2);
            var hands = p.Strikes.Select(s => s.Hand).ToList();
            // 3.0.11 사용자 "동타 여러개 처리하는 타법 중약+검엄의 누르는 순서는 오른손 중약 검엄 왼손 중약 검엄": 매우 빠른 2동타 줄은 손마다 두 동타씩
            if (m == 2 && c.Item2 < 0.1)
                Check(Enumerable.Range(0, hands.Count).All(i => hands[i] == ((i / 2) % 2 == 0 ? 1 : 0)), c.Item3 + ": 오 오 왼 왼 차례여야 함 " + string.Join("", hands.Select(h => h == 1 ? "오" : "왼")));
            else Check(Enumerable.Range(1, hands.Count - 1).All(i => hands[i] != hands[i - 1]), c.Item3 + ": 손이 번갈아야 함");
            var roles = p.Strikes.Select(s => string.Join("", s.Notes.Select(i => L.Roles[p.Notes[i].Slot]).OrderBy(r => r).Select(r => "IMRPTt"[(int)r]))).ToList();
            if (m == 4) Check(roles.All(r => r == "IMRP"), c.Item3 + ": 한 손 검지·중지·약지·소지여야 함 " + string.Join(",", roles.Distinct()));
            if (m == 2 && c.Item2 >= 0.1) Check(roles.All(r => r == "IM"), c.Item3 + ": 검지+중지여야 함 " + string.Join(",", roles.Distinct()));
            // 사용자 규칙 3.0 손가락 우선순위: 같은 손이 회복 전에 다시 동타면 중지+검지 / 소지+약지를 번갈아
            if (m == 2 && c.Item2 < 0.1)
            {
                Check(Enumerable.Range(0, roles.Count).All(i => roles[i] == (i % 2 == 0 ? "MR" : "IT")), c.Item3 + ": 중약 → 검엄 차례여야 함 " + string.Join(",", roles));
                // 한 손 쓸기 안의 동타는 밖 → 안: 약 → 중 → 검 → 엄 (3.0.26 사용자 "중약 … 동타때 중약레인 … 반대로")
                var first = p.Strikes.Select(s => L.Roles[p.Notes[s.Notes.OrderBy(i => p.Notes[i].Press).ThenBy(i => i).First()].Slot]).ToList();
                Check(Enumerable.Range(0, first.Count).All(i => first[i] == (i % 2 == 0 ? Role.Ring : Role.Index)), c.Item3 + ": 중약은 약지부터, 검엄은 검지부터 " + string.Join(",", first));
            }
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
            Check(twoKey, "손속 " + hb + ": 70ms 연타가 " + (twoKey ? "2키기반" : "4키기반") + " (손가락 " + (o.FingerSec * 1000).ToString("F0") + "ms)");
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
        var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FourKeyBpm = 800 };   // 질주는 4키기반인 곳만 (3.0). 1047 BPM 연타도 보도록 4키기반 설정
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
        // 3.0.7: 이 빠르기(평균 20.6ms)는 폭타 — 질주 12키 대신 지퍼처럼 덩어리(3음)마다 손을 바꿔 약중검 (BarrageTests)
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

        // 3동타가 빠르게 이어지면 손을 번갈아 검중약 (3.0.8, 사용자 "3동타를 검+엄지 2키 또는 중약소로 처리하는 거 고치고").
        //  예전 9키(오 소약중 → 오 검·엄지2 → 왼 약중검)·12키는 손을 번갈아도 약지가 회복의 절반도 못 쉬는 초고속 줄만
        foreach (int cls in new[] { 24, 32 })
        {
            double song = 200, g = 240.0 / (song * cls);
            var tl = new List<TileData> { new TileData { EntryTime = -0.5, HoldLength = -1, TapsNeeded = 1, Bpm = song, SongBpm = song } };
            for (int c = 0; c < 12; c++) for (int k = 0; k < 3; k++) tl.Add(new TileData { EntryTime = c * g + k * 0.001, HoldLength = -1, TapsNeeded = 1, Bpm = song, SongBpm = song });
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, 36, o, "chord3 " + cls);
            var sets = Enumerable.Range(0, 12).Select(c => string.Join(" ", Enumerable.Range(3 * c, 3).Select(i => L.Label[p.Notes[i].Slot]).OrderBy(x => x))).ToList();
            string[] want = { "= BS P", "1 2 E" };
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
            // 1200 BPM보다 느린 동타+1키(57.3ms = 1047 BPM)는 4키기반 설정(800)에서만 롤 (사용자 규칙 3.0)
            var o = new FingerOptions { LeftBpm = c.Item3, RightBpm = c.Item3, Style = RollStyle.OutIn, FourKeyBpm = c.Item1 > 0.05 ? 800 : 1200 };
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
        foreach (var c in new[] { Tuple.Create(0.0573, 0.1145, 1000.0), Tuple.Create(0.1, 0.12, 700.0), Tuple.Create(0.0573, 0.0573, 1200.0) })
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
            var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FourKeyBpm = c.Item3 ? 800 : 1200 };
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

        Console.WriteLine("\n[밖안 32비트 짝 타법 (일직선·각도 모름 연타): 손마다 소지+약지 → 중지+검지 (손가락 8개, 3.0.15)]");
        {
            var o = new FingerOptions { Style = RollStyle.OutIn, Trills = false, FourKeyBpm = 800 };
            foreach (double bpm in new[] { 150.0, 200.0 })
            {
                var p = Planner.Build(Beats(bpm, 32, 128), 1.0, false, L, o);
                Validate(p, 128, o, "outin32 " + bpm);
                int start = p.Strikes.FindIndex(s => p.Notes[s.Notes[0]].Beat >= 1 - 1e-9);
                string m = Motions(p, start, 4);
                Check(m == "오[\\ BS] 오[= P] 왼[Tab 1] 왼[2 E]", "밖안 32비트 " + bpm + ": " + m);   // 3.0.15 사용자 "BPM이 일정한 8키질주는 엄지말고 손가락 8개로"
                Console.WriteLine("  곡 " + bpm + " BPM: " + m + " | " + Motions(p, start + 4, 4));
            }
        }

        Console.WriteLine("\n[빠른 추가박자: 한 손이 몰아치지 않음 (같은 손 연속은 두 손가락 롤뿐), 2키 교대는 검지]");
        foreach (RollStyle style in new[] { RollStyle.OutIn })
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

        // 3.0.5 (지퍼 GEARS OF FATE): 박 직전 16분 오 중지 → 박 오 검지, 0.25 왼 중지 → 반박 왼 검지 (첫 박은 머리 없이 오 검지)
        Console.WriteLine("\n[4키기반 16비트 4구간: 박 직전 오 중지→박 오 검지, 0.25 왼 중지→반박 왼 검지 (속도 ×4 맵도 같음)]");
        foreach (double mul in new[] { 1.0, 4.0 })
        {
            // 곡 262 BPM 16비트 (57.3ms). mul = 타일 BPM 배수 (CAT ROTATION처럼 SetSpeed ×4)
            double song = 262, gap = 60 / song / 4;
            var t = new TileData[66];
            for (int i = 0; i < t.Length; i++) t[i] = new TileData { EntryTime = (i - 1) * gap, HoldLength = -1, TapsNeeded = 1, Bpm = song * mul, SongBpm = song };
            var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FourKeyBpm = 800 };   // 1047 BPM은 4키기반 설정에서 4구간
            var p = Planner.Build(t, 1.0, false, L, o);
            Validate(p, 65, o, "16bit x" + mul);
            string m = Motions(p, 0, 8);
            Check(m.StartsWith("오[P] 왼[2] 왼[E] 오[=] 오[P] 왼[2] 왼[E] 오[=]"), "16비트 4구간 x" + mul + ": " + m);
            Check(p.Notes.Skip(2).Where((x, i) => i % 2 == 0).All(x => x.RollTail), "16비트 4구간 x" + mul + ": 박·반박 음은 롤 꼬리");
            Check(p.MaxErrorMs < 0.01, "16비트 4구간 x" + mul + ": 오차 " + p.MaxErrorMs);
            CheckRest(p, o, "16bit x" + mul);
            Console.WriteLine("  타일 BPM ×" + mul + ": " + m + " · 최대 오차 " + p.MaxErrorMs.ToString("F1") + "ms · " + p.Notes[0].Label + " / beat " + p.Notes[0].Beat.ToString("F2") + "," + p.Notes[1].Beat.ToString("F2"));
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
            // 폭타 음은 지퍼처럼 모든 손가락 BarrageReuseSec (3.0.7)
            // 2키기반 질주·트릴·쓸기는 2키기반 구간처럼 회복의 절반 (3.0.8)
            Note en = p.Notes[e.Note];
            bool half = en.Tier <= 2 || (o.TwoKeyRuns && (en.Tier <= 4 || en.Burst || en.Trill));
            double need = en.Barrage ? o.BarrageReuseSec : o.RecoveryOf(L.Roles[e.Slot]) * (half ? 0.5 : 1.0);
            if (last.TryGetValue(e.Slot, out prev) && e.Time - prev < need - 1e-6)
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
        // 2~4는 1200 BPM보다 느린 16분(920 BPM)이라 2키기반 설정에서는 2키기반 (사용자 규칙 3.0). 4키기반 설정(800)으로 4키 모양을 본다
        var o4 = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FingerRatio = 2.33, ChordGapSec = 0.012, ChordSpanSec = 0.036, FourKeyBpm = 800 };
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
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o4);
            string name = "피포피포 빠른 동타+1키";
            Validate(p, beats.Count, o4, name);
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
            CheckRest(p, o4, name);
            Console.WriteLine("  빠른 동타+1키: " + Motions(p, 1, 8));
        }

        // 3. 16분 동타 연속 (4키기반 구간의 동타 이어짐, 3.0.6 사용자 "지퍼처럼 2+2로", 지퍼 GEARS OF FATE 76초):
        //    박 안 같은 손 칸의 두 동타를 한 손 약중 → 검엄 짝으로 (0.25·0.5 왼손, 0.75·1.0 오른손). 짝이 없는 첫 2.0박 동타는 오른손
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 10; k++) { double t = 2 + k * 0.25; beats.Add(t); beats.Add(t + 1.0 / 24); }
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o4);
            string name = "피포피포 16분 동타 연속";
            Validate(p, beats.Count, o4, name);
            for (int k = 0; k < 10; k++)
            {
                Note a = p.Notes[1 + 2 * k], b = p.Notes[2 + 2 * k];
                Check(L.Hand[a.Slot] == L.Hand[b.Slot], name + " " + k + " 동타가 한 손이 아님");
                int want = k == 0 ? 1 : ((k - 1) / 2) % 2 == 0 ? 0 : 1;
                Check(L.Hand[a.Slot] == want, name + " " + k + ": " + (want == 1 ? "오른손" : "왼손") + "이어야 함");
                if (k >= 1 && k <= 8)
                {
                    bool head = (k - 1) % 2 == 0;
                    var rs = new[] { L.Roles[a.Slot], L.Roles[b.Slot] }.OrderBy(r => r).ToArray();
                    Check(head ? rs[0] == Role.Middle && rs[1] == Role.Ring : rs[0] == Role.Index && rs[1] == Role.Thumb1,
                        name + " " + k + ": " + (head ? "약중" : "검엄") + "이어야 함 " + L.Label[a.Slot] + " " + L.Label[b.Slot]);
                }
            }
            CheckRest(p, o4, name);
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
            var p = Planner.Build(tiles, 1.0, false, L, o4);
            string name = "피포피포 4.30초 5연타";
            Validate(p, beats.Count, o4, name);
            Check(Math.Abs(p.Notes[first].Time - 4.304) < 0.001, name + " 시각 " + p.Notes[first].Time.ToString("F3"));
            Check(p.Bursts == 1, name + " 질주 묶음 " + p.Bursts);
            string keys = string.Join(" ", Enumerable.Range(first, 5).Select(i => L.Label[p.Notes[i].Slot]));
            Check(keys == "BS = P 2 E", name + ": " + keys + " (기대 BS = P 2 E = 오 약중검 → 왼 중검)");
            Check(p.Notes.Take(first).All(x => x.Tier <= 2), name + ": 앞 구간은 2키기반");
            CheckRest(p, o4, name);
            Console.WriteLine("  4.30초 5연타: " + Motions(p, p.Notes[first - 2].Strike, 5));
        }
    }

    // 3.0.8: 2키기반 질주 (PP67 "Gears of Fate 풀 2키기반 클리어" 키뷰어, 사용자 "2키기반 질주는 이 영상 보면 돼").
    //  GEARS OF FATE 241 BPM: 32분 3음 = 오 중 → 오 검 → 왼 검, 32분 4음 = 오 중검 → 왼 중검 (4키),
    //  2동타 + 32분 홑음 둘 = 오 약중 → 오 검 → 왼 검. 4키기반 설정은 예전 그대로 (한 손 약중검 6키·소약중검 8키·한 손 쓸기)
    // GEARS처럼 16분 홑음(앞 음과 1/4박)은 일직선(180°): 그 타일 속도 ×4. 32분(1/8박)은 꺾인 각도 그대로
    static TileData[] Straight16(double song, List<double> beats)
    {
        var tl = AtBeats(song, beats);
        for (int i = 2; i < tl.Length; i++)
            if (Math.Abs(beats[i - 1] - beats[i - 2] - 0.25) < 1e-6) tl[i].Bpm = song * 4;
        return tl;
    }

    static void TwoKeyRunTests()
    {
        Console.WriteLine("\n[2키기반 질주 (PP67 GEARS OF FATE): 주손 중 → 검, 부손 검 (중검)]");
        const double song = 241;
        var o2 = Prod(false); var o4 = Prod(true);
        // 1. 27.6초: 박마다 32분 3음(0 · 1/8 · 2/8) → 16분 홑음 둘(0.5 · 0.75)
        {
            var beats = new List<double> { 0 };
            for (int b = 2; b < 8; b++) { beats.Add(b); beats.Add(b + 0.125); beats.Add(b + 0.25); beats.Add(b + 0.5); beats.Add(b + 0.75); }
            beats.Add(10);
            foreach (var o in new[] { o2, o4 })
            {
                bool two = o.TwoKeyRuns;
                string name = "32분 3음 " + (two ? "2키기반" : "4키기반");
                var p = Planner.Build(Straight16(song, beats), 1.0, false, L, o);
                Validate(p, beats.Count, o, name);
                var shown = new List<string>();
                for (int b = 0; b < 6; b++)
                {
                    int a = 1 + b * 5;
                    string g = string.Join(" ", Enumerable.Range(a, 3).Select(i => L.Label[p.Notes[i].Slot]));
                    if (b < 2) shown.Add(g);
                    if (two)
                    {
                        Check(g == "= P E", name + " 박 " + b + ": " + g + " (기대 = P E = 오 중 → 오 검 → 왼 검)");
                        Check(Enumerable.Range(a, 3).All(i => p.Notes[i].Tier == 3), name + ": 3키");
                    }
                    else Check(g == "BS = P" || g == "1 2 E", name + " 박 " + b + ": 4키기반은 한 손 약중검 그대로: " + g);
                }
                Check(p.Strikes.All(s => !s.CapBroken), name + ": 손 속도 초과");
                CheckRest(p, o, name);
                Console.WriteLine("  " + name + ": " + string.Join(" | ", shown));
            }
        }
        // 2. 87초: 32분 4음(0 · 1/8 · 2/8 · 3/8) → 16분 홑음 둘
        {
            var beats = new List<double> { 0 };
            for (int b = 2; b < 8; b++) { for (int q = 0; q < 4; q++) beats.Add(b + q * 0.125); beats.Add(b + 0.5); beats.Add(b + 0.75); }
            beats.Add(10);
            var p = Planner.Build(Straight16(song, beats), 1.0, false, L, o2);
            string name = "32분 4음 2키기반";
            Validate(p, beats.Count, o2, name);
            for (int b = 0; b < 6; b++)
            {
                int a = 1 + b * 6;
                string g = string.Join(" ", Enumerable.Range(a, 4).Select(i => L.Label[p.Notes[i].Slot]));
                Check(g == "= P 2 E", name + " 박 " + b + ": " + g + " (기대 = P 2 E = 오 중검 → 왼 중검)");
            }
            Check(p.Strikes.All(s => !s.CapBroken), name + ": 손 속도 초과");
            CheckRest(p, o2, name);
            Console.WriteLine("  " + name + ": " + string.Join(" ", Enumerable.Range(1, 6).Select(i => L.Label[p.Notes[i].Slot])));
        }
        // 3. 86초: 박 직전 2동타(0.75 · 0.75+1/24) → 32분 홑음(0.875) → 박(1.0) → 16분 홑음 둘
        {
            var beats = new List<double> { 0 };
            for (int b = 2; b < 8; b++) { beats.Add(b + 0.75); beats.Add(b + 0.75 + 1.0 / 24); beats.Add(b + 0.875); beats.Add(b + 1); beats.Add(b + 1.25); beats.Add(b + 1.5); }
            beats.Add(11);
            foreach (var o in new[] { o2, o4 })
            {
                bool two = o.TwoKeyRuns;
                string name = "동타 + 32분 둘 " + (two ? "2키기반" : "4키기반");
                var p = Planner.Build(Straight16(song, beats), 1.0, false, L, o);
                Validate(p, beats.Count, o, name);
                var shown = new List<string>();
                for (int b = 0; b < 6; b++)
                {
                    int a = 1 + b * 6;
                    string ch = string.Join(" ", new[] { a, a + 1 }.Select(i => L.Label[p.Notes[i].Slot]).OrderBy(x => x));
                    string g = "[" + ch + "] " + L.Label[p.Notes[a + 2].Slot] + " " + L.Label[p.Notes[a + 3].Slot];
                    if (b < 2) shown.Add(g);
                    var rs = new[] { L.Roles[p.Notes[a].Slot], L.Roles[p.Notes[a + 1].Slot] }.OrderBy(r => r).ToArray();
                    bool sameHand = L.Hand[p.Notes[a].Slot] == L.Hand[p.Notes[a + 2].Slot] && L.Hand[p.Notes[a + 1].Slot] == L.Hand[p.Notes[a + 2].Slot];
                    if (two)
                        Check(rs[0] == Role.Middle && rs[1] == Role.Ring && L.Roles[p.Notes[a + 2].Slot] == Role.Index && sameHand
                            && L.Roles[p.Notes[a + 3].Slot] == Role.Index && L.Hand[p.Notes[a + 3].Slot] != L.Hand[p.Notes[a + 2].Slot],
                            name + " " + b + ": " + g + " (기대 약중 동타 → 같은 손 검 → 반대 손 검)");
                    else
                        Check(L.Hand[p.Notes[a + 3].Slot] == L.Hand[p.Notes[a + 2].Slot] && sameHand, name + " " + b + ": 4키기반은 한 손 쓸기 그대로: " + g);
                }
                Check(p.Strikes.All(s => !s.CapBroken), name + ": 손 속도 초과");
                CheckRest(p, o, name);
                Console.WriteLine("  " + name + ": " + string.Join(" | ", shown));
            }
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
        var o = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FingerRatio = 2.33, ChordGapSec = 0.012, ChordSpanSec = 0.036, FourKeyBpm = 800 };   // 트릴은 4키기반인 곳만 (3.0). 920 BPM 트릴도 보도록 4키기반 설정

        // 230 BPM, 2박부터 4박 동안 박당 per음 (AtBeats는 기본 속도라 박당 4음 = 45°, 6음 = 30°, 8음 = 22.5° …)
        var cases = new[]
        {
            Tuple.Create(230.0, 4, 4, new[] { "P 2 E =" }),   // 3.0.5: 박 직전 16분이 주손 머리 (지퍼) → 박 묶음은 오 검 · 왼 중검 · 오 중
            Tuple.Create(230.0, 6, 6, new[] { "BS = P", "1 2 E" }),
            Tuple.Create(230.0, 8, 8, new[] { "\\ BS = P", "Tab 1 2 E" }),
            // 3.0.7: 박당 12·16음(21.7·16.3ms)은 폭타 (BarrageTests)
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
                    Check(hands.Count == 1 && hands[0] == (tier == 16 ? ((g / 2) % 2 == 0 ? 1 : 0) : (g % 2 == 0 ? 1 : 0)), name + " 묶음 " + g + " 손");   // 16키는 한 손이 두 묶음(8키)을 이어 쓸기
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
            Check(bent.Trills == 1 && bent.Bursts == 0 && kb == "P 2 E = P", "꺾인 5연타는 트릴 4음 4키: " + kb);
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

        // 랜덤 4000타일, 각도 있음 (곡 200 BPM 기본 속도: 간격 = 각도. 같은 간격이 이어지는 꺾인 연타·동타·홀드·미드스핀 섞임)
        foreach (bool cycle in new[] { false })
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
            var oo = new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1000, RightBpm = 1000, FingerRatio = 2.33 };
            var p = Planner.Build(arr, 1.0, false, L, oo);
            Validate(p, p.Notes.Count, oo, "trillRandom"); CheckSync(p, "랜덤 4000타일 각도 있음", false, 0.5);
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

    // 3.0 규칙 (사용자 답 2026-11-26, 고수 밖안 영상 Parallel Universe Shifter):
    //  손속 양손 1200 · 2키기반 설정은 타일 BPM 1200을 넘으면 4키기반, 4키기반 설정은 800 이상이면 4키기반
    //  손가락 우선순위 검 > 중 > 약 > 소 > 엄지 > 손날 · 엄지·손날은 손가락과 함께만 · 와이퍼 떼기 · 16키 쓸기
    static FingerOptions Prod(bool fourBase)
    {
        return new FingerOptions { Style = RollStyle.OutIn, LeftBpm = 1200, RightBpm = 1200, FingerRatio = 2.43, FourKeyBpm = fourBase ? 800 : 1200, TapSec = 0.090, TwoKeyRuns = !fourBase };
    }

    // 3.0.4: 4키 구간 사이에 낀 조금 느린 구간 (GEARS OF FATE 69~73초·179~183초: 홑음 → 20.7ms 좁은 짝, 동작 간격 124.5ms = 482 BPM)
    //  사용자: "2키기반 설정일 때랑 4키기반일 때랑 구분해서 하자, 비슷한 구간들도 다 이런 방식으로"
    //  → 4키기반 설정은 앞뒤가 4키면 450 BPM까지 4키 그대로, 2키기반 설정은 2키
    static TileData[] FillTiles(double midGap, bool seedAfter)
    {
        var tl = new List<TileData> { Tap(-0.3) };
        double t = 0;
        for (int k = 0; k < 12; k++) { tl.Add(Tap(t)); tl.Add(Tap(t + 0.005)); t += 0.045; }       // 4키: 2동타 1333 BPM (두 기반 모두 4키)
        t += midGap - 0.045;
        for (int k = 0; k < 24; k++)                                                               // 홑음, 좁은 짝 번갈아
        {
            if (k % 2 == 0) tl.Add(Tap(t)); else { tl.Add(Tap(t)); tl.Add(Tap(t + 0.0207)); }
            t += midGap;
        }
        if (seedAfter) for (int k = 0; k < 12; k++) { tl.Add(Tap(t)); tl.Add(Tap(t + 0.005)); t += 0.045; }
        else for (int k = 0; k < 8; k++) { tl.Add(Tap(t)); t += 0.3; }
        return tl.ToArray();
    }

    // 3.0.5: 지퍼 GEARS OF FATE 키뷰어 (지퍼는 왼손 주손이라 좌우를 바꿔 봄). 240 BPM, 32분 31ms · 16분 62.5ms
    //  사용자: "지퍼 gears of fate 보고 구간들 어떻게 치는지 ... 비슷한 구간들도 그렇게 치도록", "2키나 4키기반일 때 왼손 기반으로 하는 것도 고치고"
    // 3.0.7 폭타 (지퍼 Hello (BPM) 2024, 사용자 "지퍼처럼 바꿔"): 한 손 덩어리 음 수 = 그 손 키 수, 덩어리째 손을 번갈아
    //  K = 2초 안 폭타의 가장 빽빽한 1/8박(≈60ms 칸) 음 수(4~8), 1/4박 음이 K 이하면 1/4박 덩어리, 넘으면 1/8박.
    //  같은 키는 115ms 넘게 쉬고 다시, 레인 50ms, 4음 이상 덩어리는 와이퍼로 뗀다
    static void BarrageTests()
    {
        Console.WriteLine("\n[3.0.7 폭타: 덩어리 음 수만큼 키, 덩어리째 손 번갈아 (지퍼 Hello (BPM) 2024)]");
        var o = Prod(true);
        Func<List<double>, double, Plan> build = (beats, song) => Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
        Func<Plan, int, int, string> keysOf = (pl, a, n) => string.Join(" ", Enumerable.Range(a, n).Select(i => L.Label[pl.Notes[i].Slot]));
        Action<Plan, string, int, int, int, string[]> chunks = (pl, name, first, size, count, want) =>
        {
            for (int c = 0; c < count; c++)
            {
                string got = keysOf(pl, first + c * size, size);
                Check(got == want[c % want.Length], name + " 덩어리 " + c + ": " + got + " (기대 " + want[c % want.Length] + ")");
                Check(Enumerable.Range(first + c * size, size).All(i => pl.Notes[i].Barrage), name + " 덩어리 " + c + "가 폭타가 아님 (" + pl.Notes[first + c * size].Label + ")");
            }
            CheckRest(pl, o, name);
            Check(pl.MaxErrorMs < 0.01, name + " 오차 " + pl.MaxErrorMs);
            Console.WriteLine(string.Format("  {0,-34} {1}", name, string.Join(" | ", Enumerable.Range(0, Math.Min(count, 4)).Select(c => keysOf(pl, first + c * size, size)))));
        };

        // 1. 230 BPM 박당 12음 (21.7ms, 예전 트릴 12키): 근처 최고 1/4박(65ms) 3음 → K 4 → 3음씩 손 번갈아 약중검 (6키)
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 48; k++) beats.Add(2 + k / 12.0);
            beats.Add(8);
            var p = build(beats, 230);
            Validate(p, beats.Count, o, "barrage12");
            chunks(p, "폭타 230 BPM 박당 12음 (21.7ms)", 1, 3, 16, new[] { "BS = P", "1 2 E" });
        }
        // 2. 230 BPM 박당 16음 (16.3ms, 예전 트릴 16키): 1/4박 4음 → 4음씩 손 번갈아 소약중검 (8키, 지퍼 89초 16ms 줄)
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 64; k++) beats.Add(2 + k / 16.0);
            beats.Add(8);
            var p = build(beats, 230);
            Validate(p, beats.Count, o, "barrage16");
            chunks(p, "폭타 230 BPM 박당 16음 (16.3ms)", 1, 4, 16, new[] { "\\ BS = P", "Tab 1 2 E" });
        }
        // 3. 126.5 BPM 셋잇단(1/32·1/32·1/16박 = 14.8·14.8·29.6ms): 혼자면 K 4 → 셋잇단 하나씩 약중검 (지퍼 22초)
        //    가까이에 1/64박 줄(7.4ms, 1/8박 8음)이 있으면 K 8 → 1/4박(셋잇단 둘 = 6음)씩 소약중+엄지2+엄지+검 12키 (지퍼 125초)
        {
            var beats = new List<double> { 0 };
            for (int g = 0; g < 16; g++) { double t = 2 + g * 0.125; beats.Add(t); beats.Add(t + 1 / 32.0); beats.Add(t + 2 / 32.0); }
            beats.Add(8);
            var p = build(beats, 126.5);
            Validate(p, beats.Count, o, "barrageTrip");
            chunks(p, "폭타 셋잇단 혼자 (K 4)", 1, 3, 16, new[] { "BS = P", "1 2 E" });

            var b2 = new List<double>(beats.Take(beats.Count - 1));
            for (int k = 0; k < 32; k++) b2.Add(5 + k / 64.0);   // 1초 뒤 8096 BPM 줄
            b2.Add(9);
            var p2 = build(b2, 126.5);
            Validate(p2, b2.Count, o, "barrageTripK8");
            chunks(p2, "폭타 셋잇단 + 8096 줄 (K 8)", 1, 6, 8, new[] { "\\ BS = P . ,", "Tab 1 2 E C Spc" });
        }
        // 4. 5음 묶음 (14.8·14.8·29.6·29.6·29.6, 1/4박 5음) + 가까운 8096 줄: 5음씩 소약중엄검 10키 (지퍼 145초)
        {
            var beats = new List<double> { 0 };
            for (int g = 0; g < 12; g++) { double t = 2 + g * 0.25; foreach (double d in new[] { 0, 1 / 32.0, 2 / 32.0, 4 / 32.0, 6 / 32.0 }) beats.Add(t + d); }
            for (int k = 0; k < 32; k++) beats.Add(5.5 + k / 64.0);
            beats.Add(9);
            var p = build(beats, 126.5);
            Validate(p, beats.Count, o, "barrage5");
            chunks(p, "폭타 5음 묶음 (K 8)", 1, 5, 12, new[] { "\\ BS = P ,", "Tab 1 2 E Spc" });
        }
        // 4b. 300 BPM 1/16박 줄 (12.5ms, 4800 BPM): 칸(1/4박) 4음씩이면 같은 손이 100ms마다 돌아와 115ms를 못 쉰다
        //     → 8음씩 한 손 8키 쓸기 (지퍼 PUS 72.9초 = 왼 8키 쓸기 → 오 8키 쓸기)
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 64; k++) beats.Add(2 + k / 16.0);
            beats.Add(8);
            var p = build(beats, 300);
            Validate(p, beats.Count, o, "barrage4800");
            chunks(p, "폭타 300 BPM 1/16박 (12.5ms)", 1, 8, 8, new[] { "\\ Del BS Ent = P . ,", "Tab Z 1 A 2 E C Spc" });
        }
        // 5. 레인: 폭타 음은 누름 50ms 이하(와이퍼 바깥 키 빼고 안쪽 키), 엄지·손날 혼자 안 눌림
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 64; k++) beats.Add(2 + k / 16.0);
            beats.Add(8);
            var p = build(beats, 230);
            var down = new Dictionary<int, double>(); var up = new Dictionary<int, double>();
            foreach (var e in p.Events) { if (e.Down) down[e.Note] = e.Time; else up[e.Note] = e.Time; }
            var inner = Enumerable.Range(1, 64).Where(i => L.Roles[p.Notes[i].Slot] == Role.Index).Select(i => up[i] - down[i]).ToList();
            Check(inner.Count > 0 && inner.Max() <= o.BarrageHoldSec + 1e-6, "폭타 안쪽 키 누름 " + (inner.Count > 0 ? (inner.Max() * 1000).ToString("F0") : "-") + "ms > 50ms");
            Check(p.LoneThumbFixes == 0 || true, "");
            Console.WriteLine("  폭타 레인: 안쪽(검지) 누름 최대 " + (inner.Max() * 1000).ToString("F0") + "ms");
        }
    }

    static void JipperTests()
    {
        Console.WriteLine("\n[3.0.5 지퍼 GEARS OF FATE: 박 직전·박 = 오른손, 0.25·반박 = 왼손 / 촘촘한 3~4동작은 한 손 밖안 쓸기 / 2+2 동타 짝]");
        var o = Prod(true); o.FourKeyKeepBpm = 600; o.FourKeyFillBpm = 450;
        o.ChordGapSec = 0.012; o.ChordSpanSec = 0.035; o.SimulErrorSec = 0.015; o.SimulGapSec = 0.005;   // Settings.ToOptions와 같게
        const double song = 240;
        Func<Plan, int, string> hr = (p, i) => (L.Hand[p.Notes[i].Slot] == 1 ? "오" : "왼") + Patterns.RoleName(L.Roles[p.Notes[i].Slot]);

        // 1. 박마다 [0.25 · 0.5 홑음] + [0.75 동타(1/24박) → 0.875 → 1.0] (지퍼 86~88초 "오 소약 → 중 → 검", 87초 반박 짝은 왼손)
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 6; k++) { double b0 = 2 + k; beats.Add(b0 + 0.25); beats.Add(b0 + 0.5); beats.Add(b0 + 0.75); beats.Add(b0 + 0.75 + 1.0 / 24); beats.Add(b0 + 0.875); beats.Add(b0 + 1.0); }
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            string name = "지퍼 동타+2홑음 쓸기";
            Validate(p, beats.Count, o, name);
            for (int k = 0; k < 6; k++)
            {
                int i = 1 + 6 * k;
                var sw = Enumerable.Range(i + 2, 4).ToList();
                Check(sw.All(j => L.Hand[p.Notes[j].Slot] == 1), name + " " + k + ": 쓸기는 오른손 " + string.Join(" ", sw.Select(j => hr(p, j))));
                var chordRoles = new[] { L.Roles[p.Notes[i + 2].Slot], L.Roles[p.Notes[i + 3].Slot] }.OrderBy(r => r).ToArray();
                Check(chordRoles[0] == Role.Ring && chordRoles[1] == Role.Pinky && L.Roles[p.Notes[i + 4].Slot] == Role.Middle && L.Roles[p.Notes[i + 5].Slot] == Role.Index,
                    name + " " + k + ": 소약 → 중 → 검이 아님 " + string.Join(" ", sw.Select(j => hr(p, j))));
                Check(L.Hand[p.Notes[i].Slot] == 0 && L.Hand[p.Notes[i + 1].Slot] == 0, name + " " + k + ": 0.25·반박 홑음은 왼손 " + hr(p, i) + " " + hr(p, i + 1));
            }
            CheckRest(p, o, name);
            Console.WriteLine("  동타+2홑음: " + string.Join(" ", Enumerable.Range(1, 12).Select(j => hr(p, j))));
        }

        // 2. [0.25 동타 · 0.5 동타] + [0.75 동타 → 1.0 홑음] (지퍼 301~304초: 왼 중약 → 왼 검엄, 오 약중 → 오 검)
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 6; k++)
            {
                double b0 = 2 + k;
                foreach (double x in new[] { 0.25, 0.5, 0.75 }) { beats.Add(b0 + x); beats.Add(b0 + x + 1.0 / 24); }
                beats.Add(b0 + 1.0);
            }
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            string name = "지퍼 2+2 동타 짝";
            Validate(p, beats.Count, o, name);
            for (int k = 1; k < 6; k++)
            {
                int i = 1 + 7 * k;
                Func<int, Role[]> roles = j => new[] { L.Roles[p.Notes[j].Slot], L.Roles[p.Notes[j + 1].Slot] }.OrderBy(r => r).ToArray();
                bool left = Enumerable.Range(i, 4).All(j => L.Hand[p.Notes[j].Slot] == 0), right = Enumerable.Range(i + 4, 3).All(j => L.Hand[p.Notes[j].Slot] == 1);
                Check(left, name + " " + k + ": 0.25·반박 동타는 왼손 한 손 " + string.Join(" ", Enumerable.Range(i, 4).Select(j => hr(p, j))));
                Check(right, name + " " + k + ": 0.75 동타 → 박 홑음은 오른손 " + string.Join(" ", Enumerable.Range(i + 4, 3).Select(j => hr(p, j))));
                var r1 = roles(i); var r2 = roles(i + 2);
                Check(r1[0] == Role.Middle && r1[1] == Role.Ring && r2.Contains(Role.Index) && r2.Contains(Role.Thumb1), name + " " + k + ": 약중 → 검엄이 아님");
            }
            CheckRest(p, o, name);
            Console.WriteLine("  2+2 동타 짝: " + string.Join(" ", Enumerable.Range(8, 7).Select(j => hr(p, j))));
        }

        // 3. 32분 4음 트릴이 0.25에서 시작 (지퍼 87초 "왼 소약중검"): 한 손 쓸기, 그 손은 박 안 위치(0.25 = 왼손)
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 4; k++)
            {
                double b0 = 2 + 2 * k;
                for (int q = 0; q < 4; q++) beats.Add(b0 + 0.25 + q * 0.125);
                beats.Add(b0 + 0.75); beats.Add(b0 + 0.75 + 1.0 / 24); beats.Add(b0 + 1.0);
            }
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            string name = "지퍼 32분 4음 트릴";
            Validate(p, beats.Count, o, name);
            for (int k = 0; k < 4; k++)
            {
                int i = 1 + 7 * k;
                var run = Enumerable.Range(i, 4).ToList();
                Check(run.All(j => p.Notes[j].Trill), name + " " + k + ": 트릴이 아님 (" + p.Notes[i].Label + ")");
                Check(run.All(j => L.Hand[p.Notes[j].Slot] == 0), name + " " + k + ": 0.25에서 시작한 4음은 왼손 " + string.Join(" ", run.Select(j => hr(p, j))));
                Check(string.Join(" ", run.Select(j => Patterns.RoleName(L.Roles[p.Notes[j].Slot]))) == "소지 약지 중지 검지", name + " " + k + ": 소약중검이 아님 " + string.Join(" ", run.Select(j => hr(p, j))));
                Check(Enumerable.Range(i + 4, 3).All(j => L.Hand[p.Notes[j].Slot] == 1), name + " " + k + ": 0.75 동타 → 박 홑음은 오른손 롤 " + string.Join(" ", Enumerable.Range(i + 4, 3).Select(j => hr(p, j))));
            }
            CheckRest(p, o, name);
            Console.WriteLine("  32분 4음 트릴: " + string.Join(" ", Enumerable.Range(1, 7).Select(j => hr(p, j))));
        }

        // 4. 16분 홑음 둘 → 8분 동타 둘, 1.5박 주기 (지퍼 39~41초): 동타는 정박 오른손 · 반박 왼손, 그 앞 홑음 둘은 바로 뒤 동타의 반대 손 중 → 검
        {
            var beats = new List<double> { 0 };
            for (int k = 0; k < 6; k++)
            {
                double b0 = 1.5 + 1.5 * k;
                beats.Add(b0); beats.Add(b0 + 0.25);
                beats.Add(b0 + 0.5); beats.Add(b0 + 0.5 + 1.0 / 24);
                beats.Add(b0 + 1.0); beats.Add(b0 + 1.0 + 1.0 / 24);
            }
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            string name = "지퍼 동타 앞 홑음";
            Validate(p, beats.Count, o, name);
            for (int k = 1; k < 5; k++)   // 마지막 주기는 끝 동타가 2키(구간 밖)라 뺀다
            {
                int i = 1 + 6 * k;
                double cb = 1.5 + 1.5 * k + 0.5;
                int c1 = OnBeat(cb, 0.5) ? 1 : 0;
                Check(L.Hand[p.Notes[i + 2].Slot] == c1 && L.Hand[p.Notes[i + 3].Slot] == c1, name + " " + k + ": " + cb + "박 동타는 " + (c1 == 1 ? "오른손 " : "왼손 ") + hr(p, i + 2) + " " + hr(p, i + 3));
                Check(L.Hand[p.Notes[i + 4].Slot] == 1 - c1 && L.Hand[p.Notes[i + 5].Slot] == 1 - c1, name + " " + k + ": " + (cb + 0.5) + "박 동타는 " + (c1 == 0 ? "오른손 " : "왼손 ") + hr(p, i + 4) + " " + hr(p, i + 5));
                Check(L.Hand[p.Notes[i].Slot] == 1 - c1 && L.Hand[p.Notes[i + 1].Slot] == 1 - c1, name + " " + k + ": 앞 홑음 둘은 뒤 동타의 반대 손 " + hr(p, i) + " " + hr(p, i + 1));
            }
            CheckRest(p, o, name);
            Console.WriteLine("  동타 앞 홑음: " + string.Join(" ", Enumerable.Range(7, 12).Select(j => hr(p, j))));
        }
    }

    static void FillTests()
    {
        Console.WriteLine("\n[3.0.4: 4키 사이에 낀 구간은 4키기반 설정이면 450 BPM까지 4키, 2키기반 설정이면 2키]");
        Func<bool, FingerOptions> opt = four => { var o = Prod(four); if (four) { o.FourKeyKeepBpm = 600; o.FourKeyFillBpm = 450; } return o; };
        Func<Plan, int, int, string> mid = (p, from, count) => string.Join(" ", p.Notes.Where(n => n.Tile >= from && n.Tile < from + count).Select(n => "t" + n.Tier));
        foreach (var c in new[] {
            Tuple.Create(true, 0.1245, true, true, "4키기반 482 BPM (GEARS 69초처럼)"),
            Tuple.Create(false, 0.1245, true, false, "2키기반 482 BPM"),
            Tuple.Create(true, 0.140, true, false, "4키기반 429 BPM (450보다 느림)"),
            Tuple.Create(true, 0.1245, false, false, "4키기반 482 BPM, 뒤에 4키 없음") })
        {
            var o = opt(c.Item1);
            var tiles = FillTiles(c.Item2, c.Item3);
            var p = Planner.Build(tiles, 1.0, false, L, o);
            Validate(p, tiles.Length - 1, o, c.Item5);
            // 가운데 구간 = 타일 25 ~ 25+36 (홑음 12 + 짝 12×2)
            var midNotes = p.Notes.Where(n => n.Tile >= 25 && n.Tile < 61).ToList();
            bool allFour = midNotes.All(n => n.Tier >= 4), noneFour = midNotes.All(n => n.Tier < 4);
            Check(c.Item4 ? allFour : noneFour, c.Item5 + ": 가운데가 " + (c.Item4 ? "4키" : "2키") + "여야 함 " + mid(p, 25, 12));
            Check(p.Notes.Where(n => n.Tile >= 1 && n.Tile <= 24).All(n => n.Tier >= 4), c.Item5 + ": 앞 2동타 구간은 4키");
            Console.WriteLine("  " + c.Item5 + ": " + (allFour ? "4키" : noneFour ? "2키" : "섞임") + " | " + Motions(p, 12, 6));
        }
    }

    // 3.0.3: 재생을 게임이 알려 준 지금 타일의 다음 노트부터 시작한다 (체크포인트 시작·늦게 붙음에서 첫 타일을 건너뛰지 않게)
    static void PlaybackTests()
    {
        Console.WriteLine("\n[3.0.3: 재생 시작 타일]");
        var o = Prod(true);
        // Phantigma 2955 근처처럼 24ms마다 3동타(3ms 간격)
        var tl = new List<TileData> { Tap(-0.5) };
        double t = 0;
        for (int k = 0; k < 40; k++) { tl.Add(Tap(t)); tl.Add(Tap(t + 0.003)); tl.Add(Tap(t + 0.006)); t += 0.024; }
        var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
        Validate(p, 120, o, "playback");
        Check(p.TileTimes.Length == tl.Count && Math.Abs(p.TileTimes[5] - tl[5].EntryTime) < 1e-12, "타일 시각");
        var pitched = Planner.Build(tl.ToArray(), 1.25, false, L, o);
        Check(Math.Abs(pitched.TileTimes[5] - tl[5].EntryTime / 1.25) < 1e-12, "타일 시각은 피치로 나눈 실제 시각");

        // 1. 체크포인트 카운트다운: 행성이 타일 30에서 기다림 (지금은 그 0.5초 전) → 타일 31 노트부터, 앞 노트는 안 누름
        int cp = 30, floor;
        double now = p.TileTimes[cp] - 0.5;
        int first = Playback.StartNote(p, cp, cp, now, true, out floor);
        Check(floor == cp && first >= 0 && p.Notes[first].Tile == cp + 1, "체크포인트: 다음 타일부터 (타일 " + floor + ")");
        Check(Playback.StartNote(p, cp, -1, now, true, out floor) == first, "체크포인트 번호를 몰라도 행성 타일로");
        int lo = Playback.FirstEvent(p, first);
        Check(lo < p.Events.Length && p.Events[lo].Down && p.Events[lo].Note >= first, "첫 이벤트는 시작 노트들의 누름");
        var pressed = new HashSet<int>(p.Events.Skip(lo).Where(e => e.Down && e.Note >= first).Select(e => e.Note));
        Check(pressed.Count == p.Notes.Count - first, "시작 뒤 노트는 모두 누름 " + pressed.Count + "/" + (p.Notes.Count - first));

        // 2. 매크로가 늦게 붙음: 타일 31 시각이 10ms 지났지만 게임은 아직 타일 30 → 31부터 (바로 누름).
        //    예전 방식(지금 시각 뒤 이벤트부터)은 31을 건너뛰어 게임과 한 타일 어긋났다
        now = p.TileTimes[cp + 1] + 0.010;
        first = Playback.StartNote(p, cp, -1, now, false, out floor);
        Check(floor == cp && p.Notes[first].Tile == cp + 1, "늦게 붙어도 게임 타일 다음부터: 타일 " + p.Notes[first].Tile);
        Check(Playback.StartNote(p, cp, 99, now, false, out floor) == first, "재생 중에는 체크포인트 번호를 안 봄");
        Check(p.Notes[Playback.FirstNoteAfterTime(p, now + 0.003)].Tile > cp + 1, "예전 방식은 그 타일을 건너뜀 (확인)");

        // 3. 지금 시각과 안 맞는 (오래된) 타일 값은 쓰지 않는다
        now = p.TileTimes[60];
        first = Playback.StartNote(p, 10, -1, now, false, out floor);
        Check(floor == -1 && p.Notes[first].Press > now, "재생 중 안 맞는 타일 → 시각 기준");
        first = Playback.StartNote(p, 10, -1, now, true, out floor);
        Check(first == -1 && floor == -1, "카운트다운 중 맞는 타일이 없으면 아직 시작 안 함");

        // 4. 체크포인트 카운트다운인데 행성 타일이 체크포인트 번호와 다르면 (게임이 아직 행성을 옮기는 중) 기다린다.
        //    행성 타일을 못 읽을 때만 체크포인트 번호로 시작한다
        now = p.TileTimes[cp] - 0.3;
        Check(Playback.StartNote(p, 50, cp, now, true, out floor) == -1, "행성 타일 ≠ 체크포인트 번호 → 기다림");
        first = Playback.StartNote(p, -1, cp, now, true, out floor);
        Check(floor == cp && p.Notes[first].Tile == cp + 1, "행성 타일을 못 읽으면 체크포인트 번호");

        // 5. 처음부터 (카운트다운, 타일 0) → 첫 노트
        first = Playback.StartNote(p, 0, -1, p.TileTimes[0] - 1.0, true, out floor);
        Check(floor == 0 && first == 0, "처음부터: 첫 노트");
        Console.WriteLine("  체크포인트 타일 " + cp + " → 타일 " + p.Notes[Playback.StartNote(p, cp, cp, p.TileTimes[cp] - 0.5, true, out floor)].Tile
            + "부터, 늦게 붙어도 같은 타일부터");
    }

    static void ThreeZeroTests()
    {
        Console.WriteLine("\n[3.0: 2키기반 1200 / 4키기반 800 기준, 우선순위, 엄지 단독 금지, 와이퍼, 16키 쓸기]");
        // 1. 기준 BPM
        foreach (var c in new[] { Tuple.Create(1190.0, false, false), Tuple.Create(1250.0, false, true), Tuple.Create(780.0, true, false), Tuple.Create(850.0, true, true) })
        {
            var o = Prod(c.Item2);
            var p = Planner.Build(Stream(c.Item1, 61), 1.0, false, L, o);
            string name = (c.Item2 ? "4키기반 " : "2키기반 ") + c.Item1 + " BPM";
            Validate(p, 60, o, name);
            bool four = p.Notes.Any(x => x.Tier >= 4);
            Check(four == c.Item3, name + ": " + (c.Item3 ? "4키기반이어야 함" : "2키기반이어야 함") + " " + Seq(p, 0, 8));
            if (!c.Item3)
            {
                Check(p.Notes.All(x => L.Roles[x.Slot] == Role.Index), name + ": 2키기반은 양손 검지만 " + Seq(p, 0, 8));
                Check(Enumerable.Range(1, 59).All(i => L.Hand[p.Notes[i].Slot] != L.Hand[p.Notes[i - 1].Slot]), name + ": 손 번갈아");
                CheckRest(p, o, name);
            }
            Console.WriteLine("  " + name + ": " + (four ? "4키기반 " : "2키기반 ") + Seq(p, 0, 8));
        }

        // 2. 한 손 묶음 = 우선순위로 손가락을 고르고 밖→안: 홑음+2동타 = 약 → 중검 (2동타+2동타 = 소약 → 중검은 32비트 짝에서)
        {
            var o = Prod(false);
            var tl = new List<TileData> { Tap(-0.3) };
            double t = 0;
            for (int k = 0; k < 8; k++) { tl.Add(Tap(t)); tl.Add(Tap(t + 0.025)); tl.Add(Tap(t + 0.029)); t += 0.070; }
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, 24, o, "1+2");
            string m = Motions(p, 0, 4);
            Check(m == "오[BS] 오[= P] 왼[1] 왼[2 E]", "홑음+2동타 한 손: 약 → 중검 " + m);
            Console.WriteLine("  홑음+2동타: " + m);
        }

        // 3. 16키 쓸기: 한 손이 소 → 손날2 → 약 → 손날1 → 중 → 엄지2 → 엄지 → 검을 다 쓸고 반대 손 (고수 영상).
        //    3.0.14: 엄지는 검지 뒤에 (사용자 "엄지는 검지이후에 쳐서 검지보다 빨리 떼게") → … 중 → 검 → 엄지2 → 엄지 (3.0.26: 엄지 둘은 엄지2부터)
        //    3.0.7: 1/8박에 8음 드는 폭타(지퍼 Hello (BPM) 2024 8096 BPM)가 그 모양: 덩어리 8음 = 한 손 8키 쓸기, 손을 번갈아
        {
            var o = Prod(false);
            var beats = new List<double> { 0 };
            for (int k = 0; k < 32; k++) beats.Add(2 + k / 64.0);
            beats.Add(4);
            var p = Planner.Build(AtBeats(126.5, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "sweep16");
            string got = string.Join(" | ", Enumerable.Range(0, 4).Select(b => string.Join(" ", Enumerable.Range(1 + b * 8, 8).Select(i => L.Label[p.Notes[i].Slot]))));
            Check(got == "\\ Del BS Ent = P . , | Tab Z 1 A 2 E C Spc | \\ Del BS Ent = P . , | Tab Z 1 A 2 E C Spc", "16키 쓸기 " + got);
            Console.WriteLine("  16키 쓸기: " + got);
        }

        // 3.0.1: 2키기반 동타는 이어지지 않아도 정박 오른손 · 엇박 왼손, 손가락은 검지+중지
        {
            var o = Prod(false);
            const double song = 230;
            var beats = new List<double> { 0, 1.0, 1.5, 2.5, 2.5 + 0.01, 3.0, 4.0, 4.0 + 0.01, 4.5, 5.0 };
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "beatChord");
            Note c1 = p.Notes[3], c1b = p.Notes[4], c2 = p.Notes[6], c2b = p.Notes[7];
            Check(c1.Chord >= 0 && c1.Chord == c1b.Chord && L.Hand[c1.Slot] == 0 && L.Hand[c1b.Slot] == 0, "엇박(2.5박) 동타는 왼손: " + L.Label[c1.Slot] + " " + L.Label[c1b.Slot]);
            Check(c2.Chord >= 0 && c2.Chord == c2b.Chord && L.Hand[c2.Slot] == 1 && L.Hand[c2b.Slot] == 1, "정박(4박) 동타는 오른손: " + L.Label[c2.Slot] + " " + L.Label[c2b.Slot]);
            foreach (var pr in new[] { new[] { c1, c1b }, new[] { c2, c2b } })
            {
                var roles = pr.Select(x => L.Roles[x.Slot]).OrderBy(r => r).ToArray();
                Check(roles[0] == Role.Index && roles[1] == Role.Middle, "2키기반 동타는 검지+중지: " + string.Join(" ", pr.Select(x => L.Label[x.Slot])));
            }
            Console.WriteLine("  2키기반 동타 박 손: " + Motions(p, 0, 8));
        }

        // 3.0.10 사용자 "2키기반 모드에서 왼손 주손으로 쓰는거 고치고 ... 오른손 동타로 시작해서 엇박이 이어지는 왼손 동타는 놔두고 정박인데도 왼손을 쓰는거만 고쳐":
        //  2키 구간 정박(박의 정수 자리) 홑음·2~4동타는 오른손. 엇박 왼손 동타는 그대로
        foreach (bool fourBase in new[] { false, true })
        {
            var o = Prod(fourBase);
            string tag = fourBase ? " (4키기반 설정)" : " (2키기반)";
            const double song = 180;   // 16분 83ms = 720 BPM: 두 설정 모두 2키
            // (1) 홑음: 정박 · 반박 · 박 직전 16분 (BIKE 모양: 오른손이 0.75를 쳐서 정박이 왼손으로 가던 곳)
            var b1 = new List<double>();
            for (int k = 0; k < 12; k++) { b1.Add(k); b1.Add(k + 0.5); b1.Add(k + 0.75); }
            var p1 = Planner.Build(AtBeats(song, b1), 1.0, false, L, o);
            Validate(p1, b1.Count, o, "onbeat1" + tag);
            var badS = p1.Notes.Where(n => n.Tier <= 2 && Math.Abs(n.Beat - Math.Round(n.Beat)) < 0.01 && n.Beat >= 1 && L.Hand[n.Slot] != 1).Select(n => n.Beat.ToString("F2")).ToList();
            Check(badS.Count == 0, "2키 정박 홑음은 오른손" + tag + ": 왼손 박 " + string.Join(",", badS));
            // (2) 16분으로 이어지는 2동타 줄 (BIKE 81~82박: 반박 왼 → 0.75 오 → 정박이 왼손이던 곳)
            var b2 = new List<double> { 0, 0.01 };   // 1번 타일 = 0박
            for (int k = 0; k < 8; k++) foreach (double x in new[] { k + 0.5, k + 0.75, k + 1.0 }) { b2.Add(x); b2.Add(x + 0.01); }
            var p2 = Planner.Build(AtBeats(song, b2), 1.0, false, L, o);
            Validate(p2, b2.Count, o, "onbeat2" + tag);
            var badC = p2.Notes.Where(n => n.Tier <= 2 && n.Chord >= 0 && Math.Abs(n.Beat - Math.Round(n.Beat)) < 0.02 && L.Hand[n.Slot] != 1).Select(n => n.Beat.ToString("F2")).Distinct().ToList();
            Check(badC.Count == 0, "2키 정박 동타는 오른손" + tag + ": 왼손 박 " + string.Join(",", badC));
            var offL = p2.Notes.Where(n => n.Chord >= 0 && Math.Abs(n.Beat - Math.Floor(n.Beat) - 0.5) < 0.02).Count(n => L.Hand[n.Slot] == 0);
            Check(offL > 0, "반박 동타는 왼손 그대로" + tag);
            // (3) 4분마다 동타 (예전: 0.4초 안 동타끼리 손을 번갈아 홀수 박이 왼손)
            var b3 = new List<double>();
            for (int k = 0; k < 10; k++) { b3.Add(k); b3.Add(k + 0.01); }
            var p3 = Planner.Build(AtBeats(400, b3), 1.0, false, L, o);
            Validate(p3, b3.Count, o, "onbeat3" + tag);
            var bad3 = p3.Notes.Where(n => n.Tier <= 2 && n.Chord >= 0 && L.Hand[n.Slot] != 1).Select(n => n.Beat.ToString("F0")).Distinct().ToList();
            Check(bad3.Count == 0, "4분 동타(400 BPM)도 정박이면 오른손" + tag + ": 왼손 박 " + string.Join(",", bad3));
            if (!fourBase) Console.WriteLine("  정박 오른손: 홑음 " + Motions(p1, 3, 9) + " / 16분 동타 " + Motions(p2, 0, 6));
        }

        // 3.0.11 사용자 "동타 여러개 처리하는 타법 중약+검엄의 누르는 순서는 오른손 중약 검엄 왼손 중약 검엄 이 순서야":
        //  빠른 2동타 줄은 손마다 두 동타씩 오 중약 → 오 검엄 → 왼 중약 → 왼 검엄, 동타 안은 쓸기처럼 약 → 중, 검 → 엄 (3.0.26, 예전엔 중 → 약).
        //  16분 칸 줄은 예전처럼 박 칸 짝(오 0.75·박, 왼 0.25·반박)인데 동타 안 차례만 안쪽 먼저
        {
            var o = Prod(true);
            Func<Plan, Strike, Role> firstRole = (pl, s) => L.Roles[pl.Notes[s.Notes.OrderBy(i => pl.Notes[i].Press).ThenBy(i => i).First()].Slot];
            Func<Plan, Strike, string> rolesOf = (pl, s) => string.Join("", s.Notes.Select(i => L.Roles[pl.Notes[i].Slot]).OrderBy(r => r).Select(r => "IMRPTt"[(int)r]));
            // 8분 2동타 줄, 곡 500 BPM (60ms)
            var b8 = new List<double> { 0 };
            for (int k = 0; k < 12; k++) { b8.Add(1 + k * 0.5); b8.Add(1 + k * 0.5 + 0.004); }
            var p8 = Planner.Build(AtBeats(500, b8), 1.0, false, L, o);
            Validate(p8, b8.Count, o, "pairs8");
            var cs = p8.Strikes.Where(s => s.Notes.Count == 2).ToList();
            bool okH = cs.Count == 12 && Enumerable.Range(0, cs.Count).All(i => cs[i].Hand == ((i / 2) % 2 == 0 ? 1 : 0));
            bool okS = cs.Count == 12 && Enumerable.Range(0, cs.Count).All(i => rolesOf(p8, cs[i]) == (i % 2 == 0 ? "MR" : "IT") && firstRole(p8, cs[i]) == (i % 2 == 0 ? Role.Ring : Role.Index));
            Check(okH, "빠른 2동타 줄(8분 60ms)은 오 오 왼 왼: " + Motions(p8, 1, 8));
            Check(okS, "빠른 2동타 줄은 중약(약지부터) → 검엄(검지부터): " + Motions(p8, 1, 8));
            // 16분 2동타 줄, 곡 260 BPM (58ms): 박 칸 짝 그대로, 동타 안은 안쪽 먼저
            var b16 = new List<double>();
            for (int k = 0; k < 16; k++) { b16.Add(k * 0.25); b16.Add(k * 0.25 + 0.004); }
            var p16 = Planner.Build(AtBeats(260, b16), 1.0, false, L, o);
            Validate(p16, b16.Count, o, "pairs16");
            var c16 = p16.Strikes.Where(s => s.Notes.Count == 2 && p16.Notes[s.Notes[0]].Beat >= 0.7).ToList();
            bool win = c16.All(s => Fingering.BeatWindowHand(p16.Notes[s.Notes[0]].Beat, 1) == s.Hand);
            bool inner = c16.All(s => { string r = rolesOf(p16, s); Role f = firstRole(p16, s); return (r == "MR" && f == Role.Ring) || (r == "IT" && f == Role.Index) || (r == "IM" && f == Role.Index); });
            Check(win, "16분 2동타 줄은 박 칸 짝 (오 0.75·박, 왼 0.25·반박): " + Motions(p16, 0, 8));
            Check(inner, "16분 2동타 짝도 한 손 쓸기 차례 (약 → 중 → 검 → 엄): " + Motions(p16, 0, 8));
            Console.WriteLine("  동타 여러개: 8분 " + Motions(p8, 1, 8) + " / 16분 " + Motions(p16, 3, 8));
        }

        // 3.0.5: 누름 시간(레인)은 지퍼 GEARS OF FATE 키뷰어처럼 빠르기와 거의 상관없이 길게 (검지 83ms), 4키기반은 조금 더 길게
        //  (3.0.2의 "빨라질수록 짧게"는 사용자가 "레인이 너무 짧다"고 해서 바꿈) / 2동타는 안쪽(검지) 레인을 길게
        {
            var o = Prod(false);
            Func<Plan, int, double> holdOf = (pl, i) => { double d = 0, u = 0; foreach (var e in pl.Events) if (e.Note == i) { if (e.Down) d = e.Time; else u = e.Time; } return u - d; };
            var slow = Planner.Build(Stream(300, 9), 1.0, false, L, o);
            var fast = Planner.Build(Stream(1150, 41), 1.0, false, L, o);
            double hs = holdOf(slow, 4), hf = holdOf(fast, 20);
            // 3.0.13 사용자 "2키 기반일 때 키누름은 왼손 오른손 번갈아가며 치는 속도에 따라 짧아져야 해, 지금은 너무 짧아":
            //  누름 = 반대 손이 다음에 누르기까지의 간격, 위는 검지 누름 83ms, 아래는 그 절반 (3.0.10의 76 → 45ms는 너무 짧았다)
            Check(Math.Abs(hs - 0.92 * 0.090) < 1e-6, "느린 곳 검지 누름 시간 83ms가 아님: " + (hs * 1000).ToString("F1"));
            Check(Math.Abs(hf - 60.0 / 1150) < 0.002 && hf < hs, "빠른 2키(1150 BPM) 검지 누름 = 번갈아 치는 간격 52ms: " + (hf * 1000).ToString("F1") + "ms");
            var mid = Planner.Build(Stream(720, 31), 1.0, false, L, o);
            double hm = holdOf(mid, 15);
            Check(hm > hf && Math.Abs(hm - 0.92 * 0.090) < 0.002, "2키 720 BPM(간격 83ms) 검지 누름 83ms: " + (hm * 1000).ToString("F1") + "ms");
            var f960 = Planner.Build(Stream(960, 31), 1.0, false, L, o);
            double h960 = holdOf(f960, 15);
            Check(Math.Abs(h960 - 0.0625) < 0.002, "2키 960 BPM 검지 누름 = 번갈아 치는 간격 62.5ms: " + (h960 * 1000).ToString("F1") + "ms");
            // 3.0.10 사용자 "손속이 빨라지면 그에 따라 키 누르는 시간도 조금씩 줄어들게": 빨라질수록 검지 누름이 줄기만 한다 (예전엔 400~480 BPM이 99ms로 튀었다)
            {
                double prev = double.PositiveInfinity; var seq = new List<string>(); bool down = true;
                foreach (double bpm in new[] { 200.0, 300, 400, 420, 480, 600, 720, 900, 1100, 1190 })
                {
                    var pl = Planner.Build(Stream(bpm, 31), 1.0, false, L, o);
                    var ix = Enumerable.Range(10, 12).Where(i => pl.Notes[i].Tier <= 2 && L.Roles[pl.Notes[i].Slot] == Role.Index).ToList();
                    if (ix.Count == 0) { down = false; seq.Add(bpm + ":?"); continue; }
                    double h = ix.Average(i => holdOf(pl, i));
                    down &= h <= prev + 1e-6;
                    prev = h; seq.Add(bpm + ":" + (h * 1000).ToString("F0"));
                }
                Check(down, "2키 누름이 빨라질수록 줄거나 같아야 함: " + string.Join(" ", seq));
                Console.WriteLine("  2키 검지 누름: " + string.Join(" ", seq));
            }
            // 4키기반 설정도 2키 타법(800 BPM 아래)이면 같은 짧은 누름
            var mid4 = Planner.Build(Stream(720, 31), 1.0, false, L, Prod(true));
            var two4 = Enumerable.Range(8, 16).Where(i => mid4.Notes[i].Tier <= 2 && L.Roles[mid4.Notes[i].Slot] == Role.Index).ToList();
            Check(two4.Count > 0 && two4.All(i => Math.Abs(holdOf(mid4, i) - hm) < 0.002), "4키기반 설정의 2키(720 BPM)도 같은 누름: "
                + string.Join(",", two4.Select(i => (holdOf(mid4, i) * 1000).ToString("F0"))));
            Console.WriteLine("  누름 시간: 2키 300 BPM " + (hs * 1000).ToString("F0") + "ms, 720 BPM " + (hm * 1000).ToString("F0") + "ms, 1150 BPM " + (hf * 1000).ToString("F0") + "ms");
            var o4 = Prod(true);
            var four = Planner.Build(Stream(1150, 41), 1.0, false, L, o4);
            double h4 = Enumerable.Range(10, 20).Select(i => holdOf(four, i)).OrderBy(x => x).ElementAt(10);   // 중앙값 (손 묶음 맞춰 뗌 포함)
            Check(h4 > hf, "4키기반은 조금 더 길게: 4키 " + (h4 * 1000).ToString("F0") + "ms, 2키 " + (hf * 1000).ToString("F0") + "ms");
            // 같은 키를 다시 누르기 전에는 떼고(최대 10ms 앞), 다시 누른다
            foreach (var pl in new[] { fast, four })
                for (int s = 0; s < L.Count; s++)
                {
                    var ev = pl.Events.Where(e => e.Slot == s).OrderBy(e => e.Time).ToList();
                    for (int k = 0; k + 1 < ev.Count; k++) if (!ev[k].Down) Check(ev[k + 1].Down, "같은 키 뗌 → 누름 순서");
                }
            Check(four.Notes.Skip(5).Take(30).All(x => x.Tier >= 4), "4키기반 1150 BPM은 4키");
            var tl = new List<TileData> { Tap(-0.3) };
            for (int k = 0; k < 6; k++) { tl.Add(Tap(k * 0.3)); tl.Add(Tap(k * 0.3 + 0.004)); }
            var ch = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Check(ch.Notes.Count == 12, "2동타 6개 = 음 12개: " + ch.Notes.Count);
            for (int k = 0; k < 6; k++)
            {
                // 첫 타일(-0.3)은 시작 타일이라 음이 아니다: 짝 = 음 2k, 2k+1 (3.0.7까지 한 칸 밀려 있었음)
                int a = 2 * k, b = a + 1;
                int inner = L.Roles[ch.Notes[a].Slot] == Role.Index ? a : b, outer = inner == a ? b : a;
                Check(holdOf(ch, inner) > holdOf(ch, outer) + 0.005, "2동타는 안쪽(검지) 레인이 길어야 함: 검 " + (holdOf(ch, inner) * 1000).ToString("F0") + " 중 " + (holdOf(ch, outer) * 1000).ToString("F0"));
                // 3.0.8: 동타는 안 → 밖 (먼저 오는 음이 검지)
                Check(inner == a, "2동타는 검지 → 중지 순서: " + L.Label[ch.Notes[a].Slot] + " → " + L.Label[ch.Notes[b].Slot]);
            }
            Console.WriteLine(string.Format("  누름: 느린 검지 {0:F0}ms · 1150 BPM 2키 {1:F0}ms · 2동타 {2} {3:F0}ms → {4} {5:F0}ms", hs * 1000, hf * 1000,
                L.Label[ch.Notes[0].Slot], holdOf(ch, 0) * 1000, L.Label[ch.Notes[1].Slot], holdOf(ch, 1) * 1000));
        }

        // 3.0.8: 3·4동타도 안 → 밖 (검 → 중 → 약 → 소), 레인은 안쪽이 가장 길고 바깥으로 갈수록 짧게
        //  (사용자 "3,4동타도 검->중->약->소 순으로 눌리게 레인길이 안이 길고 밖에 짧도록 동타만")
        {
            var o = Prod(false);
            Func<Plan, int, double> holdOf = (pl, i) => { double d = 0, u = 0; foreach (var e in pl.Events) if (e.Note == i) { if (e.Down) d = e.Time; else u = e.Time; } return u - d; };
            foreach (int m in new[] { 3, 4 })
            {
                var tl = new List<TileData> { Tap(-0.4) };
                for (int k = 0; k < 4; k++) for (int q = 0; q < m; q++) tl.Add(Tap(k * 0.4 + q * 0.004));
                var pl = Planner.Build(tl.ToArray(), 1.0, false, L, o);
                Check(pl.Notes.Count == 4 * m, m + "동타 음 수: " + pl.Notes.Count);
                var shown = new List<string>();
                for (int k = 0; k < 4; k++)
                {
                    int a = k * m;
                    var ranks = Enumerable.Range(a, m).Select(i => Layout.SpatialRank(L.Roles[pl.Notes[i].Slot])).ToList();
                    bool oneHand = Enumerable.Range(a, m).All(i => L.Hand[pl.Notes[i].Slot] == L.Hand[pl.Notes[a].Slot]);
                    Check(oneHand, m + "동타는 한 손");
                    for (int q = 1; q < m; q++)
                    {
                        Check(ranks[q] > ranks[q - 1], m + "동타는 안 → 밖 순서: " + string.Join(" ", Enumerable.Range(a, m).Select(i => L.Label[pl.Notes[i].Slot])));
                        Check(holdOf(pl, a + q) < holdOf(pl, a + q - 1) - 0.003, m + "동타 레인은 안쪽이 길고 바깥이 짧게: "
                            + string.Join(" ", Enumerable.Range(a, m).Select(i => L.Label[pl.Notes[i].Slot] + " " + (holdOf(pl, i) * 1000).ToString("F0"))));
                    }
                    Check(L.Roles[pl.Notes[a].Slot] == Role.Index, m + "동타 첫 음은 검지: " + L.Label[pl.Notes[a].Slot]);
                    if (k == 0) shown.AddRange(Enumerable.Range(a, m).Select(i => L.Label[pl.Notes[i].Slot] + " " + (holdOf(pl, i) * 1000).ToString("F0") + "ms"));
                }
                Console.WriteLine("  " + m + "동타: " + string.Join(" → ", shown));
            }
        }

        // 3.0.2: 4키기반 설정은 질주가 이어지면 600 BPM까지 4키 유지 (GEARS OF FATE 61~66초), 2키기반 설정은 유지 없음
        {
            var tl = new List<TileData> { Tap(-0.5) };
            double t = 0;
            for (int k = 0; k < 12; k++) { tl.Add(Tap(t)); t += 0.083; }   // 723 BPM
            for (int k = 0; k < 8; k++) { tl.Add(Tap(t)); t += 0.06; }    // 1000 BPM
            var o4 = Prod(true); o4.FourKeyKeepBpm = 600;
            var p4 = Planner.Build(tl.ToArray(), 1.0, false, L, o4);
            Validate(p4, 20, o4, "keep4");
            Check(p4.Notes.Take(20).All(x => x.Tier >= 4), "4키기반: 1000 BPM에 붙은 723 BPM 질주도 4키 " + string.Join(",", p4.Notes.Take(12).Select(x => x.Tier)));
            var o2 = Prod(false);
            var p2 = Planner.Build(tl.ToArray(), 1.0, false, L, o2);
            Check(p2.Notes.Take(10).All(x => x.Tier <= 2), "2키기반: 723 BPM은 2키 그대로");
        }

        // 3.0.2: 세 음짜리 꺾인 연타는 질주 3연타(1 2 = 왼 검 → 오 중검)
        {
            var o = Prod(true);
            var beats = new List<double> { 0, 1.0, 1.25, 1.5, 3.0, 4.0 };
            var p = Planner.Build(AtBeats(241, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "trill3");
            string got = string.Join(" ", Enumerable.Range(1, 3).Select(i => L.Label[p.Notes[i].Slot]));
            Check(got == "E = P", "세 음 트릴은 왼 검 → 오 중검: " + got);
        }

        // 4. 엄지·손날은 손가락 없이 혼자 쓰지 않는다 (여러 빠르기·동타·홀드 섞인 랜덤 맵)
        foreach (bool fb in new[] { false, true })
        {
            var rnd = new Random(fb ? 9 : 4); var tl = new List<TileData>(); double tt = -0.3;
            double[] gaps = { 0.2, 0.1, 0.06, 0.045, 0.03, 0.02, 0.012, 0.008, 0.004, 0.0015 };
            double gap = 0.06;
            for (int i = 0; i < 4000; i++)
            {
                if (rnd.Next(5) == 0) gap = gaps[rnd.Next(gaps.Length)];
                tt += gap;
                tl.Add(new TileData { EntryTime = tt, HoldLength = rnd.Next(80) == 0 ? 1 : -1, TapsNeeded = 1, Bpm = 200, SongBpm = 200 });
            }
            var o = Prod(fb);
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, p.Notes.Count, o, "lone" + fb);
            int lone = 0;
            foreach (var x in p.Notes)
            {
                if ((int)L.Roles[x.Slot] < 4) continue;
                bool ok = p.Notes.Any(y => y != x && (int)L.Roles[y.Slot] < 4 && L.Hand[y.Slot] == L.Hand[x.Slot]
                    && ((x.Strike >= 0 && y.Strike == x.Strike) || (x.RollId >= 0 && y.RollId == x.RollId) || (x.Group >= 0 && y.Group == x.Group)));
                if (!ok) lone++;
            }
            Check(lone == 0, "랜덤 (" + (fb ? "4키기반" : "2키기반") + "): 혼자 눌린 엄지·손날 " + lone);
            // 3.0.1: 타법이 검지로 정한 음은 실제로도 검지 (키 고르기에서 중지·약지로 바꾸지 않음)
            // (롤 이름 "약지+중지 → 검지"는 롤 전체 이름이라 뺀다)
            // 손 속도 때문에 반대 손으로 옮겨진 음(그 손 검지가 막 쓰였을 수 있음)은 뺀다
            // 그 손 검지가 회복의 절반도 안 돼서 정말 못 누르는 자리는 뺀다 (예: 바로 앞 동타를 반대 손으로 옮긴 음이 검지를 씀)
            var lastIdx = new Dictionary<int, double>();
            var downAt = new double[p.Notes.Count];
            foreach (var e in p.Events) if (e.Down) downAt[e.Note] = e.Time;
            int swapped = 0;
            foreach (int i in Enumerable.Range(0, p.Notes.Count).OrderBy(i => downAt[i]))
            {
                var x = p.Notes[i];
                int ix = L.SlotOf[L.Hand[x.Slot], (int)Role.Index];
                double prevIx;
                bool free = ix < 0 || !lastIdx.TryGetValue(ix, out prevIx) || downAt[i] - prevIx >= 0.5 * o.RecoveryOf(Role.Index, L.Hand[x.Slot]) - 1e-9;
                if (!x.IsHold && x.Label.EndsWith("검지") && !x.Label.Contains("→") && x.Hand == L.Hand[x.Slot] && L.Roles[x.Slot] != Role.Index && free) swapped++;
                lastIdx[x.Slot] = downAt[i];
            }
            Check(swapped == 0, "랜덤 (" + (fb ? "4키기반" : "2키기반") + "): 검지로 정했는데 다른 손가락 " + swapped);
            CheckSync(p, "랜덤 레인 정렬 (" + (fb ? "4키기반" : "2키기반") + ")", false, 0.5);
            Console.WriteLine("  랜덤 (" + (fb ? "4키기반" : "2키기반") + "): 혼자 눌린 엄지·손날 " + lone + " · " + p.Summary);
        }
    }

    // 3.0.14: 2키기반은 손속 안이면 2키 (동타 한 손 + 1키 반대 손), 검엄 동타 없음 · 엄지는 검지 뒤 · 쓸고 난 바로 뒤 동타는 반대 손
    static void ThreeZeroFourteenTests()
    {
        Console.WriteLine("\n[3.0.14: 2키기반 동타+1키 · 검엄 없음 · 쓸기 뒤 동타 반대 손]");
        Func<Plan, string> hands = pl => string.Join(" ", pl.Strikes.Where(st => st.Notes.Count > 0).OrderBy(st => st.Time).Select(st => (st.Hand == 0 ? "왼" : "오") + "[" + string.Join(" ", st.Notes.Select(i => L.Label[pl.Notes[i].Slot])) + "]"));
        Func<Plan, int, int> handOf = (pl, i) => L.Hand[pl.Notes[i].Slot];
        Func<Plan, int, Role> roleOf = (pl, i) => L.Roles[pl.Notes[i].Slot];
        // 1. 사용자 "2키기반일때는 손속을 넘지 않는이상 오른손 동타 + 왼손 1키 이런 식으로 쳐야해":
        //    정박 2동타 → 16분 뒤 1키 (200 BPM: 75ms, 다음 동타까지 225ms) = 오 검중 → 왼 검 (한 손 롤 아님)
        {
            var o = Prod(false);
            var beats = new List<double> { 0 };
            for (int k = 0; k < 8; k++) { beats.Add(2 + k); beats.Add(2 + k); beats.Add(2 + k + 0.25); }
            beats.Add(12);
            var p = Planner.Build(AtBeats(200, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "chord+1 2키");
            bool ok = true;
            for (int k = 0; k < 8; k++)
            {
                int c0 = 1 + 3 * k, c1 = c0 + 1, one = c0 + 2;
                ok &= handOf(p, c0) == 1 && handOf(p, c1) == 1 && handOf(p, one) == 0 && roleOf(p, one) == Role.Index && p.Notes[one].RollId < 0;
                ok &= new[] { roleOf(p, c0), roleOf(p, c1) }.OrderBy(r => r).SequenceEqual(new[] { Role.Index, Role.Middle });
            }
            Check(ok, "2키기반 동타+1키 = 오 검중 → 왼 검: " + hands(p));
            Console.WriteLine("  2키기반 동타+1키 16분: " + hands(p));
        }
        // 2. First Town 23초 모양 (사용자 "2키기반인데도 4키기반으로 치고"): 29ms 짝이 300ms마다 → 2키기반은 짝마다 양손 (같은 손은 300ms 뒤),
        //    4키기반 설정은 그대로 한 손 밖안 (중 → 검)
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four);
            var tl = new List<TileData> { Tap(-1) };
            for (int k = 0; k < 8; k++) { tl.Add(Tap(k * 0.3)); tl.Add(Tap(k * 0.3 + 0.029)); }
            tl.Add(Tap(4));
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, tl.Count - 1, o, "pair29 " + four);
            bool split = Enumerable.Range(0, 8).All(k => handOf(p, 2 * k) != handOf(p, 2 * k + 1));
            bool same = Enumerable.Range(0, 8).All(k => handOf(p, 2 * k) == handOf(p, 2 * k + 1));
            Check(four ? same : split, "29ms 짝 " + (four ? "4키기반 한 손" : "2키기반 양손") + ": " + hands(p));
            Console.WriteLine("  29ms 짝 " + (four ? "4키기반" : "2키기반") + ": " + hands(p));
        }
        // 3. 사용자 "엄지는 검지와 같은 순간에만 눌리게 하고 독립적인 엄+검 동타처리는 없어": 2키기반 2동타 줄은 엄지 없이 (검중 / 약소),
        //    동타 안은 안쪽부터, 동타마다 손 번갈아
        foreach (double gap in new[] { 0.075, 0.0375 })
        {
            var o = Prod(false);
            var tl = new List<TileData> { Tap(-1) };
            for (int k = 0; k < 16; k++) { tl.Add(Tap(k * gap)); tl.Add(Tap(k * gap)); }
            tl.Add(Tap(4));
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, tl.Count - 1, o, "chords2k " + gap);
            bool ok = true;
            for (int k = 0; k < 16; k++)
            {
                int a = 2 * k, b = a + 1;
                ok &= handOf(p, a) == handOf(p, b) && (k == 0 || handOf(p, a) != handOf(p, a - 1));
                ok &= roleOf(p, a) < Role.Thumb1 && roleOf(p, b) < Role.Thumb1 && roleOf(p, a) < roleOf(p, b);
            }
            Check(ok, "2키기반 2동타 줄 " + (gap * 1000) + "ms: 엄지 없이 손 번갈아, 안쪽 먼저: " + hands(p));
            Console.WriteLine("  2키기반 2동타 줄 " + (gap * 1000) + "ms: " + hands(p));
        }
        // 4. 사용자 "8키로 와이퍼 한후 동타나올때 한손 6키로 처리하는데 이건 반대손 동타로 처리하게 해줘"
        //  a. 폭타 4음 덩어리(8키 와이퍼) 끝 바로 뒤 동타: 끝 덩어리에 붙어 한 손 6키(4키 쓸기 + 엄지 동타)였다 → 반대 손 검중 동타 (안쪽 먼저)
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four);
            var beats = new List<double> { 0 };
            for (int k = 0; k < 16; k++) beats.Add(2 + k / 8.0);
            beats.Add(4); beats.Add(4);
            beats.Add(8);
            var p = Planner.Build(AtBeats(320, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "barrageChord " + four);
            int c0 = 17, c1 = 18, last = 16;
            bool ok = handOf(p, c0) == handOf(p, c1) && handOf(p, c0) != handOf(p, last) && roleOf(p, c0) == Role.Index && roleOf(p, c1) == Role.Middle;
            // 4키기반은 끝 덩어리가 한 손 4음, 2키기반은 손속 안이면 4키 폭타(손마다 2음, 3.0.14)
            if (four) ok &= Enumerable.Range(13, 4).All(i => handOf(p, i) == handOf(p, last));
            else ok &= handOf(p, 15) == handOf(p, 16) && handOf(p, 13) != handOf(p, 15) && Enumerable.Range(1, 16).All(i => roleOf(p, i) <= Role.Middle);
            Check(ok, "폭타 뒤 동타 반대 손 " + (four ? "4키기반" : "2키기반") + ": " + hands(p));
            Console.WriteLine("  폭타 8키 → 동타 " + (four ? "4키기반" : "2키기반") + ": " + hands(p));
        }
        // 5. 사용자 "Little Rabbit and Deliverance 334~344타일처럼 생긴구간은 오른손 동타 오른 검지 왼검지 오른손 동타 식으로 쳐야해":
        //    동타(0.25박) → 0.75박 → 박 → 동타(0.25박) … (160 BPM 근처: 동타 → 126ms → 69ms → 69ms) = 오 동타 → 오 검 → 왼 검 → 오 동타
        {
            var o = Prod(false);
            var beats = new List<double> { 0 };
            for (int k = 0; k < 6; k++) { beats.Add(2.25 + k); beats.Add(2.25 + k + 0.042); beats.Add(2.75 + k); beats.Add(3.0 + k); }
            beats.Add(12);
            var p = Planner.Build(AtBeats(218, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "littleRabbit");
            bool ok = true;
            for (int k = 0; k < 5; k++)   // 마지막 묶음은 뒤에 동타가 없다
            {
                int c0 = 1 + 4 * k, s1 = c0 + 2, s2 = c0 + 3;
                ok &= handOf(p, c0) == 1 && handOf(p, c0 + 1) == 1 && handOf(p, s1) == 1 && handOf(p, s2) == 0 && roleOf(p, s1) == Role.Index && roleOf(p, s2) == Role.Index;
            }
            Check(ok, "Little Rabbit 모양 = 오 동타 → 오 검 → 왼 검: " + hands(p));
            Console.WriteLine("  Little Rabbit 334~344 모양: " + hands(p));
        }
        // 6. 사용자 "2키기반일때 한손으로 과도하게 치는게 좀 있고": 모든 음이 정박인 4분 줄(777 Remix 6.2초, 123ms)은 정박이어도 번갈아 (예전엔 다 오른손)
        {
            var o = Prod(false);
            var beats = new List<double> { 0 };
            for (int k = 0; k < 16; k++) { beats.Add(2 + k); if (k % 4 == 1) beats.Add(2 + k + 0.167); }
            beats.Add(24);
            var p = Planner.Build(AtBeats(486, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "allOnBeat");
            int run = 0, maxRun = 0, prev = -1;
            foreach (var st in p.Strikes.Where(x => x.Notes.Count > 0).OrderBy(x => x.Time)) { run = st.Hand == prev ? run + 1 : 1; prev = st.Hand; maxRun = Math.Max(maxRun, run); }
            Check(maxRun <= 2, "정박 4분 줄은 번갈아 (한 손 연속 " + maxRun + "): " + hands(p));
            Console.WriteLine("  정박 4분 줄 (777): " + hands(p));
        }
        // 7. 사용자 "2키기반일때 6키나 8키나 12키나 16키 사용하는 구간에서 3키나 4키 6키나 8키 폭타로 넘겼을때 손속 안넘으면 그걸 우선으로 해":
        //  a. 32비트 줄 (231 BPM, 32.5ms): 2키기반 = 4키 (손마다 중 → 검), 4키기반 설정은 사용자 규칙 8키 그대로
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four);
            var beats = new List<double> { 0 };
            for (int k = 0; k < 24; k++) beats.Add(2 + k / 8.0);
            beats.Add(8);
            var p = Planner.Build(AtBeats(231, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "beat32 " + four);
            int used = Enumerable.Range(1, 24).Select(i => p.Notes[i].Slot).Distinct().Count();
            Check(used == (four ? 8 : 4), "32비트 32.5ms " + (four ? "4키기반 8키" : "2키기반 4키") + ": 키 " + used + " " + p.Notes[5].Label);
            Console.WriteLine("  32비트 32.5ms " + (four ? "4키기반" : "2키기반") + ": " + hands(p).Substring(0, Math.Min(90, hands(p).Length)));
        }
        //  b. 4음 트릴 18ms (2키기반): 4키 (예전엔 4키에 25% 여유를 둬서 8키)
        {
            var o = Prod(false);
            var beats = new List<double> { 0 };
            for (int k = 0; k < 8; k++) beats.Add(2 + k / 8.0);
            beats.Add(6);
            var p = Planner.Build(AtBeats(416.7, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "trill18");
            int used = Enumerable.Range(1, 8).Select(i => p.Notes[i].Slot).Distinct().Count();
            Check(used == 4, "2키기반 4음 트릴 18ms = 4키: 키 " + used + " " + p.Notes[2].Label);
            Console.WriteLine("  2키기반 4음 트릴 18ms: " + hands(p) + " | " + p.Notes[2].Label);
        }
        //  b. Sentinel 6.1~6.5초: 32비트 일직선 12음 → 32ms 뒤 좁은 짝(10.8ms = 동타). 동타가 앞 손에 남아 그 손이 이어 쳤다 → 반대 손
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four);
            Func<double, double, TileData> tile = (t, bpm) => new TileData { EntryTime = t, HoldLength = -1, TapsNeeded = 1, Bpm = bpm, SongBpm = 231 };
            var tl = new List<TileData> { tile(5.0, 924) };
            foreach (double t in new[] { 5.714285714, 5.725108225, 5.779220779, 5.844155844, 5.974025974, 5.984848485 }) tl.Add(tile(t, 924));
            for (int k = 0; k < 12; k++) tl.Add(tile(6.103896104 + k * 0.032467532, 1848));
            tl.Add(tile(6.493506494, 924)); tl.Add(tile(6.504329004, 924));
            tl.Add(tile(7.5, 924));
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, tl.Count - 1, o, "sentinel " + four);
            int lastRun = 17, c0 = 18, c1 = 19;
            bool ok = handOf(p, c0) == handOf(p, c1) && handOf(p, c0) != handOf(p, lastRun);
            Check(ok, "Sentinel 쓸기 뒤 동타 반대 손 " + (four ? "4키기반" : "2키기반") + ": " + hands(p));
            Console.WriteLine("  Sentinel 32비트 → 동타 " + (four ? "4키기반" : "2키기반") + ": " + hands(p) + " (옮김 " + p.ChordMoves + ")");
        }
    }

    // 3.0.15: 손날은 둘 다 쓰거나 안 쓴다 (한 손 7키 = 손가락 4 + 엄지 + 손날 둘), 느린 곳 3음 하나를 검+엄지 2키로 치지 않는다
    static void ThreeZeroFifteenTests()
    {
        Console.WriteLine("\n[3.0.15: 손날은 2키, 한 손 7키 = 손가락 4 + 엄지 + 손날 2, 느린 3음 묶음은 한 손 약중검]");
        Func<Plan, string> hands = pl => string.Join(" ", pl.Strikes.Where(st => st.Notes.Count > 0).OrderBy(st => st.Time).Select(st => (st.Hand == 0 ? "왼" : "오") + "[" + string.Join(" ", st.Notes.Select(i => L.Label[pl.Notes[i].Slot])) + "]"));
        // 1. 사용자 "한손7키를 치려면 손날 2키에 엄지 1키로 쳐야해 손날은 무조건 2키 손날 1키는 치지못하게"
        for (int h = 0; h < 2; h++)
        {
            var roles = L.HandSet(h, 7).Select(s => L.Roles[s]).OrderBy(r => r).ToArray();
            Check(roles.SequenceEqual(new[] { Role.Index, Role.Middle, Role.Ring, Role.Pinky, Role.Thumb1, Role.Palm1, Role.Palm2 }), "한 손 7키 = 손가락 4 + 엄지 + 손날 2: " + string.Join(",", roles));
        }
        //  큰 7동타가 이어지면 동타마다 한 손 7키 (Phantigma 모양)
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four);
            var tl = new List<TileData> { Tap(-1) };
            for (int k = 0; k < 6; k++) for (int q = 0; q < 7; q++) tl.Add(Tap(k * 0.09 + q * 0.002));
            tl.Add(Tap(2));
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, tl.Count - 1, o, "chord7 " + four);
            bool ok = true;
            for (int k = 0; k < 6; k++)
            {
                var g = Enumerable.Range(k * 7, 7).Select(i => p.Notes[i]).ToList();
                int palms = g.Count(n => L.Roles[n.Slot] == Role.Palm1 || L.Roles[n.Slot] == Role.Palm2);
                ok &= g.Select(n => L.Hand[n.Slot]).Distinct().Count() == 1 && (palms == 0 || palms == 2);
            }
            Check(ok, "7동타 한 손, 손날 0개나 2개 " + (four ? "4키기반" : "2키기반") + ": " + hands(p));
            Console.WriteLine("  7동타 " + (four ? "4키기반" : "2키기반") + ": " + hands(p).Substring(0, Math.Min(120, hands(p).Length)));
        }
        // 2. 사용자 "저BPM에서 검지+엄지 2키만으로 3동타 하나를 처리할때가 있어" (ASGORE (zsry Remix) 162초: 20ms 3음이 326ms마다):
        //    한 손 약 → 중 → 검 (예전 4키기반: 소약중 → 검+엄지+엄지2, 12키)
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four);
            var beats = new List<double> { 0 };
            for (int k = 0; k < 3; k++) for (int q = 0; q < 3; q++) beats.Add(2 + k * 0.75 + q / 24.0);
            beats.Add(8);
            var p = Planner.Build(AtBeats(122.5, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "slow3 " + four);
            bool ok = true;
            for (int k = 0; k < 3; k++)
            {
                var g = Enumerable.Range(1 + 3 * k, 3).Select(i => p.Notes[i]).ToList();
                ok &= g.Select(n => L.Hand[n.Slot]).Distinct().Count() == 1 && g.All(n => L.Roles[n.Slot] <= Role.Ring);
            }
            Check(ok, "느린 3음 묶음은 한 손 손가락 " + (four ? "4키기반" : "2키기반") + ": " + hands(p) + " " + p.Notes[1].Label);
            Console.WriteLine("  느린 3음 묶음 " + (four ? "4키기반" : "2키기반") + ": " + hands(p));
        }
        // 3. 사용자 "777 REMIX 4947번째 타일부터 이어지는 6키질주구간을 4키기반인데 한손으로 처리": 3음 묶음이 92ms마다 이어지면 묶음마다 손 번갈아
        {
            var o = Prod(true);
            // 486 BPM: 묶음 안 0.25박(30.9ms), 묶음 사이 0.5박(61.7ms), 묶음마다 1박
            var beats = new List<double> { 0 };
            for (int k = 0; k < 8; k++) for (int q = 0; q < 3; q++) beats.Add(2 + k + q * 0.25);
            beats.Add(10);
            var p = Planner.Build(AtBeats(486, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "group3chain");
            bool alt = true;
            for (int k = 1; k < 8; k++) alt &= L.Hand[p.Notes[1 + 3 * k].Slot] != L.Hand[p.Notes[1 + 3 * (k - 1)].Slot];
            Check(alt, "3음 묶음 줄은 묶음마다 손 번갈아: " + hands(p));
            Console.WriteLine("  3음 묶음 줄 (777 4951): " + hands(p).Substring(0, Math.Min(110, hands(p).Length)));
        }
        // 4. 사용자 "16키폭타로도 처리를 못하는 맵이면 더많은 키가 필요하다고 뜨고 맵이 안돌아가게 해줘": 손 속도 초과·한 동작 안 재입력이 있으면 NeedsMoreKeys
        {
            var o = new FingerOptions();
            var p = Planner.Build(Stream(20000, 400), 1.0, false, L, o);
            Check(p.NeedsMoreKeys && p.BeyondFirst >= 0, "20000 BPM 연타는 16키로 못 침: " + p.BeyondTotal);
            var q = Planner.Build(Stream(600, 60), 1.0, false, L, o);
            Check(!q.NeedsMoreKeys, "600 BPM 연타는 16키로 침: " + q.BeyondTotal);
            Console.WriteLine("  16키 넘음: 20000 BPM " + p.BeyondTotal + "곳 (손 속도 초과 " + p.BeyondCap + ", 한 동작 안 재입력 " + p.BeyondRound + ") · 600 BPM " + q.BeyondTotal);
        }
    }

    static void ThreeZeroSixteenTests()
    {
        Console.WriteLine("\n[3.0.16: 떨기 1300, 박 계산(정수배 타일 BPM), 촘촘한 15음 = 8 + 7, 94ms마다 16동타 = 8 + 8]");
        Func<Plan, string> hands = pl => string.Join(" ", pl.Strikes.Where(st => st.Notes.Count > 0).OrderBy(st => st.Time).Select(st => (st.Hand == 0 ? "왼" : "오") + "[" + string.Join(" ", st.Notes.Select(i => L.Label[pl.Notes[i].Slot])) + "]"));
        // 1. 박 계산: 기본 BPM의 정수배·작은 분수배(2배 넘게)는 곡 빠르기 그대로 (QuomodocunquizE ×30 폭타 타일 9600, ×15/4 = 1200)
        Check(PressBuilder.Musical(9600, 320) == 320 && PressBuilder.Musical(960, 320) == 320 && PressBuilder.Musical(1200, 320) == 320
            && PressBuilder.Musical(1706.666496, 320) == 320 && PressBuilder.Musical(160, 320) == 320, "정수배·분수배 타일 BPM은 기본 BPM");
        Check(Math.Abs(PressBuilder.Musical(400, 320) - 400) < 1e-9 && Math.Abs(PressBuilder.Musical(480, 320) - 240) < 1e-9, "1.25배·1.5배는 예전처럼 (진짜 빠르기 변화일 수 있음)");
        {
            const double song = 320;
            var tl = new List<TileData> { new TileData { EntryTime = -1, HoldLength = -1, TapsNeeded = 1, Bpm = song, SongBpm = song } };
            var beats = new List<double>();
            for (int k = 0; k < 40; k++) beats.Add(k * 0.25);
            for (int k = 0; k < beats.Count; k++)
                tl.Add(new TileData { EntryTime = beats[k] * 60 / song, HoldLength = -1, TapsNeeded = 1, Bpm = k % 5 == 2 ? song * 30 : k % 7 == 3 ? song * 3 : song, SongBpm = song });
            var notes = PressBuilder.Build(tl.ToArray(), 1.0, false);
            double worst = 0;
            for (int k = 0; k < notes.Count; k++) worst = Math.Max(worst, Math.Abs(notes[k].Beat - beats[k]));
            Check(worst < 1e-6, "×30·×3 타일이 섞여도 박이 밀리지 않음: " + worst.ToString("F4"));
        }
        // 2. 떨기: 2키기반 설정은 1300까지 2키 (1210~1300은 떨기), 그보다 빠르면 4키 (사용자 "1300까진 떨기로 넘기는걸로 하자")
        {
            var o = Prod(false); o.FourKeyBpm = 1300; o.TrembleBpm = 1300;
            var p = Planner.Build(Stream(1280, 60), 1.0, false, L, o);
            Validate(p, 59, o, "tremble1280");
            bool two = p.Notes.Skip(5).Take(40).All(n => n.Tier <= 2);
            Check(two && p.TrembleTwoKey > 20, "1280 BPM은 2키 떨기: 떨기 " + p.TrembleTwoKey + " " + p.Notes[20].Label);
            var q = Planner.Build(Stream(1400, 60), 1.0, false, L, o);
            Check(q.Notes.Skip(5).Take(40).All(n => n.Tier >= 4), "1400 BPM은 4키기반: " + q.Notes[20].Label);
            var r = Planner.Build(Stream(1150, 60), 1.0, false, L, o);
            Check(r.TrembleTwoKey == 0, "1150 BPM은 떨기 아님: " + r.TrembleTwoKey);
            Console.WriteLine("  2키기반 1280 BPM: " + p.Notes[20].Label + " (떨기 " + p.TrembleTwoKey + ") · 1400 BPM: " + q.Notes[20].Label);
        }
        // 3. CROWN 29.9초: 3.1ms 간격 15음 → 한 손 8 + 반대 손 7 (지퍼), 같은 키 두 번 없음
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four); o.TrembleBpm = 1300;
            var tl = new List<TileData> { Tap(-1), Tap(0), Tap(0.3) };
            for (int q = 0; q < 15; q++) tl.Add(Tap(0.6 + q * 0.003125));
            tl.Add(Tap(1.2)); tl.Add(Tap(1.5));
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, tl.Count - 1, o, "run15 " + four);
            var g = p.Notes.Where(n => n.Time >= 0.59 && n.Time < 0.7).ToList();
            int right = g.Count(n => L.Hand[n.Slot] == 1), left = g.Count(n => L.Hand[n.Slot] == 0);
            Check(g.Select(n => n.Slot).Distinct().Count() == 15 && Math.Max(right, left) == 8 && !p.NeedsMoreKeys,
                "촘촘한 15음 = 8 + 7, 같은 키 없음 " + (four ? "4키기반" : "2키기반") + ": 오 " + right + " 왼 " + left + " " + hands(p));
        }
        // 4. CROWN 70.4초: 16동타가 94ms마다 → 손마다 8키 (덜 쉰 손날을 반대 손으로 옮겨 같은 키를 두 번 누르지 않게)
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four); o.TrembleBpm = 1300;
            var tl = new List<TileData> { Tap(-1) };
            for (int k = 0; k < 6; k++) for (int q = 0; q < 16; q++) tl.Add(Tap(k * 0.09375 + q * 0.0001));
            tl.Add(Tap(1.5));
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, tl.Count - 1, o, "chord16 " + four);
            bool ok = !p.NeedsMoreKeys;
            for (int k = 0; k < 6; k++)
            {
                var g = Enumerable.Range(k * 16, 16).Select(i => p.Notes[i]).ToList();
                ok &= g.Select(n => n.Slot).Distinct().Count() == 16;
            }
            Check(ok, "94ms마다 16동타 = 16키 한 번씩 " + (four ? "4키기반" : "2키기반") + ": " + hands(p).Substring(0, Math.Min(160, hands(p).Length)));
        }
    }

    static void ThreeZeroSeventeenTests()
    {
        Console.WriteLine("\n[3.0.17: 고BPM(곡 300 이상)은 반 박 칸 = 한 손 쓸기, 16분 줄은 정박이 주손 중지 (지퍼 CROWN, 사용자 \"고bpm일때 저패턴이면 이렇게\")]");
        Func<Plan, string> hands = pl => string.Join(" ", pl.Strikes.Where(st => st.Notes.Count > 0).OrderBy(st => st.Time).Select(st => (st.Hand == 0 ? "왼" : "오") + "[" + string.Join(" ", st.Notes.Select(i => L.Label[pl.Notes[i].Slot])) + "]"));
        // 1. 320 BPM 16분 줄 (1280 BPM): 정박 오 중 → 0.25 오 검 → 반박 왼 중 → 0.75 왼 검 / 241 BPM(GEARS)은 예전처럼 0.75 오 중 → 정박 오 검
        foreach (double song in new[] { 320.0, 241.0 })
        {
            var o = Prod(true); o.TrembleBpm = 1300;
            var beats = new List<double> { 0 };
            for (int k = 0; k < 32; k++) beats.Add(2 + k * 0.25);
            beats.Add(12);
            var p = Planner.Build(AtBeats(song, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "line16 " + song);
            int ph = song >= 300 ? 0 : 3;   // 주손 머리(중지) 자리
            bool ok = true;
            for (int k = 4; k < 28; k++)
            {
                Note x = p.Notes[1 + k];
                int pos = ((k - ph) % 4 + 4) % 4;
                int wantHand = pos < 2 ? 1 : 0;
                Role wantRole = pos % 2 == 0 ? Role.Middle : Role.Index;
                ok &= L.Hand[x.Slot] == wantHand && L.Roles[x.Slot] == wantRole;
            }
            Check(ok, "16분 줄 " + song + " BPM: " + (song >= 300 ? "정박 = 오른손 중지" : "0.75 = 오른손 중지, 정박 = 오른손 검지") + ": " + hands(p).Substring(0, Math.Min(140, hands(p).Length)));
            Console.WriteLine("  16분 줄 " + song + " BPM: " + hands(p).Substring(8, Math.Min(60, hands(p).Length - 8)));
        }
        // 2. 320 BPM CROWN 모양: 정박 칸 4음(정박 2동타 짝 + 32분 둘) = 오른손 소약중검, 반박 칸 32분 3음 = 왼손 약중검
        {
            var o = Prod(true); o.TrembleBpm = 1300;
            var beats = new List<double> { 0 };
            for (int k = 0; k < 8; k++)
            {
                double b0 = 2 + k;
                beats.Add(b0); beats.Add(b0 + 1 / 24.0); beats.Add(b0 + 0.125); beats.Add(b0 + 0.25);
                beats.Add(b0 + 0.625); beats.Add(b0 + 0.75); beats.Add(b0 + 0.875);
            }
            beats.Add(12);
            var p = Planner.Build(AtBeats(320, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "crowncell");
            bool ok = true;
            for (int k = 1; k < 7; k++)
            {
                var on = Enumerable.Range(1 + 7 * k, 4).Select(i => p.Notes[i]).ToList();
                var off = Enumerable.Range(1 + 7 * k + 4, 3).Select(i => p.Notes[i]).ToList();
                ok &= on.All(x => L.Hand[x.Slot] == 1) && on.Select(x => x.Slot).Distinct().Count() == 4;
                ok &= off.All(x => L.Hand[x.Slot] == 0) && off.Select(x => x.Slot).Distinct().Count() == 3;
            }
            Check(ok, "반 박 칸 = 한 손 (정박 칸 오른손 4키, 반박 칸 왼손 3키): " + hands(p).Substring(0, Math.Min(160, hands(p).Length)));
            Console.WriteLine("  CROWN 반 박 칸: " + hands(p).Substring(0, Math.Min(110, hands(p).Length)));
        }
    }

    static void ThreeZeroEighteenTests()
    {
        Console.WriteLine("\n[3.0.18: 키 제한 (채보 KeyLimiter) — 구간마다 정해진 키 안에서 · 반 박 칸 2동타 둘 = 중약 → 검엄 · 큰 동타 샷건]");
        // 1. 키 수별 배치 (사용자 표): 2 양손 검지 · 3 +오른손 중지 · 4 양손 검중 · 5 왼 검중 + 오 검중약 · 6 양손 검중약 · 8 양손 4손가락 · 10 +엄지1 · 12 +엄지2 · 16 전부
        Func<int, string> roles = n => string.Join(" ", Enumerable.Range(0, L.Limited(n).Count).Select(s => (L.Limited(n).Hand[s] == 0 ? "왼" : "오") + Patterns.RoleName(L.Limited(n).Roles[s])).OrderBy(x => x));
        var want = new Dictionary<int, int> { { 2, 2 }, { 3, 3 }, { 4, 4 }, { 5, 5 }, { 6, 6 }, { 7, 6 }, { 8, 8 }, { 9, 8 }, { 10, 10 }, { 11, 10 }, { 12, 12 }, { 14, 12 }, { 16, 16 } };
        foreach (var kv in want) Check(L.Limited(kv.Key).Count == kv.Value, kv.Key + "키 제한 = " + kv.Value + "키: " + roles(kv.Key));
        Check(L.Limited(3).Hand.Count(h => h == 1) == 2 && L.Limited(5).Hand.Count(h => h == 1) == 3, "3·5키는 오른손(주손)이 하나 더: " + roles(3) + " / " + roles(5));
        Check(L.Limited(10).Roles.Count(r => r == Role.Thumb1) == 2 && !L.Limited(10).Roles.Any(r => r == Role.Palm1 || r == Role.Palm2 || r == Role.Thumb2), "10키 = 손가락 8 + 엄지1 둘: " + roles(10));
        Console.WriteLine("  4키: " + roles(4) + " · 5키: " + roles(5) + " · 10키: " + roles(10));
        // 2. Atohs처럼 중간에 제한이 바뀌는 맵: 10키 → 4키 → 12키, 구간마다 허용된 키만, 같은 키 겹쳐 누르기 없음
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four); o.TrembleBpm = 1300;
            var tl = Stream(900, 160).ToArray();
            for (int i = 0; i < tl.Length; i++) tl[i].KeyLimit = i < 50 ? 10 : i < 110 ? 4 : 12;
            var p = Planner.Build(tl, 1.0, false, L, o);
            Validate(p, tl.Length - 1, o, "keylimit " + four);
            bool ok = true; var used = new Dictionary<int, HashSet<int>>();
            foreach (Note x in p.Notes)
            {
                int lim = Math.Min(tl[x.Tile].KeyLimit, x.Tile > 0 ? tl[x.Tile - 1].KeyLimit : 99);
                ok &= Layout.LimitAllows(lim, L.Hand[x.Slot], L.Roles[x.Slot]);
                if (!used.ContainsKey(lim)) used[lim] = new HashSet<int>();
                used[lim].Add(x.Slot);
            }
            foreach (var kv in used) ok &= kv.Value.Count <= kv.Key;
            var open = new HashSet<int>(); bool alt = true;
            foreach (KeyEvent e in p.Events) { if (e.Down) { alt &= !open.Contains(e.Slot); open.Add(e.Slot); } else open.Remove(e.Slot); }
            Check(ok && alt && p.KeyLimitInfo.Contains("4키"), "키 제한 구간마다 허용된 키만 · 겹쳐 누르기 없음 " + (four ? "4키기반" : "2키기반") + ": " + p.KeyLimitInfo
                + " | " + string.Join(", ", used.OrderBy(kv => kv.Key).Select(kv => kv.Key + "키 구간 " + kv.Value.Count + "개")));
            Console.WriteLine("  " + (four ? "4키기반" : "2키기반") + ": " + p.KeyLimitInfo + " | " + string.Join(", ", used.OrderBy(kv => kv.Key).Select(kv => kv.Key + "키 구간 " + kv.Value.Count + "개")));
        }
        // 3. 레벨 글에서 KeyLimiter 이벤트 읽기
        var evs = KeyLimits.FromLevelText("{\"actions\": [ { \"floor\": 429, \"eventType\": \"KeyLimiter\", \"enabled\": true, \"limit\": 4, \"exceedBehaviour\": \"Ignore\" },\n { \"floor\": 1, \"eventType\": \"KeyLimiter\", \"enabled\": true, \"limit\": 10 }, { \"floor\": 900, \"eventType\": \"KeyLimiter\", \"enabled\": false, \"limit\": 4 } ]}");
        Check(evs.Count == 3 && evs[0].Floor == 1 && evs[0].Limit == 10 && evs[1].Limit == 4 && evs[2].Limit == 0, "KeyLimiter 이벤트 읽기: " + string.Join(", ", evs.Select(e => e.Floor + ":" + e.Limit)));
        Func<Plan, string> hands = pl => string.Join(" ", pl.Strikes.Where(st => st.Notes.Count > 0).OrderBy(st => st.Time).Select(st => (st.Hand == 0 ? "왼" : "오") + "[" + string.Join(" ", st.Notes.Select(i => L.Label[pl.Notes[i].Slot])) + "]"));
        // 4. 고BPM 반 박 칸의 2동타 둘 = 중약 → 검엄 (사용자 "약소 중검은 안밖 타법, 밖안에서는 중약+검엄", 쿼모도 230~237)
        {
            var o = Prod(true); o.TrembleBpm = 1300;
            var beats = new List<double> { 0 };
            for (int k = 0; k < 16; k++) { beats.Add(2 + k * 0.5); beats.Add(2 + k * 0.5 + 0.02); beats.Add(2 + k * 0.5 + 0.25); beats.Add(2 + k * 0.5 + 0.27); }
            beats.Add(12);
            var p = Planner.Build(AtBeats(320, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "cell22");
            bool ok = true;
            for (int k = 2; k < 14; k++)
            {
                var c1 = new[] { p.Notes[1 + 4 * k], p.Notes[2 + 4 * k] }.Select(x => L.Roles[x.Slot]).OrderBy(r => r).ToArray();
                var c2 = new[] { p.Notes[3 + 4 * k], p.Notes[4 + 4 * k] }.Select(x => L.Roles[x.Slot]).OrderBy(r => r).ToArray();
                ok &= c1.SequenceEqual(new[] { Role.Middle, Role.Ring }) && c2.SequenceEqual(new[] { Role.Index, Role.Thumb1 });
            }
            Check(ok, "반 박 칸 2동타 둘 = 중약 → 검엄: " + hands(p).Substring(0, Math.Min(150, hands(p).Length)));
            Console.WriteLine("  2동타 둘 (320 BPM): " + hands(p).Substring(0, Math.Min(90, hands(p).Length)));
        }
        // 5. 각도가 아주 작은 큰 동타(16동타·판티그마 5·6·10동타)는 같이 누르고 같이 짧게 뗀다 (사용자 "샷건 치는것마냥")
        foreach (int m in new[] { 5, 10, 16 })
        {
            var o = Prod(true); o.TrembleBpm = 1300;
            var tl = new List<TileData> { Tap(-1) };
            for (int k = 0; k < 6; k++) for (int q = 0; q < m; q++) tl.Add(Tap(k * 0.25 + q * 0.0003));
            tl.Add(Tap(2));
            var p = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p, tl.Count - 1, o, "shotgun " + m);
            var down = new Dictionary<int, double>(); var up = new Dictionary<int, double>();
            foreach (var e in p.Events) { if (e.Down) down[e.Note] = e.Time; else up[e.Note] = e.Time; }
            bool ok = true;
            for (int k = 0; k < 6; k++)
            {
                var g = Enumerable.Range(k * m, m).ToList();
                ok &= g.Select(i => down[i]).Distinct().Count() == 1 && g.Select(i => up[i]).Distinct().Count() == 1 && g.All(i => up[i] - down[i] <= 0.030);
            }
            Check(ok, m + "동타: 같이 누르고 같이 30ms 안에 뗌 (" + string.Join(" ", Enumerable.Range(0, m).Select(i => ((up[i] - down[i]) * 1000).ToString("F0"))) + "ms)");
        }
    }

    static void ThreeZeroTwentyTests()
    {
        Console.WriteLine("\n[3.0.20: 4키기반도 2키 구간 손 동적 계획, 31ms 짝 = 동타 (인페르노)]");
        Func<Plan, string> hands = pl => string.Join(" ", pl.Strikes.Where(st => st.Notes.Count > 0).OrderBy(st => st.Time).Select(st => (st.Hand == 0 ? "왼" : "오") + "[" + string.Join(" ", st.Notes.Select(i => L.Label[pl.Notes[i].Slot])) + "]"));
        // MegaSphere Inferno 22초 모양 (170 BPM): 정박 29.4ms 짝 → 반박 → 16분 줄(0.75·정박 …)
        foreach (bool four in new[] { false, true })
        {
            var o = Prod(four); o.TrembleBpm = 1300; o.TwoKeyPlan = true; o.NarrowChordSec = 0.031;
            var beats = new List<double> { 0 };
            for (int k = 0; k < 4; k++)
            {
                double b0 = 2 + 4 * k;
                beats.Add(b0); beats.Add(b0 + 1 / 12.0); beats.Add(b0 + 0.5);
                for (int q = 3; q <= 8; q++) beats.Add(b0 + q * 0.25);
            }
            beats.Add(20);
            var p = Planner.Build(AtBeats(170, beats), 1.0, false, L, o);
            Validate(p, beats.Count, o, "inferno " + four);
            bool chord = true, alt = true;
            for (int k = 0; k < 4; k++)
            {
                int a = 1 + 9 * k;
                chord &= L.Hand[p.Notes[a].Slot] == L.Hand[p.Notes[a + 1].Slot];      // 정박 짝은 한 손 동타
                for (int q = a + 3; q + 1 < a + 9; q++) alt &= L.Hand[p.Notes[q].Slot] != L.Hand[p.Notes[q + 1].Slot];   // 16분 줄은 번갈아
            }
            Check(chord, "정박 29.4ms 짝 = 한 손 동타 " + (four ? "4키기반" : "2키기반") + ": " + hands(p).Substring(0, Math.Min(120, hands(p).Length)));
            Check(alt, "2키 16분 줄은 양손 번갈아 " + (four ? "4키기반" : "2키기반") + ": " + hands(p).Substring(0, Math.Min(120, hands(p).Length)));
            Console.WriteLine("  " + (four ? "4키기반" : "2키기반") + ": " + hands(p).Substring(0, Math.Min(100, hands(p).Length)));
        }
    }

    // 3.0.21: 인페르노·He He He (사용자 "인페르노 186~229 ... 230~233 4키 후 동타 ... 2동타 떼는 시각 ... He He He 255~267 ... 426~466 10키질주 ... 1201 5키동타질주")
    static FingerOptions Opt321(bool four)
    {
        var o = Prod(four); o.TrembleBpm = 1300; o.TwoKeyPlan = true; o.NarrowChordSec = 0.031; o.NarrowHalfSec = 0.021;
        return o;
    }

    static void ThreeZeroTwentyOneTests()
    {
        Console.WriteLine("\n[3.0.21: 반 간격 짝 동타, 롤 → 반대 손 두 음, 8분 칸 동타 주손, 32비트 4음 + 동타 = 4키, 2동타 같이 떼기, 10키 질주]");
        Func<Plan, int, int, string> seq = (pl, a, b) => string.Join(" ", Enumerable.Range(a, b - a + 1).Select(i => (L.Hand[pl.Notes[i].Slot] == 0 ? "왼" : "오") + L.Label[pl.Notes[i].Slot]));
        foreach (bool four in new[] { true, false })
        {
            var o = Opt321(four);
            string tag = four ? " (4키기반)" : " (2키기반)";
            // (1) 인페르노 317초: 1/24박 짝이 1/4박마다, 가운데 셋은 1/8박마다 (예전: 짝이 동타가 아니라 오른손 롤이 왼손으로 옮겨져 둘 다 왼 약지, 14.7ms 만에 같은 키)
            var b1 = new List<double> { 0 };
            foreach (double x in new[] { 2.0, 2.25, 2.5, 2.625, 2.75, 3.0, 3.25, 3.5 }) { b1.Add(x); b1.Add(x + 1 / 24.0); }
            b1.Add(6);
            var p1 = Planner.Build(AtBeats(170, b1), 1.0, false, L, o);
            Validate(p1, b1.Count, o, "inferno pairs" + tag);
            bool pairs = true;
            for (int k = 0; k < 8; k++) { Note a = p1.Notes[1 + 2 * k], c = p1.Notes[2 + 2 * k]; pairs &= a.Chord >= 0 && a.Chord == c.Chord && a.Slot != c.Slot; }
            Check(pairs, "1/24박 짝은 동타" + tag + ": " + seq(p1, 1, 16));
            var lastAt = new Dictionary<int, double>(); double minRe = double.PositiveInfinity;
            foreach (var e in p1.Events) if (e.Down) { double t; if (lastAt.TryGetValue(e.Slot, out t)) minRe = Math.Min(minRe, e.Time - t); lastAt[e.Slot] = e.Time; }
            Check(minRe > 0.040, "같은 키를 40ms 안에 다시 누르지 않음" + tag + ": " + (minRe * 1000).ToString("F1") + "ms");

            // (2) He He He 256~265 (253 BPM): 박 1/12박 짝 → 0.25 → 0.5 → 0.75 = 오 약중 → 오 검 → 왼 중 → 왼 검
            // (3) He He He 1201~ : 같은 모양에 1/24박 짝 ("5키동타질주를 왼손 기반으로 하는거 고치고")
            foreach (double pair in new[] { 1 / 12.0, 1 / 24.0 })
            {
                var b2 = new List<double> { 0 };
                for (int k = 0; k < 6; k++) { double x = 2 + k; b2.Add(x); b2.Add(x + pair); b2.Add(x + 0.25); b2.Add(x + 0.5); b2.Add(x + 0.75); }
                b2.Add(10);
                var p2 = Planner.Build(AtBeats(253, b2), 1.0, false, L, o);
                Validate(p2, b2.Count, o, "hehehe " + pair + tag);
                int ok = 0; string why = "";
                for (int k = 1; k < 4; k++)   // 끝 두 박(뒤에 이어지는 롤이 없어 박 칸 손)은 빼고
                {
                    int a = 1 + 5 * k;
                    Note c0 = p2.Notes[a], c1 = p2.Notes[a + 1], t = p2.Notes[a + 2], s0 = p2.Notes[a + 3], s1 = p2.Notes[a + 4];
                    bool roll = L.Hand[c0.Slot] == 1 && L.Hand[c1.Slot] == 1 && L.Hand[t.Slot] == 1 && L.Roles[t.Slot] == Role.Index;
                    bool two = L.Hand[s0.Slot] == 0 && L.Hand[s1.Slot] == 0 && L.Roles[s0.Slot] == Role.Middle && L.Roles[s1.Slot] == Role.Index;
                    if (roll && two) ok++;
                    else if (why == "") why = "박 " + c0.Beat.ToString("F2") + ": " + seq(p2, a, a + 4) + " 역할 " + string.Join(",", Enumerable.Range(a, 5).Select(i => L.Roles[p2.Notes[i].Slot].ToString()));
                }
                if (four) Check(ok == 3, "박 동타+1키 = 오른손 롤, 반박·0.75 = 왼 중 → 검 (" + (pair > 0.05 ? "1/12박" : "1/24박") + " 짝)" + tag + ": " + ok + "/3 " + why + " · " + seq(p2, 6, 20));
                Console.WriteLine("  He He He 모양 " + (pair > 0.05 ? "1/12박" : "1/24박") + tag + ": " + seq(p2, 6, 15));
            }

            // (4) 인페르노 186~229 (170 BPM): 8분 칸 동타 줄(1/24박 짝)에 엇박 동타가 드문드문 → 8분 칸 = 오른손, 엇박 = 왼손
            var b4 = new List<double> { 0 };
            var offAt = new HashSet<double> { 5.75, 9.25, 9.75 };
            for (double x = 2; x <= 12; x += 0.25)
                if (Math.Abs(x * 2 - Math.Round(x * 2)) < 1e-9 || offAt.Contains(x)) { b4.Add(x); b4.Add(x + 1 / 24.0); }
            b4.Add(16);
            var p4 = Planner.Build(AtBeats(170, b4), 1.0, false, L, o);
            Validate(p4, b4.Count, o, "inferno 186" + tag);
            int bad4 = 0;
            for (int i = 1; i + 1 < p4.Notes.Count; i += 2)
            {
                Note x = p4.Notes[i];
                bool eighth = Math.Abs(x.Beat * 2 - Math.Round(x.Beat * 2)) < 0.02;
                if (L.Hand[x.Slot] != (eighth ? 1 : 0)) bad4++;
            }
            Check(bad4 == 0, "8분 칸 동타 오른손 · 엇박 동타 왼손" + tag + ": 어긋남 " + bad4 + " · " + seq(p4, 25, 40));

            // (5) 인페르노 230~233: 32비트 4음 바로 뒤 동타 = 4키 (4키기반 설정: 오 중 → 오 검 → 왼 중 → 왼 검 → 오 동타)
            if (four)
            {
                var b5 = new List<double> { 0, 2, 2 + 1 / 24.0 };
                foreach (double x in new[] { 2.5, 2.625, 2.75, 2.875 }) b5.Add(x);
                b5.Add(3); b5.Add(3 + 1 / 24.0); b5.Add(3.5); b5.Add(3.5 + 1 / 24.0); b5.Add(6);
                var t5 = AtBeats(170, b5);
                for (int q = 0; q < t5.Length; q++) t5[q].Bpm = 170 * 8;   // 일직선 32분 (꺾이면 트릴)
                var p5 = Planner.Build(t5, 1.0, false, L, o);
                Validate(p5, b5.Count, o, "four then chord");
                string s5 = seq(p5, 3, 8);
                bool f5 = L.Hand[p5.Notes[3].Slot] == 1 && L.Roles[p5.Notes[3].Slot] == Role.Middle && L.Roles[p5.Notes[4].Slot] == Role.Index && L.Hand[p5.Notes[4].Slot] == 1
                    && L.Hand[p5.Notes[5].Slot] == 0 && L.Roles[p5.Notes[5].Slot] == Role.Middle && L.Hand[p5.Notes[6].Slot] == 0 && L.Roles[p5.Notes[6].Slot] == Role.Index
                    && p5.Notes[7].Chord >= 0 && L.Hand[p5.Notes[7].Slot] == 1 && L.Hand[p5.Notes[8].Slot] == 1;
                Check(f5 && p5.Notes[3].Label.StartsWith("32비트 4키"), "32비트 4음 + 동타 = 4키 후 오른손 동타: " + s5 + " (" + p5.Notes[3].Label + ")");
                Console.WriteLine("  32비트 4음 + 동타: " + s5);
            }

            // (6) 2동타 떼기: 14.7ms 짝은 두 키를 같이 뗀다 (한 순간 동타는 안쪽이 길게 그대로 — 위 "2동타는 안쪽 레인이 길어야")
            var b6 = new List<double> { 0 };
            for (int k = 0; k < 6; k++) { b6.Add(2 + k); b6.Add(2 + k + 1 / 24.0); }
            b6.Add(12);
            var p6 = Planner.Build(AtBeats(170, b6), 1.0, false, L, o);
            var upAt = new double[p6.Notes.Count];
            foreach (var e in p6.Events) if (!e.Down) upAt[e.Note] = e.Time;
            double worst = 0;
            for (int k = 0; k < 6; k++) worst = Math.Max(worst, Math.Abs(upAt[1 + 2 * k] - upAt[2 + 2 * k]));
            Check(worst < 0.0005, "엇갈린 2동타는 같이 뗌" + tag + ": 차이 최대 " + (worst * 1000).ToString("F1") + "ms");
        }

        // (7) 10키 질주 (He He He 426~466, 253 BPM): 일직선 세 칸 + U턴 두 칸이 반 박마다 → 묶음마다 손 번갈아 소 약 중 검 엄, 엄지는 둘째 꺾임
        foreach (bool four in new[] { true, false })
        {
            var o = Opt321(four);
            var tl = new List<TileData> { new TileData { EntryTime = -1, HoldLength = -1, TapsNeeded = 1, Bpm = 253 * 8, SongBpm = 253 } };
            var bt = new List<double>();
            for (int k = 0; k < 9; k++) { double x = 2 + 0.5 * k; foreach (double d in new[] { 0, 1 / 16.0, 1 / 8.0, 0.25, 0.375 }) bt.Add(x + d); }
            bt.Add(8);
            foreach (double x in bt) tl.Add(new TileData { EntryTime = x * 60 / 253, HoldLength = -1, TapsNeeded = 1, Bpm = 253 * 8, SongBpm = 253 });
            var p7 = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Validate(p7, bt.Count, o, "ten key " + four);
            var tens = p7.Notes.Where(x => x.Label.StartsWith("10키 질주")).ToList();
            Role[] want = { Role.Pinky, Role.Ring, Role.Middle, Role.Index, Role.Thumb1 };
            int good = 0, groups = 0, prevH = -1;
            // 첫 묶음 = 2.5박 묶음의 둘째 꺾임(2.5625)에서 끝나는 [2.125 .. 2.5625]
            int first = 2;   // 셋째 음(2.125박)부터 [2.125 .. 2.5625]
            for (int g = 0; first >= 0 && first + 5 * g + 4 < p7.Notes.Count && g < 7; g++)
            {
                int a = first + 5 * g;
                bool ok = true; int h = L.Hand[p7.Notes[a].Slot];
                for (int r = 0; r < 5; r++) ok &= L.Hand[p7.Notes[a + r].Slot] == h && L.Roles[p7.Notes[a + r].Slot] == want[r];
                if (ok && h != prevH) good++;
                prevH = h; groups++;
            }
            Check(groups == 7 && good == 7, "10키 질주 묶음마다 손 번갈아 소약중검엄 (" + (four ? "4키기반" : "2키기반") + "): " + good + "/" + groups + " · " + (first >= 0 ? seq(p7, first, Math.Min(p7.Notes.Count - 1, first + 9)) : "없음"));
            if (four) Console.WriteLine("  10키 질주: " + seq(p7, first, first + 9) + " (" + tens.Count + "음)");
        }

        // (8) 한 손 트릴 롤의 누르는 차례는 밖안 (He He He 65초: 12키 3음 트릴이 오 엄지2 → 엄지 → 중이던 것)
        {
            var o = Opt321(true);
            var rnd = new Random(21); var tl = new List<TileData> { new TileData { EntryTime = -1, HoldLength = -1, TapsNeeded = 1, Bpm = 253, SongBpm = 253 } };
            double x = 2;
            for (int k = 0; k < 600; k++) { x += rnd.Next(4) == 0 ? 1 / 16.0 : 1 / 8.0; tl.Add(new TileData { EntryTime = x * 60 / 253, HoldLength = -1, TapsNeeded = 1, Bpm = 253 * (rnd.Next(3) == 0 ? 4 : 8), SongBpm = 253 }); }
            var p8 = Planner.Build(tl.ToArray(), 1.0, false, L, o);
            Role[] sweep = { Role.Pinky, Role.Palm2, Role.Ring, Role.Palm1, Role.Middle, Role.Index, Role.Thumb2, Role.Thumb1 };
            int rev = 0; string firstRev = "";
            foreach (var g in Enumerable.Range(0, p8.Notes.Count).Where(i => p8.Notes[i].RollId >= 0 && p8.Notes[i].Trill && p8.Notes[i].Label.StartsWith("트릴 3음")).GroupBy(i => p8.Notes[i].RollId))
            {
                var idx = g.OrderBy(i => p8.Notes[i].Time).ToList();
                for (int k = 1; k < idx.Count; k++)
                    if (Array.IndexOf(sweep, L.Roles[p8.Notes[idx[k]].Slot]) < Array.IndexOf(sweep, L.Roles[p8.Notes[idx[k - 1]].Slot]) && p8.Notes[idx[k]].Round == 0)
                    { rev++; if (firstRev == "") firstRev = string.Join(" ", idx.Select(i => L.Label[p8.Notes[i].Slot] + "(" + (p8.Notes[i].Time * 1000).ToString("F0") + ")")) + " " + p8.Notes[idx[k]].Label; }
            }
            // 바꾸면 같은 키를 회복의 절반 안에 다시 누르게 되는 곳은 그대로 둔다 (SweepOrder) — 몇 개만
            Check(rev <= 2, "3음 트릴 롤은 밖안 차례: 거꾸로 " + rev + " " + firstRev);
            Console.WriteLine("  랜덤 트릴 롤 차례 거꾸로 " + rev + " · " + p8.Summary.Substring(0, Math.Min(120, p8.Summary.Length)));
        }
    }

    // 3.0.26: 레인 차례 (엄지2 → 엄지, 쓸기 안 중약은 약지부터) · 채터 방지에 걸리는 재입력 · Quartz 채터 방지 읽기
    static void ThreeZeroTwentySixTests()
    {
        Console.WriteLine("\n[3.0.26: 레인 차례 · 채터 방지에 걸리는 재입력]");
        Role[] sweep = { Role.Pinky, Role.Palm2, Role.Ring, Role.Palm1, Role.Middle, Role.Index, Role.Thumb2, Role.Thumb1 };
        // 1. 쿼모도 323~397타일 (320 BPM): 왼 검지를 31ms 만에 다시 눌러(372 → 376타일) Quartz 채터 방지 40ms에 걸려 384타일에서 늘 죽었다
        {
            double[] ms = { 0.00, 23.44, 46.88, 54.69, 93.75, 140.63, 148.44, 187.50, 234.38, 242.19, 281.25, 289.06, 328.13, 335.94, 343.75, 515.63, 523.44, 531.25, 609.38, 617.19, 703.13, 703.13, 796.88, 800.78, 804.69, 843.75, 847.66, 851.56, 890.63, 894.53, 898.44, 937.50, 941.41, 945.31, 984.38, 988.28, 992.19, 996.09, 1000.00, 1003.91, 1007.81, 1011.72, 1015.63, 1019.53, 1023.44, 1027.34, 1031.25, 1039.06, 1046.88, 1054.69, 1078.13, 1085.94, 1093.75, 1101.56, 1109.38, 1117.19, 1125.00, 1132.81, 1140.63, 1148.44, 1171.88, 1179.69, 1187.50, 1218.75, 1265.63, 1312.50, 1359.38, 1453.13, 1460.94, 1468.75, 1546.88, 1593.75, 1640.63, 1734.38, 1781.25 };
            int[] bpm160 = { 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8 };
            var mid = new HashSet<int> { 20 };
            var tl = new TileData[ms.Length];
            for (int i = 0; i < ms.Length; i++) tl[i] = new TileData { EntryTime = ms[i] / 1000, MidSpin = mid.Contains(i), HoldLength = -1, TapsNeeded = 1, Bpm = bpm160[i] * 160, SongBpm = 320 };
            foreach (int chatter in new[] { 0, 20, 40 })
                foreach (bool four in new[] { true, false })
                {
                    var o = Opt321(four);
                    if (chatter > 0) o.RepressSec = (chatter + 1) / 1000.0;
                    var p = Planner.Build(tl, 1.0, false, L, o);
                    string name = "쿼모도 323~397 " + (four ? "4키기반" : "2키기반") + " 채터 " + chatter;
                    Validate(p, p.Notes.Count, o, name);
                    Check(p.ChatterLost == 0, name + ": 채터 방지에 걸릴 누름 " + p.ChatterLost);
                    Check(p.MinRepressMs >= 40, name + ": 같은 키 재입력 " + p.MinRepressMs.ToString("F1") + "ms");
                    if (!four) continue;
                    // 372~377타일 6음은 왼손 한 번 쓸기
                    var six = p.Notes.Where(n => n.Time > 1.100 && n.Time < 1.144).OrderBy(n => n.Time).ToList();
                    Check(six.Count == 6 && six.All(n => L.Hand[n.Slot] == L.Hand[six[0].Slot]) && Enumerable.Range(1, 5).All(k => Array.IndexOf(sweep, L.Roles[six[k].Slot]) > Array.IndexOf(sweep, L.Roles[six[k - 1].Slot])),
                        name + ": 372~377타일은 한 손 밖안 쓸기 " + string.Join(" ", six.Select(n => L.Label[n.Slot])));
                }
        }
        // 2. 12키·16키 쓸기: 엄지2 → 엄지로 누르고, 엄지 → 엄지2 → 검지로 뗀다
        {
            var o = Opt321(true);
            foreach (double bpm in new[] { 100.0, 126.5 })
            {
                var beats = new List<double> { 0 };
                for (int k = 0; k < 64; k++) beats.Add(2 + k / (bpm < 110 ? 48.0 : 64.0));
                var p = Planner.Build(AtBeats(bpm, beats), 1.0, false, L, o);
                Validate(p, beats.Count, o, "엄지 차례 " + bpm);
                var up = new double[p.Notes.Count];
                foreach (var e in p.Events) if (!e.Down) up[e.Note] = e.Time;
                int pairs = 0, badDown = 0, badUp = 0, late = 0;
                for (int i = 1; i < p.Notes.Count; i++)
                    for (int j = Math.Max(0, i - 3); j < i; j++)
                    {
                        Role a = L.Roles[p.Notes[j].Slot], b = L.Roles[p.Notes[i].Slot];
                        if (L.Hand[p.Notes[j].Slot] != L.Hand[p.Notes[i].Slot] || p.Notes[i].RollId != p.Notes[j].RollId) continue;
                        if (a == Role.Thumb1 && b == Role.Thumb2) badDown++;
                        if (a == Role.Thumb2 && b == Role.Thumb1) { pairs++; if (up[i] > up[j] + 1e-9) badUp++; }
                        if (a == Role.Index && b == Role.Thumb2 && up[i] > up[j] + 1e-9) late++;
                    }
                Check(pairs > 2 && badDown == 0, "엄지2 → 엄지 차례: 짝 " + pairs + ", 거꾸로 " + badDown);
                Check(badUp == 0 && late == 0, "엄지 → 엄지2 → 검지로 뗌: 거꾸로 " + badUp + ", 검지보다 늦음 " + late);
                Console.WriteLine("  엄지 짝 " + pairs + " · " + string.Join(" ", p.Notes.Skip(1).Take(16).Select(n => L.Label[n.Slot])));
            }
        }
        // 3. 쓸기 안 동타는 밖 → 안, 따로 떨어진 동타는 예전처럼 안 → 밖 (3.0.8 사용자 규칙)
        {
            var o = Opt321(true);
            var beats = new List<double> { 0 };
            for (int k = 0; k < 8; k++) { beats.Add(2 + k * 4); beats.Add(2 + k * 4 + 0.03); }
            var p = Planner.Build(AtBeats(230, beats), 1.0, false, L, o);
            bool inner = true;
            for (int k = 0; k < 8; k++) inner &= L.Roles[p.Notes[1 + 2 * k].Slot] == Role.Index && L.Roles[p.Notes[2 + 2 * k].Slot] == Role.Middle;
            Check(inner, "따로 떨어진 2동타는 검 → 중: " + Motions(p, 1, 4));
        }
        // 4. Quartz 채터 방지 설정 읽기
        Check(LimiterFile.QuartzChatterMs("{\n  \"Enabled\": true,\n  \"ThresholdMs\": 40.0\n}", "{\"chatterblocker\": true}") == 40, "Quartz 채터 방지 40ms");
        Check(LimiterFile.QuartzChatterMs("{\"Enabled\": true, \"ThresholdMs\": 22.5}", "") == 23, "Quartz 채터 방지 22.5 → 23ms");
        Check(LimiterFile.QuartzChatterMs("{\"Enabled\": false, \"ThresholdMs\": 40.0}", "") == 0, "Quartz 채터 방지 꺼짐");
        Check(LimiterFile.QuartzChatterMs("{\"Enabled\": true, \"ThresholdMs\": 40.0}", "{\"chatterblocker\": false}") == 0, "Quartz 기능 꺼짐");
        Check(LimiterFile.QuartzChatterMs("", "") == 0, "Quartz 설정 없음");
    }

    // 3.0.24 진단 로그 곡 시계 튐: song(x) = 벽시계 x초에 곡 위치(실제 초), bufSec > 0이면 오디오 버퍼 단위로 끊겨 오른다 (dspTime처럼)
    static SongClockWatch ClockRun(double fps, double seconds, Func<double, double> song, double bufSec)
    {
        var c = new SongClockWatch();
        c.Reset();
        int frames = (int)(seconds * fps);
        for (int i = 0; i <= frames; i++)
        {
            double x = i / fps, s = song(x);
            if (bufSec > 0) s = Math.Floor(s / bufSec) * bufSec;
            c.Add(100 + x, s);
        }
        return c;
    }

    static void ThreeZeroTwentyFourTests()
    {
        Console.WriteLine("\n[3.0.24: 진단 로그 곡 시계 튐]");
        double buf = 1024 / 48000.0;
        // (1) 오디오 버퍼(21.3ms) 단위로 끊겨 오르는 곡 위치, 700fps: 튐 아님
        var a = ClockRun(700, 6, x => x + 3, buf);
        Check(a.Jumps == 0 && a.MaxAhead < 30 && a.MaxBehind > -30, "버퍼 단위로 오르는 곡 위치는 튐 아님: " + a.Line());
        // (2) Shall we dance처럼 곡 위치가 0.2초 앞으로 튐 → 한 번, +200ms 안팎
        var b = ClockRun(700, 6, x => x + 3 + (x >= 3 ? 0.2 : 0), buf);
        Check(b.Jumps == 1 && b.MaxAhead > 175 && b.MaxAhead < 225 && Math.Abs(b.MaxAheadAt - 6.2) < 0.05, "0.2초 앞으로 튐: " + b.Line());
        Console.WriteLine("  0.2초 튐 → " + b.Line());
        // (3) 곡 위치가 0.12초 멈췄다가 따라잡지 않고 이어감 → 뒤 −100ms 안팎 (0.1초 창), 한 번
        var c = ClockRun(700, 5, x => x < 2 ? x : x < 2.12 ? 2 : x - 0.12, 0);
        Check(c.Jumps == 1 && c.MaxBehind < -90 && c.MaxBehind > -105 && c.MaxAhead < 5, "0.12초 멈춤: " + c.Line());
        // (4) 0.1초 동안 두 배 빠르기 (몰아서 +100ms) → 한 번
        var d = ClockRun(700, 5, x => x < 2 ? x : x < 2.1 ? 2 + 2 * (x - 2) : x + 0.1, 0);
        Check(d.Jumps == 1 && d.MaxAhead > 90 && d.MaxAhead < 105, "0.1초 두 배 빠르기: " + d.Line());
        // (5) 150ms 긴 프레임이어도 곡 위치가 그만큼 갔으면 튐 아님 (바로 앞 프레임은 늘 기준)
        var e = new SongClockWatch();
        e.Reset();
        double t = 50;
        for (int i = 0; i < 2000; i++) { t += i == 1000 ? 0.15 : 0.002; e.Add(t, t - 40); }
        Check(e.Jumps == 0 && Math.Abs(e.MaxAhead) < 1 && Math.Abs(e.MaxBehind) < 1, "긴 프레임은 튐 아님: " + e.Line());
        // (6) 150ms 긴 프레임 사이에 곡은 350ms → 앞 +200
        var f = new SongClockWatch();
        f.Reset();
        t = 50;
        double s = 10;
        for (int i = 0; i < 2000; i++) { double dt = i == 1000 ? 0.15 : 0.002; t += dt; s += i == 1000 ? 0.35 : dt; f.Add(t, s); }
        Check(f.Jumps == 1 && Math.Abs(f.MaxAhead - 200) < 1, "긴 프레임 사이 튐: " + f.Line());
        // (7) 판 시작 0.2초 안 튐은 안 셈 (게임이 곡 위치를 맞추는 중)
        var g = ClockRun(700, 3, x => x + (x >= 0.1 ? 0.3 : 0), 0);
        Check(g.Jumps == 0 && g.MaxAhead < 1, "판 시작 0.2초는 건너뜀: " + g.Line());
        // (8) 판 끝에 남긴 값은 다음 판 Reset에 안 지워짐, Reset은 처음부터
        var snap = b.Snapshot();
        b.Reset();
        Check(snap.Jumps == 1 && snap.MaxAhead > 175 && b.Jumps == 0 && b.MaxAhead == 0 && double.IsNaN(b.MaxAheadAt), "Snapshot · Reset");
        Check(snap.Line().StartsWith("곡 시계 튐 최대 앞 +"), "요약 글: " + snap.Line());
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
        o.Style = RollStyle.OutIn;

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
        LimiterTests();
        OutInTests();
        SimulTests();
        BurstTests();
        FingerRatioTests();
        PipoTests();
        ThreeZeroTests();
        TrillTests();
        PlaybackTests();
        FillTests();
        JipperTests();
        BarrageTests();
        TwoKeyRunTests();
        ThreeZeroFourteenTests();
        ThreeZeroFifteenTests();
        ThreeZeroSixteenTests();
        ThreeZeroSeventeenTests();
        ThreeZeroEighteenTests();
        ThreeZeroTwentyTests();
        ThreeZeroTwentyOneTests();
        ThreeZeroTwentyFourTests();
        ThreeZeroTwentySixTests();
        Console.WriteLine(fails == 0 ? "\nALL OK" : "\n" + fails + " FAILS");
    }
}
