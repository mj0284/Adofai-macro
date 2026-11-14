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
    //  2. 키 지정: 설정 창의 키 버튼을 누른 뒤 누른 키를 잡는다 (Alt처럼 막힌 키도 잡힌다).
    internal static class KeyHook
    {
        public static volatile bool Block;        // 지금 단축키를 막을지 (Driver가 매 프레임 정함)
        public static volatile bool BlockShift;   // Shift를 키로 쓰는 배치면 Shift도 막음
        public static volatile bool BlockCtrl;    // Ctrl을 키로 쓰는 배치면 Ctrl도 막음
        public static volatile bool Capturing;    // 키 지정 대기 중
        public static volatile int Captured;      // 잡힌 키 VK (0 = 아직)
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

        static readonly LowLevelKeyboardProc proc = Hook; // GC에 수거되지 않게 붙잡아 둔다
        static IntPtr hook = IntPtr.Zero;
        static Thread thread;
        static uint threadId;
        static uint myPid;

        public static void Start()
        {
            if (thread != null || !Native.IsWindows) return;
            myPid = (uint)Process.GetCurrentProcess().Id;
            thread = new Thread(Loop) { IsBackground = true, Name = "TabeopMacro KeyHook" };
            thread.Start();
        }

        public static void Stop()
        {
            Block = false; Capturing = false;
            if (thread == null) return;
            PostThreadMessage(threadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
            thread = null;
        }

        static void Loop()
        {
            try
            {
                threadId = GetCurrentThreadId();
                hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, proc, GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero) { Error = "키보드 훅 설치 실패 (" + Marshal.GetLastWin32Error() + ")"; return; }
                MSG msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
            }
            catch (Exception e) { Error = e.Message; }
            finally
            {
                if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }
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

        static IntPtr Hook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return CallNextHookEx(hook, nCode, wParam, lParam);
            int vk = Marshal.ReadInt32(lParam, 0);
            int flags = Marshal.ReadInt32(lParam, 8);
            int m = wParam.ToInt32();
            bool down = m == 0x0100 || m == 0x0104;           // WM_KEYDOWN, WM_SYSKEYDOWN
            bool injected = (flags & 0x10) != 0;               // 매크로가 보낸 키
            bool fg = GameForeground();

            if (Capturing && fg && !injected)
            {
                if (down && Captured == 0) Captured = vk;
                return (IntPtr)1;                              // 키 지정 중에는 게임·윈도우 모두에 안 보냄
            }

            // 다음 훅(게임의 비동기 입력)에는 넘겨 주고, 윈도우 단축키 처리만 막는다
            IntPtr r = CallNextHookEx(hook, nCode, wParam, lParam);
            if (Block && fg && SystemKey(vk)) return (IntPtr)1;
            return r;
        }
    }
}
