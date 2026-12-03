using System;
using System.Reflection;

namespace TabeopMacro.Game
{
    // 매크로가 치는 동안에는 유니티 GC를 끈다 (3.0.3).
    // 게임 프로세스에서 GC가 돌면 관리 스레드가 모두 멈춘다. 입력 스레드도 같이 멈춰서 70~130ms 동안 키가 안 나가
    // 다음 타일을 놓치고 죽었다 (Phantigma 처음부터 66초, 2756부터 34초: 게임이 죽은 시각과 밀린 키가 한꺼번에 나간 시각이 같음).
    // 재생이 끝나면(실패·일시정지·메뉴·창 전환) 원래 모드로 되돌린다.
    // 메모리 안전장치: 재생을 시작할 때 힙이 가장 작았던 때보다 1GB 넘게 크면 이번 판은 끄지 않고(그 사이 GC가 못 돌았음),
    // 재생 중 그만큼 늘면 다시 켠다.
    // UnityEngine.Scripting.GarbageCollector는 리플렉션으로 쓴다 (없으면 아무것도 안 함).
    internal static class GcControl
    {
        const long Limit = 1L << 30;

        static PropertyInfo mode;
        static object disabled, saved;
        static bool tried, off;
        static long startUsed, lowWater = long.MaxValue;
        static int frames;

        public static bool Off { get { return off; } }

        static bool Init()
        {
            if (tried) return mode != null;
            tried = true;
            try
            {
                Type t = typeof(UnityEngine.Application).Assembly.GetType("UnityEngine.Scripting.GarbageCollector");
                PropertyInfo p = t == null ? null : t.GetProperty("GCMode", BindingFlags.Public | BindingFlags.Static);
                if (p == null || !p.CanWrite || !p.PropertyType.IsEnum) return false;
                disabled = Enum.ToObject(p.PropertyType, 0);   // Mode.Disabled
                mode = p;
            }
            catch { mode = null; }
            return mode != null;
        }

        // 재생을 시작할 때
        public static void Pause()
        {
            if (off || !Init()) return;
            try
            {
                long used = GC.GetTotalMemory(false);
                if (used < lowWater) lowWater = used;
                if (used - lowWater > Limit)
                {
                    Main.Log("힙이 " + ((used - lowWater) >> 20) + "MB 커져 있어 이번 판은 GC를 켜 둠");
                    return;
                }
                saved = mode.GetValue(null, null);
                if (Convert.ToInt32(saved) == 0) return;   // 이미 꺼져 있다 (건드리지 않는다)
                startUsed = used;
                mode.SetValue(null, disabled, null);
                off = true;
                frames = 0;
            }
            catch (Exception e) { mode = null; Main.Log("GC 끄기 실패: " + e.Message); }
        }

        // 재생 중 매 프레임. 힙이 너무 늘면 다시 켠다
        public static void Guard()
        {
            if (!off || ++frames % 120 != 0) return;
            long used = GC.GetTotalMemory(false);
            if (used - Math.Min(startUsed, lowWater) > Limit)
            {
                Resume();
                Main.Log("재생 중 힙이 " + ((used - startUsed) >> 20) + "MB 늘어 이번 판은 GC를 다시 켬");
            }
        }

        // 재생이 끝날 때. 돌려주는 값: 꺼 둔 동안 늘어난 힙(MB), 끄지 않았으면 -1
        public static long Resume()
        {
            if (!off) return -1;
            long grown = GC.GetTotalMemory(false) - startUsed;
            try { mode.SetValue(null, saved, null); } catch { }
            off = false;
            return grown >> 20;
        }
    }
}
