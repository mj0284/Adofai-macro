using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TabeopMacro.Core;

namespace TabeopMacro
{
    // Settings.txt (키=값) 로 저장한다.
    // 3.0부터 설정은 켜기 단축키·키 배치·기반(2키/4키)·화면 표시·단축키 막기만 남기고, 타법 세부 값은 코드 안에 고정했다
    // (사용자: 밖안을 완벽하게 만든 뒤에 다른 타법을 만든다. 매크로는 세부 설정 없이).
    internal sealed class Settings
    {
        // 5 (3.0): 밖안 고정, 세부 설정 없앰
        public const int CurrentVersion = 5;

        public bool Armed = false;               // 매크로 켜짐 (단축키로 전환)
        public string ToggleKey = "F8";

        // 키 배치 (기본: 16키 곡선형. 디시 얼불춤 갤 키배치 정리 2번 + 손날·엄지, 수식키는 안전한 키로 바꿈)
        public string LeftKeys = "", RightKeys = "", LeftThumb = "", RightThumb = "", LeftPalm = "", RightPalm = "";
        // 줄 배치 입력: 윗줄 = LeftKeys + RightKeys (손가락 4+4), 아랫줄 = BottomLeft + BottomRight (4+4).
        // 아랫줄 왼손은 왼쪽부터 손날 2 + 엄지 2, 오른손은 엄지 2 + 손날 2. ApplyRows()가 엄지·손날 칸으로 나눈다.
        public string BottomLeft = "", BottomRight = "";

        // 기반 (사용자 규칙 3.0): 0 = 2키기반 (타일 BPM 1200을 넘으면 4키기반), 1 = 4키기반 (800 이상이면 4키기반)
        public int Base = 0;
        public bool ShowOverlay = true;
        public bool BlockShortcuts = true;       // 레벨 안에서 매크로가 켜져 있으면 Alt·Win 단축키 막기
        public bool DiagLog = false;             // 진단 로그 (3.0.22): 손으로 칠 때도 키·프레임·모드를 기록, 죽으면 diag 폴더에 파일

        // ---- 고정 값 (설정 창에 없음) ----
        public const float HandBpm = 1200f;      // 양손 최대 손속 (사용자 규칙 3.0)
        public const float FingerRatio = 2.43f;  // 한 손가락 최소 간격 = 손 간격(60000/손속 ms) × 이 배수 (손속에 비례)
        public const float TwoKeyLimitBpm = 1200f, FourKeyFromBpm = 800f;
        // 떨기 (3.0.16, 사용자 "떨기는 1210부터 1300까지 기본 최대 손속은 1200", "1300까진 떨기로 넘기는걸로 하자"):
        //  손속 1200으로 못 지키는 타격은 1300까지 떨어서, 2키기반 설정은 1300까지 2키 (1210~1300은 떨기)
        public const float TrembleBpm = 1300f;
        public const float FourKeyFillFromBpm = 450f;  // 4키기반 설정: 4키 구간 사이에 낀 구간은 이 BPM까지 4키 (3.0.4)

        public Settings() { Preset16(); }

        public void Preset16()
        {
            LeftKeys = "Tab 1 2 E";
            RightKeys = "P = Backspace \\";
            LeftThumb = "Space C";
            RightThumb = ", .";
            LeftPalm = "A Z";
            RightPalm = "Enter Delete";
            RowsFromFields();
        }

        public void Preset8()
        {
            LeftKeys = "A S D F";
            RightKeys = "J K L ;";
            LeftThumb = RightThumb = LeftPalm = RightPalm = "";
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

        // 배치에 있는 키는 모두 쓴다 (3.0부터 최대 사용 키 설정 없음)
        public int MaxKeys { get { return 16; } }

        public FingerOptions ToOptions()
        {
            return new FingerOptions
            {
                Style = RollStyle.OutIn,
                MainHand = 1,
                FourKeyBpm = Base == 1 ? FourKeyFromBpm : TrembleBpm,   // 2키기반: 1200을 넘어도 1300까지는 떨기로 2키 (3.0.16)
                FourKeyKeepBpm = Base == 1 ? FourKeyFromBpm * 0.75f : 0,   // 4키기반은 질주가 이어지면 600까지 4키 유지 (3.0.2)
                FourKeyFillBpm = Base == 1 ? FourKeyFillFromBpm : 0,       // 4키기반은 4키 사이에 낀 구간을 450까지 4키로 (3.0.4)
                FourKeyBase = false,
                TwoKeyRuns = Base != 1,   // 2키기반 질주 (3.0.8, PP67 영상)
                TwoKeyPlan = true,        // 2키 구간 손 동적 계획은 두 기반 모두 (3.0.20, 인페르노)
                // 앞뒤보다 훨씬 좁은 짝은 31ms까지 동타 (3.0.20, 사용자 "동타를 검지 2개로 처리하는 버그", 인페르노 정박 29.4ms 짝을 양손 검지로 치던 것)
                NarrowChordSec = 0.031,
                NarrowHalfSec = 0.021,
                // 키 누름 시간 전체 10% 줄임 (3.0.20, 사용자 "전체적인 키 입력 시간도 10%정도 줄여줘"): 90 → 81ms, 폭타 50 → 45ms, 2키 번갈기 비율 0.9
                BarrageHoldSec = 0.045,
                HoldTwoKeyAltRatio = 0.9,
                FingerRatio = FingerRatio,
                ChordGapSec = 0.012,
                ChordSpanSec = 0.035,
                TapSec = 0.081,   // 키 누름 시간 (3.0.5: 지퍼 GEARS OF FATE 키뷰어 기준 90ms × 손가락 배수, 3.0.20부터 10% 줄여 81ms)
                OffsetSec = 0,
                LeftBpm = HandBpm,
                RightBpm = HandBpm,
                TrembleBpm = TrembleBpm,
                HumanFingers = true,
                BeatPatterns = true,
                PairExact = false,
                SyncRelease = true,
                SimulErrorSec = 0.015,
                SimulGapSec = 0.005,
            };
        }

        // 계획을 다시 만들어야 하는지 판단하는 값
        public string Signature()
        {
            return string.Join("|", new[] { LeftKeys, RightKeys, LeftThumb, RightThumb, LeftPalm, RightPalm, Base.ToString() });
        }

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
                }
                if (d.TryGetValue("Base", out v)) int.TryParse(v, out s.Base);
                s.Base = s.Base == 1 ? 1 : 0;
                if (d.TryGetValue("ShowOverlay", out v)) bool.TryParse(v, out s.ShowOverlay);
                if (d.TryGetValue("BlockShortcuts", out v)) bool.TryParse(v, out s.BlockShortcuts); // 2.5부터. 없으면 켬
                if (d.TryGetValue("DiagLog", out v)) bool.TryParse(v, out s.DiagLog);               // 3.0.22부터. 없으면 끔
                // 2.x의 세부 설정(손속·롤 방식·순환 방식·손가락 간격 등)은 읽지 않는다 (3.0부터 고정 값)
            }
            catch { }
            return s;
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
                    "Base=" + Base,
                    "ShowOverlay=" + ShowOverlay,
                    "BlockShortcuts=" + BlockShortcuts,
                    "DiagLog=" + DiagLog,
                });
            }
            catch { }
        }
    }
}
