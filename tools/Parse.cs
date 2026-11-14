// .adofai -> 타일 시각 (곡 시간, pitch 1 기준). parse.py와 같은 일을 하는 C# 판 (파이썬이 없는 PC용).
//   Parse level.adofai tiles.csv
// 한 줄 = 타일 하나: 시각, 미드스핀(0/1), BPM, 홀드 길이(-1 없음), 자동 타일(0/1), 레벨 기본 BPM
// 아는 이벤트: Twirl, SetSpeed(angleOffset 0만), Pause, Hold, AutoPlayTiles, 미드스핀(999). MultiPlanet·FreeRoam은 모름.
// 액션이 한 줄에 하나씩 있는 보통의 .adofai 형식만 읽는다 (angleData 형식).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

static class Parse
{
    static readonly CultureInfo ci = CultureInfo.InvariantCulture;

    static string Str(string line, string key)
    {
        Match m = Regex.Match(line, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
        return m.Success ? m.Groups[1].Value : null;
    }

    static double Num(string line, string key, double fallback)
    {
        Match m = Regex.Match(line, "\"" + key + "\"\\s*:\\s*(-?[0-9.eE+-]+)");
        double v;
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, ci, out v) ? v : fallback;
    }

    static int Main(string[] a)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (a.Length < 2) { Console.WriteLine("Parse level.adofai tiles.csv"); return 1; }
        string[] lines = File.ReadAllLines(a[0], Encoding.UTF8);

        double[] ang = null;
        double bpm = 100;
        var ev = new Dictionary<int, List<string>>();
        foreach (string line in lines)
        {
            if (ang == null && line.Contains("\"angleData\""))
            {
                int s = line.IndexOf('['), e = line.LastIndexOf(']');
                string[] parts = line.Substring(s + 1, e - s - 1).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                ang = new double[parts.Length];
                for (int i = 0; i < parts.Length; i++) ang[i] = double.Parse(parts[i].Trim(), ci);
            }
            else if (line.Contains("\"eventType\"") && line.Contains("\"floor\""))
            {
                string type = Str(line, "eventType");
                if (type != "Twirl" && type != "SetSpeed" && type != "Pause" && type != "Hold" && type != "AutoPlayTiles") continue;
                int floor = (int)Num(line, "floor", -1);
                List<string> list;
                if (!ev.TryGetValue(floor, out list)) ev[floor] = list = new List<string>();
                list.Add(line);
            }
            else if (Regex.IsMatch(line, "^\\s*\"bpm\"\\s*:")) bpm = Num(line, "bpm", 100);
        }
        if (ang == null) { Console.WriteLine("angleData를 찾지 못함 (pathData 형식은 아직)"); return 1; }

        int n = ang.Length;                      // 타일 수 = n+1 (0번 포함)
        double songBpm = bpm;                    // 레벨 기본 BPM (음악 박자 기준)
        bool cw = true, auto = false;
        var times = new List<double> { 0.0 };
        var bpms = new List<double>(); var holds = new List<int>(); var autos = new List<bool>();
        int offs = 0, mids = 0;
        var empty = new List<string>();
        for (int k = 0; k <= n; k++)
        {
            List<string> es;
            if (!ev.TryGetValue(k, out es)) es = empty;
            foreach (string e in es)
            {
                string type = Str(e, "eventType");
                if (type == "Twirl") cw = !cw;
                else if (type == "AutoPlayTiles") auto = Regex.IsMatch(e, "\"enabled\"\\s*:\\s*(true|\"Enabled\")");
                else if (type == "SetSpeed")
                {
                    if (Num(e, "angleOffset", 0) != 0) offs++;
                    if (Str(e, "speedType") == "Multiplier") bpm *= Num(e, "bpmMultiplier", 1);
                    else bpm = Num(e, "beatsPerMinute", bpm);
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
                if (travel < 1e-9) travel = 360.0;
            }
            int hl = -1;
            foreach (string e in es)
            {
                string type = Str(e, "eventType");
                if (type == "Pause") travel += Num(e, "duration", 0) * 180.0;
                if (type == "Hold") { double d = Num(e, "duration", 0); travel += d * 360.0; hl = (int)d; }
            }
            holds.Add(hl);
            bpms.Add(bpm);
            times.Add(times[times.Count - 1] + travel / 180.0 * 60.0 / bpm);
        }

        using (var f = new StreamWriter(a[1]))
            for (int i = 0; i <= n; i++)
                f.WriteLine(times[i].ToString("F9", ci) + "," + (i < n && ang[i] == 999 ? 1 : 0) + "," + bpms[i].ToString("F6", ci) + "," + holds[i] + "," + (autos[i] ? 1 : 0) + "," + songBpm.ToString("F6", ci));
        Console.WriteLine("tiles " + (n + 1) + " length " + times[n].ToString("F1", ci) + "s angleOffset!=0 " + offs + " midspins " + mids);
        return 0;
    }
}
