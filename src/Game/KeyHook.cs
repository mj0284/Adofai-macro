using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace TabeopMacro.Game
{
    // 저수준 키보드 훅 (자기 스레드 + 메시지 루프).
    //  1. 단축키 막기: 레벨 안에서 매크로가 켜져 있으면 Alt·Win·메뉴 키(그리고 키 배치에 들어간 Shift·Ctrl)를
    //     윈도우가 처리하지 못하게 한다 → Alt+Tab, Alt+F4, Alt 메뉴, 시작 메뉴, 고정 키 창이 뜨지 않는다.
    //     다음 훅(게임의 비동기 입력 SkyHook)은 먼저 불러 주므로 게임은 키를 그대로 받는다.
    //  2. 손으로 누른 키 막기 (3.0.3): 매크로가 치는 동안에는 손으로 누른 키(Esc·켜기 단축키·F키·미디어 키 빼고)를
    //     게임에도 보내지 않는다. 손이 닿아 눌린 키가 한 타일로 세어지면 매크로 누름이 한 타일씩 밀려 죽는다
    //     (Phantigma: 한영+Space가 눌려 너무 빠름 2번, 1814 판 48초 Alt+Tab).
    //  3. 키 지정: 설정 창의 키 버튼을 누른 뒤 누른 키를 잡는다 (Alt처럼 막힌 키도 잡힌다).
    // 훅은 먼저 설치된 것이 체인 뒤로 간다. 게임 훅보다 앞에 있어야 2가 되므로 재생을 시작할 때마다 다시 설치한다.
    // 윈도우는 응답이 늦은 저수준 훅(긴 GC 멈춤 등)을 말없이 빼 버리므로, 다시 설치하면 그것도 되살아난다.
    internal static class KeyHook
    {
        public static volatile bool Block;         // 지금 단축키를 막을지 (Driver가 매 프레임 정함)
        public static volatile bool BlockShift;    // Shift를 키로 쓰는 배치면 Shift도 막음
        public static volatile bool BlockCtrl;     // Ctrl을 키로 쓰는 배치면 Ctrl도 막음
        public static volatile bool BlockPhysical; // 매크로가 치는 중: 손으로 누른 키를 게임에도 안 보냄
        public static volatile int PassVk;         // 손으로 눌러도 늘 통과시킬 키 (켜기 단축키)
        public static volatile bool Capturing;     // 키 지정 대기 중
        public static volatile int Captured;       // 잡힌 키 VK (0 = 아직)
        public static volatile int Injected;       // 훅이 본 매크로 키 수 (훅이 살아 있는지 확인용)
        public static volatile int BlockedPhysical;// 막은 손 키 수
        // 3.0.20 (사용자 "매크로 키고 esc누르면 맵 수정되는 문제도 있어서 매크로 끝나고 1초동안은 맵 수정도 막고"):
        //  재생 중 Esc를 누르면 그 자리에서 입력 스레드의 누름을 멈추고(HaltTarget), 1초 동안 Esc·켜기 단축키 말고는 키 누름을 게임에 안 보낸다.
        //  매크로가 끝날 때도 1초 막는다 (BlockFor). 에디터로 돌아간 뒤 매크로 키가 타일을 만들거나 지우지 않게
        public static volatile InputSender HaltTarget;
        public static volatile int BlockedAfter;   // 끝난 뒤 막은 키 수
        static long blockUntil;
        public static void BlockFor(double sec) { Interlocked.Exchange(ref blockUntil, Stopwatch.GetTimestamp() + (long)(sec * Stopwatch.Frequency)); }
        // 3.0.9 진단: 입력 스레드가 SendInput을 부른 뒤 이 훅이 매크로 키를 받기까지(MaxHookLagMs),
        // 이 훅 뒤의 훅들(게임 비동기 입력·다른 모드)이 키를 넘겨받아 처리하는 데 걸린 시간(MaxChainMs, 8ms 넘은 횟수 SlowChain).
        // 재생을 시작할 때 Driver가 ResetStats로 0으로 돌린다
        public static double MaxHookLagMs, MaxChainMs;
        public static int SlowChain;
        static long sendStamp;
        public static long SendStamp { set { Interlocked.Exchange(ref sendStamp, value); } }
        public static void ResetStats() { MaxHookLagMs = 0; MaxChainMs = 0; SlowChain = 0; Interlocked.Exchange(ref sendStamp, 0); }
        public static bool Running { get { return hook != IntPtr.Zero; } }
        public static string Error = "";

        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

        const uint WM_QUIT = 0x0012, WM_REINSTALL = 0x8000 + 1;   // WM_APP + 1

        static readonly LowLevelKeyboardProc proc = Hook; // GC에 수거되지 않게 붙잡아 둔다
        static IntPtr hook = IntPtr.Zero;
        static Thread thread;
        static uint threadId;
        static uint myPid;

        public static void Start()
        {
            if (thread != null || !Native.IsWindows) return;
            myPid = (uint)Process.GetCurrentProcess().Id;
            // 저수준 훅은 체인 앞쪽이 늦으면 뒤(게임 입력)도 늦는다 → 입력 스레드처럼 높은 우선순위 (3.0.9)
            thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "TabeopMacro KeyHook" };
            thread.Start();
        }

        public static void Stop()
        {
            Block = false; Capturing = false; BlockPhysical = false;
            if (thread == null) return;
            PostThreadMessage(threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            thread = null;
        }

        // 훅을 빼고 다시 단다 → 체인 맨 앞으로 가고, 윈도우가 빼 버렸으면 되살아난다
        public static void Reinstall()
        {
            if (thread != null && threadId != 0) PostThreadMessage(threadId, WM_REINSTALL, IntPtr.Zero, IntPtr.Zero);
        }

        static void Loop()
        {
            try
            {
                threadId = GetCurrentThreadId();
                if (!Install()) return;
                MSG msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                    if (msg.message == WM_REINSTALL) Install();
            }
            catch (Exception e) { Error = e.Message; }
            finally
            {
                if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }
        }

        static bool Install()
        {
            IntPtr old = hook;
            IntPtr h = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, proc, GetModuleHandle(null), 0);
            if (h == IntPtr.Zero)
            {
                Error = "키보드 훅 설치 실패 (" + Marshal.GetLastWin32Error() + ")";
                return old != IntPtr.Zero;   // 다시 달기에 실패하면 예전 훅을 그대로 쓴다
            }
            hook = h;
            if (old != IntPtr.Zero) UnhookWindowsHookEx(old);
            Error = "";
            return true;
        }

        static bool GameForeground()
        {
            uint pid;
            GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            return pid == myPid;
        }

        static bool SystemKey(int vk)
        {
            switch (vk)
            {
                case 0x12: case 0xA4: case 0xA5:      // Alt
                case 0x5B: case 0x5C: case 0x5D:      // Win, 메뉴
                    return true;
                case 0x10: case 0xA0: case 0xA1:      // Shift (고정 키 창, Ctrl+Shift 입력기 전환)
                    return BlockShift;
                case 0x11: case 0xA2: case 0xA3:      // Ctrl
                    return BlockCtrl;
            }
            return false;
        }

        // 매크로가 치는 동안에도 손으로 누르면 통과시키는 키:
        // Esc(일시정지), 켜기 단축키, F1~F24(녹화 프로그램 단축키), PrintScreen·Pause·NumLock·ScrollLock, 볼륨·미디어 키
        static bool AlwaysPass(int vk)
        {
            return vk == 0x1B || vk == PassVk || (vk >= 0x70 && vk <= 0x87) || vk == 0x2C || vk == 0x13
                || vk == 0x90 || vk == 0x91 || (vk >= 0xA6 && vk <= 0xB7);
        }

        static IntPtr Hook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return CallNextHookEx(hook, nCode, wParam, lParam);
            int vk = Marshal.ReadInt32(lParam, 0);
            int flags = Marshal.ReadInt32(lParam, 8);
            int m = wParam.ToInt32();
            bool down = m == 0x0100 || m == 0x0104;           // WM_KEYDOWN, WM_SYSKEYDOWN
            bool injected = (flags & 0x10) != 0;               // 매크로가 보낸 키
            int di = Diag.On ? Diag.KeyIn(vk, down, injected, (uint)Marshal.ReadInt32(lParam, 12)) : -1;   // 진단 로그 (3.0.22)

            // 재생 중 Esc: 바로 누름을 멈추고 1초 키 막기
            if (down && !injected && vk == 0x1B)
            {
                InputSender ht = HaltTarget;
                if (ht != null) { ht.Halt(); BlockFor(1.0); }
            }
            // 매크로가 끝난 뒤(또는 Esc 뒤) 1초: Esc·켜기 단축키 말고는 누름을 게임에 안 보낸다 (매크로 키·손 키 모두)
            if (down && vk != 0x1B && vk != PassVk && Stopwatch.GetTimestamp() < Interlocked.Read(ref blockUntil) && GameForeground())
            {
                BlockedAfter++;
                Diag.Blocked(di);
                return (IntPtr)1;
            }

            if (injected)
            {
                Injected++;
                long st = Interlocked.Read(ref sendStamp);
                if (st != 0)
                {
                    double lag = (Stopwatch.GetTimestamp() - st) * 1000.0 / Stopwatch.Frequency;
                    if (lag > MaxHookLagMs && lag < 5000) MaxHookLagMs = lag;
                }
            }
            else
            {
                if (Capturing && GameForeground())
                {
                    if (down && Captured == 0) Captured = vk;
                    Diag.Blocked(di);
                    return (IntPtr)1;                          // 키 지정 중에는 게임·윈도우 모두에 안 보냄
                }
                // 매크로가 치는 동안 손으로 누른 키는 게임에도 안 보낸다 (뗌은 보낸다: 미리 눌려 있던 키가 풀리게)
                if (BlockPhysical && down && !AlwaysPass(vk) && GameForeground())
                {
                    BlockedPhysical++;
                    Diag.Blocked(di);
                    return (IntPtr)1;
                }
            }

            // 다음 훅(게임의 비동기 입력)에는 넘겨 주고, 윈도우 단축키 처리만 막는다
            long c0 = Stopwatch.GetTimestamp();
            Diag.CurIdx = di;   // 탐침 훅이 이 기록에 받은 시각을 쓴다
            IntPtr r = CallNextHookEx(hook, nCode, wParam, lParam);
            Diag.KeyOut(di);
            Diag.CurIdx = -1;
            if (injected)
            {
                double ms = (Stopwatch.GetTimestamp() - c0) * 1000.0 / Stopwatch.Frequency;
                if (ms > MaxChainMs) MaxChainMs = ms;
                if (ms > 8) SlowChain++;
            }
            if (Block && SystemKey(vk) && GameForeground()) return (IntPtr)1;
            return r;
        }
    }
}
