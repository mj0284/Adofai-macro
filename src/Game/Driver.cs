using System;
using System.Collections;
using TabeopMacro.Core;
using UnityEngine;

namespace TabeopMacro.Game
{
    // 매 프레임 게임 상태를 읽어 입력 스레드를 시작·정지하고, 화면 오버레이를 그린다.
    internal sealed class Driver : MonoBehaviour
    {
        public static Driver Instance;
        public readonly InputSender Sender = new InputSender();

        public string Status = "대기";
        public string LastSummary = "";
        public string LayoutError = "";

        Plan plan;
        Layout layout;
        int[] slotVk;
        object planFloors;
        int planCount;
        double planPitch, planLast;
        string planSig;

        bool session;
        double lastReal;
        bool clockInit;
        double clockEst;
        int frame;
        bool hotkeyWasDown;
        bool lastInLevel;
        string lastError;

        void Awake()
        {
            Instance = this;
            if (Native.IsWindows) Sender.Start();
        }

        void OnDestroy()
        {
            Sender.Shutdown();
            if (Instance == this) Instance = null;
        }

        void OnApplicationQuit() { Sender.Shutdown(); }

        void Update()
        {
            Settings s = Main.Settings;
            if (s == null) return;
            CheckHotkey(s);
            if (!session) EnsureLayout(s);

            if (!Native.IsWindows) { Status = "윈도우에서만 동작"; return; }
            bool inLevel = false;
            try { inLevel = UpdateCore(s); }
            finally
            {
                KeyHook.BlockShift = s.UsesVk(0x10, 0xA0, 0xA1);
                KeyHook.BlockCtrl = s.UsesVk(0x11, 0xA2, 0xA3);
                KeyHook.Block = s.BlockShortcuts && s.Armed && inLevel;
            }
        }

        // 레벨 안이면 true
        bool UpdateCore(Settings s)
        {
            if (!GameBridge.Ready) { Stop("게임 연결 안 됨: " + GameBridge.Error); return false; }

            // 메뉴에서는 6프레임에 한 번만 본다 (instance 게터가 무거울 수 있음)
            if (!session && (frame++ % 6) != 0) return lastInLevel;

            object ctrl = null, cond = null;
            try { ctrl = GameBridge.Controller(); cond = GameBridge.Conductor(); }
            catch { }
            if (ctrl == null || cond == null) { Stop("대기"); return lastInLevel = false; }

            try
            {
                if (!GameBridge.InGameWorld(ctrl, cond)) { Stop("대기 (레벨 밖)"); return lastInLevel = false; }
                lastInLevel = true;

                string state = GameBridge.State(ctrl);
                bool paused = GameBridge.Paused(ctrl);
                double pitch = GameBridge.Pitch(cond);
                double real = GameBridge.SongPos(cond) / pitch;
                UpdateClock(real);

                bool playing = (state == "PlayerControl" || state == "Countdown") && !paused;
                if (!s.Armed) { Stop("꺼짐"); lastReal = real; return true; }
                if (!Application.isFocused) { Stop("일시 중지 (게임 창 밖)"); lastReal = real; return true; }
                if (GameBridge.Auto()) { Stop("게임 자동 플레이(오토) 켜져 있음"); lastReal = real; return true; }
                if (!playing) { Stop(paused ? "일시정지" : "대기 (" + state + ")"); lastReal = real; return true; }

                // 되감기·체크포인트 재시작
                if (session && real < lastReal - 0.05) Stop("재시작");
                lastReal = real;

                if (!session) Begin(real, pitch, s, cond);
            }
            catch (Exception e)
            {
                Stop("오류: " + e.Message);
                string text = e.ToString();
                if (text != lastError) { lastError = text; Main.Log("Update 오류: " + text); }
            }
            return lastInLevel;
        }

        void Begin(double real, double pitch, Settings s, object cond)
        {
            IList floors = GameBridge.Floors();
            if (floors == null || floors.Count < 2) { Status = "타일 없음"; return; }

            string sig = s.Signature();
            double last = GameBridge.ReadTiles(new object[] { floors[floors.Count - 1] }, null)[0].EntryTime;
            if (plan == null || !ReferenceEquals(planFloors, floors) || planCount != floors.Count
                || planPitch != pitch || planLast != last || planSig != sig)
            {
                string err;
                Layout l = Layout.Parse(s.LeftKeys, s.RightKeys, s.LeftThumb, s.RightThumb, s.LeftPalm, s.RightPalm, s.MaxKeys, out err);
                if (l == null) { LayoutError = err; Status = "키 배치 오류: " + err; return; }
                LayoutError = "";

                var watch = System.Diagnostics.Stopwatch.StartNew();
                TileData[] tiles = GameBridge.ReadTiles(floors, cond);
                plan = Planner.Build(tiles, pitch, GameBridge.MultitapHitOnce(), l, s.ToOptions());
                layout = l;
                slotVk = l.Vk.ToArray();
                planFloors = floors; planCount = floors.Count; planPitch = pitch; planLast = last; planSig = sig;
                LastSummary = plan.Summary;
                Main.Log(string.Format("계획 생성: 타일 {0}개, {1} ({2}ms, pitch {3})", floors.Count, plan.Summary, watch.ElapsedMilliseconds, pitch));
            }

            // 지금 이후의 이벤트부터
            int start = 0;
            double from = real + 0.003;
            KeyEvent[] ev = plan.Events;
            int lo = 0, hi = ev.Length;
            while (lo < hi) { int mid = (lo + hi) / 2; if (ev[mid].Time <= from) lo = mid + 1; else hi = mid; }
            start = lo;

            Sender.Play(ev, slotVk, start);
            session = true;
            Status = "재생 중";
        }

        void Stop(string why)
        {
            if (session) Sender.StopPlaying();
            session = false;
            Status = why;
        }

        void UpdateClock(double real)
        {
            double cand = real - Sender.Now;
            if (!clockInit || Math.Abs(cand - clockEst) > 0.03) { clockEst = cand; clockInit = true; }
            else clockEst += (cand - clockEst) * 0.05;
            Sender.Offset = clockEst;
        }

        void CheckHotkey(Settings s)
        {
            if (!Native.IsWindows || !Application.isFocused) { hotkeyWasDown = false; return; }
            int vk;
            if (!KeyNames.TryParse(s.ToggleKey ?? "", out vk)) return;
            bool down = (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
            if (down && !hotkeyWasDown)
            {
                s.Armed = !s.Armed;
                Main.Log("매크로 " + (s.Armed ? "켜짐" : "꺼짐"));
            }
            hotkeyWasDown = down;
        }

        public void InvalidatePlan() { plan = null; Stop(Status); }

        string layoutSig;
        void EnsureLayout(Settings s)
        {
            string sig = s.LeftKeys + "|" + s.RightKeys + "|" + s.LeftThumb + "|" + s.RightThumb + "|" + s.LeftPalm + "|" + s.RightPalm + "|" + s.MaxKeys;
            if (sig == layoutSig) return;
            layoutSig = sig;
            string err;
            Layout l = Layout.Parse(s.LeftKeys, s.RightKeys, s.LeftThumb, s.RightThumb, s.LeftPalm, s.RightPalm, s.MaxKeys, out err);
            LayoutError = err ?? "";
            if (l != null) { layout = l; slotVk = l.Vk.ToArray(); }
        }

        // ---- 오버레이 ----

        void OnGUI()
        {
            Settings s = Main.Settings;
            if (s == null || !s.ShowOverlay) return;

            const float pad = 8, key = 34, gapKey = 4;
            int slots = layout != null ? layout.Count : 0;
            float keysWidth = slots * (key + gapKey) + (slots > 0 ? 10 : 0);
            float w = Math.Max(360, keysWidth + pad * 2);
            float h = 108;
            var area = new Rect(10, Screen.height - h - 10, w, h);

            Color oldBg = GUI.backgroundColor, oldColor = GUI.color;
            GUI.backgroundColor = new Color(0, 0, 0, 0.8f);
            GUI.Box(area, "");
            GUI.backgroundColor = oldBg;

            GUI.color = s.Armed ? new Color(1f, 0.75f, 0.3f, 1f) : new Color(0.7f, 0.7f, 0.7f, 1f);
            GUI.Label(new Rect(area.x + pad, area.y + 4, w - pad * 2, 20),
                "타법 매크로 " + (s.Armed ? "ON" : "OFF") + " [" + s.ToggleKey + "]  ·  " + Status);
            GUI.color = Color.white;

            string line = "";
            int note = Sender.LastNote;
            if (session && plan != null && note >= 0 && note < plan.Notes.Count) line = "타법: " + plan.Notes[note].Label;
            else if (plan != null) line = "동시입력 " + plan.Simul + "번 · 최대 " + plan.MaxStrike + "키 · 최대 오차 " + plan.MaxErrorMs.ToString("0.0") + "ms";
            GUI.Label(new Rect(area.x + pad, area.y + 22, w - pad * 2, 20), line);

            // 왼손 | 오른손 사이를 조금 띄우고 손 이름을 위에 쓴다
            float x = area.x + pad;
            for (int i = 0; i < slots; i++)
            {
                if (i > 0 && layout.Hand[i] != layout.Hand[i - 1]) x += 10;
                if (i == 0 || layout.Hand[i] != layout.Hand[i - 1])
                    GUI.Label(new Rect(x, area.y + 42, 80, 20), layout.Hand[i] == 0 ? "왼손" : "오른손");
                bool lit = i < Sender.SlotDown.Length && Sender.SlotDown[i];
                GUI.backgroundColor = lit ? new Color(1f, 0.55f, 0.15f, 1f) : new Color(0.25f, 0.25f, 0.25f, 1f);
                GUI.Box(new Rect(x, area.y + 64, key, key), layout.Label[i]);
                x += key + gapKey;
            }
            GUI.backgroundColor = oldBg;
            GUI.color = oldColor;
        }
    }
}
