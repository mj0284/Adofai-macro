using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TabeopMacro.Core
{
    // 채보의 키 제한 (3.0.18, 사용자 "키제한이 있는 맵은 ATOHS가 대표적 … 그 키를 초과하면 입력이 무시돼 정해진 키 안에서 타법을 짜야해").
    //  KeyLimiter 이벤트 (PACL2·KeyLimiter 모드): {"floor": F, "eventType": "KeyLimiter", "enabled": true, "limit": N, "exceedBehaviour": "Ignore", …}
    //  PACL2 동작 (PACL2.dll KeyLimitStateManager): 이벤트가 있는 타일에서 허용 키 목록을 비우고 한도 N을 새로 정한다.
    //  그 뒤 처음 누른 서로 다른 키 N개가 허용 키, 다른 키는 무시(Ignore, 다른 설정이면 죽음). 그래서 구간마다 N키 안에서 새로 고르면 된다.
    public static class KeyLimits
    {
        public struct LimitEvent { public int Floor; public int Limit; }   // Limit 0 = 제한 끔

        // 레벨 파일(.adofai) 글에서 KeyLimiter 이벤트를 찾는다 (느슨한 JSON이라 정규식으로)
        public static List<LimitEvent> FromLevelText(string text)
        {
            var list = new List<LimitEvent>();
            if (string.IsNullOrEmpty(text) || text.IndexOf("KeyLimiter", StringComparison.Ordinal) < 0) return list;
            var order = new List<int>();
            foreach (Match m in Regex.Matches(text, "\"eventType\"\\s*:\\s*\"KeyLimiter\""))
            {
                int a = text.LastIndexOf('{', m.Index), b = text.IndexOf('}', m.Index);
                if (a < 0 || b < 0) continue;
                string obj = text.Substring(a, b - a + 1);
                int floor = Int(obj, "floor", -1);
                if (floor < 0) continue;
                bool on = Bool(obj, "enabled", true);
                int lim = Int(obj, "limit", 0);
                list.Add(new LimitEvent { Floor = floor, Limit = on && lim > 0 ? lim : 0 });
                order.Add(order.Count);
            }
            // 같은 층이면 파일 순서대로 (뒤에 오는 것이 이긴다)
            var idx = new List<int>(order);
            idx.Sort((x, y) => { int c = list[x].Floor.CompareTo(list[y].Floor); return c != 0 ? c : x.CompareTo(y); });
            var sorted = new List<LimitEvent>();
            foreach (int i in idx) sorted.Add(list[i]);
            return sorted;
        }

        // 타일마다 그 타일 입력에 걸린 키 제한 (이벤트 층부터 다음 이벤트 전까지)
        public static int Apply(TileData[] tiles, List<LimitEvent> evs)
        {
            if (tiles == null || evs == null || evs.Count == 0) return 0;
            int cur = 0, k = 0, n = 0;
            for (int i = 0; i < tiles.Length; i++)
            {
                while (k < evs.Count && evs[k].Floor <= i) { cur = evs[k].Limit; k++; }
                tiles[i].KeyLimit = cur;
                if (cur > 0) n++;
            }
            return n;
        }

        static int Int(string obj, string key, int def)
        {
            Match m = Regex.Match(obj, "\"" + key + "\"\\s*:\\s*\"?(-?\\d+)");
            int v;
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        static bool Bool(string obj, string key, bool def)
        {
            Match m = Regex.Match(obj, "\"" + key + "\"\\s*:\\s*\"?(\\w+)");
            if (!m.Success) return def;
            string v = m.Groups[1].Value.ToLowerInvariant();
            return v == "true" || v == "enabled" || v == "1";
        }
    }
}
