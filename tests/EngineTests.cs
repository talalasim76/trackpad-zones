using System; using System.Collections.Generic; using System.IO; using TrackpadZones;
class Fake : IActions {
  public List<string> Log = new List<string>(); public double Level = 0.5;
  public double GetLevel(SlideAction a) { return Level; }
  public void SetLevel(SlideAction a, double v) { Level = v; Log.Add(a + "=" + v.ToString("0.00")); }
  public void Step(SlideAction a, int d) { Log.Add(a + (d > 0 ? "+" : "-")); }
  public void Commit(SlideAction a, double v) { Log.Add("commit:" + v.ToString("0.00")); }
  public void Open(string target, string name) { Log.Add("open:" + target); }
  public void Tap(TapAction a) { Log.Add("tap:" + a); }
}
class FakeMic : IMic { public bool Stuck, M; public string Id { get; set; } public bool Muted { get { return M; } set { if (!Stuck) M = value; } } }
static class T {
  static int fails, count; static Fake a; static Engine e; static List<Zone> z; static long t; static int pr = 48;
  static void New() { a = new Fake(); e = new Engine(a); z = Config.DefaultZones(); t = 0; pr = 48; }
  static void F(double x, double y, int n = 1, bool b = false) { t += 12; e.Frame(new TouchFrame { Ms = t, Fingers = n, X = x, Y = y, Button = b, Pressure = pr }, z); }
  static void Up() { F(0, 0, 0); }
  static void Move(double x0, double y0, double x1, double y1, int n = 25) { for (int i = 0; i <= n; i++) F(x0 + (x1 - x0) * i / n, y0 + (y1 - y0) * i / n); }
  static void Ok(string name, bool c) { count++; if (!c) { fails++; Console.WriteLine("FAIL " + name + "  log=[" + string.Join(" ", a.Log.ToArray()) + "] level=" + a.Level); } }
  static int Main() {
    New(); Move(.95, .7, .95, .4); Ok("volume up", a.Level > .72 && a.Level < .82 && a.Log[0].StartsWith("Volume")); Ok("captured", e.Captured); Up(); Ok("released", !e.Captured); Ok("slide is not a tap", !a.Log.Exists(s => s.StartsWith("tap")));
    New(); Move(.05, .3, .05, .6); Up(); Ok("brightness down", a.Level < .28 && a.Log[0].StartsWith("Brightness"));
    New(); Move(.95, .8, .95, .75, 40); Ok("first change is small, no jump", a.Log.Count == 0 || Math.Abs(a.Level - .5) < .03);
    New(); Move(.95, .8, .95, .0); Move(.95, .0, .95, .1); Ok("reverses at end stop", a.Level > .85 && a.Level < .95);
    New(); Move(.04, .98, .04, .5); Up(); Ok("slide from the bottom corner", a.Level > .9);
    New(); Move(.96, .01, .96, .3); Up(); Ok("slide from the top corner", a.Level < .3);
    New(); foreach (var p0 in new[] { new[] {.60,.22}, new[] {.52,.16}, new[] {.52,.16}, new[] {.53,.18}, new[] {.50,.19} }) { F(p0[0], p0[1]); F(p0[0], p0[1]); Up(); } Ok("all five recorded top-centre taps count", a.Log.Count == 5 && a.Log.TrueForAll(s => s == "tap:PlayPause"));
    New(); F(.5, .35); Up(); Ok("tap below the zone stays a click", a.Log.Count == 0);
    New(); F(.5, .05); F(.5, .05); Up(); Ok("tap play", a.Log.Count == 1 && a.Log[0] == "tap:PlayPause");
    New(); F(.2, .05); Up(); F(.8, .05); Up(); Ok("tap prev,next", string.Join(",", a.Log.ToArray()) == "tap:PreviousTrack,tap:NextTrack");
    New(); F(.5, .05); t += 500; F(.5, .05); Up(); Ok("long press is not a tap", a.Log.Count == 0);
    New(); Move(.5, .05, .5, .5); Ok("moving out of tap zone gives cursor back", !e.Captured); Up(); Ok("..and no tap", a.Log.Count == 0);
    New(); Move(.5, .5, .95, .5); Move(.95, .5, .95, .2); Up(); Ok("drifting into a zone does nothing", a.Log.Count == 0);
    New(); F(.95, .5); F(.95, .5, 2); Ok("second finger releases", !e.Captured); Move(.95, .5, .95, .2); Up(); Ok("..and stays released", a.Log.Count == 0);
    New(); F(.95, .5); F(.95, .5, 1, true); Ok("physical click releases", !e.Captured); Up(); Ok("..and no tap", a.Log.Count == 0);
    New(); F(.95, .5, 1, true); Ok("click landing in zone is ignored", !e.Captured);
    New(); Move(.95, .5, .6, .5); Ok("sideways from volume gives cursor back", !e.Captured && a.Log.Count == 0);
    New(); a.Level = -1; Move(.95, .7, .95, .4); Ok("missing control is safe", a.Log.Count == 0 && !e.Captured);
    New(); z = new List<Zone> { new Zone("s", 0, .8, 1, .2, SlideAction.ArrowKeys, SlideAxis.Horizontal, TapAction.None) }; Move(.2, .9, .5, .9); Ok("arrow keys forward", a.Log.Count >= 4 && a.Log.TrueForAll(s => s == "ArrowKeys+")); int n = a.Log.Count; Move(.5, .9, .2, .9); Ok("arrow keys back", a.Log.Count > n && a.Log[a.Log.Count - 1] == "ArrowKeys-");
    New(); z.Clear(); Move(.95, .7, .95, .4); Up(); Ok("no zones", a.Log.Count == 0);
    Action seekZone = () => { New(); z = new List<Zone> { new Zone("s", .1, .89, .8, .11, SlideAction.Seek, SlideAxis.Horizontal, TapAction.PlayPause) { StartTap = TapAction.Back5, EndTap = TapAction.Forward5 } }; };
    seekZone(); a.Level = .2; Move(.3, .95, .7, .95); Ok("seek only previews while sliding", !a.Log.Exists(s => s.StartsWith("commit"))); Up(); Ok("seek lands once on lift, half the zone = half the song", a.Log.FindAll(s => s.StartsWith("commit")).Count == 1 && a.Level > .62 && a.Level < .71 && a.Log[a.Log.Count - 1] == "commit:" + a.Level.ToString("0.00"));
    seekZone(); F(.15, .95); Up(); F(.5, .95); Up(); F(.85, .95); Up(); Ok("left, middle, right taps", string.Join(",", a.Log.ToArray()) == "tap:Back5,tap:PlayPause,tap:Forward5");
    seekZone(); Move(.15, .95, .5, .95); Up(); Ok("sliding from an end is a slide, not a skip", !a.Log.Exists(s => s.StartsWith("tap")) && a.Log.Exists(s => s.StartsWith("commit")));
    seekZone(); Move(.3, .95, .6, .95); F(.6, .95, 2); Up(); Ok("second finger cancels the seek", !a.Log.Exists(s => s.StartsWith("commit")));
    seekZone(); a.Level = -1; Move(.3, .95, .6, .95); Up(); Ok("nothing playing is safe", a.Log.Count == 0);
    seekZone(); F(.85, .95); F(.85, .95, 1, true); Up(); Ok("pressing the pad in there still clicks", a.Log.Count == 0);
    seekZone(); z[0].StartTap = TapAction.None; F(.15, .95); Up(); Ok("unset end uses the middle action", a.Log[0] == "tap:PlayPause");
    New(); z[0].StartTap = TapAction.Back5; z[0].EndTap = TapAction.Forward5; F(.05, .95); Up(); F(.05, .05); Up(); Ok("vertical ends: bottom, top", string.Join(",", a.Log.ToArray()) == "tap:Back5,tap:Forward5");
    var tn = DateTimeOffset.Now; Ok("live position", Media.Live(22, tn.AddSeconds(-100), tn, 1, 0, 300) == 122 && Media.Live(22, tn.AddSeconds(-100), tn, 0, 0, 300) == 22 && Media.Live(250, tn.AddSeconds(-100), tn, 1, 0, 300) == 300 && Media.Live(22, new DateTimeOffset(), tn, 1, 0, 300) == 22);
    Ok("clock", Media.Clock(83.9) == "1:23" && Media.Clock(3725) == "1:02:05");
    Func<bool, bool, bool, List<IMic>> mics = (p1, p2, p3) => new List<IMic> { new FakeMic { Id = "a", M = p1 }, new FakeMic { Id = "b", M = p2 }, new FakeMic { Id = "c", M = p3 } };
    Func<List<IMic>, string> st = l => string.Join("", l.ConvertAll(m => m.Muted ? "x" : "o").ToArray()); var ours = new HashSet<string>(); New();
    var ms = mics(false, false, true); string r1 = Microphones.Toggle(ms, "b", ours); Ok("mic: mutes all", st(ms) == "xxx" && r1 == "Microphone muted"); string r2 = Microphones.Toggle(ms, "b", ours); Ok("mic: restores only what it muted", st(ms) == "oox" && r2 == "Microphone on");
    ours.Clear(); ms = mics(false, true, false); r1 = Microphones.Toggle(ms, "b", ours); Ok("mic: undoes the laptop's own mute key", st(ms) == "ooo" && r1 == "Microphone on");
    ours.Clear(); ms = mics(true, true, true); Microphones.Toggle(ms, "a", ours); Ok("mic: all muted after a restart comes back", st(ms) == "ooo");
    ours.Clear(); ms = mics(false, false, false); ((FakeMic)ms[2]).Stuck = true; r1 = Microphones.Toggle(ms, "a", ours); Ok("mic: warns if one stays live", r1.Contains("Couldn't"));
    ours.Clear(); ms = mics(false, false, false); Microphones.Toggle(ms, "a", ours); ms.RemoveAt(1); Microphones.Toggle(ms, "gone", ours); Ok("mic: unplugging one is fine", st(ms) == "oo"); Ok("mic: none", Microphones.Toggle(new List<IMic>(), null, ours) == "No microphone found");
    New(); string pf = Path.Combine(Path.GetTempPath(), "tz-" + Guid.NewGuid().ToString("N")), prog = Path.Combine(pf, "prog"), data = Path.Combine(pf, "data"); Directory.CreateDirectory(prog);
    string where = Config.PathFor(prog, data); Ok("settings: go to the profile", where == Path.Combine(data, "TrackpadZones", "settings.xml")); new Config { Zones = Config.DefaultZones() }.Save(where); Ok("settings: folder is created on first save", Config.Load(where).Zones.Count == 5);
    File.WriteAllText(Path.Combine(prog, "settings.xml"), ""); Ok("settings: a file beside the program wins", Config.PathFor(prog, data) == Path.Combine(prog, "settings.xml")); Directory.Delete(pf, true);
    New(); var sf = new SwipeFilter(); const int unk = unchecked((int)0x80098003), badread = unchecked((int)0x80098008);
    Ok("swipe: unknown finger counts", sf.Accept(unk, 0, 1000)); Ok("swipe: repeat of the same swipe doesn't", !sf.Accept(unk, 0, 1300)); Ok("swipe: next one does", sf.Accept(0, 0, 2400));
    Ok("swipe: smudged reads don't", !sf.Accept(badread, 0, 9000) && !sf.Accept(unk, 3, 9000)); Ok("swipe: ..and don't block a good one", sf.Accept(unk, 0, 9100));
    var sw2 = new SwipeFilter(); sw2.Accept(0, 0, int.MaxValue - 100); Ok("swipe: clock wrap-around", sw2.Accept(0, 0, unchecked(int.MaxValue + 900)));
    Func<int, double> slide = q => { New(); z[1].Pressure = true; a.Level = .2; pr = q; Move(.95, .8, .95, .65); return a.Level - .2; };
    double li = slide(38), no = slide(48), fi = slide(58); Ok("harder is faster " + li.ToString("0.00") + " " + no.ToString("0.00") + " " + fi.ToString("0.00"), Math.Abs(li - no) < .011 && fi > no * 2.5);
    New(); z[1].Pressure = true; a.Level = .1; pr = 57; Move(.95, .9, .95, .8, 12); pr = 45; Move(.95, .8, .95, .75, 4); Ok("short dips keep most of the boost", a.Level > .1 + .10 * 2.4);
    New(); pr = 58; a.Level = .2; Move(.95, .8, .95, .65); Ok("pressure is ignored unless switched on", Math.Abs(a.Level - .2 - no) < .02);
    New(); z[1].Pressure = true; Move(.95, .8, .95, .6); F(.95, .59, 1, true); Ok("a hard press mid-slide keeps sliding", e.Captured); Up(); Ok("..and lifts cleanly", !e.Captured);
    New(); z[1].Pressure = true; F(.95, .5); F(.95, .5, 1, true); Ok("a click before sliding still clicks", !e.Captured);
    New(); z[3].Tap = TapAction.OpenApp; z[3].AppTarget = "x"; F(.5, .05); Up(); Ok("tap opens app once", a.Log.Count == 1 && a.Log[0] == "open:x");
    New(); z[3].Tap = TapAction.OpenApp; Move(.5, .05, .5, .5); Up(); Ok("moving through does not open", a.Log.Count == 0);
    Ok("web address", Launcher.AsWebAddress("youtube.com").Target == "https://youtube.com/" && Launcher.AsWebAddress("www.bbc.co.uk/news").Name == "bbc.co.uk");
    Ok("not web addresses", Launcher.AsWebAddress("notepad") == null && Launcher.AsWebAddress("file:///c:/x.y") == null && Launcher.AsWebAddress("a b.com") == null && Launcher.AsWebAddress(@"shell:AppsFolder\A.B") == null);
    string p = Path.Combine(Path.GetTempPath(), "tz-test-" + Guid.NewGuid().ToString("N") + ".xml");
    var c = Config.Load(p); Ok("defaults", c.Zones.Count == 5); c.Zones[0].Sensitivity = 2; c.Enabled = false; c.FingerSwipe = TapAction.MicMute; c.Zones[1].Pressure = true; c.Zones[3].AppTarget = "https://a.b/?x=1&y=2"; c.Save(p); c.Save(p); var d = Config.Load(p);
    Ok("settings round trip", d.Zones.Count == 5 && d.Zones[0].Sensitivity == 2 && !d.Enabled && d.Zones[1].Slide == SlideAction.Volume && d.Zones[3].Tap == TapAction.PlayPause);
    File.WriteAllText(p, "<broken"); Ok("new settings round trip", d.FingerSwipe == TapAction.MicMute && d.Zones[1].Pressure && d.Zones[3].AppTarget == "https://a.b/?x=1&y=2");
    Ok("broken settings fall back", Config.Load(p).Zones.Count == 5 && File.Exists(p + ".bad"));
    File.Delete(p); File.Delete(p + ".bad");
    Console.WriteLine((count - fails) + "/" + count + " passed"); return fails;
  }
}
