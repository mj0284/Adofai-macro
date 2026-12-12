// .adofai -> 타일 시각 (곡 시간, pitch 1 기준). parse.py와 같은 일을 하는 C# 판 (파이썬이 없는 PC용).
//   Parse level.adofai tiles.csv
// 한 줄 = 타일 하나: 시각, 미드스핀(0/1), BPM, 홀드 길이(-1 없음), 자동 타일(0/1), 레벨 기본 BPM
// 3.0.9: 느슨한 JSON으로 읽는다 (한 줄에 다 있든 값마다 줄이 나뉘든, 끝 쉼표·BOM 상관없음).
//   타일: angleData(각도) 또는 옛 pathData(글자) · 아는 이벤트: Twirl, SetSpeed(angleOffset 포함), Pause, Hold, AutoPlayTiles,
//   MultiPlanet(세 행성 = 한 타일에 60° 덜 돈다), 미드스핀(999). FreeRoam은 모름 (있으면 경고).
// 게임 안에서는 이 파일이 아니라 게임의 타일(scrFloor.entryTime)을 쓴다. 이건 시뮬레이션용.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

static class Parse
{
    static readonly CultureInfo ci = CultureInfo.InvariantCulture;

    // ---- 느슨한 JSON: 객체 = Dictionary, 배열 = List, 숫자 = double, 문자열, bool, null. 쉼표는 공백처럼 건너뛴다 ----
    sealed class Json
    {
        readonly string s;
        int i;
        public Json(string text) { s = text; }

        void Skip()
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == ',' || c == '﻿') i++;
                else if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; }
                else break;
            }
        }

        public object Value()
        {
            Skip();
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{')
            {
                i++;
                var o = new Dictionary<string, object>();
                while (true)
                {
                    Skip();
                    if (i >= s.Length) return o;
                    if (s[i] == '}') { i++; return o; }
                    string key = s[i] == '"' ? Str() : Bare();
                    Skip();
                    if (i < s.Length && s[i] == ':') i++;
                    o[key] = Value();
                }
            }
            if (c == '[')
            {
                i++;
                var a = new List<object>();
                while (true)
                {
                    Skip();
                    if (i >= s.Length) return a;
                    if (s[i] == ']') { i++; return a; }
                    a.Add(Value());
                }
            }
            if (c == '"') return Str();
            string w = Bare();
            if (w == "true") return true;
            if (w == "false") return false;
            if (w == "null") return null;
            double d;
            if (double.TryParse(w, NumberStyles.Float, ci, out d)) return d;
            return w;
        }

        string Bare()
        {
            int st = i;
            while (i < s.Length && "{}[]:,\" \t\r\n".IndexOf(s[i]) < 0) i++;
            if (i == st) i++;   // 모르는 글자 하나는 버린다
            return s.Substring(st, i - st);
        }

        string Str()
        {
            var b = new StringBuilder();
            i++;
            while (i < s.Length && s[i] != '"')
            {
                char c = s[i++];
                if (c != '\\' || i >= s.Length) { b.Append(c); continue; }
                char e = s[i++];
                if (e == 'n') b.Append('\n');
                else if (e == 't') b.Append('\t');
                else if (e == 'r') b.Append('\r');
                else if (e == 'u' && i + 4 <= s.Length) { b.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; }
                else b.Append(e);
            }
            i++;
            return b.ToString();
        }
    }

    // 옛 pathData 글자 → 각도 (999 = 미드스핀). '5'·'6'은 오각형 108°·252°, '7'·'8'은 칠각형
    static double PathAngle(char c)
    {
        switch (c)
        {
            case 'R': return 0; case 'p': return 15; case 'J': return 30; case 'E': return 45; case 'T': return 60; case 'o': return 75;
            case 'U': return 90; case 'q': return 105; case 'G': return 120; case 'Q': return 135; case 'H': return 150; case 'W': return 165;
            case 'L': return 180; case 'x': return 195; case 'N': return 210; case 'Z': return 225; case 'F': return 240; case 'V': return 255;
            case 'D': return 270; case 'Y': return 285; case 'B': return 300; case 'C': return 315; case 'M': return 330; case 'A': return 345;
            case '5': return 108; case '6': return 252; case '7': return 900.0 / 7; case '8': return 360 - 900.0 / 7;
            case '!': return 999;
        }
        return double.NaN;
    }

    static double Num(Dictionary<string, object> o, string key, double fallback)
    {
        object v;
        if (o == null || !o.TryGetValue(key, out v) || v == null) return fallback;
        if (v is double) return (double)v;
        double d;
        return double.TryParse(v.ToString(), NumberStyles.Float, ci, out d) ? d : fallback;
    }

    static string Text(Dictionary<string, object> o, string key)
    {
        object v;
        return o != null && o.TryGetValue(key, out v) && v != null ? v.ToString() : null;
    }

    sealed class SpeedChange { public double At; public bool Mult; public double Value; }

    static int Main(string[] a)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (a.Length < 2) { Console.WriteLine("Parse level.adofai tiles.csv"); return 1; }
        var root = new Json(File.ReadAllText(a[0], Encoding.UTF8)).Value() as Dictionary<string, object>;
        if (root == null) { Console.WriteLine("JSON을 읽지 못함"); return 1; }

        var ang = new List<double>();
        object ad, pd;
        int unknownChars = 0;
        if (root.TryGetValue("angleData", out ad) && ad is List<object>)
        {
            foreach (object v in (List<object>)ad) ang.Add(v is double ? (double)v : double.Parse(v.ToString(), ci));
        }
        else if (root.TryGetValue("pathData", out pd) && pd is string)
        {
            foreach (char c in (string)pd)
            {
                double x = PathAngle(c);
                if (double.IsNaN(x)) { unknownChars++; continue; }
                ang.Add(x);
            }
        }
        else { Console.WriteLine("angleData·pathData를 찾지 못함"); return 1; }

        object so;
        var settings = root.TryGetValue("settings", out so) ? so as Dictionary<string, object> : null;
        double bpm = Num(settings, "bpm", 100);
        double songBpm = bpm;                    // 레벨 기본 BPM (음악 박자 기준)

        var ev = new Dictionary<int, List<Dictionary<string, object>>>();
        object ao;
        int freeRoam = 0, threeAt = 0;
        var keyLimits = new List<KeyValuePair<int, int>>();
        if (root.TryGetValue("actions", out ao) && ao is List<object>)
            foreach (object x in (List<object>)ao)
            {
                var e = x as Dictionary<string, object>;
                if (e == null) continue;
                string type = Text(e, "eventType");
                if (type == "FreeRoam") freeRoam++;
                if (type == "KeyLimiter")
                {
                    // 키 제한 (3.0.18): 그 층부터 키 N개만 (enabled가 false면 끔)
                    string en = Text(e, "enabled");
                    bool on = en == null || en == "" || en == "True" || en == "true" || en == "Enabled";
                    int lim = (int)Num(e, "limit", 0);
                    keyLimits.Add(new KeyValuePair<int, int>((int)Num(e, "floor", -1), on && lim > 0 ? lim : 0));
                }
                if (type != "Twirl" && type != "SetSpeed" && type != "Pause" && type != "Hold" && type != "AutoPlayTiles" && type != "MultiPlanet") continue;
                int floor = (int)Num(e, "floor", -1);
                List<Dictionary<string, object>> list;
                if (!ev.TryGetValue(floor, out list)) ev[floor] = list = new List<Dictionary<string, object>>();
                list.Add(e);
            }

        int n = ang.Count;                       // 타일 수 = n+1 (0번 포함)
        bool cw = true, auto = false, three = false;
        var times = new List<double> { 0.0 };
        var bpms = new List<double>(); var holds = new List<int>(); var autos = new List<bool>();
        int offs = 0, mids = 0;
        var pending = new List<SpeedChange>();   // angleOffset이 있는 SetSpeed: 타일 시작에서 그 각도만큼 돈 뒤에 바뀐다
        var empty = new List<Dictionary<string, object>>();
        for (int k = 0; k <= n; k++)
        {
            List<Dictionary<string, object>> es;
            if (!ev.TryGetValue(k, out es)) es = empty;
            foreach (var e in es)
            {
                string type = Text(e, "eventType");
                if (type == "Twirl") cw = !cw;
                else if (type == "AutoPlayTiles")
                {
                    string en = Text(e, "enabled");
                    auto = en == "True" || en == "true" || en == "Enabled";
                }
                else if (type == "MultiPlanet") { three = Text(e, "planets") == "ThreePlanets"; if (three) threeAt++; }
                else if (type == "SetSpeed")
                {
                    bool mult = Text(e, "speedType") == "Multiplier";
                    double val = mult ? Num(e, "bpmMultiplier", 1) : Num(e, "beatsPerMinute", bpm);
                    double off = Num(e, "angleOffset", 0);
                    if (off > 1e-9) { offs++; pending.Add(new SpeedChange { At = off, Mult = mult, Value = val }); }
                    else bpm = mult ? bpm * val : val;
                }
            }
            autos.Add(auto);
            if (k == n) { bpms.Add(bpm); holds.Add(-1); break; }

            double exitA = ang[k];
            bool mid = exitA == 999;
            if (mid) mids++;
            double entry;
            if (k == 0) entry = 180.0;
            else
            {
                double p = ang[k - 1];
                entry = p == 999 ? (k >= 2 ? ang[k - 2] : 0.0) : p + 180.0;
            }
            double travel = 0;
            if (!mid)
            {
                travel = ((cw ? entry - exitA : exitA - entry) % 360.0 + 360.0) % 360.0;
                if (three) travel -= 60;          // 세 행성: 다음 행성이 60° 앞에 있다
                if (travel < 1e-9) travel += 360.0;
            }
            int hl = -1;
            foreach (var e in es)
            {
                string type = Text(e, "eventType");
                if (type == "Pause") travel += Num(e, "duration", 0) * 180.0;
                if (type == "Hold") { double d = Num(e, "duration", 0); travel += d * 360.0; hl = (int)d; }
            }
            holds.Add(hl);
            bpms.Add(bpm);

            // 이 타일을 도는 시간: angleOffset 위치에서 BPM이 바뀌면 나눠서 더한다 (타일보다 뒤면 다음 타일로 넘긴다)
            double sec = 0, done = 0;
            pending.Sort((x, y) => x.At.CompareTo(y.At));
            var carry = new List<SpeedChange>();
            foreach (SpeedChange c in pending)
            {
                if (c.At >= travel - 1e-9) { c.At -= travel; carry.Add(c); continue; }
                double seg = Math.Max(0, Math.Min(travel, c.At) - done);
                sec += seg / 180.0 * 60.0 / bpm;
                done += seg;
                bpm = c.Mult ? bpm * c.Value : c.Value;
            }
            pending = carry;
            sec += Math.Max(0, travel - done) / 180.0 * 60.0 / bpm;
            times.Add(times[times.Count - 1] + sec);
        }

        // 키 제한: 타일마다 걸린 한도 (층 순서, 같은 층은 파일 순서)
        var kl = new int[n + 1];
        {
            var sortedKl = new List<KeyValuePair<int, int>>(keyLimits);
            var order = new List<int>(); for (int q = 0; q < sortedKl.Count; q++) order.Add(q);
            order.Sort((x, y) => { int c = sortedKl[x].Key.CompareTo(sortedKl[y].Key); return c != 0 ? c : x.CompareTo(y); });
            int cur = 0, k2 = 0;
            for (int i = 0; i <= n; i++)
            {
                while (k2 < order.Count && sortedKl[order[k2]].Key <= i) { cur = sortedKl[order[k2]].Value; k2++; }
                kl[i] = cur;
            }
        }
        using (var f = new StreamWriter(a[1]))
            for (int i = 0; i <= n; i++)
                f.WriteLine(times[i].ToString("F9", ci) + "," + (i < n && ang[i] == 999 ? 1 : 0) + "," + bpms[i].ToString("F6", ci) + "," + holds[i] + "," + (autos[i] ? 1 : 0) + "," + songBpm.ToString("F6", ci)
                    + (keyLimits.Count > 0 ? ",1," + kl[i] : ""));
        if (keyLimits.Count > 0)
        {
            var parts = new List<string>();
            foreach (var kv in keyLimits) parts.Add("층 " + kv.Key + ": " + (kv.Value > 0 ? kv.Value + "키" : "끔"));
            Console.WriteLine("키 제한 " + string.Join(", ", parts.ToArray()));
        }
        Console.WriteLine("tiles " + (n + 1) + " length " + times[n].ToString("F1", ci) + "s angleOffset!=0 " + offs + " midspins " + mids
            + (threeAt > 0 ? " threePlanets " + threeAt : "") + (freeRoam > 0 ? " FreeRoam " + freeRoam + "(모름)" : "")
            + (unknownChars > 0 ? " 모르는 pathData 글자 " + unknownChars : ""));
        return 0;
    }
}
