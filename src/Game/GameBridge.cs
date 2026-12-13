using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using TabeopMacro.Core;

namespace TabeopMacro.Game
{
    // 게임 코드(Assembly-CSharp)는 이름으로만 읽는다. 게임이 업데이트돼 이름이 바뀌어도
    // 모드 전체가 깨지지 않고 어느 멤버가 없는지만 로그에 남긴다.
    internal static class GameBridge
    {
        public static bool Ready;
        public static string Error = "";

        static Func<object> controller, conductor, levelMaker;
        static Func<object, object> ctrlState, condSong, lmFloors;
        static Func<object, bool> ctrlPaused, ctrlGameworld, condGameWorld;
        static Func<object, double> condSongPos, condBpm;
        static Func<bool> rdcAuto;
        static Func<object> multitap;
        static Func<object> levelPath;               // ADOBase.levelPath (지금 레벨 파일 경로, 키 제한 읽기 3.0.18)
        static Func<object, object> ctrlCurrFloor;   // scrController.currFloor (행성이 지금 있는 타일)
        static Func<object, int> fSeqId;             // scrFloor.seqID (타일 번호)
        static Func<int> checkpointNum;              // GCS.checkpointNum (체크포인트 시작 타일)
        // 에디터 (3.0.21: 켜기 단축키로 선택한 타일부터 한 판 재생)
        static Func<object> editorInst;              // scnEditor.instance
        static Func<object, bool> editorPlayMode;    // scnEditor.playMode (재생 중이면 true, Esc로 편집에 돌아오면 false)
        static MethodInfo editorPlay;                // scnEditor.Play() = 에디터 재생 단축키 (타일 하나를 골랐으면 그 타일부터)

        static Type floorType;
        static Func<object, double> fEntry, fSpeed;
        static Func<object, bool> fMidSpin, fAuto;
        static Func<object, int> fHold, fTaps;

        static Type audioType;
        static Func<object, float> audioPitch;

        public static void Init(Action<string> log)
        {
            var missing = new List<string>();
            try
            {
                Assembly game = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetName().Name == "Assembly-CSharp") { game = a; break; }
                if (game == null) { Error = "Assembly-CSharp를 찾지 못함"; return; }

                Type tController = game.GetType("scrController");
                Type tConductor = game.GetType("scrConductor");
                Type tLevelMaker = game.GetType("scrLevelMaker");
                Type tRDC = game.GetType("RDC");
                Type tPersistence = game.GetType("Persistence");
                floorType = game.GetType("scrFloor");
                if (tController == null || tConductor == null || tLevelMaker == null || floorType == null)
                {
                    Error = "게임 클래스(scrController/scrConductor/scrLevelMaker/scrFloor)를 찾지 못함";
                    return;
                }

                controller = StaticGetter<object>(tController, missing, "instance", "_instance");
                conductor = StaticGetter<object>(tConductor, missing, "instance", "_instance");
                levelMaker = StaticGetter<object>(tLevelMaker, missing, "instance", "_instance");

                ctrlState = Getter<object>(tController, missing, "state", "currentState");
                ctrlPaused = Getter<bool>(tController, missing, "paused");
                ctrlGameworld = Getter<bool>(tController, null, "gameworld");
                condGameWorld = Getter<bool>(tConductor, null, "isGameWorld");
                condSongPos = Getter<double>(tConductor, missing, "songposition_minusi");
                condBpm = Getter<double>(tConductor, null, "bpm");
                condSong = Getter<object>(tConductor, missing, "song");
                lmFloors = Getter<object>(tLevelMaker, missing, "listFloors");

                fEntry = Getter<double>(floorType, missing, "entryTime");
                fMidSpin = Getter<bool>(floorType, missing, "midSpin");
                fHold = Getter<int>(floorType, missing, "holdLength");
                fTaps = Getter<int>(floorType, null, "tapsNeeded");
                fAuto = Getter<bool>(floorType, null, "auto");
                fSpeed = Getter<double>(floorType, null, "speed");

                if (tRDC != null) rdcAuto = StaticGetter<bool>(tRDC, null, "auto");
                if (tPersistence != null) multitap = StaticGetter<object>(tPersistence, null, "multiTapTileBehavior");
                // 재생 시작 타일 (3.0.3). 없으면 예전처럼 시각으로 시작한다
                ctrlCurrFloor = Getter<object>(tController, null, "currFloor");
                fSeqId = Getter<int>(floorType, null, "seqID");
                Type tGCS = game.GetType("GCS");
                if (tGCS != null) checkpointNum = StaticGetter<int>(tGCS, null, "checkpointNum", "_checkpointNum");
                Type tADOBase = game.GetType("ADOBase");
                if (tADOBase != null) levelPath = StaticGetter<object>(tADOBase, null, "levelPath");
                Type tEditor = game.GetType("scnEditor");
                if (tEditor != null)
                {
                    editorInst = StaticGetter<object>(tEditor, null, "instance");
                    editorPlayMode = Getter<bool>(tEditor, null, "playMode");
                    editorPlay = tEditor.GetMethod("Play", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
                }

                if (missing.Count > 0) { Error = "게임에서 못 찾은 멤버: " + string.Join(", ", missing.ToArray()); return; }
                Ready = true;
                log("게임 연결 완료" + (fTaps == null ? " (다중탭 정보 없음)" : "") + (rdcAuto == null ? " (RDC.auto 없음)" : "")
                    + (condBpm == null || fSpeed == null ? " (곡 BPM을 못 읽음: 비트 패턴·각도 트릴 꺼짐)" : ""));
            }
            catch (Exception e)
            {
                Error = "게임 연결 실패: " + e.Message;
            }
        }

        // ---- 읽기 ----

        public static object Controller() { return controller(); }
        // 지금 레벨 파일 경로 (모르면 null)
        public static string LevelPath()
        {
            if (levelPath == null) return null;
            try { object v = levelPath(); return v as string; } catch { return null; }
        }
        public static object Conductor() { return conductor(); }

        public static string State(object ctrl)
        {
            object s = ctrlState(ctrl);
            return s == null ? "" : s.ToString();
        }

        public static bool Paused(object ctrl) { return ctrlPaused(ctrl); }

        public static bool InGameWorld(object ctrl, object cond)
        {
            if (ctrlGameworld != null) return ctrlGameworld(ctrl);
            if (condGameWorld != null && cond != null) return condGameWorld(cond);
            return true;
        }

        public static bool Auto() { return rdcAuto != null && rdcAuto(); }

        // 행성이 지금 있는 타일 번호 (-1 = 모름)
        public static int CurrentFloor(object ctrl)
        {
            try
            {
                if (ctrlCurrFloor == null || fSeqId == null) return -1;
                object f = ctrlCurrFloor(ctrl);
                return f == null ? -1 : fSeqId(f);
            }
            catch { return -1; }
        }

        // 체크포인트에서 시작할 때의 타일 번호 (-1 = 모름)
        public static int CheckpointNum()
        {
            try { return checkpointNum == null ? -1 : checkpointNum(); }
            catch { return -1; }
        }

        public static double SongPos(object cond) { return condSongPos(cond); }

        static object Editor()
        {
            if (editorInst == null) return null;
            object e = editorInst();
            UnityEngine.Object u = e as UnityEngine.Object;
            return u == null ? null : e;   // 장면을 나가 없어진 에디터는 null (유니티 객체 비교)
        }

        // 레벨 에디터에서 편집 중(재생하지 않음)이면 true
        public static bool EditorEditing()
        {
            try
            {
                object e = Editor();
                return e != null && editorPlayMode != null && !editorPlayMode(e);
            }
            catch { return false; }
        }

        // 에디터의 재생 단축키와 같은 scnEditor.Play(): 고른 타일부터 재생. 못 하면 false
        public static bool EditorPlay(out string error)
        {
            error = "";
            try
            {
                object e = Editor();
                if (e == null || editorPlay == null) { error = "에디터를 못 찾음"; return false; }
                editorPlay.Invoke(e, null);
                return true;
            }
            catch (Exception ex)
            {
                error = (ex.InnerException ?? ex).Message;
                return false;
            }
        }

        public static double Pitch(object cond)
        {
            object song = condSong(cond);
            if (song == null) return 1;
            Type t = song.GetType();
            if (t != audioType)
            {
                audioType = t;
                audioPitch = Getter<float>(t, null, "pitch");
            }
            double p = audioPitch == null ? 1 : audioPitch(song);
            return p > 0 ? p : 1;
        }

        public static bool MultitapHitOnce()
        {
            if (multitap == null) return false;
            object v = multitap();
            return v != null && v.ToString() == "HitOnce";
        }

        public static IList Floors()
        {
            object lm = levelMaker();
            return lm == null ? null : lmFloors(lm) as IList;
        }

        // cond: scrConductor (곡 기본 BPM). null이면 비트 정보 없이 읽는다
        public static TileData[] ReadTiles(IList floors, object cond)
        {
            double baseBpm = 0;
            if (cond != null && condBpm != null) { try { baseBpm = condBpm(cond); } catch { baseBpm = 0; } }
            var tiles = new TileData[floors.Count];
            for (int i = 0; i < tiles.Length; i++)
            {
                object f = floors[i];
                tiles[i] = new TileData
                {
                    EntryTime = fEntry(f),
                    MidSpin = fMidSpin(f),
                    HoldLength = fHold(f),
                    TapsNeeded = fTaps != null ? fTaps(f) : 1,
                    Auto = fAuto != null && fAuto(f),
                    Bpm = baseBpm > 0 && fSpeed != null ? baseBpm * fSpeed(f) : 0,
                    SongBpm = baseBpm,
                };
            }
            return tiles;
        }

        // ---- 리플렉션 도우미 ----

        const BindingFlags Inst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
        const BindingFlags Stat = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy;

        static MemberInfo Find(Type t, BindingFlags flags, string[] names)
        {
            foreach (string n in names)
            {
                for (Type c = t; c != null; c = c.BaseType)
                {
                    FieldInfo fi = c.GetField(n, flags | BindingFlags.DeclaredOnly);
                    if (fi != null) return fi;
                    PropertyInfo pi = c.GetProperty(n, flags | BindingFlags.DeclaredOnly);
                    if (pi != null && pi.GetGetMethod(true) != null && pi.GetIndexParameters().Length == 0) return pi;
                }
            }
            return null;
        }

        static Func<object, T> Getter<T>(Type t, List<string> missing, params string[] names)
        {
            MemberInfo m = Find(t, Inst, names);
            if (m == null) { if (missing != null) missing.Add(t.Name + "." + names[0]); return null; }
            try
            {
                ParameterExpression p = Expression.Parameter(typeof(object), "o");
                Expression inst = Expression.Convert(p, t);
                Expression body = m is FieldInfo ? Expression.Field(inst, (FieldInfo)m) : (Expression)Expression.Property(inst, (PropertyInfo)m);
                return Expression.Lambda<Func<object, T>>(Expression.Convert(body, typeof(T)), p).Compile();
            }
            catch
            {
                var fi = m as FieldInfo;
                var pi = m as PropertyInfo;
                return o => (T)Convert.ChangeType(fi != null ? fi.GetValue(o) : pi.GetValue(o, null), typeof(T));
            }
        }

        static Func<T> StaticGetter<T>(Type t, List<string> missing, params string[] names)
        {
            MemberInfo m = Find(t, Stat, names);
            if (m == null) { if (missing != null) missing.Add(t.Name + "." + names[0]); return null; }
            try
            {
                Expression body = m is FieldInfo ? Expression.Field(null, (FieldInfo)m) : (Expression)Expression.Property(null, (PropertyInfo)m);
                return Expression.Lambda<Func<T>>(Expression.Convert(body, typeof(T))).Compile();
            }
            catch
            {
                var fi = m as FieldInfo;
                var pi = m as PropertyInfo;
                return () => (T)Convert.ChangeType(fi != null ? fi.GetValue(null) : pi.GetValue(null, null), typeof(T));
            }
        }
    }
}
