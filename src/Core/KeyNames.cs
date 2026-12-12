using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    // 키 이름 → 윈도우 가상 키 코드(VK)
    public static class KeyNames
    {
        static readonly Dictionary<string, int> map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<int, string> names = new Dictionary<int, string>();   // VK → 대표 이름 (키 지정 버튼용)
        // 확장 키는 SendInput에 KEYEVENTF_EXTENDEDKEY가 필요하다
        static readonly HashSet<int> extended = new HashSet<int>
        {
            0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x6F, 0xA3, 0xA5, 0x90
        };

        static KeyNames()
        {
            for (char c = 'A'; c <= 'Z'; c++) Add(c, c.ToString());
            for (char c = '0'; c <= '9'; c++) Add(c, c.ToString());
            for (int i = 1; i <= 12; i++) Add(0x6F + i, "F" + i);
            for (int i = 0; i <= 9; i++) Add(0x60 + i, "Num" + i, "Numpad" + i);
            Add(0x15, "Hangul", "한영");
            Add(0x19, "Hanja", "한자");
            Add(0x5B, "LWin");
            Add(0x5C, "RWin");
            Add(0x5D, "Menu", "Apps");
            Add(0x20, "Space", "스페이스");
            Add(0x09, "Tab");
            Add(0x08, "Backspace", "BS", "Back");
            Add(0x0D, "Enter", "Return");
            Add(0x14, "CapsLock", "Caps");
            Add(0xA0, "LShift", "Shift");
            Add(0xA1, "RShift");
            Add(0xA2, "LCtrl", "Ctrl");
            Add(0xA3, "RCtrl");
            Add(0xA4, "LAlt", "Alt");
            Add(0xA5, "RAlt", "한/영");
            Add(0xBA, ";", "Semicolon");
            Add(0xBB, "=", "Equals", "Plus");
            Add(0xBC, ",", "Comma");
            Add(0xBD, "-", "Minus");
            Add(0xBE, ".", "Period");
            Add(0xBF, "/", "Slash");
            Add(0xC0, "`", "BackQuote", "Tilde");
            Add(0xDB, "[", "LBracket");
            Add(0xDC, "\\", "₩", "Backslash", "Won");
            Add(0xDD, "]", "RBracket");
            Add(0xDE, "'", "Quote");
            Add(0x2D, "Insert", "Ins");
            Add(0x2E, "Delete", "Del");
            Add(0x24, "Home");
            Add(0x23, "End");
            Add(0x21, "PageUp", "PgUp");
            Add(0x22, "PageDown", "PgDn");
            Add(0x25, "Left");
            Add(0x26, "Up");
            Add(0x27, "Right");
            Add(0x28, "Down");
            Add(0x6A, "Num*", "NumpadMultiply");
            Add(0x6B, "Num+", "NumpadPlus");
            Add(0x6D, "Num-", "NumpadMinus");
            Add(0x6E, "Num.", "NumpadPeriod");
            Add(0x6F, "Num/", "NumpadDivide");
            Add(0x91, "ScrollLock", "ScrLk");
        }

        static void Add(int vk, params string[] names)
        {
            foreach (string n in names) map[n] = vk;
            if (!KeyNames.names.ContainsKey(vk)) KeyNames.names[vk] = names[0];
        }

        // 키 지정 버튼: 누른 키의 이름. 모르는 키면 null
        public static string NameOf(int vk)
        {
            string n;
            return names.TryGetValue(vk, out n) ? n : null;
        }

        public static bool TryParse(string name, out int vk)
        {
            return map.TryGetValue(name.Trim(), out vk);
        }

        public static bool IsExtended(int vk) { return extended.Contains(vk); }

        public static string Pretty(string name)
        {
            int vk;
            if (!TryParse(name, out vk)) return name;
            switch (vk)
            {
                case 0x20: return "Spc";
                case 0x08: return "BS";
                case 0x14: return "Caps";
                case 0x0D: return "Ent";
                case 0x2E: return "Del";
                case 0x2D: return "Ins";
                case 0x09: return "Tab";
                case 0xDC: return "\\";
                case 0x15: return "한영";
                case 0x19: return "한자";
                case 0xA0: return "LSft";
                case 0xA1: return "RSft";
                case 0xA2: return "LCtl";
                case 0xA3: return "RCtl";
            }
            return name.Length <= 4 ? name.ToUpperInvariant() : name.Substring(0, 4);
        }
    }

    // 손 안의 역할. 숫자가 작을수록 먼저 쓴다(검지 → 중지 → 약지 → 소지 → 엄지 → 손날).
    public enum Role { Index = 0, Middle = 1, Ring = 2, Pinky = 3, Thumb1 = 4, Thumb2 = 5, Palm1 = 6, Palm2 = 7 }

    // 손가락 배치. 슬롯 = 키 하나.
    // 16키 = 손마다 손가락 4 + 엄지 2 + 손날 2 (BWIKI ADOFAI 指南 V2: 엄지 9~12번, 손날 13~16번).
    public sealed class Layout
    {
        public readonly List<int> Vk = new List<int>();
        public readonly List<int> Hand = new List<int>();    // 0 왼손, 1 오른손
        public readonly List<Role> Roles = new List<Role>();
        public readonly List<string> Label = new List<string>();
        public readonly int[,] SlotOf = new int[2, 8];
        // 손별 손가락 슬롯 (검지 → 소지 순). 타법 순환(1·2·4·6·8키)은 이것만 쓴다.
        public readonly List<int>[] Inner = { new List<int>(), new List<int>() };
        public readonly List<int>[] Thumbs = { new List<int>(), new List<int>() };
        public readonly List<int>[] Palms = { new List<int>(), new List<int>() };
        // 손별 전체 슬롯, 쓰는 순서(검지·중지·약지·소지·엄지1·엄지2·손날1·손날2)
        public readonly List<int>[] ByPriority = { new List<int>(), new List<int>() };
        public readonly int[] Thumb = { -1, -1 };

        public int Count { get { return Vk.Count; } }

        // 한 손 n키 (3.0.15, 사용자 "한손7키를 치려면 손날 2키에 엄지 1키로 쳐야해 손날은 무조건 2키 손날 1키는 치지못하게"):
        //  쓰는 순서 앞에서 n개(검 중 약 소 엄지 엄지2 손날1 손날2)인데, 7키는 엄지2 대신 손날 둘 (손날은 둘 다 쓰거나 안 쓴다)
        public List<int> HandSet(int h, int n)
        {
            var r = new List<int>();
            if (n == 7 && Inner[h].Count == 4 && Thumbs[h].Count >= 1 && Palms[h].Count == 2)
            {
                r.AddRange(Inner[h]);
                r.Add(Thumbs[h][0]);
                r.AddRange(Palms[h]);
                return r;
            }
            List<int> pr = ByPriority[h];
            for (int i = 0; i < Math.Min(n, pr.Count); i++) r.Add(pr[i]);
            return r;
        }

        // 안쪽(다른 손 쪽)부터의 위치: 검지, 엄지, 중지, 약지, 소지, 손날 (밖안 롤은 이 역순)
        public static int SpatialRank(Role r)
        {
            switch (r)
            {
                case Role.Index: return 0;
                case Role.Thumb1: return 1;
                case Role.Thumb2: return 2;
                case Role.Middle: return 3;
                case Role.Ring: return 4;
                case Role.Pinky: return 5;
                case Role.Palm1: return 6;
                default: return 7;
            }
        }

        // left/right: 손가락 키를 키보드 왼쪽부터 (왼손 소지→검지, 오른손 검지→소지)
        // 엄지·손날: 손마다 2개까지, 먼저 적은 키를 먼저 쓴다
        // maxKeys: 4(검지·중지), 8(손가락), 12(+엄지), 16 또는 0(전부)
        public static Layout Parse(string left, string right, string leftThumb, string rightThumb,
            string leftPalm, string rightPalm, int maxKeys, out string error)
        {
            error = null;
            var l = new Layout();
            for (int h = 0; h < 2; h++) for (int r = 0; r < 8; r++) l.SlotOf[h, r] = -1;
            var used = new HashSet<int>();
            string[] lk = Split(left), rk = Split(right), lt = Split(leftThumb), rt = Split(rightThumb), lp = Split(leftPalm), rp = Split(rightPalm);
            if (lk.Length > 4 || rk.Length > 4) { error = "손가락 키는 손마다 4개까지(검지~소지)"; return null; }
            if (lt.Length > 2 || rt.Length > 2) { error = "엄지 키는 손마다 2개까지"; return null; }
            if (lp.Length > 2 || rp.Length > 2) { error = "손날 키는 손마다 2개까지"; return null; }

            int limitFinger = maxKeys == 4 ? 2 : 4;
            bool thumbs = maxKeys == 0 || maxKeys >= 12;
            bool palms = maxKeys == 0 || maxKeys >= 16;

            // 화면 표시 순서: 왼손 손날, 왼손 소지→검지, 왼손 엄지 | 오른손 엄지, 오른손 검지→소지, 오른손 손날
            if (palms) for (int i = lp.Length - 1; i >= 0; i--) if (!l.AddKey(lp[i], 0, (Role)(6 + i), used, ref error)) return null;
            for (int i = 0; i < lk.Length; i++)
            {
                int finger = lk.Length - 1 - i;
                if (finger < limitFinger && !l.AddKey(lk[i], 0, (Role)finger, used, ref error)) return null;
            }
            if (thumbs) for (int i = lt.Length - 1; i >= 0; i--) if (!l.AddKey(lt[i], 0, (Role)(4 + i), used, ref error)) return null;
            if (thumbs) for (int i = 0; i < rt.Length; i++) if (!l.AddKey(rt[i], 1, (Role)(4 + i), used, ref error)) return null;
            for (int i = 0; i < rk.Length; i++)
                if (i < limitFinger && !l.AddKey(rk[i], 1, (Role)i, used, ref error)) return null;
            if (palms) for (int i = 0; i < rp.Length; i++) if (!l.AddKey(rp[i], 1, (Role)(6 + i), used, ref error)) return null;

            l.Finish();
            if (l.Inner[0].Count + l.Inner[1].Count == 0) { error = "손가락 키가 하나도 없음"; return null; }
            return l;
        }

        void Finish()
        {
            for (int h = 0; h < 2; h++)
            {
                for (int r = 0; r < 8; r++)
                {
                    int s = SlotOf[h, r];
                    if (s < 0) continue;
                    ByPriority[h].Add(s);
                    if (r < 4) Inner[h].Add(s);
                    else if (r < 6) Thumbs[h].Add(s);
                    else Palms[h].Add(s);
                }
                Thumb[h] = Thumbs[h].Count > 0 ? Thumbs[h][0] : -1;
            }
        }

        // 키 제한 (3.0.18, 사용자 "키제한이 있으면 그 키를 초과하면 입력이 무시돼 정해진 키 안에서 타법을 짜야해"):
        //  키 수 n에 쓰는 역할 — 2 양손 검지 · 3 + 오른손(주손) 중지 · 4 양손 검중 · 5 왼 검중 + 오 검중약 · 6 양손 검중약 ·
        //  8 양손 검중약소 · 10 + 엄지1 · 12 + 엄지2 · 16 전부. 사용자가 정하지 않은 수(7·9·11·13~15)는 그보다 작은 정한 수로 (덜 써야 안전).
        public static bool LimitAllows(int n, int hand, Role r)
        {
            int ri = (int)r;
            if (n >= 16) return true;
            if (n <= 1) return hand == 1 && r == Role.Index;
            if (n == 2) return r == Role.Index;
            if (n == 3) return r == Role.Index || (hand == 1 && r == Role.Middle);
            if (n == 4) return ri <= (int)Role.Middle;
            if (n == 5) return ri <= (int)Role.Middle || (hand == 1 && r == Role.Ring);
            if (n <= 7) return ri <= (int)Role.Ring;
            if (n <= 9) return ri <= (int)Role.Pinky;
            if (n <= 11) return ri <= (int)Role.Thumb1;
            return ri <= (int)Role.Thumb2;
        }

        // 키 n개만 쓰는 배치 (같은 키·같은 역할에서 위 표에 든 것만). n이 이 배치 키 수 이상이면 그대로
        public Layout Limited(int n)
        {
            if (n >= Count) return this;
            var l = new Layout();
            for (int h = 0; h < 2; h++) for (int r = 0; r < 8; r++) l.SlotOf[h, r] = -1;
            for (int s = 0; s < Count; s++)
            {
                if (!LimitAllows(n, Hand[s], Roles[s])) continue;
                int slot = l.Vk.Count;
                l.Vk.Add(Vk[s]); l.Hand.Add(Hand[s]); l.Roles.Add(Roles[s]); l.Label.Add(Label[s]);
                l.SlotOf[Hand[s], (int)Roles[s]] = slot;
            }
            l.Finish();
            return l.Inner[0].Count + l.Inner[1].Count > 0 ? l : this;
        }

        static string[] Split(string s)
        {
            // 쉼표는 키 이름(,)이라 띄어쓰기로만 나눈다
            return (s ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        bool AddKey(string name, int hand, Role role, HashSet<int> used, ref string error)
        {
            int vk;
            if (name == "-") return true; // 빈 칸 (키 지정 버튼에서 비운 자리)
            if (!KeyNames.TryParse(name, out vk)) { error = "모르는 키 이름: " + name; return false; }
            if (!used.Add(vk)) { error = "같은 키가 두 번 들어감: " + name; return false; }
            int slot = Vk.Count;
            Vk.Add(vk); Hand.Add(hand); Roles.Add(role); Label.Add(KeyNames.Pretty(name));
            SlotOf[hand, (int)role] = slot;
            return true;
        }
    }
}
