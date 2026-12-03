using System;

namespace TabeopMacro.Core
{
    // 재생을 어디서부터 시작할지 정한다 (3.0.3).
    // 예전에는 "지금 시각 이후의 이벤트부터" 시작했다. 체크포인트에서 시작하거나 매크로가 한두 프레임 늦게 붙으면
    // 이미 시각이 지난 첫 타일의 누름을 건너뛰는데, 게임은 그 타일을 아직 기다리므로 그 뒤 누름이 모두 한 타일씩
    // 밀려 곧 죽었다 (Phantigma 2955 체크포인트: 2956 누름이 빠져 0.1초·2.9초 만에 죽음).
    // 이제 게임이 알려 주는 지금 타일의 다음 노트부터 친다. 그 시각이 이미 지났으면 입력 스레드가 바로 누른다.
    public static class Playback
    {
        // 행성이 floor 타일 위에 있을 때 처음 칠 노트 (floor보다 뒤 타일의 첫 노트)
        public static int FirstNoteAfterTile(Plan plan, int floor)
        {
            var notes = plan.Notes;
            for (int i = 0; i < notes.Count; i++)
                if (notes[i].Tile > floor) return i;
            return notes.Count;
        }

        // 게임 타일을 모를 때: 누르는 시각이 from 뒤인 첫 노트 (예전 방식)
        public static int FirstNoteAfterTime(Plan plan, double from)
        {
            var notes = plan.Notes;
            for (int i = 0; i < notes.Count; i++)
                if (notes[i].Press > from) return i;
            return notes.Count;
        }

        // minNote부터의 누름이 처음 나오는 이벤트. 그 뒤에 섞인 앞 노트의 누름은 입력 스레드가 MinNote로 거른다
        public static int FirstEvent(Plan plan, int minNote)
        {
            KeyEvent[] ev = plan.Events;
            for (int i = 0; i < ev.Length; i++)
                if (ev[i].Down && ev[i].Note >= minNote) return i;
            return ev.Length;
        }

        // 게임이 알려 준 타일이 지금 시각과 맞는지 (오래된 값이면 쓰지 않는다).
        // waiting = 카운트다운·체크포인트 상태: 행성이 시작 타일에서 기다리므로 그 타일 시각은 지금이거나 조금 뒤.
        // 재생 중: 그 타일 시각은 지났고 다음 타일 시각은 아직 크게 지나지 않았다.
        public static bool FloorMatchesTime(Plan plan, int floor, double now, bool waiting)
        {
            double[] t = plan.TileTimes;
            if (floor < 0 || floor >= t.Length) return false;
            double next = floor + 1 < t.Length ? t[floor + 1] : double.PositiveInfinity;
            if (waiting) return t[floor] >= now - 0.2 && t[floor] <= now + 15;
            return t[floor] <= now + 0.2 && next >= now - 0.25;
        }

        // 처음 칠 노트.
        //   planet: 행성이 있는 타일 (게임의 currFloor, -1 = 못 읽음). 다음 누름은 늘 이 타일의 다음 타일이다.
        //   expected: 체크포인트 카운트다운이면 체크포인트 타일 번호 (아니면 -1).
        //     카운트다운 중에 둘이 다르면 게임이 아직 행성을 옮기는 중일 수 있으니 기다린다 (오래된 타일 번호로 시작하면 여러 타일을 건너뛴다).
        //     행성 타일을 못 읽을 때만 expected를 쓴다.
        // 정한 타일은 floor로 돌려준다. 못 정하면 floor = -1이고
        //   waiting이면 -1을 돌려준다 (아직 시작 안 함: 체크포인트 앞 타일을 카운트다운 중에 누르면 안 됨),
        //   재생 중이면 시각 기준 (예전 방식).
        public static int StartNote(Plan plan, int planet, int expected, double now, bool waiting, out int floor)
        {
            floor = -1;
            if (FloorMatchesTime(plan, planet, now, waiting))
            {
                if (!waiting || expected < 0 || expected == planet) floor = planet;
            }
            else if (planet < 0 && FloorMatchesTime(plan, expected, now, waiting)) floor = expected;
            if (floor >= 0) return FirstNoteAfterTile(plan, floor);
            return waiting ? -1 : FirstNoteAfterTime(plan, now + 0.003);
        }
    }
}
