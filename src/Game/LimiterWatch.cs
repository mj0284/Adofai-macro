using System;
using System.IO;
using System.Reflection;
using TabeopMacro.Core;

namespace TabeopMacro.Game
{
    // 다른 모드(KeyboardChatterBlocker, 3.0.26부터 Quartz 채터 방지도)의 키 제한·채터 임계값을 읽어서, 매크로 키 배치에
    // 게임이 무시할 키가 있으면 경고한다. 2초에 한 번만 파일을 본다.
    internal static class LimiterWatch
    {
        public static string Warning = "";   // 키 제한에 없는 키가 있을 때의 경고문 (없으면 빈 문자열)
        public static int ChatterMs;         // 채터 임계값 (0 = 그 모드가 없음)
        public static string ChatterName = ""; // 그 임계값을 가진 모드

        static string modsDir;
        static int nextTick;
        static bool first = true;
        static string logged = "";

        public static void Init(string modPath)
        {
            try { modsDir = Directory.GetParent(modPath.TrimEnd('\\', '/')).FullName; }
            catch { modsDir = null; }
        }

        public static void Refresh(Layout layout)
        {
            int now = Environment.TickCount;
            if (!first && unchecked(now - nextTick) < 0) return;
            first = false;
            nextTick = now + 2000;

            string warning = "";
            int chatter = 0;
            string chatterName = "";
            try
            {
                LimiterFile f = Read();
                if (f != null)
                {
                    chatter = f.ChatterMs;
                    chatterName = "KeyboardChatterBlocker";
                    var missing = f.Missing(layout);
                    if (missing.Count > 0)
                        warning = "KeyboardChatterBlocker 키 제한에 없는 키: " + string.Join(" ", missing.ToArray())
                            + "  → 게임이 이 키를 무시해서 그 자리에서 죽음. 키 배치를 허용된 키로 바꾸거나 그 모드에서 허용할 것";
                }
            }
            catch { }
            try
            {
                int q = ReadQuartz();
                if (q > chatter) { chatter = q; chatterName = "Quartz"; }
            }
            catch { }
            Warning = warning;
            ChatterMs = chatter;
            ChatterName = chatterName;
            if (warning != logged) { logged = warning; if (warning.Length > 0) Main.Log("⚠ " + warning); }
        }

        // 그 모드가 켜져 있을 때만 (어셈블리가 올라와 있을 때만) 설정을 읽는다
        static LimiterFile Read()
        {
            if (modsDir == null || !Loaded("KeyboardChatterBlocker")) return null;
            foreach (string dir in Directory.GetDirectories(modsDir, "KeyboardChatterBlocker*"))
            {
                string path = Path.Combine(dir, "Setting.json");
                if (File.Exists(path)) return LimiterFile.Parse(File.ReadAllText(path));
            }
            return null;
        }

        // Quartz 채터 방지 (모드가 올라와 있을 때만)
        static int ReadQuartz()
        {
            if (modsDir == null || !(Loaded("Quartz") || Loaded("QuartzUmm"))) return 0;
            foreach (string dir in Directory.GetDirectories(modsDir, "Quartz*"))
            {
                string user = Path.Combine(dir, "UserData"), path = Path.Combine(user, "ChatterBlocker.json"), feat = Path.Combine(user, "Features.json");
                if (File.Exists(path)) return LimiterFile.QuartzChatterMs(File.ReadAllText(path), File.Exists(feat) ? File.ReadAllText(feat) : "");
            }
            return 0;
        }

        static bool Loaded(string name)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == name) return true;
            return false;
        }
    }
}
