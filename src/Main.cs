using System;
using System.IO;
using TabeopMacro.Core;
using TabeopMacro.Game;
using UnityEngine;
using UnityModManagerNet;

namespace TabeopMacro
{
    public static class Main
    {
        internal static Settings Settings;
        static UnityModManager.ModEntry mod;
        static GameObject host;
        static string settingsPath;
        internal static string ModPath = "";

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            mod = modEntry;
            settingsPath = Path.Combine(modEntry.Path, "Settings.txt");
            ModPath = modEntry.Path;
            Settings = Settings.Load(settingsPath);
            GameBridge.Init(Log);
            LimiterWatch.Init(modEntry.Path);
            KeyHook.Start();
            if (!GameBridge.Ready) mod.Logger.Error(GameBridge.Error);

            modEntry.OnToggle = OnToggle;
            modEntry.OnGUI = OnGUI;
            modEntry.OnSaveGUI = e => Settings.Save(settingsPath);
            modEntry.OnUnload = e => { Destroy(); KeyHook.Stop(); Diag.Shutdown(); return true; };
            return true;
        }

        internal static void Log(string msg)
        {
            if (mod != null) mod.Logger.Log(msg);
        }

        static bool OnToggle(UnityModManager.ModEntry e, bool on)
        {
            if (on)
            {
                if (host == null)
                {
                    host = new GameObject("TabeopMacro");
                    UnityEngine.Object.DontDestroyOnLoad(host);
                    host.AddComponent<Driver>();
                }
            }
            else
            {
                Settings.Armed = false;
                Destroy();
            }
            return true;
        }

        static void Destroy()
        {
            if (host != null) { UnityEngine.Object.Destroy(host); host = null; }
        }

        // ---- 설정 창 (Ctrl+F10) ----

        static readonly string[] bases = { "2키기반", "4키기반" };

        static void OnGUI(UnityModManager.ModEntry e)
        {
            Settings s = Settings;
            string before = s.Signature();
            Driver d = Driver.Instance;

            if (!GameBridge.Ready) GUILayout.Label("⚠ " + GameBridge.Error);
            if (!Native.IsWindows) GUILayout.Label("⚠ 윈도우에서만 키 입력을 보낼 수 있음");

            s.Armed = GUILayout.Toggle(s.Armed, " 매크로 켜기 (레벨 시작 전에 켜 두기 · 한 판 치면 꺼짐 · 에디터에서는 단축키로 고른 타일부터 바로 한 판)");
            PollCapture(s);
            GUILayout.BeginHorizontal();
            GUILayout.Label("켜기/끄기 단축키", GUILayout.Width(150));
            if (GUILayout.Button(bindRow == -2 ? "키를 누르세요…" : s.ToggleKey, GUILayout.Width(110))) BeginCapture(-2, 0, 0);
            GUILayout.EndHorizontal();
            if (d != null) GUILayout.Label("상태: " + d.Status);
            if (d != null && d.LastSummary.Length > 0) GUILayout.Label("마지막 계획: " + d.LastSummary);

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            GUILayout.Label("키 배치", GUILayout.Width(150));
            if (GUILayout.Button("16키 곡선형", GUILayout.Width(120))) s.Preset16();
            if (GUILayout.Button("8키 기본 (ASDF JKL;)", GUILayout.Width(170))) s.Preset8();
            GUILayout.EndHorizontal();
            GUILayout.Label("버튼을 누르고 쓸 키를 누르면 그 키로 바뀐다.  Esc = 취소 · 기다리는 중에 같은 버튼을 한 번 더 누르면 그 칸을 비움");
            if (!KeyHook.Running) GUILayout.Label("⚠ 키 입력을 잡을 수 없음 (윈도우에서만 동작" + (KeyHook.Error.Length > 0 ? ": " + KeyHook.Error : "") + ")");
            KeyRow(s, 0, "윗줄 (손가락)", topNames);
            KeyRow(s, 1, "아랫줄 (엄지·손날)", bottomNames);
            GUILayout.Label("   → 왼손 손날 [" + s.LeftPalm + "] 엄지 [" + s.LeftThumb + "]  ·  오른손 엄지 [" + s.RightThumb + "] 손날 [" + s.RightPalm + "]  (먼저 쓰는 키부터)");
            string rowErr = s.RowError();
            if (rowErr != null) GUILayout.Label("⚠ " + rowErr);
            else if (d != null && d.LayoutError.Length > 0) GUILayout.Label("⚠ " + d.LayoutError);
            if (LimiterWatch.Warning.Length > 0) GUILayout.Label("⚠ " + LimiterWatch.Warning);
            if (d != null && d.ChatterWarning.Length > 0) GUILayout.Label("⚠ " + d.ChatterWarning);
            s.BlockShortcuts = GUILayout.Toggle(s.BlockShortcuts, " 단축키 막기: 레벨 안에서 매크로가 켜져 있으면 Alt·Win 키(배치에 있으면 Shift·Ctrl도)를 윈도우가 처리하지 않게 (Alt+Tab, Alt+F4, 시작 메뉴, 고정 키 창 안 뜸)");
            if (s.BlockShortcuts) GUILayout.Label("   매크로가 치는 동안에는 손으로 누른 키도 게임에 안 들어간다 (Esc·켜기 단축키만 통과). 창을 바꾸려면 "
                + s.ToggleKey + "로 매크로를 끄거나 레벨을 나가면 됨.");

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            GUILayout.Label("기반", GUILayout.Width(150));
            s.Base = GUILayout.Toolbar(s.Base == 1 ? 1 : 0, bases, GUILayout.Width(240));
            GUILayout.EndHorizontal();
            GUILayout.Label(s.Base == 1
                ? "   4키기반: 타일 BPM 800 이상이면 4키기반, 그 아래는 2키기반 (양손 번갈아 검지)"
                : "   2키기반: 양손 번갈아 검지로 타일 BPM 1200까지, 1200을 넘으면 4키기반");
            GUILayout.Label("   타법은 밖안 하나 (손속 양손 1200, 손가락 우선순위 검지 > 중지 > 약지 > 소지 > 엄지 > 손날, 엄지·손날은 손가락과 함께만,");
            GUILayout.Label("   레인은 손마다 안쪽부터 떼는 와이퍼). 세부 값은 고정이다.");

            GUILayout.Space(8);
            s.ShowOverlay = GUILayout.Toggle(s.ShowOverlay, " 화면에 키 표시");
            GUILayout.Space(8);
            s.DiagLog = GUILayout.Toggle(s.DiagLog, " 진단 로그 (갑자기 죽는 원인 찾기): 손으로 칠 때도 키가 게임에 들어가기까지 걸린 시간 · 프레임 · 모드 목록을 기록");
            if (s.DiagLog)
            {
                GUILayout.Label("   판마다 요약은 모드 폴더 diag\\판요약.txt, 죽으면 죽기 전 3초를 diag 폴더에 파일로. 모드를 하나씩 끄고 돌려 보면 어느 모드 때 키가 늦는지 비교된다.");
                if (Diag.ProbeError.Length > 0) GUILayout.Label("   ⚠ " + Diag.ProbeError);
            }

            GUILayout.Space(8);
            GUILayout.Label("· 게임의 비동기 입력을 켜 둘 것. 같은 키를 한 순간에 여러 번 누르는 재입력은 비동기 입력에서만 세어짐.");
            GUILayout.Label("· 키 제한(Key Limiter)을 쓰면 위 키들이 모두 허용돼 있어야 함. 재생 중에는 직접 키를 누르지 말 것.");

            if (s.Signature() != before && d != null) d.InvalidatePlan();
        }

        // ---- 키 지정 버튼 ----
        static readonly string[,] topNames = { { "소지", "약지", "중지", "검지" }, { "검지", "중지", "약지", "소지" } };
        static readonly string[,] bottomNames = { { "손날", "손날", "엄지", "엄지" }, { "엄지", "엄지", "손날", "손날" } };
        static int bindRow = -1, bindHand, bindCol;   // -1 없음, -2 켜기/끄기 단축키, 0·1 줄

        static void KeyRow(Settings s, int row, string label, string[,] roles)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("", GUILayout.Width(150));
            for (int h = 0; h < 2; h++)
            {
                if (h == 1) GUILayout.Label("", GUILayout.Width(20));
                for (int c = 0; c < 4; c++) GUILayout.Label(roles[h, c], GUILayout.Width(66));
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(150));
            for (int h = 0; h < 2; h++)
            {
                if (h == 1) GUILayout.Label("|", GUILayout.Width(20));
                string[] keys = s.RowKeys(row, h);
                for (int c = 0; c < 4; c++)
                {
                    bool waiting = bindRow == row && bindHand == h && bindCol == c;
                    string text = waiting ? "누르세요" : keys[c] == "-" ? "·" : KeyNames.Pretty(keys[c]);
                    if (GUILayout.Button(text, GUILayout.Width(62), GUILayout.Height(28)))
                    {
                        if (waiting) { s.SetKey(row, h, c, "-"); EndCapture(); }
                        else BeginCapture(row, h, c);
                    }
                    GUILayout.Space(4);
                }
            }
            GUILayout.EndHorizontal();
        }

        static void BeginCapture(int row, int hand, int col)
        {
            bindRow = row; bindHand = hand; bindCol = col;
            KeyHook.Captured = 0;
            KeyHook.Capturing = KeyHook.Running;
        }

        static void EndCapture()
        {
            bindRow = -1;
            KeyHook.Capturing = false;
            KeyHook.Captured = 0;
        }

        static string captureNote = "";

        static void PollCapture(Settings s)
        {
            if (bindRow == -1 || !KeyHook.Running) { if (captureNote.Length > 0) GUILayout.Label(captureNote); return; }
            int vk = KeyHook.Captured;
            if (vk == 0) return;
            if (vk == 0x1B) { EndCapture(); captureNote = ""; return; }   // Esc 취소
            string name = KeyNames.NameOf(vk);
            if (name == null) { captureNote = "⚠ 이 키는 쓸 수 없음 (VK 0x" + vk.ToString("X2") + ")"; KeyHook.Captured = 0; return; }
            captureNote = "";
            if (bindRow == -2) s.ToggleKey = name;
            else s.SetKey(bindRow, bindHand, bindCol, name);
            EndCapture();
        }

    }
}
