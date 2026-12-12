using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using TabeopMacro.Core;

namespace TabeopMacro.Game
{
    // 한 번 재생한 기록 (진단용, 재생이 끝날 때 로그에 남긴다)
    internal sealed class PlayReport
    {
        public int Sent;            // 보낸 누름
        public int Late;            // 10ms 넘게 늦게 보낸 누름
        public double MaxLateMs;
        public int Skipped;         // 250ms 넘게 늦어 버린 누름
        public int Stalls;          // 입력 스레드가 15ms 넘게 못 돈 횟수
        public int StallsGc;        // 그중 그 사이에 GC가 돈 횟수
        public double MaxStallMs;
        public double MaxStallAt;   // 가장 길게 멈춘 곡 시각(초)
        public int StuckReleased;   // 시작할 때 눌린 채로 남아 있어서 뗀 키
        // 3.0.9: SendInput 한 번이 8ms 넘게 걸린 횟수. SendInput은 모든 저수준 키보드 훅(이 모드·게임 비동기 입력·
        // 다른 모드·다른 프로그램)이 키를 받을 때까지 기다리므로, 여기서 늦으면 훅 쪽이 느린 것이다 (스레드 멈춤과 구분)
        public int SendBlocks;
        public double MaxSendMs;
        public double MaxSendAt;    // 가장 오래 걸린 SendInput의 곡 시각(초)
    }

    // 전용 스레드가 계획된 키 이벤트를 정확한 시각에 SendInput으로 보낸다.
    // 시각 기준: 실제 시간(초) = 스톱워치 시간 + Offset. Offset은 메인 스레드가 매 프레임
    // 게임의 songposition_minusi / pitch 와 스톱워치를 비교해 고친다.
    internal sealed class InputSender
    {
        sealed class Session
        {
            public KeyEvent[] Events;
            public int[] Vk;
            public int Cursor;
            public int MinNote;          // 이 노트보다 앞 노트의 누름은 보내지 않는다 (시작 타일 전)
            public volatile bool Gate;   // true면 누름을 잠시 막는다 (게임이 아직 카운트다운·체크포인트 상태)
            public readonly PlayReport Report = new PlayReport();
        }

        public readonly bool[] SlotDown = new bool[32];
        public volatile int LastNote = -1;
        public volatile int Fired;
        public volatile int LateMs;     // 가장 최근 입력이 늦은 정도(디버그)

        volatile Session session;
        long offsetBits;
        volatile bool stop;
        Thread thread;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly bool[] vkDown = new bool[256];

        public double Now { get { return clock.Elapsed.TotalSeconds; } }

        public double Offset
        {
            get { return BitConverter.Int64BitsToDouble(Interlocked.Read(ref offsetBits)); }
            set { Interlocked.Exchange(ref offsetBits, BitConverter.DoubleToInt64Bits(value)); }
        }

        public bool Running { get { return session != null; } }

        public void Start()
        {
            if (thread != null) return;
            stop = false;
            thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "TabeopMacro Input" };
            thread.Start();
        }

        public void Shutdown()
        {
            session = null;
            stop = true;
            if (thread != null) { thread.Join(500); thread = null; }
            ReleaseAll();
        }

        // startIndex부터 재생. minNote 앞 노트의 누름은 건너뛴다. gate면 OpenGate()까지 누르지 않는다.
        public void Play(KeyEvent[] events, int[] vk, int startIndex, int minNote, bool gate)
        {
            Fired = 0;
            LastNote = -1;
            session = new Session { Events = events, Vk = vk, Cursor = startIndex, MinNote = minNote, Gate = gate };
        }

        // 지금부터 누름을 보내지 않는다 (떼기는 보낸다). 재생 중 Esc를 누르면 키보드 훅이 바로 부른다 (3.0.20)
        public void Halt()
        {
            Session s = session;
            if (s != null) s.Gate = true;
        }

        // 게임이 칠 수 있는 상태(PlayerControl)가 되면 막아 둔 누름을 푼다
        public void OpenGate()
        {
            Session s = session;
            if (s != null && s.Gate) s.Gate = false;
        }

        // 재생을 멈추고 그 재생의 기록을 돌려준다 (재생 중이 아니었으면 null)
        public PlayReport StopPlaying()
        {
            Session s = session;
            session = null;
            return s == null ? null : s.Report;
        }

        void Loop()
        {
            Native.timeBeginPeriod(1);
            Session current = null;
            double lastIter = 0;
            int lastGc = 0;
            try
            {
                while (!stop)
                {
                    Session s = session;
                    if (s != current)
                    {
                        ReleaseAll();
                        if (s != null) s.Report.StuckReleased = ReleaseStuck(s.Vk);
                        current = s;
                        lastIter = Now;
                        lastGc = GC.CollectionCount(0);
                    }
                    if (s == null || s.Cursor >= s.Events.Length)
                    {
                        Thread.Sleep(2);
                        continue;
                    }

                    // 이 스레드가 15ms 넘게 못 돌았으면 기록한다 (GC로 프로세스 전체가 멈추면 키도 같이 늦는다).
                    // SendInput 안에서 기다린 시간은 빼고 잰다 (그건 SendBlocks로 따로)
                    double t = Now;
                    if (t - lastIter > 0.015)
                    {
                        PlayReport r = s.Report;
                        int gc = GC.CollectionCount(0);
                        double ms = (t - lastIter) * 1000;
                        r.Stalls++;
                        if (gc != lastGc) r.StallsGc++;
                        if (ms > r.MaxStallMs) { r.MaxStallMs = ms; r.MaxStallAt = lastIter + Offset; }
                        lastGc = gc;
                    }
                    lastIter = t;

                    KeyEvent e = s.Events[s.Cursor];
                    if (e.Down && e.Note < s.MinNote) { s.Cursor++; continue; }
                    double now = t + Offset;
                    double wait = e.Time - now;
                    if (wait > 0.004) { Thread.Sleep(1); continue; }
                    if (wait > 0.0002) { Thread.SpinWait(50); continue; }
                    if (e.Down && s.Gate) { Thread.Sleep(1); continue; }   // 열리면 바로 보낸다

                    // 지금 보낼 이벤트를 모두 모아 SendInput 한 번으로 보낸다 (동시입력은 한 묶음으로 들어간다)
                    int count = 0;
                    while (s.Cursor < s.Events.Length && count < batch.Length)
                    {
                        KeyEvent ev = s.Events[s.Cursor];
                        double late = now - ev.Time;
                        if (late < -0.0002) break;
                        if (ev.Down && ev.Note < s.MinNote) { s.Cursor++; continue; }
                        if (ev.Down && s.Gate) break;
                        if (ev.Down)
                        {
                            PlayReport r = s.Report;
                            double ms = late * 1000;
                            // 너무 늦은 누르기(멈춤·되감기 직후)는 건너뛴다. 떼기는 항상 보낸다.
                            if (late > 0.25) r.Skipped++;
                            else
                            {
                                Queue(s.Vk[ev.Slot], ev.Slot, true, ref count);
                                r.Sent++;
                                if (ms > 10) r.Late++;
                                if (ms > r.MaxLateMs) r.MaxLateMs = ms;
                            }
                            LastNote = ev.Note; Fired++; LateMs = (int)Math.Round(ms);
                        }
                        else Queue(s.Vk[ev.Slot], ev.Slot, false, ref count);
                        s.Cursor++;
                    }
                    if (count > 0)
                    {
                        long st = Stopwatch.GetTimestamp();
                        KeyHook.SendStamp = st;
                        Native.Send(batch, count);
                        double ms = (Stopwatch.GetTimestamp() - st) * 1000.0 / Stopwatch.Frequency;
                        if (ms > 8)
                        {
                            PlayReport r = s.Report;
                            r.SendBlocks++;
                            if (ms > r.MaxSendMs) { r.MaxSendMs = ms; r.MaxSendAt = now; }
                        }
                        lastIter = Now;
                    }
                }
            }
            finally
            {
                ReleaseAll();
                Native.timeEndPeriod(1);
            }
        }

        readonly Native.INPUT[] batch = new Native.INPUT[1024];

        void Queue(int vk, int slot, bool down, ref int count)
        {
            if (vk <= 0 || vk > 255) return;
            if (vkDown[vk] == down) return;  // 이미 같은 상태
            vkDown[vk] = down;
            if (slot >= 0 && slot < SlotDown.Length) SlotDown[slot] = down;
            batch[count++] = Native.Make((ushort)vk, down);
        }

        // 입력 스레드 안에서만, 또는 스레드가 멈춘 뒤에만 부른다
        void ReleaseAll()
        {
            for (int vk = 1; vk < 256; vk++)
                if (vkDown[vk]) { vkDown[vk] = false; Native.Send(new[] { Native.Make((ushort)vk, false) }, 1); }
            for (int i = 0; i < SlotDown.Length; i++) SlotDown[i] = false;
        }

        // 재생을 시작할 때 배치의 키가 윈도우에서 눌린 채로 남아 있으면 뗀다 (3.0.3).
        // 눌린 채로 남은 키를 다시 누르면 게임이 반복 입력으로 보고 버려서 그 타일이 빠졌다 (Phantigma 2955, = 키)
        int ReleaseStuck(int[] vks)
        {
            int n = 0;
            foreach (int vk in vks)
                if (vk > 0 && vk < 256 && !vkDown[vk] && (Native.GetAsyncKeyState(vk) & 0x8000) != 0)
                {
                    Native.Send(new[] { Native.Make((ushort)vk, false) }, 1);
                    n++;
                }
            return n;
        }
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion u; }

        const uint INPUT_KEYBOARD = 1, KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2;

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("winmm.dll")]
        public static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        public static extern uint timeEndPeriod(uint uPeriod);

        static readonly int size = Marshal.SizeOf(typeof(INPUT));
        static readonly ushort[] scan = new ushort[256];

        public static INPUT Make(ushort vk, bool down)
        {
            uint flags = down ? 0u : KEYEVENTF_KEYUP;
            if (KeyNames.IsExtended(vk)) flags |= KEYEVENTF_EXTENDEDKEY;
            if (scan[vk] == 0) scan[vk] = (ushort)MapVirtualKey(vk, 0);
            var input = new INPUT { type = INPUT_KEYBOARD };
            input.u.ki = new KEYBDINPUT { wVk = vk, wScan = scan[vk], dwFlags = flags, time = 0, dwExtraInfo = IntPtr.Zero };
            return input;
        }

        // 배열 앞 count개를 순서대로 한 번에 넣는다
        public static void Send(INPUT[] inputs, int count)
        {
            if (count > 0) SendInput((uint)count, inputs, size);
        }

        public static bool IsWindows
        {
            get
            {
                PlatformID p = Environment.OSVersion.Platform;
                return p == PlatformID.Win32NT || p == PlatformID.Win32Windows;
            }
        }
    }
}
