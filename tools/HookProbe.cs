// 바깥 탐침 (3.0.23 진단): 게임을 켜기 바로 전에 켜 두는 작은 프로그램. 저수준 키보드 훅은 나중에 단 것이 체인 앞에 오므로
//  게임 비동기 입력(SkyHook)·모드 훅보다 뒤, 그 전에 켜 둔 프로그램(Discord·보안 프로그램 등) 훅보다 앞에 선다.
//  키마다 이 훅이 받은 시각과 다음 훅들(먼저 켠 프로그램)을 지나 돌아온 시각을 모드 폴더 diag\바깥탐침.log에 쓴다 (QPC, 게임과 같은 시계).
//  게임 안 진단 로그(Diag.cs)가 이 파일을 읽어 "탐침 뒤" 멈춤을 게임 입력 몫과 먼저 켠 프로그램 몫으로 나눈다.
//  창을 닫으면 끝난다.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class HookProbe
{
    struct Rec { public long In, Out; public int Vk; public bool Down, Injected; }
    static readonly Rec[] ring = new Rec[1 << 16];
    static int written, flushed;
    static long maxChainTicks; static int slow;

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    static readonly LowLevelKeyboardProc proc = Hook;
    static IntPtr hook;

    static IntPtr Hook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return CallNextHookEx(hook, nCode, wParam, lParam);
        long t0 = Stopwatch.GetTimestamp();
        int vk = Marshal.ReadInt32(lParam, 0), flags = Marshal.ReadInt32(lParam, 8), m = wParam.ToInt32();
        IntPtr r = CallNextHookEx(hook, nCode, wParam, lParam);
        long t1 = Stopwatch.GetTimestamp();
        int i = written & (ring.Length - 1);
        ring[i] = new Rec { In = t0, Out = t1, Vk = vk, Down = m == 0x0100 || m == 0x0104, Injected = (flags & 0x10) != 0 };
        written++;
        if (t1 - t0 > maxChainTicks) maxChainTicks = t1 - t0;
        if ((t1 - t0) * 1000.0 / Stopwatch.Frequency > 8) slow++;
        return r;
    }

    static string FindDiagDir()
    {
        string exe = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        string mod = File.Exists(Path.Combine(exe, "Info.json")) ? exe : Path.GetDirectoryName(exe);
        if (mod == null || !File.Exists(Path.Combine(mod, "Info.json"))) mod = exe;
        string dir = Path.Combine(mod, "diag");
        Directory.CreateDirectory(dir);
        return dir;
    }

    static void Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.Title = "TabeopMacro 바깥 탐침";
        if (Process.GetProcessesByName("A Dance of Fire and Ice").Length > 0)
            Console.WriteLine("⚠ 게임이 벌써 켜져 있어. 게임을 끄고, 이 창을 켜 둔 채 게임을 다시 켜야 게임 입력 몫과 다른 프로그램 몫이 나뉜다.");
        string path = Path.Combine(FindDiagDir(), "바깥탐침.log");
        var w = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
        w.WriteLine("freq=" + Stopwatch.Frequency + " started=" + Stopwatch.GetTimestamp());
        w.Flush();
        hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) { Console.WriteLine("훅 설치 실패 (" + Marshal.GetLastWin32Error() + ")"); Console.ReadLine(); return; }
        Console.WriteLine("바깥 탐침 켜짐 → " + path);
        Console.WriteLine("이제 게임을 켜고, 게임 설정의 진단 로그를 켠 채 쳐 봐. 다 끝나면 이 창을 닫으면 된다.");
        var flush = new Thread(() =>
        {
            int ticks = 0;
            while (true)
            {
                Thread.Sleep(50);
                int upTo = written;
                if (upTo - flushed > ring.Length) flushed = upTo - ring.Length;
                var sb = new StringBuilder();
                for (; flushed < upTo; flushed++)
                {
                    Rec r = ring[flushed & (ring.Length - 1)];
                    sb.Append(r.In).Append(',').Append(r.Out).Append(',').Append(r.Vk).Append(',').Append(r.Down ? 1 : 0).Append(',').Append(r.Injected ? 1 : 0).Append('\n');
                }
                if (sb.Length > 0) { w.Write(sb.ToString()); w.Flush(); }
                if (++ticks % 200 == 0)
                    Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " 키 " + written + "개 · 이 탐침 뒤 훅들(먼저 켠 프로그램) 최대 "
                        + (maxChainTicks * 1000.0 / Stopwatch.Frequency).ToString("F1") + "ms · 8ms 넘음 " + slow + "번");
            }
        }) { IsBackground = true };
        flush.Start();
        MSG msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
        UnhookWindowsHookEx(hook);
    }
}
