using System; using System.Reflection; using System.Collections;
class Run { static void Main() {
  Console.OutputEncoding = System.Text.Encoding.UTF8;
  var game = Assembly.LoadFrom("Assembly-CSharp.dll");
  var lm = game.GetType("scrLevelMaker").GetField("instance").GetValue(null);
  var list = (IList)lm.GetType().GetField("listFloors").GetValue(lm);
  var ft = game.GetType("scrFloor");
  for (int i = 0; i < 6; i++) { var f = Activator.CreateInstance(ft); ft.GetField("entryTime").SetValue(f, i * 0.3); if (i==3) ft.GetField("holdLength").SetValue(f, 1); if (i==5) ft.GetMethod("SetAuto").Invoke(f, new object[]{true}); list.Add(f); }
  var mod = Assembly.LoadFrom("../../build/TabeopMacro.dll");
  var gb = mod.GetType("TabeopMacro.Game.GameBridge");
  gb.GetMethod("Init", BindingFlags.Static|BindingFlags.Public).Invoke(null, new object[]{ (Action<string>)(s => Console.WriteLine("log: " + s)) });
  Console.WriteLine("Ready=" + gb.GetField("Ready").GetValue(null) + " Error=" + gb.GetField("Error").GetValue(null));
  object ctrl = gb.GetMethod("Controller").Invoke(null, null), cond = gb.GetMethod("Conductor").Invoke(null, null);
  Console.WriteLine("state=" + gb.GetMethod("State").Invoke(null, new[]{ctrl}) + " paused=" + gb.GetMethod("Paused").Invoke(null, new[]{ctrl}) + " world=" + gb.GetMethod("InGameWorld").Invoke(null, new[]{ctrl, cond}));
  Console.WriteLine("songpos=" + gb.GetMethod("SongPos").Invoke(null, new[]{cond}) + " pitch=" + gb.GetMethod("Pitch").Invoke(null, new[]{cond}) + " auto=" + gb.GetMethod("Auto").Invoke(null, null) + " hitOnce=" + gb.GetMethod("MultitapHitOnce").Invoke(null, null));
  var floors = (IList)gb.GetMethod("Floors").Invoke(null, null);
  var tiles = (Array)gb.GetMethod("ReadTiles").Invoke(null, new object[]{floors, cond});
  foreach (var t in tiles) { var tt = t.GetType(); Console.WriteLine("  tile entry=" + tt.GetField("EntryTime").GetValue(t) + " bpm=" + tt.GetField("Bpm").GetValue(t) + " hold=" + tt.GetField("HoldLength").GetValue(t) + " auto=" + tt.GetField("Auto").GetValue(t)); }
}}
