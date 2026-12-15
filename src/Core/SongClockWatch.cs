using System;

namespace TabeopMacro.Core
{
    // 곡 시계 튐 (3.0.24, 진단 로그). 사용자 "가끔 툭하고 이유없이 죽어":
    // Shall we dance 판이 키를 안 눌렀는데 마지막 판정(XP) 0.11초 뒤, 다음 타일 0.12초 전에 죽었다. 그 순간 키보드 훅 체인은 0.2ms로 멀쩡했고
    // TUFReplay 판 기록의 곡 시계 불연속이 다른 판의 6배 넘게(2620번) 많았다. 소리 쪽에서 곡 위치가 앞으로 튀면 공이 타일을 지나쳐
    // 키 없이 놓침으로 죽는다 — 그걸 판마다 센다.
    // 프레임마다 (곡 위치 − 벽시계) 차이를 0.1초 창으로 본다: 창 안 가장 작은 값보다 얼마나 앞섰는지(+, 곡이 앞으로 튐),
    // 가장 큰 값보다 얼마나 뒤졌는지(−, 곡이 멈춤·뒤로). 한 번에 튄 것과 0.1초 안에 몰아서 앞선 것을 같이 잡고,
    // 오디오 버퍼 단위로 끊겨 오르는 곡 위치(±20ms 안팎)는 CountMs(30ms) 밑이라 세지 않는다. 판 시작 0.2초는 건너뜀(게임이 곡 위치를 맞추는 중).
    // 긴 프레임(창보다 긴)이어도 바로 앞 프레임은 늘 기준으로 남긴다.
    public sealed class SongClockWatch
    {
        public const double WindowSec = 0.1, CountMs = 30, SkipSec = 0.2;
        const int Cap = 4096;

        public double MaxAhead, MaxBehind;                                // ms (+ 앞으로 튐, − 멈춤·뒤로)
        public double MaxAheadAt = double.NaN, MaxBehindAt = double.NaN;  // 그때 곡 위치 (실제 초)
        public int Jumps;                                                 // CountMs를 넘은 번 (한 번 튄 것은 한 번)
        public double LastStep = double.NaN;                              // 방금 프레임의 값 (ms, 시작 0.2초 안이면 NaN)

        readonly double[] w = new double[Cap], d = new double[Cap];
        int head, n;
        double start = double.NaN;
        bool inJump;

        public void Reset()
        {
            MaxAhead = MaxBehind = 0; MaxAheadAt = MaxBehindAt = double.NaN; Jumps = 0; LastStep = double.NaN;
            head = n = 0; start = double.NaN; inJump = false;
        }

        // wall = 벽시계 초 (Stopwatch), real = 곡 위치 (실제 초 = songposition / pitch)
        public void Add(double wall, double real)
        {
            if (double.IsNaN(start)) start = wall;
            double diff = real - wall;
            // 창 밖으로 나간 기록을 버린다 (바로 앞 프레임 하나는 남김)
            while (n > 1 && w[head] < wall - WindowSec) { head = (head + 1) % Cap; n--; }
            LastStep = double.NaN;
            if (n > 0 && wall - start >= SkipSec)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                for (int k = 0; k < n; k++) { double x = d[(head + k) % Cap]; if (x < lo) lo = x; if (x > hi) hi = x; }
                double ahead = (diff - lo) * 1000, behind = (diff - hi) * 1000;
                double step = ahead >= -behind ? ahead : behind;
                LastStep = step;
                if (ahead > MaxAhead) { MaxAhead = ahead; MaxAheadAt = real; }
                if (behind < MaxBehind) { MaxBehind = behind; MaxBehindAt = real; }
                bool big = Math.Abs(step) > CountMs;
                if (big && !inJump) Jumps++;
                if (big) inJump = true;
                else if (Math.Abs(step) < CountMs / 2) inJump = false;
            }
            if (n == Cap) { head = (head + 1) % Cap; n--; }
            int t = (head + n) % Cap;
            w[t] = wall; d[t] = diff; n++;
        }

        public SongClockWatch Snapshot()
        {
            var s = new SongClockWatch();
            s.MaxAhead = MaxAhead; s.MaxBehind = MaxBehind; s.MaxAheadAt = MaxAheadAt; s.MaxBehindAt = MaxBehindAt; s.Jumps = Jumps;
            return s;
        }

        public string Line()
        {
            return string.Format("곡 시계 튐 최대 앞 +{0:F0}ms{1} · 뒤 {2:F0}ms{3}({4:F0}ms 넘음 {5}번)",
                MaxAhead, double.IsNaN(MaxAheadAt) ? "" : " (곡 " + MaxAheadAt.ToString("F2") + "초)",
                MaxBehind, double.IsNaN(MaxBehindAt) ? "" : " (곡 " + MaxBehindAt.ToString("F2") + "초)", CountMs, Jumps);
        }
    }
}
