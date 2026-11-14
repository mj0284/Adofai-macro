using System.Collections.Generic;
public enum States { Start, Countdown, PlayerControl, Won, Fail }
public enum MultitapTileBehavior { HitAll, HitOnce }
public class ADOBase { }
public class FakeAudio { public float pitch { get; set; } }
public class scrController : ADOBase {
  static scrController _inst = new scrController();
  public static scrController instance { get { return _inst; } }
  public States state = States.PlayerControl;
  public bool paused;
  public bool gameworld = true;
}
public class scrConductor : ADOBase {
  public static scrConductor instance = new scrConductor();
  public double songposition_minusi = 1.25;
  public float bpm = 180f;
  public FakeAudio song = new FakeAudio { pitch = 1.5f };
}
public class scrFloor { public float speed = 2f; public double entryTime; public bool midSpin; public int holdLength = -1; public int tapsNeeded = 1; private bool auto; public void SetAuto(bool v){auto=v;} }
public class scrLevelMaker { public static scrLevelMaker instance = new scrLevelMaker(); public List<scrFloor> listFloors = new List<scrFloor>(); }
public static class RDC { public static bool auto; }
public static class Persistence { public static MultitapTileBehavior multiTapTileBehavior { get { return MultitapTileBehavior.HitOnce; } } }
