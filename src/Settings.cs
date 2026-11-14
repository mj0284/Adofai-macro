using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TabeopMacro.Core;

namespace TabeopMacro
{
    // Settings.txt (키=값) 로 저장한다
    internal sealed class Settings
    {
        // 4 (2.7): 롤 방식 기본이 밖안. 예전 설정은 불러올 때 한 번 밖안으로 바꾼다
        public const int CurrentVersion = 4;

        public bool Armed = false;               // 매크로 켜짐 (단축키로 전환)
        public string ToggleKey = "F8";

        // 키 배치 (기본: 16키 곡선형. 디시 얼불춤 갤 키배치 정리 2번 + 손날·엄지, 수식키는 안전한 키로 바꿈)
        public string LeftKeys = "", RightKeys = "", LeftThumb = "", RightThumb = "", LeftPalm = "", RightPalm = "";
        // 줄 배치 입력: 윗줄 = LeftKeys + RightKeys (손가락 4+4), 아랫줄 = BottomLeft + BottomRight (4+4).
        // 아랫줄 왼손은 왼쪽부터 손날 2 + 엄지 2, 오른손은 엄지 2 + 손날 2. ApplyRows()가 엄지·손날 칸으로 나눈다.
        public string BottomLeft = "", BottomRight = "";
        public int MaxKeys = 16;                 // 4, 8, 12, 16

        public int InputMode = 0;                // 0 타법, 1 순환 (타일마다 키 하나를 타일 시각 그대로)
        public float Cycle4Bpm = 2000f, Cycle8Bpm = 4000f, Cycle16Bpm = 8000f; // 순환 방식: 이 BPM부터 4 / 8 / 16키

        public int MainHand = 1;                 // 0 왼손, 1 오른손
        public int Style = 1;                    // 0 안밖, 1 밖안(기본, 사용자 규칙), 2 계단, 3 역계단
        public bool FourKeyBase = false;
        // 한 손가락 최소 간격 = 그 손 간격(60000/손속 ms) × FingerRatio (2.9.1부터 손속에 비례).
        // 기본 2.43 = 손속 1120일 때 130ms. 예전 FingerMs는 불러올 때 그 손속 기준 배수로 옮긴다.
        public float FingerRatio = 2.43f;
        public float LeftBpm = 1120f;            // 왼손 손속 (최대 빠르기)
        public float RightBpm = 1120f;           // 오른손 손속
        public bool HumanFingers = true;         // 사람 손가락 모델
        public bool BeatPatterns = true;         // 24·32비트 짝 타법 (사용자 규칙)
        public bool PairExact = false;           // 짝을 타일 시각 그대로 (끄면 한 순간에 동타)
        public bool SyncRelease = true;          // 레인 정렬: 4·6·8키 구간에서 손마다 같은 시각에 떼기 (키뷰어)
        public float SimulErrMs = 15f;           // 한 손 묶음 폭 (손 동작으로 묶는 범위)
        public float SimulGapMs = 5f;            // 앞 음과 이 간격 이하인 초고속 동타만 한 순간에 같이 누름 (2.8.1)
        public float ChordMs = 12f;
        public float TapMs = 60f;
        public float OffsetMs = 0f;
        public bool ShowOverlay = true;
        public bool BlockShortcuts = true;       // 레벨 안에서 매크로가 켜져 있으면 Alt·Win 단축키 막기

        public Settings() { Preset16(); }

        public void Preset16()
        {
            LeftKeys = "Tab 1 2 E";
            RightKeys = "P = Backspace \\";
            LeftThumb = "Space C";
            RightThumb = ", .";
            LeftPalm = "A Z";
            RightPalm = "Enter Delete";
            MaxKeys = 16;
            RowsFromFields();
        }

        public void Preset8()
        {
            LeftKeys = "A S D F";
            RightKeys = "J K L ;";
            LeftThumb = RightThumb = LeftPalm = RightPalm = "";
            MaxKeys = 8;
            RowsFromFields();
        }

        static string[] Keys(string s)
        {
            return (s ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        static string Join(string[] k, int from, int count)
        {
            return count <= 0 ? "" : string.Join(" ", k, from, count);
        }

        // 아랫줄 → 엄지·손날. 엄지는 손 안쪽(왼손은 오른쪽 끝, 오른손은 왼쪽 끝) 2개, 나머지는 손날.
        // 2개 이하만 적으면 모두 엄지 (12키). 같은 역할 2키는 손 안쪽 키를 먼저 쓴다
        // (엄지·손날 칸은 "먼저 쓰는 키부터" 적는 형식이라 왼손은 뒤집어 넣는다).
        public void ApplyRows()
        {
            string[] l = Keys(BottomLeft), r = Keys(BottomRight);
            Array.Reverse(l);   // 왼손: 안쪽(오른쪽)부터
            int lt = Math.Min(2, l.Length), rt = Math.Min(2, r.Length);
            LeftThumb = Join(l, 0, lt);
            LeftPalm = Join(l, lt, l.Length - lt);
            RightThumb = Join(r, 0, rt);
            RightPalm = Join(r, rt, r.Length - rt);
        }

        // 엄지·손날 → 아랫줄 (예전 설정 불러올 때, 프리셋)
        public void RowsFromFields()
        {
            string[] l = Keys(LeftThumb + " " + LeftPalm);
            Array.Reverse(l);
            BottomLeft = string.Join(" ", l);
            BottomRight = string.Join(" ", Keys(RightThumb + " " + RightPalm));
        }

        // ---- 키 지정 버튼: 줄(0 윗줄, 1 아랫줄) × 손(0 왼, 1 오) × 칸(키보드 왼쪽부터 0~3) ----
        // 빈 칸은 "-". 왼손은 손 안쪽(오른쪽)부터, 오른손은 손 안쪽(왼쪽)부터 채워진 것으로 본다.
        public string[] RowKeys(int row, int hand)
        {
            string src = row == 0 ? (hand == 0 ? LeftKeys : RightKeys) : (hand == 0 ? BottomLeft : BottomRight);
            string[] k = Keys(src);
            var r = new string[] { "-", "-", "-", "-" };
            int n = Math.Min(4, k.Length);
            for (int i = 0; i < n; i++)
                if (hand == 0) r[4 - n + i] = k[k.Length - n + i];
                else r[i] = k[i];
            return r;
        }

        void SetRow(int row, int hand, string[] keys)
        {
            string v = string.Join(" ", keys);
            if (row == 0) { if (hand == 0) LeftKeys = v; else RightKeys = v; }
            else { if (hand == 0) BottomLeft = v; else BottomRight = v; ApplyRows(); }
        }

        // 한 칸에 키를 넣는다 (name이 "-"면 비움). 같은 키가 다른 칸에 있으면 그 칸은 비운다.
        public void SetKey(int row, int hand, int col, string name)
        {
            int vk;
            bool real = name != "-" && KeyNames.TryParse(name, out vk);
            for (int r = 0; r < 2; r++)
                for (int h = 0; h < 2; h++)
                {
                    string[] keys = RowKeys(r, h);
                    bool changed = false;
                    for (int c = 0; c < 4; c++)
                    {
                        if (r == row && h == hand && c == col) { keys[c] = name; changed = true; }
                        else if (real && SameKey(keys[c], name)) { keys[c] = "-"; changed = true; }
                    }
                    if (changed) SetRow(r, h, keys);
                }
        }

        static bool SameKey(string a, string b)
        {
            int x, y;
            return a != "-" && KeyNames.TryParse(a, out x) && KeyNames.TryParse(b, out y) && x == y;
        }

        // 배치에 이 키가 있나 (Shift·Ctrl을 키로 쓰면 그 단축키도 막는다)
        public bool UsesVk(params int[] vks)
        {
            foreach (string s in new[] { LeftKeys, RightKeys, LeftThumb, RightThumb, LeftPalm, RightPalm })
                foreach (string k in Keys(s))
                {
                    int vk;
                    if (KeyNames.TryParse(k, out vk) && Array.IndexOf(vks, vk) >= 0) return true;
                }
            return false;
        }

        // 줄 배치 입력 오류 (없으면 null)
        public string RowError()
        {
            if (Keys(LeftKeys).Length > 4 || Keys(RightKeys).Length > 4) return "윗줄은 손마다 4개까지";
            if (Keys(BottomLeft).Length > 4 || Keys(BottomRight).Length > 4) return "아랫줄은 손마다 4개까지";
            return null;
        }

        public FingerOptions ToOptions()
        {
            float c4 = Math.Max(60f, Cycle4Bpm), c8 = Math.Max(c4, Cycle8Bpm), c16 = Math.Max(c8, Cycle16Bpm);
            return new FingerOptions
            {
                Mode = InputMode == 1 ? Core.InputMode.Cycle : Core.InputMode.Tabeop,
                Cycle4Bpm = c4,
                Cycle8Bpm = c8,
                Cycle16Bpm = c16,
                Style = (RollStyle)Style,
                MainHand = MainHand,
                FourKeyBase = false, // 2.8부터 자동: 2키기반, 어려운 곳만 4키기반 (예전 설정값은 쓰지 않는다)
                FingerRatio = Math.Max(1f, Math.Min(6f, FingerRatio)),
                ChordGapSec = Math.Max(0f, ChordMs) / 1000.0,
                ChordSpanSec = Math.Max(ChordMs * 3f, 35f) / 1000.0,
                TapSec = Math.Max(5f, TapMs) / 1000.0,
                OffsetSec = OffsetMs / 1000.0,
                LeftBpm = Math.Max(60f, LeftBpm),
                RightBpm = Math.Max(60f, RightBpm),
                HumanFingers = HumanFingers,
                BeatPatterns = BeatPatterns,
                PairExact = PairExact,
                SyncRelease = SyncRelease,
                SimulErrorSec = Math.Max(1f, SimulErrMs) / 1000.0,
                SimulGapSec = Math.Max(0f, SimulGapMs) / 1000.0,
            };
        }

        // 계획을 다시 만들어야 하는지 판단하는 값
        public string Signature()
        {
            return string.Join("|", new[]
            {
                LeftKeys, RightKeys, LeftThumb, RightThumb, LeftPalm, RightPalm, MaxKeys.ToString(),
                MainHand.ToString(), Style.ToString(), FourKeyBase.ToString(),
                F(FingerRatio), F(LeftBpm), F(RightBpm), F(SimulErrMs), F(ChordMs), F(TapMs), F(OffsetMs),
                HumanFingers.ToString(), BeatPatterns.ToString(), PairExact.ToString(), SyncRelease.ToString(),
                InputMode.ToString(), F(Cycle4Bpm), F(Cycle8Bpm), F(Cycle16Bpm), F(SimulGapMs),
            });
        }

        static string F(float v) { return v.ToString("R", CultureInfo.InvariantCulture); }

        public static Settings Load(string path)
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(path)) return s;
                var d = new Dictionary<string, string>();
                foreach (string line in File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1);
                }
                string v;
                int version = 1;
                if (d.TryGetValue("Version", out v)) int.TryParse(v, out version);

                if (d.TryGetValue("ToggleKey", out v)) s.ToggleKey = v.Trim();
                // 1.0의 키 배치(8키)는 16키 기본값으로 바꾼다. 2.0부터는 저장된 배치를 그대로 쓴다.
                if (version >= 2)
                {
                    if (d.TryGetValue("LeftKeys", out v)) s.LeftKeys = v;
                    if (d.TryGetValue("RightKeys", out v)) s.RightKeys = v;
                    if (d.TryGetValue("LeftThumb", out v)) s.LeftThumb = v;
                    if (d.TryGetValue("RightThumb", out v)) s.RightThumb = v;
                    if (d.TryGetValue("LeftPalm", out v)) s.LeftPalm = v;
                    if (d.TryGetValue("RightPalm", out v)) s.RightPalm = v;
                    s.RowsFromFields();
                    if (d.TryGetValue("BottomLeft", out v)) s.BottomLeft = v;
                    if (d.TryGetValue("BottomRight", out v)) s.BottomRight = v;
                    if (d.TryGetValue("MaxKeys", out v)) int.TryParse(v, out s.MaxKeys);
                    // 2.0은 손속이 하나였다 → 양손에 똑같이
                    if (d.TryGetValue("HandBpm", out v)) { P(v, ref s.LeftBpm); P(v, ref s.RightBpm); }
                    if (d.TryGetValue("LeftBpm", out v)) P(v, ref s.LeftBpm);
                    if (d.TryGetValue("RightBpm", out v)) P(v, ref s.RightBpm);
                    if (d.TryGetValue("HumanFingers", out v)) bool.TryParse(v, out s.HumanFingers);
                    if (d.TryGetValue("BeatPatterns", out v)) bool.TryParse(v, out s.BeatPatterns);
                    if (d.TryGetValue("PairExact", out v)) bool.TryParse(v, out s.PairExact);
                    if (d.TryGetValue("SimulErrMs", out v)) P(v, ref s.SimulErrMs);
                }
                if (d.TryGetValue("MainHand", out v)) int.TryParse(v, out s.MainHand);
                if (d.TryGetValue("Style", out v)) int.TryParse(v, out s.Style);
                if (version < 4) s.Style = 1; // 2.7부터 밖안 타법을 주로 쓴다 (사용자 규칙). 그 뒤로는 고른 값 그대로
                if (d.TryGetValue("FourKeyBase", out v)) bool.TryParse(v, out s.FourKeyBase);
                if (d.TryGetValue("FingerRatio", out v)) P(v, ref s.FingerRatio);
                else if (d.TryGetValue("FingerMs", out v))
                {
                    // 2.9 이하: 고정 ms → 느린 손 간격의 배수로 옮긴다 (지금 손속에서 같은 값이 되게)
                    float ms = 130f;
                    P(v, ref ms);
                    float slow = Math.Max(60f, Math.Min(s.LeftBpm, s.RightBpm));
                    s.FingerRatio = ms * slow / 60000f;
                }
                s.FingerRatio = Math.Max(1f, Math.Min(6f, s.FingerRatio));
                if (d.TryGetValue("ChordMs", out v)) P(v, ref s.ChordMs);
                if (d.TryGetValue("TapMs", out v)) P(v, ref s.TapMs);
                if (d.TryGetValue("OffsetMs", out v)) P(v, ref s.OffsetMs);
                if (d.TryGetValue("ShowOverlay", out v)) bool.TryParse(v, out s.ShowOverlay);
                if (d.TryGetValue("SyncRelease", out v)) bool.TryParse(v, out s.SyncRelease); // 2.2부터. 없으면 켬
                if (d.TryGetValue("BlockShortcuts", out v)) bool.TryParse(v, out s.BlockShortcuts); // 2.5부터. 없으면 켬
                // 2.6부터. 없으면 타법 방식
                if (d.TryGetValue("InputMode", out v)) int.TryParse(v, out s.InputMode);
                if (d.TryGetValue("Cycle4Bpm", out v)) P(v, ref s.Cycle4Bpm);
                if (d.TryGetValue("Cycle8Bpm", out v)) P(v, ref s.Cycle8Bpm);
                if (d.TryGetValue("Cycle16Bpm", out v)) P(v, ref s.Cycle16Bpm);
                if (d.TryGetValue("SimulGapMs", out v)) P(v, ref s.SimulGapMs); // 2.8.1부터. 없으면 5ms
                s.InputMode = s.InputMode == 1 ? 1 : 0;
                s.MainHand = Math.Max(0, Math.Min(1, s.MainHand));
                s.Style = Math.Max(0, Math.Min(3, s.Style));
                if (s.MaxKeys != 4 && s.MaxKeys != 8 && s.MaxKeys != 12) s.MaxKeys = 16;
            }
            catch { }
            return s;
        }

        static void P(string v, ref float target)
        {
            float f;
            if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) target = f;
        }

        public void Save(string path)
        {
            try
            {
                File.WriteAllLines(path, new[]
                {
                    "Version=" + CurrentVersion,
                    "ToggleKey=" + ToggleKey,
                    "LeftKeys=" + LeftKeys,
                    "RightKeys=" + RightKeys,
                    "LeftThumb=" + LeftThumb,
                    "RightThumb=" + RightThumb,
                    "LeftPalm=" + LeftPalm,
                    "RightPalm=" + RightPalm,
                    "BottomLeft=" + BottomLeft,
                    "BottomRight=" + BottomRight,
                    "MaxKeys=" + MaxKeys,
                    "MainHand=" + MainHand,
                    "Style=" + Style,
                    "FourKeyBase=" + FourKeyBase,
                    "FingerRatio=" + F(FingerRatio),
                    "LeftBpm=" + F(LeftBpm),
                    "RightBpm=" + F(RightBpm),
                    "HumanFingers=" + HumanFingers,
                    "BeatPatterns=" + BeatPatterns,
                    "PairExact=" + PairExact,
                    "SyncRelease=" + SyncRelease,
                    "SimulErrMs=" + F(SimulErrMs),
                    "ChordMs=" + F(ChordMs),
                    "TapMs=" + F(TapMs),
                    "OffsetMs=" + F(OffsetMs),
                    "ShowOverlay=" + ShowOverlay,
                    "BlockShortcuts=" + BlockShortcuts,
                    "InputMode=" + InputMode,
                    "Cycle4Bpm=" + F(Cycle4Bpm),
                    "Cycle8Bpm=" + F(Cycle8Bpm),
                    "Cycle16Bpm=" + F(Cycle16Bpm),
                    "SimulGapMs=" + F(SimulGapMs),
                });
            }
            catch { }
        }
    }
}
