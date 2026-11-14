// 컴파일 전용 스텁 (newman55/unity-mod-manager의 ModEntry 공개 필드와 같은 모양)
using System;
namespace UnityModManagerNet
{
    public partial class UnityModManager
    {
        public partial class ModEntry
        {
            public readonly string Path;
            public readonly ModLogger Logger = null;
            public Func<ModEntry, bool> OnUnload = null;
            public Func<ModEntry, bool, bool> OnToggle = null;
            public Action<ModEntry> OnGUI = null;
            public Action<ModEntry> OnSaveGUI = null;
            public class ModLogger { public void Log(string str) { } public void Error(string str) { } }
        }
    }
}
