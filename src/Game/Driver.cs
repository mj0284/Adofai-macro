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
        public string ChatterWarning = "";
        public string MoreKeysWarning = "";   // 16키로도 손속을 못 지키는 맵 (3.0.15): 재생하지 않는다

        Plan plan;
        Layout layout;
        int[] slotVk;
        object planFloors;
        int planCount;
        double planPitch, planLast;
        string planSig;

        bool session;
        double lastReal;
        int frame;
        bool hotkeyWasDown;
        bool lastInLevel;
        string lastError;
        int healthFrames, lastFired, lastInjected;

        void Awake()
        {
            Instance = this;
            if (Native.IsWindows) Sender.Start();
        }

        void OnDestroy()
        {
            Sender.Shutdown();
            GcControl.Resume();
            if (Instance == this) Instance = null;
        }

        void OnApplicationQuit() { Sender.Shutdown(); GcControl.Resume(); Diag.Shutdown(); }
        bool diagFramed;

        void Update()
        {
            Settings s = Main.Settings;
            if (s == null) return;
            Diag.Apply(s.DiagLog);
            diagFramed = false;
            CheckHotkey(s);
            if (!session) { EnsureLayout(s); LimiterWatch.Refresh(layout); }

            if (!Native.IsWindows) { Status = "윈도우에서만 동작"; return; }
            bool inLevel = false;
            try { inLevel = UpdateCore(s); }
            finally
            {
                if (!diagFramed) Diag.Frame(false, "", false, 0, 1, session);
                int toggle;
                KeyHook.PassVk = KeyNames.TryParse(s.ToggleKey ?? "", out toggle) ? toggle : 0;
                KeyHook.BlockShift = s.UsesVk(0x10, 0xA0, 0xA1);
                KeyHook.BlockCtrl = s.UsesVk(0x11, 0xA2, 0xA3);
                KeyHook.Block = s.BlockShortcuts && s.Armed && inLevel;
                KeyHook.BlockPhysical = s.BlockShortcuts && session;
            }
        }

        // 레벨 안이면 true
        bool UpdateCore(Settings s)
        {
            if (!GameBridge.Ready) { Stop("게임 연결 안 됨: " + GameBridge.Error); return false; }

            // 메뉴에서는 6프레임에 한 번만 본다 (instance 게터가 무거울 수 있음).
            // 레벨 안에서는 매 프레임 본다: 체크포인트 시작처럼 바로 첫 타일이 오는 곳에서 늦게 붙지 않게 (3.0.3)
            if (!session && !lastInLevel && (frame++ % 6) != 0) return lastInLevel;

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

                // Checkpoint = 체크포인트에서 시작할 때의 카운트다운 (3.0.3까지는 이 상태를 몰라서 PlayerControl이 된 뒤에야 붙었다)
                bool waiting = state == "Countdown" || state == "Checkpoint";
                bool playing = (state == "PlayerControl" || waiting) && !paused;
                Diag.Frame(true, state, paused, real, pitch, session);   // 진단 로그 (3.0.22, 손으로 칠 때도)
                diagFramed = true;
                if (!s.Armed) { Stop("꺼짐"); lastReal = real; return true; }
                if (!Application.isFocused) { Stop("일시 중지 (게임 창 밖)"); lastReal = real; return true; }
                if (GameBridge.Auto()) { Stop("게임 자동 플레이(오토) 켜져 있음"); lastReal = real; return true; }
                if (!playing)
                {
                    // 켜져 있으면 시작 전에 맵 전체의 입력 시각을 미리 계산해 둔다 (시작하는 순간 멈칫하지 않게)
                    if (!session && !paused && EnsurePlan(pitch, s, cond))
                        Stop(MoreKeysWarning.Length > 0 ? "재생 안 함 · 더 많은 키가 필요한 맵" : "준비됨 · 입력 " + plan.Notes.Count + "개 시각 계산 끝 (" + state + ")");
                    else Stop(paused ? "일시정지" : "대기 (" + state + ")");
                    lastReal = real;
                    return true;
                }

                // 되감기·체크포인트 재시작
                if (session && real < lastReal - 0.05) Stop("재시작");
                lastReal = real;

                if (!session && s.Armed) Begin(real, pitch, s, cond, ctrl, state, waiting);   // 재시작으로 한 판이 끝나 꺼졌으면 시작하지 않는다
                if (session)
                {
                    if (!waiting) Sender.OpenGate();   // 이제 게임이 칠 수 있다
                    GcControl.Guard();
                    CheckHook();
                }
            }
            catch (Exception e)
            {
                Stop("오류: " + e.Message);
                string text = e.ToString();
                if (text != lastError) { lastError = text; Main.Log("Update 오류: " + text); }
            }
            return lastInLevel;
        }

        void Begin(double real, double pitch, Settings s, object cond, object ctrl, string state, bool waiting)
        {
            if (!EnsurePlan(pitch, s, cond)) { if (LayoutError.Length == 0) Status = "타일 없음"; return; }
            // 16키로도 손속을 못 지키는 맵은 치지 않는다 (3.0.15, 사용자 "16키폭타로도 처리를 못하는 맵이면 더많은 키가 필요하다고 뜨고 맵이 안돌아가게 해줘")
            if (MoreKeysWarning.Length > 0) { Status = "재생 안 함 · 더 많은 키가 필요한 맵"; return; }

            // 게임이 알려 주는 지금 타일의 다음 노트부터 친다 (3.0.3). 그 시각이 이미 지났으면 입력 스레드가 바로 누른다.
            // 체크포인트 카운트다운이면 행성 타일이 GCS.checkpointNum과 같아야 시작한다. 타일이 지금 시각과 안 맞으면
            // 카운트다운 중에는 아직 시작하지 않고, 재생 중이면 예전처럼 지금 시각 이후 노트부터.
            int current = GameBridge.CurrentFloor(ctrl);
            int checkpoint = state == "Checkpoint" ? GameBridge.CheckpointNum() : -1;
            int floor;
            int minNote = Playback.StartNote(plan, current, checkpoint, real, waiting, out floor);
            if (minNote < 0) { Status = "대기 (" + state + ", 시작 타일 확인 중)"; return; }
            int lo = Playback.FirstEvent(plan, minNote);

            ResetClock();
            UpdateClock(real);
            Sender.Play(plan.Events, slotVk, lo, minNote, waiting);
            session = true;
            KeyHook.HaltTarget = Sender;
            Status = "재생 중 (절대 시각)";
            healthFrames = 0; lastFired = 0; lastInjected = KeyHook.Injected;
            KeyHook.Reinstall();   // 게임 훅보다 앞에 두고, 윈도우가 빼 버렸으면 되살린다
            KeyHook.ResetStats();
            GcControl.Pause();
            Main.Log(string.Format("재생 시작: {0} 상태, {1} (곡 {2:F3}초, 첫 노트 {3}, GC {4})",
                state, floor >= 0 ? "타일 " + floor + " 다음부터" : "타일을 못 읽어 시각 기준 (게임 타일 " + current + ")",
                real, minNote < plan.Notes.Count ? "타일 " + plan.Notes[minNote].Tile : "없음", GcControl.Off ? "끔" : "켜 둠"));
        }

        // 재생 중 30프레임마다: 매크로가 키를 보냈는데 훅이 하나도 못 봤으면 윈도우가 훅을 뺀 것 → 다시 단다
        void CheckHook()
        {
            if (!KeyHook.Running || ++healthFrames % 30 != 0) return;
            int fired = Sender.Fired, seen = KeyHook.Injected;
            if (fired - lastFired >= 8 && seen == lastInjected)
            {
                KeyHook.Reinstall();
                Main.Log("키보드 훅이 빠져 있어서 다시 설치함");
            }
            lastFired = fired; lastInjected = seen;
        }

        // 맵 전체의 입력 시각과 키를 계산해 둔다. 레벨·설정·피치가 그대로면 다시 계산하지 않는다.
        bool EnsurePlan(double pitch, Settings s, object cond)
        {
            IList floors = GameBridge.Floors();
            if (floors == null || floors.Count < 2) return false;

            // 채터 방지 모드가 있으면 같은 키 재입력을 그 임계값보다 넓게 벌린다
            LimiterWatch.Refresh(layout);
            int chatter = LimiterWatch.ChatterMs;
            string sig = s.Signature() + "|" + chatter;
            double last = GameBridge.ReadTiles(new object[] { floors[floors.Count - 1] }, null)[0].EntryTime;
            if (plan == null || !ReferenceEquals(planFloors, floors) || planCount != floors.Count
                || planPitch != pitch || planLast != last || planSig != sig)
            {
                string err;
                Layout l = Layout.Parse(s.LeftKeys, s.RightKeys, s.LeftThumb, s.RightThumb, s.LeftPalm, s.RightPalm, s.MaxKeys, out err);
                if (l == null) { LayoutError = err; Status = "키 배치 오류: " + err; return false; }
                LayoutError = "";

                var watch = System.Diagnostics.Stopwatch.StartNew();
                TileData[] tiles = GameBridge.ReadTiles(floors, cond);
                ApplyKeyLimits(tiles);
                FingerOptions options = s.ToOptions();
                if (chatter > 0) options.RepressSec = (chatter + 1) / 1000.0;
                plan = Planner.Build(tiles, pitch, GameBridge.MultitapHitOnce(), l, options);
                SaveTiles(tiles);
                layout = l;
                slotVk = l.Vk.ToArray();
                planFloors = floors; planCount = floors.Count; planPitch = pitch; planLast = last; planSig = sig;
                LastSummary = plan.Summary;
                Main.Log(string.Format("계획 생성: 타일 {0}개, {1} ({2}ms, pitch {3})", floors.Count, plan.Summary, watch.ElapsedMilliseconds, pitch));
                // 16키로도 손속을 못 지키는 곳이 있으면 재생하지 않는다 (발키를 넣기 전까지)
                MoreKeysWarning = "";
                if (plan.NeedsMoreKeys)
                {
                    Note f = plan.BeyondFirst >= 0 ? plan.Notes[plan.BeyondFirst] : null;
                    MoreKeysWarning = "더 많은 키가 필요한 맵: " + (plan.KeyLimitInfo.Length > 0 ? "키 제한 안에서" : "16키로도") + " 손속을 못 지키는 입력 " + plan.BeyondTotal + "개"
                        + (f != null ? " (처음: 타일 " + f.Tile + ", " + TimeSpan.FromSeconds(f.Time).ToString(@"m\:ss\.fff") + ")" : "")
                        + " · 이 맵은 재생하지 않음";
                    Main.Log("⚠ " + MoreKeysWarning + " · 손 속도 초과 " + plan.BeyondCap + ", 한 동작 안 재입력 " + plan.BeyondRound
                        + ", 회복의 절반 안 재입력 " + plan.BeyondRepress);
                }
                // 채터 방지 모드가 같은 키의 빠른 재입력을 버리면 그 입력이 빠진다
                ChatterWarning = "";
                if (chatter > 0) Main.Log("채터 방지 " + LimiterWatch.ChatterName + " " + chatter + "ms에 맞춰 같은 키 재입력을 피함 (남은 곳 " + plan.ChatterLost + "개)");
                if (plan.ChatterLost > 0)
                {
                    Note c = plan.ChatterFirst >= 0 ? plan.Notes[plan.ChatterFirst] : null;
                    ChatterWarning = LimiterWatch.ChatterName + " 채터 방지(" + chatter + "ms)에 걸려 무시될 입력 " + plan.ChatterLost + "개"
                        + (c != null ? " (처음: 타일 " + c.Tile + ", " + TimeSpan.FromSeconds(c.Time).ToString(@"m\:ss\.fff") + ")" : "")
                        + " · 그 자리에서 죽을 수 있음. 채터 방지 값을 낮추거나 끌 것";
                    Main.Log("⚠ " + ChatterWarning);
                }
                if (LimiterWatch.Warning.Length > 0) Main.Log("⚠ " + LimiterWatch.Warning);
            }
            return true;
        }

        // 채보의 키 제한 (3.0.18): 레벨 파일에서 KeyLimiter 이벤트를 읽어 타일마다 한도를 붙인다 (PACL2·KeyLimiter 모드가 없어도)
        static void ApplyKeyLimits(TileData[] tiles)
        {
            string path = GameBridge.LevelPath();
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return;
            try
            {
                string text = System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8);
                System.Collections.Generic.List<KeyLimits.LimitEvent> evs = KeyLimits.FromLevelText(text);
                if (evs.Count == 0) return;
                KeyLimits.Apply(tiles, evs);
                var parts = new System.Collections.Generic.List<string>();
                foreach (KeyLimits.LimitEvent e in evs) parts.Add("타일 " + e.Floor + ": " + (e.Limit > 0 ? e.Limit + "키" : "끔"));
                Main.Log("키 제한: " + string.Join(", ", parts.ToArray()));
            }
            catch (Exception e) { Main.Log("키 제한 읽기 실패: " + e.Message); }
        }

        // 게임이 준 타일을 그대로 last_tiles.csv로 남긴다 (3.0.9). Parse.exe 출력과 같은 칸 + 다중탭 수:
        // Sim.exe last_tiles.csv events.csv 로 게임 안 계획을 그대로 다시 만들어 tufreplay.py check에 쓴다
        static void SaveTiles(TileData[] tiles)
        {
            try
            {
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                var sb = new System.Text.StringBuilder(tiles.Length * 48);
                foreach (TileData t in tiles)
                    sb.Append(t.EntryTime.ToString("F9", ci)).Append(',').Append(t.MidSpin ? 1 : 0).Append(',').Append(t.Bpm.ToString("F6", ci))
                      .Append(',').Append(t.HoldLength).Append(',').Append(t.Auto ? 1 : 0).Append(',').Append(t.SongBpm.ToString("F6", ci))
                      .Append(',').Append(t.TapsNeeded).Append(',').Append(t.KeyLimit).AppendLine();
                System.IO.File.WriteAllText(System.IO.Path.Combine(Main.ModPath, "last_tiles.csv"), sb.ToString());
            }
            catch (Exception e) { Main.Log("last_tiles.csv 저장 실패: " + e.Message); }
        }

        void Stop(string why)
        {
            if (session)
            {
                PlayReport r = Sender.StopPlaying();
                long heapMb = GcControl.Resume();
                if (r != null)
                    Main.Log(string.Format("재생 끝 ({0}): 누름 {1}개, 10ms 넘게 늦음 {2}개(최대 {3:F0}ms), 너무 늦어 버림 {4}개, "
                        + "입력 스레드 멈춤 {5}번(최대 {6:F0}ms, 곡 {7:F2}초, 그 사이 GC {8}번), 눌린 채 남은 키 뗌 {9}개, 손 키 막음 {10}개{11}"
                        + " · SendInput 8ms 넘게 걸림 {12}번(최대 {13:F0}ms, 곡 {14:F2}초) · 이 모드 훅이 키를 받기까지 최대 {15:F1}ms · 뒤 훅들(게임 입력 등) 최대 {16:F1}ms, 8ms 넘음 {17}번",
                        why, r.Sent, r.Late, r.MaxLateMs, r.Skipped, r.Stalls, r.MaxStallMs, r.MaxStallAt, r.StallsGc,
                        r.StuckReleased, KeyHook.BlockedPhysical, heapMb >= 0 ? ", GC 끈 동안 힙 +" + heapMb + "MB" : "",
                        r.SendBlocks, r.MaxSendMs, r.MaxSendAt, KeyHook.MaxHookLagMs, KeyHook.MaxChainMs, KeyHook.SlowChain));
                KeyHook.BlockedPhysical = 0;
                // 끝난 뒤 1초는 키를 막는다 (3.0.20: Esc로 에디터에 돌아간 뒤 매크로 키가 맵을 고치지 않게)
                KeyHook.HaltTarget = null;
                KeyHook.BlockFor(1.0);
                // 켜기 단축키로 켜면 한 판만 치고 꺼진다 (3.0.20, 사용자 "매크로 키기 키 누르면 매크로를 킨채로 맵을 한번플레이한다음 꺼지게").
                //  일시정지 메뉴·게임 창 밖으로 잠깐 나간 것은 판이 이어지므로 그대로
                //  3.0.21: 에디터 재생을 Esc로 끝내 편집으로 돌아온 것(일시정지로 보임)도 판 끝 — 그대로 켜져 있어 손으로 꺼야 했다
                Settings st = Main.Settings;
                bool ends = why != "일시정지" && why != "일시 중지 (게임 창 밖)" && why != "꺼짐";
                string endWhy = why;
                if (why == "일시정지" && GameBridge.EditorEditing()) { ends = true; endWhy = "에디터로 돌아감"; }
                if (st != null && st.Armed && ends)
                {
                    st.Armed = false;
                    Main.Log("한 판 끝 (" + endWhy + ") → 매크로 꺼짐");
                }
            }
            session = false;
            KeyHook.BlockPhysical = false;
            Status = why;
        }

        // ---- 절대 시각 ----
        // 계획의 시각은 곡 시간(초). 입력 스레드는 스톱워치 + Offset으로 그 시각에 키를 보낸다.
        // Offset(곡 시간 − 스톱워치)은 재생을 시작한 뒤 처음 20프레임의 중앙값으로 고정하고, 그 뒤로는
        // 최근 64프레임 중앙값이 2ms 넘게 어긋날 때만 천천히 따라간다 (오디오 시계와 스톱워치가 조금씩 벌어지는 것만).
        // 프레임마다 흔들리는 곡 시간을 그대로 따라가지 않으므로 입력이 미리 계산한 시각대로 나간다.
        // 30ms 넘게 어긋난 값이 3프레임 이어지면(되감기·곡 위치가 정말 바뀜) 다시 고정한다.
        // 한두 프레임만 튄 값은 버린다 (3.0.3: 예전에는 한 프레임만 튀어도 그 값으로 다시 고정해서 그 프레임 동안 키가 밀릴 수 있었다).
        readonly double[] clockSamples = new double[64];
        readonly double[] clockSorted = new double[64];
        int clockCount, clockNext, clockJumps;
        bool clockLocked;
        double clockLock, clockJumpFirst;

        void ResetClock() { clockCount = 0; clockNext = 0; clockLocked = false; clockJumps = 0; }

        void UpdateClock(double real)
        {
            double cand = real - Sender.Now;
            if (clockCount > 0)
            {
                double refv = clockLocked ? clockLock : clockSamples[(clockNext + clockSamples.Length - 1) % clockSamples.Length];
                if (Math.Abs(cand - refv) > 0.03)
                {
                    if (clockJumps == 0 || Math.Abs(cand - clockJumpFirst) > 0.005) { clockJumps = 1; clockJumpFirst = cand; return; }
                    if (++clockJumps < 3) return;
                    ResetClock();
                }
            }
            clockJumps = 0;
            clockSamples[clockNext] = cand;
            clockNext = (clockNext + 1) % clockSamples.Length;
            if (clockCount < clockSamples.Length) clockCount++;
            Array.Copy(clockSamples, clockSorted, clockCount);
            Array.Sort(clockSorted, 0, clockCount);
            double med = clockSorted[clockCount / 2];
            if (!clockLocked)
            {
                clockLock = med;
                if (clockCount >= 20) clockLocked = true;
            }
            else if (Math.Abs(med - clockLock) > 0.002) clockLock += (med - clockLock) * 0.05;
            Sender.Offset = clockLock;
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
                // 3.0.21: 에디터에서 편집 중이면 고른 타일부터 바로 한 판 재생 (에디터 재생 단축키와 같은 scnEditor.Play)
                //  (사용자 "지정해놓은 키를 누르면 선택한 타일에서 매크로를 킨상태로 1회 맵 플레이를 하게")
                if (s.Armed && !session && GameBridge.Ready && GameBridge.EditorEditing())
                {
                    string err;
                    if (GameBridge.EditorPlay(out err)) Main.Log("에디터: 고른 타일부터 재생");
                    else Main.Log("에디터 재생 못 함: " + err);
                }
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
            else if (plan != null) line = "한 손 묶음 " + plan.Simul + "번 · 최대 " + plan.MaxStrike + "키 · 최대 오차 " + plan.MaxErrorMs.ToString("0.0") + "ms";
            // 게임이 무시할 키가 배치에 있으면 재생 중이 아닐 때 빨갛게 알린다
            string alert = MoreKeysWarning.Length > 0 ? MoreKeysWarning : LimiterWatch.Warning.Length > 0 ? LimiterWatch.Warning : ChatterWarning;
            if (!session && alert.Length > 0)
            {
                line = "⚠ " + alert;
                GUI.color = new Color(1f, 0.45f, 0.4f, 1f);
            }
            GUI.Label(new Rect(area.x + pad, area.y + 22, Math.Max(w - pad * 2, 900), 20), line);
            GUI.color = Color.white;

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
