using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using TabeopMacro.Core;

namespace TabeopMacro.Game
{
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

        public void Play(KeyEvent[] events, int[] vk, int startIndex)
        {
            Fired = 0;
            LastNote = -1;
            session = new Session { Events = events, Vk = vk, Cursor = startIndex };
        }

        public void StopPlaying() { session = null; }

        void Loop()
        {
            Native.timeBeginPeriod(1);
            Session current = null;
            try
            {
                while (!stop)
                {
                    Session s = session;
                    if (s != current)
                    {
                        ReleaseAll();
                        current = s;
                    }
                    if (s == null || s.Cursor >= s.Events.Length)
                    {
                        Thread.Sleep(2);
                        continue;
                    }

                    KeyEvent e = s.Events[s.Cursor];
                    double now = Now + Offset;
                    double wait = e.Time - now;
                    if (wait > 0.004) { Thread.Sleep(1); continue; }
                    if (wait > 0.0002) { Thread.SpinWait(50); continue; }

                    // 지금 보낼 이벤트를 모두 모아 SendInput 한 번으로 보낸다 (동시입력은 한 묶음으로 들어간다)
                    int count = 0;
                    while (s.Cursor < s.Events.Length && count < batch.Length)
                    {
                        KeyEvent ev = s.Events[s.Cursor];
                        double late = now - ev.Time;
                        if (late < -0.0002) break;
                        // 너무 늦은 누르기(멈춤·되감기 직후)는 건너뛴다. 떼기는 항상 보낸다.
                        if (!(ev.Down && late > 0.25)) Queue(s.Vk[ev.Slot], ev.Slot, ev.Down, ref count);
                        if (ev.Down) { LastNote = ev.Note; Fired++; LateMs = (int)Math.Round(late * 1000); }
                        s.Cursor++;
                    }
                    if (count > 0) Native.Send(batch, count);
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
