using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TabeopMacro.Core
{
    // KeyboardChatterBlocker 모드의 Setting.json에서 키 제한(허용 키)과 채터 임계값을 읽는다.
    // 그 모드는 허용 목록에 없는 키와, 같은 키를 임계값(ms) 안에 다시 누른 입력을 게임에 넘기지 않는다.
    // 매크로가 그런 키를 누르면 입력이 하나 빠져서 그 자리에서 죽는다.
    public sealed class LimiterFile
    {
        public bool Enabled;                                         // 키 제한 켜짐 + 선택된 프로필에 허용 키가 있음
        public readonly HashSet<int> AllowedVk = new HashSet<int>(); // 비동기 입력 허용 키 (윈도우 VK)
        public int ChatterMs;                                        // 같은 키 최소 간격 (0 = 모름)
        public string Profile = "";

        public static LimiterFile Parse(string json)
        {
            var f = new LimiterFile();
            if (string.IsNullOrEmpty(json)) return f;

            Match m = Regex.Match(json, "\"inputInterval\"\\s*:\\s*(\\d+)");
            if (m.Success) int.TryParse(m.Groups[1].Value, out f.ChatterMs);

            bool on = Regex.IsMatch(json, "\"enableKeyLimiter\"\\s*:\\s*true");
            int at = json.IndexOf("\"keyLimiterProfiles\"", StringComparison.Ordinal);
            if (!on || at < 0) return f;

            // 프로필은 중괄호가 겹치지 않는 객체다. 선택된 프로필 하나만 본다.
            foreach (Match p in Regex.Matches(json.Substring(at), "\\{[^{}]*\\}"))
            {
                string body = p.Value;
                if (!Regex.IsMatch(body, "\"isSelected\"\\s*:\\s*true")) continue;
                Match name = Regex.Match(body, "\"name\"\\s*:\\s*\"([^\"]*)\"");
                if (name.Success) f.Profile = name.Groups[1].Value;
                Match keys = Regex.Match(body, "\"allowedAsyncKeys\"\\s*:\\s*\\[([^\\]]*)\\]");
                if (keys.Success)
                    foreach (string part in keys.Groups[1].Value.Split(','))
                    {
                        int vk;
                        if (int.TryParse(part.Trim(), out vk)) f.AllowedVk.Add(vk);
                    }
                break;
            }
            f.Enabled = f.AllowedVk.Count > 0;
            return f;
        }

        // Quartz 모드의 채터 방지 (3.0.26): UserData/ChatterBlocker.json {"Enabled", "ThresholdMs"}, 기능 스위치는 Features.json "chatterblocker".
        //  같은 키를 임계값(ms) 안에 다시 누르면 게임이 못 받는다. 꺼져 있으면 0
        public static int QuartzChatterMs(string chatterJson, string featuresJson)
        {
            if (string.IsNullOrEmpty(chatterJson)) return 0;
            if (Regex.IsMatch(chatterJson, "\"Enabled\"\\s*:\\s*false", RegexOptions.IgnoreCase)) return 0;
            if (!string.IsNullOrEmpty(featuresJson) && Regex.IsMatch(featuresJson, "\"chatterblocker\"\\s*:\\s*false", RegexOptions.IgnoreCase)) return 0;
            Match m = Regex.Match(chatterJson, "\"ThresholdMs\"\\s*:\\s*([0-9.]+)", RegexOptions.IgnoreCase);
            double v;
            if (!m.Success || !double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) return 0;
            return v > 0 && v < 1000 ? (int)Math.Ceiling(v) : 0;
        }

        // 배치에서 허용 목록에 없는 키의 이름들 (없으면 빈 목록)
        public List<string> Missing(Layout layout)
        {
            var missing = new List<string>();
            if (!Enabled || layout == null) return missing;
            for (int s = 0; s < layout.Count; s++)
                if (!AllowedVk.Contains(layout.Vk[s])) missing.Add(layout.Label[s]);
            return missing;
        }
    }
}
