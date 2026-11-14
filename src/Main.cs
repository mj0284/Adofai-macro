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

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            mod = modEntry;
            settingsPath = Path.Combine(modEntry.Path, "Settings.txt");
            Settings = Settings.Load(settingsPath);
            GameBridge.Init(Log);
            KeyHook.Start();
            if (!GameBridge.Ready) mod.Logger.Error(GameBridge.Error);

            modEntry.OnToggle = OnToggle;
            modEntry.OnGUI = OnGUI;
            modEntry.OnSaveGUI = e => Settings.Save(settingsPath);
            modEntry.OnUnload = e => { Destroy(); KeyHook.Stop(); return true; };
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

        static readonly string[] hands = { "왼손", "오른손" };
        static readonly string[] styles = { "안밖", "밖안", "계단", "역계단" };
        static readonly string[] bases = { "2키기반", "4키기반" };
        static readonly string[] maxKeyNames = { "4키", "8키", "12키 (+엄지)", "16키 (+손날)" };
        static readonly int[] maxKeyValues = { 4, 8, 12, 16 };

        static void OnGUI(UnityModManager.ModEntry e)
        {
            Settings s = Settings;
            string before = s.Signature();
            Driver d = Driver.Instance;

            if (!GameBridge.Ready) GUILayout.Label("⚠ " + GameBridge.Error);
            if (!Native.IsWindows) GUILayout.Label("⚠ 윈도우에서만 키 입력을 보낼 수 있음");

            s.Armed = GUILayout.Toggle(s.Armed, " 매크로 켜기 (레벨 시작 전에 켜 두기)");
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
            GUILayout.BeginHorizontal();
            GUILayout.Label("최대 사용 키", GUILayout.Width(150));
            int mk = Array.IndexOf(maxKeyValues, s.MaxKeys);
            mk = GUILayout.Toolbar(mk < 0 ? 3 : mk, maxKeyNames, GUILayout.Width(420));
            s.MaxKeys = maxKeyValues[mk];
            GUILayout.EndHorizontal();
            s.BlockShortcuts = GUILayout.Toggle(s.BlockShortcuts, " 단축키 막기: 레벨 안에서 매크로가 켜져 있으면 Alt·Win 키(배치에 있으면 Shift·Ctrl도)를 윈도우가 처리하지 않게 (Alt+Tab, Alt+F4, 시작 메뉴, 고정 키 창 안 뜸)");
            if (s.BlockShortcuts) GUILayout.Label("   게임에는 키가 그대로 들어간다 (비동기 입력). 창을 바꾸려면 F8로 매크로를 끄거나 레벨을 나가면 됨.");

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            GUILayout.Label("주손 (정박)", GUILayout.Width(150));
            s.MainHand = GUILayout.Toolbar(s.MainHand, hands, GUILayout.Width(200));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("롤 방식", GUILayout.Width(150));
            s.Style = GUILayout.Toolbar(s.Style, styles, GUILayout.Width(360));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("기반", GUILayout.Width(150));
            s.FourKeyBase = GUILayout.Toolbar(s.FourKeyBase ? 1 : 0, bases, GUILayout.Width(200)) == 1;
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.Label("손 매커니즘 (오른손·왼손 따로)");
            s.RightBpm = Slider("오른손 손속", s.RightBpm, 300, 3000, " BPM", 10);
            s.LeftBpm = Slider("왼손 손속", s.LeftBpm, 300, 3000, " BPM", 10);
            FingerOptions o = s.ToOptions();
            GUILayout.Label("   → 오른손은 " + (o.HandSecOf(1) * 1000).ToString("0.0") + "ms, 왼손은 " + (o.HandSecOf(0) * 1000).ToString("0.0")
                + "ms 안에 두 번 움직이지 않음. 더 빠른 입력은 동시입력으로 묶음 (BPM 제한 없음).");
            s.SimulErrMs = Slider("동시입력 허용 오차", s.SimulErrMs, 5, 40, "ms", 0.5f);
            double eff = o.EffectiveErrorSec * 1000;
            string warn = eff > 25 ? "  ⚠ 엄격 판정 Perfect(±25ms) 밖으로 나갈 수 있음" : eff > 16.6 ? "  ⚠ XPerfect(±16.7ms) 밖으로 나갈 수 있음" : "";
            GUILayout.Label("   → 실제 적용 " + eff.ToString("0.0") + "ms (느린 손 간격의 1/4 이상)" + warn);
            s.HumanFingers = GUILayout.Toggle(s.HumanFingers, " 사람 손가락 모델 (손가락마다 회복·누름 시간이 다름)");
            if (s.HumanFingers)
                GUILayout.Label("   회복 배수: 검지·중지 1.0 · 약지 1.15 · 소지 1.3 · 엄지 1.2 · 손날 1.6  /  누름 배수: 검지 0.9 · 중지 1.0 · 약지 1.05 · 소지 1.1 · 엄지 1.2 · 손날 1.4");

            GUILayout.Space(8);
            s.BeatPatterns = GUILayout.Toggle(s.BeatPatterns, " 비트 짝 타법 (24·32·48·64비트)");
            if (s.BeatPatterns)
            {
                GUILayout.Label("   24비트 6키: 주손 약지+중지 → 주손 검지+엄지 → 부손 중지+검지   /   32비트 8키: 양손 중지+약지 → 검지+엄지");
                GUILayout.Label("   손속을 넘으면 6키 → 12키(엄지 2키 + 네 손가락), 8키 → 16키(+ 손날 2키). 그래도 넘으면 동시입력.");
                s.PairExact = GUILayout.Toggle(s.PairExact, " 짝을 각 타일 시각 그대로 누르기 (끄면 한 순간에 동타. 24비트 짝은 15° 어긋남, Perfect 안)");
            }

            GUILayout.Space(8);
            s.SyncRelease = GUILayout.Toggle(s.SyncRelease, " 레인 정렬 (키뷰어): 4·6·8키 구간에서 손마다 누르는 시각은 달라도 떼는 시각은 같게");
            if (s.SyncRelease)
                GUILayout.Label("   한 손이 한 바퀴 도는 동안(같은 키가 다시 나오기 전까지) 누른 키를 한꺼번에 뗀다. 다음 누름과 붙어 보이지 않게 사이를 비움.");

            s.FingerMs = Slider("한 손가락 최소 간격", s.FingerMs, 60, 250, "ms", 1);
            GUILayout.Label("   → 2키 교대 최대 " + Bpm(s.FingerMs / 2) + " BPM.  " + TierText(s));
            s.ChordMs = Slider("동타로 볼 간격", s.ChordMs, 0, 30, "ms", 1);
            s.TapMs = Slider("키 누름 시간", s.TapMs, 10, 150, "ms", 1);

            GUILayout.BeginHorizontal();
            s.OffsetMs = Slider("타이밍 보정 (+ 늦게)", s.OffsetMs, -60, 60, "ms", 1, false);
            if (GUILayout.Button("-1", GUILayout.Width(36))) s.OffsetMs -= 1;
            if (GUILayout.Button("+1", GUILayout.Width(36))) s.OffsetMs += 1;
            if (GUILayout.Button("0", GUILayout.Width(36))) s.OffsetMs = 0;
            GUILayout.EndHorizontal();

            s.ShowOverlay = GUILayout.Toggle(s.ShowOverlay, " 화면에 키 표시");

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

        static float Slider(string label, float value, float min, float max, string unit, float step, bool ownRow = true)
        {
            if (ownRow) GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(150));
            float v = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(220));
            v = (float)Math.Round(v / step) * step;
            GUILayout.Label(" " + v.ToString(step < 1 ? "0.0" : "0") + unit, GUILayout.Width(90));
            if (ownRow) GUILayout.EndHorizontal();
            return v;
        }

        static string Bpm(double ms) { return ms <= 0 ? "∞" : Math.Round(60000.0 / ms).ToString("0"); }

        static string TierText(Settings s)
        {
            FingerOptions o = s.ToOptions();
            return "1키 ~" + Bpm(o.MinGapFor(1) * 1000) + " / 2키 ~" + Bpm(o.MinGapFor(2) * 1000)
                + " / 4키 ~" + Bpm(o.MinGapFor(4) * 1000) + " / 6키 ~" + Bpm(o.MinGapFor(6) * 1000)
                + " / 8키 ~" + Bpm(o.MinGapFor(8) * 1000) + " BPM";
        }
    }
}
