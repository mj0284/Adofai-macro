using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using TabeopMacro.Core;
using UnityModManagerNet;

namespace TabeopMacro.Game
{
    // 진단 로그 모드 (3.0.22, 사용자 "갑자기 죽는문제가 있었는데 아마 내 컴퓨터 문제인거같아 모드충돌같은거일수 있으니 로그 모드 만들어서 테스트 해보자").
    //  매크로를 켜지 않고 손으로 칠 때도 레벨 안에서는 늘 기록한다:
    //  - 키마다: 키가 생긴 시각(윈도우 이벤트 시각) → 이 모드 훅이 받기까지, 이 모드 훅 뒤 체인(다음 훅들)이 키를 넘겨받아 끝내기까지.
    //    체인은 "탐침 훅"으로 둘로 나눈다: 탐침은 모드를 읽을 때 한 번 단다 → 그 뒤에 단 훅(TUFReplay 같은 모드·게임 뒤에 켠 프로그램)은 탐침 앞,
    //    그 전에 단 훅(게임 비동기 입력·게임보다 먼저 켠 프로그램)은 탐침 뒤. 이 모드 훅은 판마다 다시 달아 맨 앞.
    //  - 프레임마다: 프레임 길이, 곡 위치, GC 횟수.
    //  - 판이 끝날 때 요약 한 줄 (Player.log와 diag/판요약.txt), 죽으면 죽기 전 3초를 diag/ 파일로 (키·긴 프레임·모드 목록·하모니 패치가 겹치는 게임 함수).
    //  - 바깥 탐침 (3.0.23, tools/HookProbe.exe를 게임보다 먼저 켜 둠)이 있으면 그 파일(diag/바깥탐침.log)을 읽어 "탐침 뒤"를 다시 나눈다:
    //    게임 입력 몫(게임 비동기 입력 훅 · 바깥 탐침 뒤에 켠 프로그램) / 먼저 켠 프로그램 몫(바깥 탐침보다 먼저 켠 프로그램). 같은 QPC 시계라 키마다 맞춘다.
    //  - 곡 시계 튐 (3.0.24, Core/SongClockWatch): 프레임마다 곡 위치가 벽시계보다 0.1초 창 안에서 얼마나 앞서거나 뒤졌는지.
    //    사용자 "가끔 툭하고 이유없이 죽어" — 키 없이 다음 타일 전에 죽은 판(소리 쪽에서 곡 위치가 앞으로 튀면 공이 타일을 지나쳐 놓침).
    //  훅 안에서는 미리 잡아 둔 배열에 숫자만 쓴다 (할당 없음).
    internal static class Diag
    {
        public static volatile bool On;
        const int KeyCap = 8192, FrameCap = 32768;
        struct KeyRec
        {
            public long In, Out, ProbeIn, ProbeOut;   // Stopwatch 시각 (0 = 없음)
            public int Vk;
            public bool Down, Injected, Blocked;
            public uint EvTick, InTick;              // 윈도우 이벤트 시각 · 이 모드 훅이 받은 시각 (GetTickCount ms)
            public float Game, Outer;                // 바깥 탐침과 맞춘 몫 (ms, -1 = 못 맞춤): 탐침 ~ 바깥 탐침 / 바깥 탐침 뒤
        }
        struct FrameRec { public long Qpc; public double Real, Pitch; public float Dt, Step; public int Gc; public bool Playing; }   // Step = 곡 시계 튐 ms (3.0.24, NaN = 안 셈)
        static readonly KeyRec[] keys = new KeyRec[KeyCap];
        static readonly FrameRec[] frames = new FrameRec[FrameCap];
        static int keyN, frameN;
        public static volatile int CurIdx = -1;     // 이 모드 훅이 다음 훅을 부르는 중인 기록 (탐침이 그 기록에 쓴다)

        [DllImport("kernel32.dll")] static extern uint GetTickCount();

        // ---- 훅 스레드에서 ----
        public static int KeyIn(int vk, bool down, bool injected, uint evTick)
        {
            if (!On) return -1;
            int i = keyN % KeyCap;
            keys[i] = new KeyRec { In = Stopwatch.GetTimestamp(), Vk = vk, Down = down, Injected = injected, EvTick = evTick, InTick = GetTickCount(), Game = -1, Outer = -1 };
            keyN++;
            return i;
        }
        public static void Blocked(int i) { if (i >= 0) keys[i].Blocked = true; }
        public static void KeyOut(int i) { if (i >= 0) keys[i].Out = Stopwatch.GetTimestamp(); }

        // ---- 탐침 훅 (자기 스레드 + 메시지 루프) ----
        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)]
        struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        static readonly LowLevelKeyboardProc probeProc = Probe;
        static IntPtr probe = IntPtr.Zero;
        static Thread probeThread;
        static uint probeTid;
        public static string ProbeError = "";

        static IntPtr Probe(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return CallNextHookEx(probe, nCode, wParam, lParam);
            int i = CurIdx;
            if (i >= 0 && keys[i].ProbeIn == 0 && keys[i].Vk == Marshal.ReadInt32(lParam, 0)) keys[i].ProbeIn = Stopwatch.GetTimestamp(); else i = -1;
            IntPtr r = CallNextHookEx(probe, nCode, wParam, lParam);
            if (i >= 0) keys[i].ProbeOut = Stopwatch.GetTimestamp();
            return r;
        }

        static void ProbeLoop()
        {
            try
            {
                probeTid = GetCurrentThreadId();
                probe = SetWindowsHookEx(13, probeProc, GetModuleHandle(null), 0);
                if (probe == IntPtr.Zero) { ProbeError = "탐침 훅 설치 실패 (" + Marshal.GetLastWin32Error() + ")"; return; }
                MSG msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
            }
            catch (Exception e) { ProbeError = e.Message; }
            finally
            {
                if (probe != IntPtr.Zero) UnhookWindowsHookEx(probe);
                probe = IntPtr.Zero;
            }
        }

        // 설정을 따라 켜고 끈다 (Driver.Update에서 매 프레임)
        public static void Apply(bool want)
        {
            if (want == On) return;
            On = want;
            if (want && probeThread == null && Native.IsWindows)
            {
                probeThread = new Thread(ProbeLoop) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "TabeopMacro DiagProbe" };
                probeThread.Start();
                Main.Log("진단 로그 켬 (탐침 훅 설치)");
            }
            else if (!want)
            {
                if (probeThread != null && probeTid != 0) PostThreadMessage(probeTid, 0x0012, IntPtr.Zero, IntPtr.Zero);
                probeThread = null; probeTid = 0;
                Main.Log("진단 로그 끔");
            }
        }

        public static void Shutdown() { Apply(false); }

        // ---- 메인 스레드: 프레임마다 ----
        static long lastFrame;
        static bool wasPlaying;
        static long playStart;
        static double playStartReal, lastReal;
        static int playGc0;
        static string levelName = "";
        sealed class Pending { public string Why, Level; public long Now, Start; public double StartReal, LastReal; public bool Macro; public SongClockWatch Clock; }
        static Pending pending;
        static readonly SongClockWatch clock = new SongClockWatch();

        public static void Frame(bool inLevel, string state, bool paused, double real, double pitch, bool macro)
        {
            if (!On) { wasPlaying = false; return; }
            long now = Stopwatch.GetTimestamp();
            float dt = lastFrame == 0 ? 0 : (float)((now - lastFrame) * 1000.0 / Stopwatch.Frequency);
            lastFrame = now;
            bool playing = inLevel && !paused && (state == "PlayerControl" || state == "Countdown" || state == "Checkpoint");
            // 판 시작 · 끝 (되감기 = 재시작도 끝)
            bool rewind = wasPlaying && playing && real < lastReal - 0.05;
            // 곡 시계 튐: 판 안 프레임과 판이 끝난 그 프레임까지 (죽게 만든 튐이 그 프레임일 수 있음)
            double wall = now / (double)Stopwatch.Frequency;
            float step = float.NaN;
            if (wasPlaying && inLevel && !rewind) { clock.Add(wall, real); step = (float)clock.LastStep; }
            int gc = GC.CollectionCount(0);
            frames[frameN % FrameCap] = new FrameRec { Qpc = now, Real = real, Pitch = pitch > 0 ? pitch : 1, Dt = dt, Step = step, Gc = gc, Playing = playing };
            frameN++;
            // 판 끝 요약은 0.3초 뒤에 쓴다 (바깥 탐침이 마지막 키를 파일에 쓸 시간)
            if (pending != null && (now - pending.Now > 0.3 * Stopwatch.Frequency || (wasPlaying && (!playing || rewind)))) { Pending p = pending; pending = null; End(p); }
            if (wasPlaying && (!playing || rewind))
            {
                string why = rewind ? "재시작" : state == "Fail" || state == "Fail2" ? "죽음" : state == "Won" ? "클리어" : paused ? "일시정지" : !inLevel ? "레벨 나감" : state;
                // 일시정지로 끝난 판은 곡 시계 튐을 안 쓴다 (3.0.25): Esc를 누른 그 프레임 앞뒤로 게임이 곡 위치를 0.2~0.3초 되돌려서 "뒤 −180~−310ms"가 찍혔다
                pending = new Pending { Why = why, Now = now, Macro = macro, Start = playStart, StartReal = playStartReal, LastReal = lastReal, Level = levelName,
                    Clock = why == "일시정지" ? null : clock.Snapshot() };
            }
            if (playing && (!wasPlaying || rewind))
            {
                playStart = now; playStartReal = real; playGc0 = gc;
                clock.Reset(); clock.Add(wall, real);
                string lp = GameBridge.LevelPath();
                levelName = string.IsNullOrEmpty(lp) ? "?" : Path.GetFileName(Path.GetDirectoryName(lp) ?? "") + "/" + Path.GetFileName(lp);
                KeyHook.Reinstall();   // 이 모드 훅을 맨 앞에 (손으로 칠 때도)
            }
            wasPlaying = playing;
            if (playing) lastReal = real;
        }

        // ---- 판 끝: 요약 (죽으면 파일) ----
        sealed class Sum
        {
            public int Keys, Hand, Macro, Blocked, SlowChain, SlowBefore;
            public double MaxBefore, MaxChain, MaxPre, MaxPost, MaxFrame; public int LongFrames, Gc;
            public double MaxChainAt = double.NaN, MaxFrameAt = double.NaN;
            public int Matched, Probed; public double MaxGame, MaxOuter;
            public SongClockWatch Clock;
        }

        static double Ms(long a, long b) { return (b - a) * 1000.0 / Stopwatch.Frequency; }

        // Stopwatch 시각 → 곡 위치(실제 초): 그 시각 바로 앞 프레임에서 이어 셈
        static double RealAt(long qpc)
        {
            int n = Math.Min(frameN, FrameCap);
            for (int k = 1; k <= n; k++)
            {
                FrameRec f = frames[(frameN - k) % FrameCap];
                if (f.Qpc <= qpc) return f.Real + (qpc - f.Qpc) / (double)Stopwatch.Frequency;
            }
            return double.NaN;
        }

        static Sum Summarize(long from, long to)
        {
            var s = new Sum();
            int n = Math.Min(keyN, KeyCap);
            for (int k = 1; k <= n; k++)
            {
                KeyRec r = keys[(keyN - k) % KeyCap];
                if (r.In < from) break;
                if (r.In > to) continue;
                s.Keys++;
                if (r.Injected) s.Macro++; else s.Hand++;
                if (r.Blocked) { s.Blocked++; continue; }
                double before = unchecked((int)(r.InTick - r.EvTick));
                if (before >= 0 && before < 5000) { s.MaxBefore = Math.Max(s.MaxBefore, before); if (before > 20) s.SlowBefore++; }
                if (r.Out != 0)
                {
                    double ch = Ms(r.In, r.Out);
                    if (ch > s.MaxChain) { s.MaxChain = ch; s.MaxChainAt = RealAt(r.In); }
                    if (ch > 8) s.SlowChain++;
                }
                if (r.ProbeIn != 0) s.MaxPre = Math.Max(s.MaxPre, Ms(r.In, r.ProbeIn));
                if (r.ProbeIn != 0 && r.ProbeOut != 0) { s.MaxPost = Math.Max(s.MaxPost, Ms(r.ProbeIn, r.ProbeOut)); s.Probed++; }
                if (r.Game >= 0) { s.Matched++; s.MaxGame = Math.Max(s.MaxGame, r.Game); s.MaxOuter = Math.Max(s.MaxOuter, r.Outer); }
            }
            int fn = Math.Min(frameN, FrameCap);
            int gcFirst = -1, gcLast = -1;
            for (int k = 1; k <= fn; k++)
            {
                FrameRec f = frames[(frameN - k) % FrameCap];
                if (f.Qpc < from) break;
                if (f.Qpc > to) continue;
                if (gcLast < 0) gcLast = f.Gc;
                gcFirst = f.Gc;
                if (!f.Playing) continue;
                if (f.Dt > s.MaxFrame) { s.MaxFrame = f.Dt; s.MaxFrameAt = f.Real; }
                if (f.Dt > 20) s.LongFrames++;
            }
            s.Gc = gcFirst >= 0 ? gcLast - gcFirst : 0;
            return s;
        }

        static string SumLine(Sum s)
        {
            return string.Format("키 {0}개(손 {1} · 매크로 {2}{3}) · 키가 이 모드 훅까지 최대 {4:F0}ms(20ms 넘음 {5}번) · 이 모드 훅 뒤 체인 최대 {6:F1}ms{7}(8ms 넘음 {8}번)"
                + " = 탐침 앞 훅들(나중에 단 훅: TUFReplay 등) 최대 {9:F1}ms · 탐침 뒤 훅들(게임 입력·먼저 켠 프로그램) 최대 {10:F1}ms · 가장 긴 프레임 {11:F0}ms{12}(20ms 넘음 {13}번) · GC {14}번",
                s.Keys, s.Hand, s.Macro, s.Blocked > 0 ? " · 막음 " + s.Blocked : "", s.MaxBefore, s.SlowBefore, s.MaxChain,
                double.IsNaN(s.MaxChainAt) ? "" : " (곡 " + s.MaxChainAt.ToString("F2") + "초)", s.SlowChain, s.MaxPre, s.MaxPost,
                s.MaxFrame, double.IsNaN(s.MaxFrameAt) ? "" : " (곡 " + s.MaxFrameAt.ToString("F2") + "초)", s.LongFrames, s.Gc)
                + (s.Clock != null ? " · " + s.Clock.Line() : "")
                + (s.Matched > 0 ? string.Format(" · 바깥 탐침과 맞춘 키 {0}/{1}: 탐침 뒤 = 게임 입력 몫 최대 {2:F1}ms + 먼저 켠 프로그램 몫 최대 {3:F1}ms", s.Matched, s.Probed, s.MaxGame, s.MaxOuter)
                    : outerState.Length > 0 ? " · " + outerState : "");
        }

        // ---- 바깥 탐침 파일 (diag/바깥탐침.log: In,Out,Vk,Down,Injected — QPC) ----
        static string outerState = "";
        static void MatchOuter(long from, long to)
        {
            outerState = "";
            string path = Path.Combine(Path.Combine(Main.ModPath, "diag"), "바깥탐침.log");
            if (!File.Exists(path)) return;
            if ((DateTime.Now - File.GetLastWriteTime(path)).TotalMinutes > 5) { outerState = "바깥 탐침 파일이 5분 넘게 안 바뀜 (꺼져 있음)"; return; }
            var ext = new List<long[]>();
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length, start = Math.Max(0, len - (4 << 20));
                    fs.Seek(start, SeekOrigin.Begin);
                    var rd = new StreamReader(fs, Encoding.UTF8);
                    if (start > 0) rd.ReadLine();
                    string line;
                    long lo = from - Stopwatch.Frequency, hi = to + Stopwatch.Frequency;
                    while ((line = rd.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line[0] == 'f') continue;
                        string[] q = line.Split(',');
                        if (q.Length < 5) continue;
                        long a, b; int vk;
                        if (!long.TryParse(q[0], out a) || !long.TryParse(q[1], out b) || !int.TryParse(q[2], out vk)) continue;
                        if (a < lo || a > hi) continue;
                        ext.Add(new long[] { a, b, vk, q[3] == "1" ? 1 : 0, 0 });
                    }
                }
            }
            catch (Exception e) { outerState = "바깥 탐침 파일 못 읽음: " + e.Message; return; }
            if (ext.Count == 0) { outerState = "바깥 탐침에 이 판 키가 없음 (게임보다 먼저 켜야 함)"; return; }
            long tol = Stopwatch.Frequency / 5000;   // 0.2ms
            int n = Math.Min(keyN, KeyCap), p0 = 0;
            var idx = new List<int>();
            for (int k = n; k >= 1; k--) { int i = (keyN - k) % KeyCap; if (keys[i].In >= from && keys[i].In <= to) idx.Add(i); }
            foreach (int i in idx)
            {
                KeyRec r = keys[i];
                if (r.ProbeIn == 0 || r.ProbeOut == 0) continue;
                while (p0 < ext.Count && ext[p0][0] < r.ProbeIn - tol) p0++;
                for (int e = p0; e < ext.Count && ext[e][0] <= r.ProbeOut + tol; e++)
                {
                    long[] x = ext[e];
                    if (x[4] != 0 || x[2] != r.Vk || (x[3] == 1) != r.Down) continue;
                    x[4] = 1;
                    keys[i].Game = (float)(Ms(r.ProbeIn, x[0]) + Ms(x[1], r.ProbeOut));
                    keys[i].Outer = (float)Ms(x[0], x[1]);
                    break;
                }
            }
        }

        static void End(Pending p)
        {
            string why = p.Why; long now = p.Now; bool macro = p.Macro;
            try
            {
                MatchOuter(p.Start, now);
                Sum s = Summarize(p.Start, now);
                s.Clock = p.Clock;
                string line = "진단: 판 끝 (" + why + ") " + p.Level + " 곡 " + p.StartReal.ToString("F1") + "~" + p.LastReal.ToString("F1") + "초 · " + SumLine(s);
                Main.Log(line);
                string dir = Path.Combine(Main.ModPath, "diag");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "판요약.txt"), DateTime.Now.ToString("MM-dd HH:mm:ss") + " " + (macro ? "[매크로] " : "[손] ") + line.Substring(4)
                    + " · 모드 " + ModsShort() + Environment.NewLine, Encoding.UTF8);
                if (why == "죽음") Dump(p, s, dir);
            }
            catch (Exception e) { Main.Log("진단 로그 쓰기 실패: " + e.Message); }
        }

        static void Dump(Pending p, Sum s, string dir)
        {
            string why = p.Why; long now = p.Now;
            var sb = new StringBuilder();
            sb.AppendLine("TabeopMacro 진단 로그 · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " · " + why + " · " + p.Level);
            sb.AppendLine("곡 " + p.StartReal.ToString("F2") + "초에 시작해 " + p.LastReal.ToString("F2") + "초에 끝 · 매크로 " + (p.Macro ? "켜짐" : "꺼짐") + (ProbeError.Length > 0 ? " · " + ProbeError : ""));
            sb.AppendLine("판 요약: " + SumLine(s));
            sb.AppendLine();
            sb.AppendLine("모드: " + ModsLong());
            sb.AppendLine("하모니 패치가 겹치는 게임 함수 (모드 둘 넘게):");
            sb.Append(HarmonyOverlaps());
            sb.AppendLine();
            long from = now - 3 * Stopwatch.Frequency;
            sb.AppendLine("죽기 전 3초 키 (곡 초 · 키 · 누름/뗌 · 손/매크로 · 키가 이 모드 훅까지 ms · 탐침 앞 ms · 탐침 뒤 ms · 체인 전체 ms"
                + " · 바깥 탐침이 있으면: 탐침 뒤 중 게임 입력 몫 / 먼저 켠 프로그램 몫):");
            int n = Math.Min(keyN, KeyCap);
            var lines = new List<string>();
            for (int k = 1; k <= n; k++)
            {
                KeyRec r = keys[(keyN - k) % KeyCap];
                if (r.In < from) break;
                double before = unchecked((int)(r.InTick - r.EvTick));
                lines.Add(string.Format("  {0,8:F3}  {1,-6} {2}  {3}  {4,4:F0}  {5,6}  {6,6}  {7,6}{8}{9}",
                    RealAt(r.In), KeyNames.NameOf(r.Vk), r.Down ? "누름" : "뗌  ", r.Injected ? "매크로" : "손    ", before,
                    r.ProbeIn != 0 ? Ms(r.In, r.ProbeIn).ToString("F1") : "-", r.ProbeIn != 0 && r.ProbeOut != 0 ? Ms(r.ProbeIn, r.ProbeOut).ToString("F1") : "-",
                    r.Out != 0 ? Ms(r.In, r.Out).ToString("F1") : "-", r.Game >= 0 ? string.Format("  {0,6:F1} / {1,6:F1}", r.Game, r.Outer) : "",
                    r.Blocked ? "  (게임에 안 보냄)" : ""));
            }
            lines.Reverse();
            foreach (string l in lines) sb.AppendLine(l);
            sb.AppendLine();
            sb.AppendLine("죽기 전 3초 긴 프레임 (12ms 넘는 것, 곡 초 · ms · GC 누적):");
            int fn = Math.Min(frameN, FrameCap);
            var fl = new List<string>();
            for (int k = 1; k <= fn; k++)
            {
                FrameRec f = frames[(frameN - k) % FrameCap];
                if (f.Qpc < from) break;
                if (f.Dt > 12) fl.Add(string.Format("  {0,8:F3}  {1,5:F0}ms  GC {2}", f.Real, f.Dt, f.Gc));
            }
            fl.Reverse();
            foreach (string l in fl) sb.AppendLine(l);
            if (fl.Count == 0) sb.AppendLine("  없음");
            sb.AppendLine();
            // 곡 시계 튐 (3.0.24): 0.1초 창에서 15ms 넘게 앞서거나 뒤진 프레임을 이어진 덩어리로 (곡 초 · 가장 큰 값 · 이어진 시간 · 그 사이 가장 긴 프레임)
            sb.AppendLine("죽기 전 3초 곡 시계 튐 (곡 위치가 벽시계보다 0.1초 안에 15ms 넘게 앞섬 + / 뒤짐 −, 곡 초 · 가장 큰 ms · 이어진 ms · 그 사이 가장 긴 프레임 ms):");
            var runs = new List<string>();
            double rStart = double.NaN, rPeak = 0, rFrame = 0; long rQ0 = 0, rQ1 = 0;
            for (int k = Math.Min(frameN, FrameCap); k >= 0; k--)
            {
                bool big = false;
                if (k >= 1)
                {
                    FrameRec f = frames[(frameN - k) % FrameCap];
                    if (f.Qpc < from) continue;
                    if (f.Qpc > now) k = 0;   // 판 끝 뒤 프레임(요약을 0.3초 미뤄 쓰는 동안)은 안 봄
                    else
                    {
                        big = !float.IsNaN(f.Step) && Math.Abs(f.Step) > 15;
                        if (big)
                        {
                            if (double.IsNaN(rStart)) { rStart = f.Real; rPeak = 0; rFrame = 0; rQ0 = f.Qpc; }
                            if (Math.Abs(f.Step) > Math.Abs(rPeak)) rPeak = f.Step;
                            rFrame = Math.Max(rFrame, f.Dt); rQ1 = f.Qpc;
                        }
                    }
                }
                if (!big && !double.IsNaN(rStart))
                {
                    runs.Add(string.Format("  {0,8:F3}  {1,7:+0.0;-0.0}ms  {2,6:F0}ms  프레임 {3,4:F0}ms", rStart, rPeak, Ms(rQ0, rQ1), rFrame));
                    rStart = double.NaN;
                }
                if (k == 0) break;
            }
            foreach (string l in runs) sb.AppendLine(l);
            if (runs.Count == 0) sb.AppendLine("  없음");
            string file = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + why + ".txt");
            File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
            Main.Log("진단: 죽기 전 3초를 " + Path.GetFileName(file) + " (모드 폴더 diag)에 남김");
        }

        // ---- 모드 목록 · 하모니 패치 ----
        static string ModsShort()
        {
            var list = new List<string>();
            try { foreach (UnityModManager.ModEntry m in UnityModManager.modEntries) if (m.Enabled) list.Add(m.Info.Id); } catch { }
            return string.Join(",", list.ToArray());
        }

        static string ModsLong()
        {
            var list = new List<string>();
            try
            {
                foreach (UnityModManager.ModEntry m in UnityModManager.modEntries)
                    list.Add(m.Info.Id + " " + m.Info.Version + (m.Enabled ? (m.Active ? "" : " (켜짐·안 돎)") : " (꺼짐)"));
            }
            catch (Exception e) { list.Add("목록 못 읽음: " + e.Message); }
            return string.Join(", ", list.ToArray());
        }

        static string harmonyCache;
        static string HarmonyOverlaps()
        {
            if (harmonyCache != null) return harmonyCache;
            var sb = new StringBuilder();
            try
            {
                var seen = new HashSet<string>();
                int shown = 0;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type h = null;
                    try { h = a.GetType("HarmonyLib.Harmony"); } catch { }
                    if (h == null) continue;
                    MethodInfo all = h.GetMethod("GetAllPatchedMethods", BindingFlags.Public | BindingFlags.Static);
                    MethodInfo info = h.GetMethod("GetPatchInfo", BindingFlags.Public | BindingFlags.Static);
                    if (all == null || info == null) continue;
                    var methods = all.Invoke(null, null) as IEnumerable;
                    if (methods == null) continue;
                    foreach (object mo in methods)
                    {
                        MethodBase m = mo as MethodBase;
                        if (m == null) continue;
                        string name = (m.DeclaringType != null ? m.DeclaringType.Name + "." : "") + m.Name;
                        object pi = info.Invoke(null, new object[] { m });
                        if (pi == null) continue;
                        PropertyInfo op = pi.GetType().GetProperty("Owners");
                        var owners = op == null ? null : op.GetValue(pi, null) as IEnumerable;
                        if (owners == null) continue;
                        var os = new List<string>();
                        foreach (object o in owners) if (o != null && !os.Contains(o.ToString())) os.Add(o.ToString());
                        if (os.Count < 2 || !seen.Add(name + "|" + a.FullName)) continue;
                        if (shown++ < 60) sb.AppendLine("  " + name + " ← " + string.Join(", ", os.ToArray()));
                    }
                }
                if (shown == 0) sb.AppendLine("  없음");
                else if (shown > 60) sb.AppendLine("  … 그 밖 " + (shown - 60) + "개");
            }
            catch (Exception e) { sb.AppendLine("  못 읽음: " + e.Message); }
            harmonyCache = sb.ToString();
            return harmonyCache;
        }
    }
}
