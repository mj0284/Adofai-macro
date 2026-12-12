using System;
using System.Collections.Generic;

namespace TabeopMacro.Core
{
    // 타일 목록 → 실제 키 입력 목록.
    // 미드스핀·홀드·다중탭 규칙은 newmouse11/ADOFAI-AutoPlay-Keyviewer- (MIT)의 TileClassifier가
    // 디컴파일한 게임 코드에서 정리한 내용을 따른다.
    //  - 0번 타일은 시작 위치라 입력이 없다.
    //  - 미드스핀 M은 다음 타일과 시간이 같고, 키 한 번이 M과 다음 타일을 함께 처리한다(첫 착지에서 누른다).
    //  - 홀드는 누른 채로 있다가 홀드 다음 타일 시간에 뗀다. 떼는 동작이 그 타일의 입력으로 세어진다.
    //  - 다중탭은 같은 시간에 tapsNeeded번 누른다. 마지막 입력이 홀드를 잡는다.
    public static class PressBuilder
    {
        public static List<Note> Build(TileData[] tiles, double pitch, bool multitapHitOnce)
        {
            if (tiles == null) throw new ArgumentNullException("tiles");
            if (!(pitch > 0)) throw new ArgumentOutOfRangeException("pitch");

            int n = tiles.Length;
            var notes = new List<Note>(n);
            int pendingNote = -1, pendingTile = -1;

            // 곡 박자 위치: 1번 타일 = 0박. 타일 i에서 i+1로 가는 동안은 타일 i의 BPM으로 센다 (게임의 entryBeat와 같음).
            // 기본 BPM을 알면 타일 BPM을 2배·절반으로 기본 BPM 근처(÷√2 ~ ×√2)에 맞춘다: 속도 ×2·×4로 각도만 바꾼 맵에서도
            // 16비트가 16비트로 잡힌다 (SetSpeed 배수는 대개 박자가 아니라 타일 모양 때문).
            var beat = new double[n];
            var beatSec = new double[n];
            for (int i = 0; i < n; i++) { beat[i] = double.NaN; beatSec[i] = double.NaN; }
            if (n > 1) beat[1] = 0;
            for (int i = 1; i + 1 < n; i++)
            {
                double bpm = Musical(tiles[i].Bpm, tiles[i].SongBpm);
                beat[i + 1] = bpm > 0 ? beat[i] + (tiles[i + 1].EntryTime - tiles[i].EntryTime) * bpm / 60.0 : double.NaN;
                beatSec[i] = bpm > 0 ? 60.0 / bpm : double.NaN;
            }
            if (n > 2) beatSec[n - 1] = beatSec[n - 2];

            // 공이 도는 각도: 타일 i-1에서 i까지 = 시간 × 그 타일 BPM(기본 BPM × 속도) / 60 × 180° (한 박 = 180° = 일직선).
            // 90°·45°·30° … 는 꺾여서 공이 도는 타일 (트릴), 180°는 일직선 (질주). 미드스핀은 0°, 홀드·쉼은 더 크다.
            var angle = new double[n];
            for (int i = 0; i < n; i++) angle[i] = double.NaN;
            for (int i = 1; i < n; i++)
                if (tiles[i - 1].Bpm > 0) angle[i] = (tiles[i].EntryTime - tiles[i - 1].EntryTime) * tiles[i - 1].Bpm / 60.0 * 180.0;

            for (int i = 1; i < n; i++)
            {
                double time = tiles[i].EntryTime / pitch;

                if (pendingNote >= 0 && i == pendingTile + 1)
                {
                    notes[pendingNote].Release = time;
                    pendingNote = -1;
                }

                int count = pendingNote >= 0 && pendingTile == i ? 0 : PressCount(tiles, i, multitapHitOnce);
                if (count == 0) continue;

                int holdTile = HoldStartedBy(tiles, i);
                for (int t = 0; t < count; t++) notes.Add(new Note { Time = time, Tile = i, Beat = beat[i], BeatSec = beatSec[i], Angle = angle[i] });

                if (holdTile >= 0)
                {
                    pendingNote = notes.Count - 1;
                    pendingTile = holdTile;
                }
            }

            // 마지막 타일이 홀드면 뗄 타일이 없다. 조금 뒤에 뗀다.
            if (pendingNote >= 0) notes[pendingNote].Release = notes[pendingNote].Time + 0.2;
            return notes;
        }

        public static double Musical(double bpm, double song)
        {
            if (!(bpm > 0) || !(song > 0)) return bpm;
            // 3.0.16: 기본 BPM의 정수배(×3·×15·×30 …)나 정수분의 1, 2배 넘게 벌어진 작은 분수배(×15/4·×16/3)면 곡 빠르기는 그대로
            //  (타일 모양 때문에 바꾼 속도. 진짜 곡 빠르기 변화는 대개 2배 안쪽이라 1.25·1.5배 같은 건 예전처럼).
            //  예전엔 2배·절반으로만 맞춰서 ×3 타일은 240, QuomodocunquizE의 ×30 폭타 타일(9600)은 300으로 세어 박이 점점 밀렸다
            //  (CROWN 155초에서 정박이 0.156박 뒤로 → 정박 손·폭타 칸·4구간 박 맞추기가 틀림)
            double k = bpm >= song ? bpm / song : song / bpm;
            int[] dens = { 1, 2, 3, 4, 6, 8 };
            foreach (int q in dens)
            {
                if (q > 1 && k < 2) break;
                double kq = k * q, rk = Math.Round(kq);
                if (rk >= 1 && rk <= 64 * q && Math.Abs(kq - rk) <= 1e-3 * rk) return song;
            }
            const double r = 1.41421356;
            while (bpm >= song * r) bpm /= 2;
            while (bpm < song / r) bpm *= 2;
            return bpm;
        }

        static int PressCount(TileData[] tiles, int i, bool hitOnce)
        {
            TileData tile = tiles[i], prev = tiles[i - 1];
            if (tile.Auto || (prev.Auto && prev.HoldLength > -1)) return 0;

            int taps = hitOnce ? 1 : Math.Max(1, tile.TapsNeeded);
            if (FollowsHold(tiles, i))
            {
                if (tile.HoldLength > -1) return taps;
                // 바로 앞이 홀드면 떼기가 첫 탭으로 세어진다. 미드스핀을 거쳤으면 입력이 필요 없다.
                return prev.HoldLength > -1 ? taps - 1 : 0;
            }
            return !prev.MidSpin || i == 1 ? taps : 0;
        }

        static bool FollowsHold(TileData[] tiles, int i)
        {
            int q = i - 1;
            while (q > 0 && tiles[q].MidSpin && tiles[q].HoldLength <= -1) q--;
            return tiles[q].HoldLength > -1;
        }

        static int HoldStartedBy(TileData[] tiles, int i)
        {
            int h = i;
            while (tiles[h].MidSpin && tiles[h].HoldLength <= -1 && h + 1 < tiles.Length) h++;
            return tiles[h].HoldLength > -1 && !tiles[h].Auto ? h : -1;
        }
    }
}
