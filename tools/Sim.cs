// 맵 시뮬레이션: python parse.py level.adofai tiles.csv  →  Sim tiles.csv events.csv [시작타일 끝타일]
// tiles.csv 대신 게임 안 계획이 쓴 타일 (모드 폴더 last_tiles.csv, 3.0.9)을 넣으면 게임 안 계획과 똑같다
// 매크로 계획기(src/Core)를 그 맵에 돌려 요약·구간·오차를 찍고, 시작~끝 타일의 입력을 한 줄씩 보여 준다.
using System; using System.IO; using System.Linq; using System.Collections.Generic; using System.Globalization; using TabeopMacro.Core;
static class Sim { static void Main(string[] a) {
  Console.OutputEncoding = System.Text.Encoding.UTF8;
  var ci = CultureInfo.InvariantCulture;
  var tiles = File.ReadAllLines(a[0]).Select(l => l.Split(',')).Select(q => new TileData { EntryTime = double.Parse(q[0], ci), MidSpin = q[1] == "1", HoldLength = q.Length > 3 ? int.Parse(q[3]) : -1, TapsNeeded = q.Length > 6 ? int.Parse(q[6]) : 1, Bpm = double.Parse(q[2], ci), Auto = q.Length > 4 && q[4] == "1", SongBpm = q.Length > 5 ? double.Parse(q[5], ci) : 0, KeyLimit = q.Length > 7 ? int.Parse(q[7]) : 0 }).ToArray();
  // 환경 변수: SETTINGS=모드의 Settings.txt 경로 (그 배치·설정 그대로 계획), BASE=4 / BASE=2 (기반 바꿔 보기),
  //            LIMITER=KeyboardChatterBlocker의 Setting.json 경로 (키 제한·채터 임계값에 걸리는 입력 찾기)
  string err; Layout L; FingerOptions o;
  string sp = Environment.GetEnvironmentVariable("SETTINGS");
  var st0 = string.IsNullOrEmpty(sp) ? new TabeopMacro.Settings() : TabeopMacro.Settings.Load(sp);
  if (Environment.GetEnvironmentVariable("BASE") == "4") st0.Base = 1;
  if (Environment.GetEnvironmentVariable("BASE") == "2") st0.Base = 0;
  L = Layout.Parse(st0.LeftKeys, st0.RightKeys, st0.LeftThumb, st0.RightThumb, st0.LeftPalm, st0.RightPalm, st0.MaxKeys, out err);
  if (L == null) { Console.WriteLine("키 배치 오류: " + err); return; }
  o = st0.ToOptions();
  Console.WriteLine("설정: " + string.Join(" ", L.Label) + " · 밖안 · " + (st0.Base == 1 ? "4키기반(800)" : "2키기반(1200)") + " · 손속 " + o.LeftBpm + " · 손가락 " + (o.FingerSec * 1000).ToString("F0") + "ms");
  string lp0 = Environment.GetEnvironmentVariable("LIMITER");
  if (!string.IsNullOrEmpty(lp0)) { int cm = LimiterFile.Parse(File.ReadAllText(lp0)).ChatterMs; if (cm > 0) o.RepressSec = (cm + 1) / 1000.0; }  // 게임 안과 같게: 재입력을 채터 임계값보다 넓게
  // CHATTER=ms: 채터 방지 임계값 (Quartz 등)을 넣어 본다 (3.0.26)
  int chm; if (int.TryParse(Environment.GetEnvironmentVariable("CHATTER"), out chm) && chm > 0) o.RepressSec = (chm + 1) / 1000.0;
  var sw = System.Diagnostics.Stopwatch.StartNew();
  var p = Planner.Build(tiles, 1.0, false, L, o);
  Console.WriteLine("계획 " + sw.ElapsedMilliseconds + "ms: " + p.Summary);
  var n = p.Notes;
  Console.WriteLine("같은 키를 다시 누르는 가장 짧은 간격 " + p.MinRepressMs.ToString("F1") + "ms · 쓰는 키: " + string.Join(" ", n.Select(x => x.Slot).Distinct().OrderBy(x => x).Select(x => L.Label[x])));
  string lp = Environment.GetEnvironmentVariable("LIMITER");
  if (!string.IsNullOrEmpty(lp)) {
    var lf = LimiterFile.Parse(File.ReadAllText(lp));
    var bad = n.Where(x => lf.Enabled && !lf.AllowedVk.Contains(L.Vk[x.Slot])).ToList();
    Console.WriteLine("키 제한(" + lf.Profile + ", 허용 " + lf.AllowedVk.Count + "키, 채터 " + lf.ChatterMs + "ms): 배치에서 빠진 키 [" + string.Join(" ", lf.Missing(L)) + "] · 무시될 입력 " + bad.Count
      + (bad.Count > 0 ? " (처음: 타일 " + bad[0].Tile + ", " + bad[0].Time.ToString("F3") + "s, " + L.Label[bad[0].Slot] + ")" : "")
      + (p.MinRepressMs < lf.ChatterMs ? " · ⚠ 채터 임계값보다 빠른 재입력 있음" : ""));
  }
  // 키 수 분포
  Console.WriteLine("구간 키 수별 입력: " + string.Join(", ", n.GroupBy(x => x.Tier).OrderBy(g => g.Key).Select(g => g.Key + "키 " + g.Count())));
  // 가장 빠른 간격
  var gaps = Enumerable.Range(1, Math.Max(0, n.Count - 1)).Select(i => n[i].Time - n[i - 1].Time).Where(g => g > 1e-6).ToList();
  if (gaps.Count > 0) Console.WriteLine("가장 짧은 입력 간격 " + (gaps.Min() * 1000).ToString("F2") + "ms (= " + (60 / gaps.Min()).ToString("F0") + " BPM), 동시(0ms) 입력 " + Enumerable.Range(1, n.Count - 1).Count(i => n[i].Time - n[i - 1].Time <= 1e-6));
  // 손별 최소 타격 간격
  for (int h = 0; h < 2; h++) { var ts = p.Strikes.Where(s => s.Hand == h).Select(s => s.Time).OrderBy(x => x).ToList(); if (ts.Count < 2) continue; double m = Enumerable.Range(1, ts.Count - 1).Min(i => ts[i] - ts[i - 1]); Console.WriteLine((h == 0 ? "왼손" : "오른손") + " 타격 " + ts.Count + "번, 최소 간격 " + (m * 1000).ToString("F1") + "ms (= " + (60 / m).ToString("F0") + " BPM)"); }
  // 판정 오차 분포
  var errs = n.Select(x => Math.Abs(x.Press - x.Time) * 1000).ToList();
  foreach (var x in n.Where(x => Math.Abs(x.Press - x.Time) * 1000 > 16.67).Take(3)) Console.WriteLine("  큰 오차: " + TimeSpan.FromSeconds(x.Time).ToString(@"m\:ss\.fff") + " " + x.Label + " " + ((x.Press - x.Time) * 1000).ToString("F1") + "ms");
  foreach (var x in n.Where(x => x.Label.Contains("손 속도 초과")).Take(5)) Console.WriteLine("  손 속도 초과: 타일 " + x.Tile + " " + TimeSpan.FromSeconds(x.Time).ToString(@"m\:ss\.fff") + " " + x.Label);
  Console.WriteLine("오차: 0ms " + errs.Count(e => e < 0.01) + ", ≤5ms " + errs.Count(e => e >= 0.01 && e <= 5) + ", ≤16.7ms(XP) " + errs.Count(e => e > 5 && e <= 16.67) + ", 그 이상 " + errs.Count(e => e > 16.67));
  // 구간 타임라인 (같은 Tier 연속 묶음, 0.5초 이상)
  Console.WriteLine("구간 (0.5초 이상):");
  int st = 0;
  for (int i = 1; i <= n.Count; i++) {
    if (i == n.Count || n[i].Tier != n[st].Tier) {
      double d = n[i - 1].Time - n[st].Time;
      if (d >= 0.5 && n[st].Tier >= 4) {
        var lab = n.Skip(st).Take(i - st).GroupBy(x => x.Label.Split('·')[0].Trim()).OrderByDescending(g => g.Count()).First().Key;
        double gg = d / Math.Max(1, i - st - 1);
        Console.WriteLine("  " + TimeSpan.FromSeconds(n[st].Time).ToString(@"m\:ss\.f") + "~" + TimeSpan.FromSeconds(n[i - 1].Time).ToString(@"m\:ss\.f") + "  " + n[st].Tier + "키  " + (i - st) + "타  평균 " + (60 / gg).ToString("F0") + " BPM  [" + lab + "]");
      }
      st = i;
    }
  }
  // 엄지·손날이 손가락 없이 혼자 눌린 곳 (사용자 규칙 3.0: 있으면 안 됨)
  int lone = 0;
  foreach (var x in n) { if ((int)L.Roles[x.Slot] < 4) continue;
    bool ok = n.Any(y => y != x && (int)L.Roles[y.Slot] < 4 && L.Hand[y.Slot] == L.Hand[x.Slot]
      && ((x.Strike >= 0 && y.Strike == x.Strike) || (x.RollId >= 0 && y.RollId == x.RollId) || (x.Group >= 0 && y.Group == x.Group)));
    if (!ok) { if (lone < 3) Console.WriteLine("  혼자 눌린 엄지·손날: 타일 " + x.Tile + " " + TimeSpan.FromSeconds(x.Time).ToString(@"m\:ss\.fff") + " " + L.Label[x.Slot] + " " + x.Label); lone++; } }
  Console.WriteLine("혼자 눌린 엄지·손날 " + lone);
  // 3.0.15: 16키로도 손속을 못 지키는 음 (게임에서는 이런 맵은 재생하지 않는다)
  Console.WriteLine("16키 넘음 " + p.BeyondTotal + " (손 속도 초과 " + p.BeyondCap + ", 타격 안 재입력 " + p.BeyondRound + (p.NeedsMoreKeys ? " → 게임에서 재생 안 함" : "") + ") · 회복 절반 안 재입력 " + p.BeyondRepress
    + (p.BeyondFirst >= 0 ? " · 처음: 타일 " + n[p.BeyondFirst].Tile + " " + TimeSpan.FromSeconds(n[p.BeyondFirst].Time).ToString(@"m\:ss\.fff") + " " + n[p.BeyondFirst].Label : ""));
  if (o.RepressSec > 0) Console.WriteLine("채터 방지에 걸릴 누름 " + p.ChatterLost + (p.ChatterFirst >= 0 ? " · 처음: 타일 " + n[p.ChatterFirst].Tile + " " + n[p.ChatterFirst].Label : ""));
  // 검지부터 안 이어진 손 동작 (3.0.12 사용자 규칙: 중만 · 중약 · 검약 같은 동작이 없어야 함)
  { int gapN = 0; var why = new Dictionary<string, int>();
    foreach (int gi in Planner.GapPresses(p, L, o)) { gapN++;
      var x = n[gi]; string fs = "검중약소"[(int)L.Roles[x.Slot]].ToString();
      string k = fs + " · " + x.Label.Split('·')[0].Trim(); why[k] = (why.ContainsKey(k) ? why[k] : 0) + 1;
      if (gapN <= 4) Console.WriteLine("  검지부터 안 이어진 동작: 타일 " + x.Tile + " " + TimeSpan.FromSeconds(x.Time).ToString(@"m\:ss\.fff") + " " + (L.Hand[x.Slot] == 0 ? "왼" : "오") + " " + fs + " " + x.Label); }
    Console.WriteLine("검지부터 안 이어진 동작 " + gapN + (gapN > 0 ? " (" + string.Join(", ", why.OrderByDescending(kv => kv.Value).Take(8).Select(kv => kv.Key + " " + kv.Value)) + ")" : "")); }
  var upAt = new double[n.Count]; foreach (var e in p.Events) if (!e.Down) upAt[e.Note] = e.Time;
  if (a.Length > 3) { int t0 = int.Parse(a[2]), t1 = int.Parse(a[3]);
    for (int i = 0; i < n.Count; i++) { var x = n[i]; if (x.Tile < t0 || x.Tile > t1) continue;
      double gap = i > 0 ? (x.Time - n[i-1].Time) * 1000 : 0;
      Console.WriteLine(x.Tile.ToString().PadLeft(5) + " " + (x.Time).ToString("F3") + " Δ" + gap.ToString("F1").PadLeft(6) + "ms beat " + x.Beat.ToString("F3") + " t" + x.Tier + " " + (L.Hand[x.Slot]==0?"왼":"오") + " " + L.Label[x.Slot].PadRight(4) + " " + ((x.Press-x.Time)*1000).ToString("F1").PadLeft(6) + " 뗌+" + ((upAt[i]-x.Press)*1000).ToString("F0").PadLeft(3) + "  " + x.Label + (x.Hand >= 0 && x.Hand != L.Hand[x.Slot] ? "  [계획 " + (x.Hand == 0 ? "왼" : "오") + "]" : "")); } }
  using (var f = new StreamWriter(a[1])) {
    f.WriteLine(string.Join("|", L.Label) + ";" + string.Join("|", Enumerable.Range(0, L.Count).Select(i => L.Hand[i])) + ";" + string.Join("|", L.Vk));   // 이름;손;VK
    foreach (var e in p.Events) f.WriteLine(e.Time.ToString("R", ci) + "," + e.Slot + "," + (e.Down ? 1 : 0) + "," + e.Note + "," + n[e.Note].Tier + "," + n[e.Note].Sync + "," + n[e.Note].Tile);   // 마지막 칸 = 타일 (tufreplay.py)
  }
}}
