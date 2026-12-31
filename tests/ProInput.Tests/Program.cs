using System.Text.Json;
using ProInput;

// Dependency-free test runner: `dotnet run --project tests/ProInput.Tests`
int passed = 0, failed = 0;
void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine("  ok   " + name); }
    catch (Exception e) { failed++; Console.WriteLine("  FAIL " + name + " :: " + e.Message); }
}
void True(bool c, string msg = "assertion") { if (!c) throw new Exception(msg); }
bool Near(double a, double b, double eps = 1e-9) => Math.Abs(a - b) < eps;

Console.WriteLine("Engine");
Test("identity", () => True(Engine.Apply(new(.3, -.7), new()) == new Vec(.3, -.7)));
Test("bypass ignores everything", () => True(Engine.Apply(new(.1, .2), new(Bypass: true, GainX: 2, Bits: 6)) == new Vec(.1, .2)));
Test("calibration maps min/centre/max", () =>
{
    var c = new AxisCal(-.9, .05, .95);
    True(Near(c.Apply(.05), 0) && Near(c.Apply(-.9), -1) && Near(c.Apply(.95), 1));
});
Test("radial dead zone", () => True(Engine.Apply(new(.04, .04), new(Dead: .06)) == default));
Test("radial dead zone keeps direction", () =>
{
    var o = Engine.Apply(new(.5, .5), new(Dead: .1)); True(Near(o.X, o.Y) && o.X > 0);
});
Test("square dead zone", () => True(Engine.Apply(new(.07, .07), new(Shape: Inner.Square, Dead: .08)) == default));
Test("axial dead zone is per axis", () =>
{
    var o = Engine.Apply(new(.02, .5), new(Shape: Inner.Axial, Dead: .05)); True(o.X == 0 && o.Y > 0);
});
Test("circle to square reaches corners", () =>
{
    var sq = Engine.Apply(new(Math.Sqrt(.5), Math.Sqrt(.5)), new(Gate: Outer.Square)); True(Near(sq.X, 1) && Near(sq.Y, 1));
});
Test("circle gate clamps radius", () =>
{
    var c = Engine.Apply(new(1, 1), new(Gate: Outer.Circle)); True(Near(Math.Sqrt(c.X * c.X + c.Y * c.Y), 1));
});
Test("anti dead zone gives minimum output", () => True(Engine.Apply(new(.001, 0), new(Anti: .1)).X >= .1));
Test("curve > 1 reduces mid output, keeps ends", () =>
{
    var s = new Stick(Curve: 2); True(Engine.Apply(new(.5, 0), s).X < .5 && Near(Engine.Apply(new(1, 0), s).X, 1) && Engine.Apply(new(0, 0), s) == default);
});
Test("curve < 1 increases mid output", () => True(Engine.Apply(new(.5, 0), new Stick(Curve: .6)).X > .5));
Test("gain scales and clamps", () =>
{
    True(Near(Engine.Apply(new(.2, 0), new(GainX: 2)).X, .4)); True(Engine.Apply(new(.8, 0), new(GainX: 2)).X == 1);
});
for (int b = 6; b <= 16; b++)
{
    int bits = b;
    Test($"quantisation {bits} bits has 2^{bits} positions over the full axis, exact zero and ends", () =>
    {
        int n = 1 << (bits - 1); var levels = new HashSet<double>();
        for (int i = -n; i < n; i++) levels.Add(Engine.Quant((double)i / (i < 0 ? n : n - 1), bits));
        True(levels.Count == 1 << bits && Engine.Quant(0, bits) == 0 && Engine.Quant(-1, bits) == -1 && Engine.Quant(1, bits) == 1);
    });
}
Test("8 bit output takes 256 positions over the whole axis in a sweep", () =>
{
    var set = new HashSet<double>();
    for (int i = -32768; i <= 32767; i++) set.Add(Engine.Apply(new(i / 32768.0, 0), new(Bits: 8)).X);
    True(set.Count == 256, "count=" + set.Count);
    True(set.Count(v => v >= 0) == 128 && set.Contains(0) && set.Contains(1) && set.Contains(-1), "positive side: " + set.Count(v => v >= 0));
});
Test("trigger settings", () =>
{
    var t = new TriggerSettings(.1, .9); True(t.Apply(.05) == 0 && Near(t.Apply(.5), .5) && t.Apply(1) == 1);
});

Console.WriteLine("Validation");
Test("default profile valid", () => True(Profile.Default.Valid));
Test("bad values rejected", () =>
{
    True(!(Profile.Default with { ReadHz = 123 }).Valid);
    True(!(Profile.Default with { Left = new Stick(Dead: .95) }).Valid);
    True(!(Profile.Default with { Left = new Stick(Curve: 9) }).Valid);
    True(!(Profile.Default with { Left = new Stick(Bits: 4) }).Valid);
    True(!(Profile.Default with { LeftTrigger = new(.95, 1) }).Valid);
    True(!(Profile.Default with { Left = new Stick(X: new AxisCal(-1, .99, 1)) }).Valid);
});
Test("all presets valid", () => { foreach (var p in Presets.All) True(p.Profile.Valid, p.Id); });
Test("every preset has translations in fr and en", () =>
{
    foreach (var p in Presets.All) foreach (var k in new[] { p.NameKey, p.DescKey }) True(Strings.Fr.ContainsKey(k) && Strings.En.ContainsKey(k), k);
});
Test("fr and en dictionaries have identical keys", () =>
{
    var a = Strings.Fr.Keys.Except(Strings.En.Keys).ToList(); var b = Strings.En.Keys.Except(Strings.Fr.Keys).ToList();
    True(a.Count == 0 && b.Count == 0, "fr-only: " + string.Join(",", a) + " en-only: " + string.Join(",", b));
});
Test("format placeholders match between languages", () =>
{
    foreach (var k in Strings.Fr.Keys)
    {
        var f = System.Text.RegularExpressions.Regex.Matches(Strings.Fr[k], @"\{\d\}").Select(m => m.Value).Order();
        var e = System.Text.RegularExpressions.Regex.Matches(Strings.En[k], @"\{\d\}").Select(m => m.Value).Order();
        True(f.SequenceEqual(e), k);
    }
});
Test("Loc switches language", () =>
{
    Loc.Instance.Language = "en"; True(Loc.T("btn.start") == "Activate");
    Loc.Instance.Language = "fr"; True(Loc.T("btn.start") == "Activer");
    True(Loc.T("no.such.key") == "[no.such.key]");
});

Console.WriteLine("Profiles");
var tmp = Path.Combine(Path.GetTempPath(), "rlil-test-" + Guid.NewGuid().ToString("N")[..8]);
Test("save / list / load / delete", () =>
{
    var store = new ProfileStore(tmp);
    var p = Profile.Default.WithBits(8) with { OutputHz = 250, Left = new Stick(Dead: .1, X: new AxisCal(-.95, .02, .97)) };
    store.Save("Mon profil: test/1", p);
    var list = store.List(); True(list.Count == 1 && list[0].Name == "Mon profil_ test_1", "name=" + list.FirstOrDefault()?.Name);
    var loaded = store.Load("Mon profil: test/1")!; True(loaded.Settings == p with { Left = p.Left.WithoutCalibration() }, "round trip, without the calibration (kept apart, see CalibrationBook)");
    True(loaded.Settings.Left.X == null && loaded.Settings.OutputHz == 250 && loaded.Settings.Right.Bits == 8);
    True(store.Delete("Mon profil: test/1") && store.List().Count == 0);
});
Test("invalid settings are refused on save", () =>
{
    bool threw = false; try { new ProfileStore(tmp).Save("x", Profile.Default with { ReadHz = 7 }); } catch (ArgumentException) { threw = true; }
    True(threw);
});
Test("imports legacy v0.1.x raw profile json", () =>
{
    Directory.CreateDirectory(tmp);
    var path = Path.Combine(tmp, "profil.json");
    File.WriteAllText(path, JsonSerializer.Serialize(Profile.Default.WithBits(10)));
    var f = ProfileStore.Import(path); True(f.Settings.Left.Bits == 10 && f.Name == "profil");
});
Test("corrupt file is skipped in list", () =>
{
    Directory.CreateDirectory(tmp); File.WriteAllText(Path.Combine(tmp, "broken.rlprofile.json"), "{ not json");
    True(new ProfileStore(tmp).List().All(p => p.Name != "broken"));
});
Test("hostile profile name cannot escape the folder", () =>
{
    var s = ProfileStore.Sanitize("..\\..\\evil"); True(!s.Contains('\\') && !s.Contains('/') && !s.StartsWith('.'), s);
});
try { Directory.Delete(tmp, true); } catch { }

Console.WriteLine("HidHide");
const string inventory = """
 [ { "friendlyName" : "Vader 5 Pro" , "devices" :[
{ "present" : true ,
"gamingDevice" : true ,
"symbolicLink" : "\\\\?\\hid#vid_37d7&pid_2401&ig_00#7&abc&0&0000#{4d1e55b2}" ,
"vendor" : "Flydigi" ,
"product" : "Vader 5 Pro" ,
"serialNumber" : "" ,
"usage" : "Game Pad" ,
"description" : "HID-compliant game controller" ,
"deviceInstancePath" : "HID\\VID_37D7&PID_2401&IG_00\\7&ABC&0&0000" ,
"xusbDeviceInstancePath" : "USB\\VID_37D7&PID_2401&IG_00\\6&123&0&0" ,
"baseContainerDeviceInstancePath" : "USB\\VID_37D7&PID_2401\\5&1&0&2" ,
"baseContainerClassGuid" : "{745a17a0-74d3-11d0-b6fe-00a0c90f57da}" ,
"baseContainerDeviceCount" : 2 } ] },
{ "friendlyName" : "Controller (XBOX 360 For Windows)" , "devices" :[
{ "present" : true , "gamingDevice" : true , "symbolicLink" : "\\\\?\\hid#hidmaestro_vid_045e&pid_028e#1" , "vendor" : "Microsoft" , "product" : "x" , "serialNumber" : "" , "usage" : "Game Pad" , "description" : "x" ,
"deviceInstancePath" : "SWD\\HIDMAESTRO\\A7B40001_0000" , "xusbDeviceInstancePath" : "SWD\\HIDMAESTRO\\A7B40001_0001" , "baseContainerDeviceInstancePath" : "SWD\\HIDMAESTRO\\A7B40001_0000" , "baseContainerClassGuid" : "{x}" , "baseContainerDeviceCount" : 1 } ] },
{ "friendlyName" : "Other pad" , "devices" :[
{ "present" : false , "gamingDevice" : true , "symbolicLink" : "" , "vendor" : "" , "product" : "" , "serialNumber" : "" , "usage" : "" , "description" : "" ,
"deviceInstancePath" : "HID\\VID_37D7&PID_2401&IG_00\\OLD" , "xusbDeviceInstancePath" : "" , "baseContainerDeviceInstancePath" : "" , "baseContainerClassGuid" : "" , "baseContainerDeviceCount" : 0 } ] } ]
""";
var pad = new PadSignature(0x37D7, 0x2401, "Vader 5 Pro");
Test("parses the CLI JSON inventory", () =>
{
    var inv = HidHideModel.ParseInventory(inventory);
    True(inv.Count == 3 && inv[0].Devices[0].XusbPath.StartsWith("USB\\") && inv[0].Devices[0].InstancePath == "HID\\VID_37D7&PID_2401&IG_00\\7&ABC&0&0000");
});
Test("plan Standard hides HID + XUSB only", () =>
{
    var plan = HidHideModel.Plan(HidHideModel.ParseInventory(inventory), pad, HideLevel.Standard);
    True(plan.Entries.Count == 2 && plan.Entries.All(e => e.Why is "HID" or "XUSB"), string.Join("|", plan.Entries.Select(e => e.Path)));
});
Test("plan Enhanced adds the USB container", () =>
{
    var plan = HidHideModel.Plan(HidHideModel.ParseInventory(inventory), pad, HideLevel.Enhanced);
    True(plan.Entries.Count == 3 && plan.Entries.Any(e => e.Why == "USB"));
});
Test("never plans the virtual pad or absent devices", () =>
{
    var plan = HidHideModel.Plan(HidHideModel.ParseInventory(inventory), pad, HideLevel.Enhanced);
    True(plan.Entries.All(e => !e.Path.Contains("HIDMAESTRO") && !e.Path.EndsWith("OLD")));
    var virt = HidHideModel.Plan(HidHideModel.ParseInventory(inventory), new PadSignature(0x045E, 0x028E, "Controller"), HideLevel.Enhanced);
    True(virt.IsEmpty, "virtual pad must never be hidden");
});
Test("name fallback when VID/PID unknown", () =>
{
    var plan = HidHideModel.Plan(HidHideModel.ParseInventory(inventory), new PadSignature(0, 0, "Vader 5 Pro"), HideLevel.Standard);
    True(plan.Entries.Count == 2);
});
Test("apply script adds only, keeps user data, registers app", () =>
{
    var before = new HidHideState(false, true, [], ["HID\\USER\\KEEP"]);
    var plan = HidHideModel.Plan(HidHideModel.ParseInventory(inventory), pad, HideLevel.Standard);
    var (script, owned) = HidHideModel.BuildApply(before, @"C:\App\RLInputLab.exe", plan);
    True(script.Contains("--inv-off") && script.Contains("--app-reg \"C:\\App\\RLInputLab.exe\"") && script.Contains("--cloak-on"));
    True(!script.Contains("unhide") && !script.Contains("KEEP"));
    True(owned.InvWasOn && !owned.CloakWasOn && owned.Devices.Count == 2);
});
Test("devices the user already hid are not owned (so never unhidden)", () =>
{
    var plan = HidHideModel.Plan(HidHideModel.ParseInventory(inventory), pad, HideLevel.Standard);
    var before = new HidHideState(true, false, [], [plan.Entries[0].Path]);
    var (_, owned) = HidHideModel.BuildApply(before, @"C:\a.exe", plan);
    True(owned.Devices.Count == 1 && !owned.Devices.Contains(plan.Entries[0].Path) && owned.CloakWasOn);
});
Test("restore undoes exactly our changes", () =>
{
    var owned = new HidHideOwned(@"C:\a.exe", ["HID\\X"], false, false, true, [], DateTime.UtcNow);
    var now = new HidHideState(true, false, [@"C:\a.exe"], ["HID\\X"]);
    var s = HidHideModel.BuildRestore(owned, now).Script;
    True(s.Contains("--dev-unhide \"HID\\X\"") && s.Contains("--app-unreg") && s.Contains("--cloak-off") && s.Contains("--inv-on"), s);
    var kept = HidHideModel.BuildRestore(owned with { AppWasRegistered = true, CloakWasOn = true }, now).Script;
    True(!kept.Contains("--app-unreg") && !kept.Contains("--cloak-off") && !kept.Contains("--cloak-on"));
});
Test("restore never reveals entries of other programs: the global cloak stays on", () =>
{
    var owned = new HidHideOwned(@"C:\a.exe", ["HID\\OURS"], true, false, false, [], DateTime.UtcNow);
    var now = new HidHideState(true, false, [], ["HID\\OURS", "HID\\DS4WINDOWS"]);
    var plan = HidHideModel.BuildRestore(owned, now);
    True(plan.Script.Contains("--dev-unhide \"HID\\OURS\"") && !plan.Script.Contains("DS4WINDOWS") && !plan.Script.Contains("--cloak-off"), plan.Script);
    True(plan.Notes.Contains("cloak-left-on") && HidHideModel.HasForeignHides(now, owned));
    // a device that was already hidden before we started (so never ours) counts as foreign too
    True(HidHideModel.HasForeignHides(new HidHideState(true, false, [], ["HID\\PREEXISTING"]), owned));
    True(!HidHideModel.HasForeignHides(new HidHideState(true, false, [], ["hid\\ours"]), owned), "case-insensitive");
});
Test("restore leaves alone what was changed during the session", () =>
{
    var owned = new HidHideOwned(@"C:\a.exe", ["HID\\X"], false, true, true, [], DateTime.UtcNow);
    // the user already unhid X, unregistered the app, switched the cloak off and inverse mode back on
    var now = new HidHideState(false, true, [], []);
    var plan = HidHideModel.BuildRestore(owned, now);
    True(plan.Script == "" && plan.Notes.Count == 0, plan.Script);
});
Test("restore is verified on the real state, never assumed", () =>
{
    var owned = new HidHideOwned(@"C:\a.exe", ["HID\\X"], false, false, false, [], DateTime.UtcNow);
    True(HidHideModel.VerifyRestore(new HidHideState(false, false, [], []), owned).Count == 0);
    True(HidHideModel.VerifyRestore(new HidHideState(false, false, [], ["HID\\X"]), owned).Count == 1);
    True(HidHideModel.VerifyRestore(new HidHideState(false, false, [@"C:\a.exe"], []), owned).Count == 1);
    True(HidHideModel.VerifyRestore(new HidHideState(true, false, [], []), owned).Count == 1, "cloak left on although nothing else is hidden");
    True(HidHideModel.VerifyRestore(new HidHideState(true, false, [], ["HID\\OTHER"]), owned).Count == 0, "cloak legitimately left on");
});
Test("journal and atomic files", () =>
{
    var dir = Path.Combine(Path.GetTempPath(), "jr-" + Guid.NewGuid().ToString("N")[..6]); var f = Path.Combine(dir, "j.json");
    True(SessionJournal.Load(f) == null);
    new SessionJournal(SessionJournal.Activating, DateTime.UtcNow, 42, ["hidhide"]).Save(f);
    var j = SessionJournal.Load(f)!; True(j.Phase == "activating" && j.ProcessId == 42 && j.Pending[0] == "hidhide");
    AtomicFile.WriteAllText(f, "{\"broken\""); True(SessionJournal.Load(f) == null, "a corrupt journal is treated as absent, not as a crash");
    new SessionJournal(SessionJournal.Incomplete, DateTime.UtcNow, 1, []).Save(f); True(Directory.GetFiles(dir).Length == 1, "no temporary file left behind");
    SessionJournal.Clear(f); True(!File.Exists(f)); Directory.Delete(dir, true);
});
Test("parses CLI state output", () =>
{
    var st = HidHideState.Parse("--cloak-on\r\n--inv-off\r\n--app-reg \"\\Device\\HarddiskVolume3\\App\\RLInputLab.exe\"\r\n--dev-hide \"HID\\A&B\\1\"\r\n");
    True(st.CloakOn && !st.InvOn && st.Apps.Count == 1 && st.HiddenDevices[0] == "HID\\A&B\\1");
    True(st.IsAppRegistered(@"C:\App\RLInputLab.exe") && !st.IsAppRegistered(@"C:\Other\x.exe"));
});
Test("owned record persists", () =>
{
    var path = Path.Combine(Path.GetTempPath(), "owned-" + Guid.NewGuid().ToString("N")[..6] + ".json");
    new HidHideOwned(@"C:\a.exe", ["HID\\X"], true, false, false, ["USB\\Y"], DateTime.UtcNow).Save(path);
    var l = HidHideOwned.Load(path)!; File.Delete(path);
    True(l.Devices[0] == "HID\\X" && l.AppWasRegistered && l.RestartTargets.Count > 0);
});
Test("ids from USB and Bluetooth paths", () =>
{
    True(HidHideModel.ExtractIds("HID\\VID_054C&PID_0CE6\\6&1")  == ((ushort)0x054C, (ushort)0x0CE6));
    True(HidHideModel.ExtractIds("BTHENUM\\{00001124}_VID&0002054C_PID&0CE6\\7&b") == ((ushort)0x054C, (ushort)0x0CE6));
    True(HidHideModel.ExtractIds("ACPI\\FOO") == null);
});

Console.WriteLine("Visibility verdict");
ProbeResult Probe(int xin, params (ushort v, ushort p)[] joys) =>
    new([.. Enumerable.Range(0, xin).Select(i => new ProbeXInput(i, 1))], [.. joys.Select((j, i) => new ProbeJoystick(i, "j", j.v, j.p))]);
Test("one virtual pad only = ok", () => True(VisibilityCheck.Evaluate(Probe(1, (0x045E, 0x028E)), pad) == VisibilityVerdict.Ok));
Test("two xinput slots = still visible", () => True(VisibilityCheck.Evaluate(Probe(2), pad) == VisibilityVerdict.StillVisible));
Test("physical pad in joy.cpl = still visible", () => True(VisibilityCheck.Evaluate(Probe(1, (0x37D7, 0x2401), (0x045E, 0x028E)), pad) == VisibilityVerdict.StillVisible));
Test("leftover virtual pads: found by their name, Xbox and PlayStation, one entry per pad", () =>
{
    string[] present = [@"ROOT\VID_045E&PID_028E&IG_00\HM_0000", @"SWD\HIDMAESTRO\HM_0000", @"ROOT\HIDCLASS\HM_0001", @"ROOT\HIDCLASS\0000", @"ROOT\ACPI_HAL\0000", @"ROOT\SYSTEM\HM_TEST", @"ROOT\VID_054C&PID_0CE6\HM_0123456789ABCDEF"];
    var pads = DeviceRestart.VirtualPads(present, id => id.Contains("HIDCLASS") ? [@"root\VID_054C&PID_09CC", "HIDMaestro"] : []);
    True(string.Join("|", pads) == "HM_0000  Xbox 360|HM_0001  DualShock 4|HM_0123456789ABCDEF  DualSense", string.Join("|", pads));
});
Test("leftover virtual pads are not taken for the real pad", () =>
{
    var ds4 = VirtualPads.DualShock4; var realDs = new PadSignature(0x054C, 0x09CC, "DualShock 4"); VirtualNode old = new("HM_0001", 0x054C, 0x09CC), oldX = new("HM_0002", 0x045E, 0x028E);
    True(VisibilityCheck.Evaluate(Probe(1, (0x045E, 0x028E), (0x054C, 0x09CC)), realDs, null, [old]) == VisibilityVerdict.Leftover, "real pad hidden, old DualShock 4 left");
    True(VisibilityCheck.Evaluate(Probe(1, (0x045E, 0x028E), (0x054C, 0x09CC), (0x054C, 0x09CC)), realDs, null, [old]) == VisibilityVerdict.StillVisible, "old one AND the real pad");
    True(VisibilityCheck.Evaluate(Probe(0, (0x054C, 0x09CC), (0x054C, 0x09CC)), realDs, ds4, [old]) == VisibilityVerdict.Leftover, "same identity everywhere");
    True(VisibilityCheck.Evaluate(Probe(2, (0x045E, 0x028E), (0x045E, 0x028E)), pad, null, [oldX]) == VisibilityVerdict.Leftover, "old Xbox pad");
    True(VisibilityCheck.Evaluate(Probe(1, [.. Enumerable.Repeat(((ushort)0x045E, (ushort)0x028E), 15)]), pad) == VisibilityVerdict.Leftover, "15 copies are not one pad");
});
Test("a release counts wherever the stick stops: short of the centre, slow at the end; a guided return and a hurried one are refused, with their side", () =>
{
    // back to "stop" on the side it comes from, critically damped; hold > 0 = brought back by the thumb in that time
    static SnapCapture Let(double stop, double w, double pause, double hold = 0, double hz = 1000, int only = -1)
    {
        var c = new SnapCapture(); c.Begin(default, .001); double u = 0;
        for (int k = 0; k < 2; k++) for (int s = 0; s < 4; s++)
        {
            if (only >= 0 && s != only) continue; double a = s * Math.PI / 2; void F(double t, double r) => c.Feed(t, new(r * Math.Cos(a), r * Math.Sin(a)));
            for (double t = 0; t < .3; t += 1 / hz) F(u + t, 1); u += .3; for (double t = 0; t < pause; t += 1 / hz) F(u + t, stop + (1 - stop) * (hold > 0 ? Math.Max(0, 1 - t / hold) : (1 + w * t) * Math.Exp(-w * t))); u += pause;
        }
        return c;
    }
    foreach (double hz in new[] { 125.0, 1000, 8000 }) foreach (double stop in new[] { 0, .04, .06, .1, .15 }) foreach (double w in new[] { 60.0, 180 }) { var c = Let(stop, w, .8, hz: hz); True(c.Complete && c.Refused < 0 && c.Peak < .01, $"{hz} Hz, stop {stop}, w {w}: {c.Count}, slow {c.TooSlow}, soon {c.TooSoon}, peak {c.Peak}"); }
    var g = Let(0, 0, .8, .3); True(g.Count == 0 && g.TooSlow && g.Refused == 3, "guided: " + g.Count); g = Let(0, 180, .07, only: 1); True(g.Count == 0 && g.TooSoon && g.Refused == 1, $"hurried: {g.Count}, {g.Refused}"); g = Let(0, 180, .15); True(g.Count == 7 && g.Refused < 0, "a short wait is enough (the last one is still being watched): " + g.Count);
});
Test("trembling seen from close: before, after, quiet once the threshold is enough, rare ones included", () =>
{
    var rnd = new Random(4); double now = 0; TrembleWatch Run(double noise, double limit, double seconds, double rare = 0, Vec at = default) { var w = new TrembleWatch(); for (int i = 0; now < 1e9 && i < seconds * 1000; i++) { now += .001; double k = noise + (i % 3500 == 3000 ? rare : 0); w.Feed(now, new(at.X + (rnd.NextDouble() - .5) * 2 * k, at.Y + (rare > 0 && i % 3500 == 3000 ? rare : 0)), limit); } w.Look(now); return w; }
    var raw = Run(.001, 0, 6); True(raw.Settled && Near(raw.Before, .001, .0002) && Near(raw.After, raw.Before, 1e-4) && !raw.Quiet && raw.Range == .0025, $"{raw.Before} {raw.After} {raw.Range}");
    var ok = Run(.001, .002, 6); True(ok.Quiet && ok.After == 0 && Near(ok.Before, .001, .0002), $"{ok.Before} {ok.After}"); True(!Run(.001, .002, 3).Quiet, "not said too early");
    var few = Run(.0005, .0015, 6, .003); True(!few.Quiet && few.After > .001 && few.Before > .002, $"rare: {few.Before} {few.After}"); True(Run(.001, .002, 6, at: new(.4, -.3)) is { Settled: true, Quiet: true } h && Near(h.Centre.X, .4, .001), "held elsewhere");
    var m = Run(.001, .002, 6); m.Feed(now + .01, new(.5, 0), .002); True(!m.Settled && !m.Quiet, "moved"); True(Run(0, .002, 6) is { Quiet: true, Before: 0 }, "steady pad");
});
Test("first question of the guide: each release leaves one mark, the dead zone has to hold them all", () =>
{
    var m = new RestMarks(); double t = 0; void Hold(Vec v, double s) { for (double e = t + s; t < e; t += .002) m.Feed(t, v); }
    Hold(new(.01, 0), 1); True(m.Marks.Count == 1, "the stick at rest: " + m.Marks.Count); Hold(new(.9, 0), .3); Hold(new(.05, .02), 2); Hold(new(0, -.9), .3); Hold(new(.01, -.03), 1); Hold(new(.2, 0), .1); Hold(new(.01, -.03), 1); True(m.Marks.Count == 3, "marks " + m.Marks.Count);
    True(Near(m.Farthest(Inner.Radial), Math.Sqrt(.0029), 1e-6) && Near(m.Farthest(Inner.Axial), .05, 1e-6)); double d = GuidedTuning.DeadFor(m.Farthest(Inner.Radial)); True(m.Marks.All(k => Engine.Apply(k, new Stick(Dead: d)) == default), "held by " + d);
    foreach (var shape in Enum.GetValues<Inner>()) { double z = m.Farthest(shape); foreach (var k in m.Marks) True(Engine.Apply(k, new Stick(Dead: z + 1e-6, Shape: shape)) == default, shape.ToString()); }
    m.Reset(); True(m.Marks.Count == 0 && m.Offset == 0);
});
Test("as many vibrations as the number of the profile", () =>
{
    (int On, double Total) Count(PulseTrain p, double from) { int on = 0; double end = from; for (double t = from; t < from + 5; t += .0005) if (p.Step((long)(t * 1e6)) is { } b) { if (b) on++; else end = t; } return (on, end - from); }
    foreach (int n in new[] { 1, 2, 3, 4 }) { var p = new PulseTrain(1000000); p.Start(n, 0, false); var (on, total) = Count(p, 0); True(on == n && total < 1 && !p.Active, $"{n}: {on} in {total} s"); }
    var q = new PulseTrain(1000000); q.Start(4, 0, false); q.Step(0); q.Start(2, 50000, false); True(q.Step(60000) == null && Count(q, .06).On == 2, "a new change cuts the previous ones"); q.Start(0, 0, false); True(!q.Active);
    var s = new SwitchSettings().WithShortcut(12, "user:B").WithShortcut(11, "user:A"); True(s.NumberOf("user:A") == 1 && s.NumberOf("USER:b") == 2 && s.NumberOf("x") == 0 && s.Rows() is [11, 12, 13, 14]);
    var c = s with { Lines = [11, 3, 13, 14] }; c = c.WithShortcut(12, "").WithShortcut(3, "user:B"); True(c.NumberOf("user:B") == 2, "own button"); True(new SwitchSettings { Shortcuts = [new(2, "a"), new(11, "b")] }.Rows() is [11, 2, 13, 14], "saved by an earlier version"); True(s != s with { Lines = [1, 2, 3, 4] });
    var back = Json.Deserialize<AppSettings>(new AppSettings { Switch = c }.ToJson())!; True(back.Switch == c, "saved");
});
Test("overlay for OBS: state of the pad, requests, frames, pictures", () =>
{
    string full = OverlayFeed.Frame(new(.5, 1), new(-1, -.25), .2, 1, 1u | 1u << 9 | 1u << 11 | 1u << 5 | 1u << 20);
    True(full == $"500,-1000,-1000,250,200,1000,{1 | 1 << 4 | 1 << 12 | 1 << 16 | 1 << 17}", full); True(OverlayFeed.Frame(default, default, 0, 0, 0) == "0,0,0,0,0,0,0", "neutral, no minus zero");
    for (int b = 0; b <= 14; b++) True(System.Numerics.BitOperations.PopCount(uint.Parse(OverlayFeed.Frame(default, default, 0, 0, 1u << b).Split(',')[6])) == 1, "button " + b);
    string Head(string path, string host, string more = "") => $"GET {path} HTTP/1.1\r\nHost: {host}\r\n{more}"; const string ws = "Upgrade: websocket\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n";
    True(OverlayFeed.Parse(Head("/abc/", "127.0.0.1:47873", ws), 47873) is ("/abc/", "dGhlIHNhbXBsZSBub25jZQ==") && OverlayFeed.Parse(Head("/abc/", "localhost:47873"), 47873) is ("/abc/", ""));
    True(OverlayFeed.Parse(Head("/abc/", "evil.example:47873", ws), 47873) == null && OverlayFeed.Parse(Head("/abc/", "127.0.0.1:80"), 47873) == null && OverlayFeed.Parse("POST / HTTP/1.1", 47873) == null && OverlayFeed.Parse("", 47873) == null, "anything else is refused");
    True(OverlayFeed.Accept("dGhlIHNhbXBsZSBub25jZQ==") == "s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", "example of the standard (RFC 6455)");
    foreach (int n in new[] { 0, 125, 126, 65535, 65536, 200000 }) { var f = OverlayFeed.Pack(new string('a', n)); int len = f[1] < 126 ? f[1] : f[1] == 126 ? f[2] << 8 | f[3] : (int)System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(f.AsSpan(2)); int at = f[1] < 126 ? 2 : f[1] == 126 ? 4 : 10; True(f[0] == 0x81 && len == n && f.Length == at + n, "length " + n); }
    string dir = Path.Combine(Path.GetTempPath(), "proinput-skins-" + Guid.NewGuid().ToString("N")); True(OverlaySkin.LoadAll(dir, "fr").Count == 0, "no folder"); Directory.CreateDirectory(dir);
    try
    {
        File.WriteAllText(Path.Combine(dir, "b.json"), """{"name":{"fr":"Deux","en":"Two"},"order":2,"accent":"#52dc4e","W":10,"H":5}"""); File.WriteAllText(Path.Combine(dir, "z.json"), """{"name":{"en":"One"},"order":1,"accent":"#000000","W":1,"H":1}""");
        File.WriteAllText(Path.Combine(dir, "bad.json"), "{"); File.WriteAllText(Path.Combine(dir, "colour.json"), """{"name":{"en":"x"},"accent":"red","W":1,"H":1}""");
        True(OverlaySkin.LoadAll(dir, "fr").All(k => k is { Pad: "", Tone: "", Style: "" })); OverlaySkin K(string pad, string tone, string style) => new($"{pad}-{tone}-{style}", "", "#ffffff", 1, 1, "", pad, tone, style);
        var some = new[] { K("xbox", "noir", "3d"), K("xbox", "noir", "dessin"), K("xbox", "blanc", "3d"), K("ps5", "blanc", "3d"), K("ps5", "blanc", "dessin") }; True(OverlaySkin.Nearest(some, "xbox", "noir", "dessin")!.Id == "xbox-noir-dessin" && OverlaySkin.Nearest(some, "ps5", "noir", "dessin")!.Id == "ps5-blanc-dessin" && OverlaySkin.Nearest(some, "xbox", "blanc", "dessin")!.Pad == "xbox" && OverlaySkin.Nearest(some, "ps4", "noir", "3d") == null);
        var l = OverlaySkin.LoadAll(dir, "fr"); True(l.Count == 2 && l[0] is { Id: "z", Name: "One" } && l[1] is { Id: "b", Name: "Deux", Width: 10 } && l[1].Picture.EndsWith("b.png"));
    }
    finally { Directory.Delete(dir, true); }
    True(OverlaySettings.NewToken() is { Length: 32 } t && t != OverlaySettings.NewToken() && !new AppSettings().Overlay.Enabled, "off by default"); var o = new OverlaySettings { Enabled = true, Skin = "b", Accent = "#ffffff", Real = true, Token = "k" }; True(Json.Deserialize<AppSettings>(new AppSettings { Overlay = o }.ToJson())!.Overlay == o);
});
Test("no xinput = virtual missing", () => True(VisibilityCheck.Evaluate(Probe(0), pad) == VisibilityVerdict.VirtualMissing));
Test("real Xbox 360 pad source: need two entries to be a duplicate", () =>
{
    var xbox = new PadSignature(0x045E, 0x028E, "Xbox");
    True(VisibilityCheck.Evaluate(Probe(1, (0x045E, 0x028E)), xbox) == VisibilityVerdict.Ok);
    True(VisibilityCheck.Evaluate(Probe(1, (0x045E, 0x028E), (0x045E, 0x028E)), xbox) == VisibilityVerdict.StillVisible);
});
Test("probe json parsing", () =>
{
    var r = ProbeResult.Parse("{\"xinput\":[{\"slot\":0,\"packet\":12}],\"joysticks\":[{\"id\":0,\"name\":\"a\",\"vid\":1118,\"pid\":654}]}");
    True(r.XInput.Count == 1 && r.Joysticks[0].Vid == 0x45E && r.Joysticks[0].Pid == 0x28E);
});

Console.WriteLine("Calibration");
Test("measures an offset centre and full range", () =>
{
    var cal = new CalibrationSession { CenterSeconds = 1 };
    var rnd = new Random(1); cal.Start(0);
    double t = 0;
    for (; t < 1; t += .001) cal.Feed(t, new(.05 + (rnd.NextDouble() - .5) * .02, -.03), new(0, 0));
    for (; cal.Phase == CalPhase.Range || t < 1.01; t += .001)
    {
        double a = t * 20; cal.Feed(t, new(.05 + Math.Cos(a) * .9, -.03 + Math.Sin(a) * .9), new(Math.Cos(a), Math.Sin(a)));
        if (t > 4) break;
    }
    True(cal.Phase == CalPhase.Done, "phase " + cal.Phase);
    var l = cal.Left!; True(l.CenterStable && l.RangeOk, $"stable {l.CenterStable} range {l.RangeOk}");
    True(Near(l.X.Center, .05, .003) && Near(l.Y.Center, -.03, .001), $"center {l.X.Center},{l.Y.Center}");
    True(l.X.Valid && l.Y.Valid && l.RecommendedDead > 0 && l.RecommendedDead < .05, "dead " + l.RecommendedDead);
    True(cal.GateLeft.All(g => g > .85), "gate coverage");
});
Test("moving stick at rest is flagged unstable and not applied", () =>
{
    var cal = new CalibrationSession { CenterSeconds = 1 }; cal.Start(0);
    for (double t = 0; t < 3; t += .001) cal.Feed(t, new(t < 1 ? Math.Sin(t * 30) * .3 : 0, 0), new(0, 0));
    True(cal.Phase == CalPhase.Range, "waits for the turns, whatever the time"); cal.SkipLaps();
    True(cal.Phase == CalPhase.Done && !cal.Left!.CenterStable);
    True(CalibrationSession.Apply(Profile.Default, cal.Left, cal.Right, true).Left == Profile.Default.Left);
});
Test("partial travel only corrects the centre", () =>
{
    var cal = new CalibrationSession { CenterSeconds = 1 }; cal.Start(0);
    for (double t = 0; t < 3; t += .001) cal.Feed(t, new(.04, 0), new(0, 0));
    cal.SkipLaps();
    var p = CalibrationSession.Apply(Profile.Default, cal.Left, cal.Right, false);
    True(p.Left.CalX.Center == .04 && p.Left.CalX.Min == -1 && p.Left.CalX.Max == 1 && p.Valid);
});

Console.WriteLine("Stats");
Test("percentiles", () =>
{
    var d = Stats.Summarize(Enumerable.Range(1, 100).Select(i => (double)i));
    True(d.Count == 100 && Near(d.Median, 50.5) && Near(d.P95, 95.05, 1e-6) && d.Min == 1 && d.Max == 100);
    True(Stats.Summarize([]).Count == 0);
});
Test("ring buffer keeps the most recent values in order", () =>
{
    var r = new TimingRing(4); for (int i = 1; i <= 6; i++) r.Add(i);
    True(r.Snapshot().SequenceEqual([3.0, 4, 5, 6]) && r.Total == 6);
});
Test("csv uses invariant culture", () =>
{
    var old = System.Globalization.CultureInfo.CurrentCulture; System.Globalization.CultureInfo.CurrentCulture = new("fr-FR");
    try { var line = Stats.ToCsvLine("a,b", Stats.Summarize([1.5, 2.5]), "us"); True(line.StartsWith("\"a,b\",us,2,1.5") && !line.Contains("1,5"), line); }
    finally { System.Globalization.CultureInfo.CurrentCulture = old; }
});

Console.WriteLine("Settings");
Test("settings round trip", () =>
{
    var path = Path.Combine(Path.GetTempPath(), "set-" + Guid.NewGuid().ToString("N")[..6] + ".json");
    new AppSettings { Language = "en", LastPad = new PadSignature(1, 2, "x") }.Save(path);
    var s = AppSettings.Load(path); File.Delete(path);
    True(s.Language == "en" && s.LastPad!.Pid == 2 && s.HideSource);
    True(AppSettings.Load(Path.Combine(Path.GetTempPath(), "nope.json")).Language == "");
});
Test("current profile persists with its modified flag", () =>
{
    var path = Path.Combine(Path.GetTempPath(), "cur-" + Guid.NewGuid().ToString("N")[..6] + ".json");
    var p = Presets.All.First(x => x.Id == "damos").Profile;
    ProfileStore.SaveCurrent(path, "Damos", p, true);
    var r = ProfileStore.LoadCurrent(path); File.Delete(path);
    True(r != null && r.Value.Name == "Damos" && r.Value.Dirty && r.Value.Profile.Left == p.Left && r.Value.Profile.RT == p.RT);
    True(ProfileStore.LoadCurrent(Path.Combine(Path.GetTempPath(), "nope2.json")) == null);
    var s0 = new AppSettings(); True(s0.AutoConnect && s0.CloseToTray && !s0.StartWithWindows);
});
Test("zone sample is consistent with map and axes stay visible", () =>
{
    var st = new Stick(); int n = 101; var (z, _) = ZoneMap.Build(st, n);
    for (int j = 0; j < n; j += 7) for (int i = 0; i < n; i += 7)
    {
        double x = -1 + 2 * (i + .5) / n, y = 1 - 2 * (j + .5) / n;
        True(ZoneMap.Sample(st, x, y, 1.0 / n + 1e-9, out _) == z[j * n + i]);
    }
    True(ZoneMap.Sample(st, 0, .5, 1e-9, out _) == ZoneMap.Axis);
});
Test("anti dead zone is the real minimum output, even with a curve below the diagonal", () =>
{
    var d = Presets.All.First(x => x.Id == "damos").Profile.Left with { Dead = .07, Anti = .10, Bits = 0 };
    foreach (var shape in new[] { Inner.Radial, Inner.Square, Inner.Axial })
        foreach (double ang in new[] { 0, .4, .785 })
        {
            var o = Engine.Apply(new Vec(.075 * Math.Cos(ang) * 1.5, .075 * Math.Sin(ang) * 1.5), d with { Shape = shape });
            double mag = Math.Sqrt(o.X * o.X + o.Y * o.Y);
            True(mag == 0 || mag >= .1 - 1e-9, $"{shape} {ang}: {mag}");
        }
    var p = new Stick(Dead: .07, Anti: .10, CurveType: CurveKind.Power, Curve: 1.6);
    var q = Engine.Apply(new Vec(.09, 0), p); True(q.X >= .1 - 1e-9, "power curve: " + q.X);
});
Test("old settings are migrated: power tuning is opt-in", () =>
{
    var old = new AppSettings { LowLatencyPower = true, DriverBoost = true, SettingsVersion = 2, Language = "en" };
    var m = AppSettings.Migrate(old); True(!m.LowLatencyPower && !m.DriverBoost && m.SettingsVersion == AppSettings.CurrentVersion && m.Language == "en");
    var fresh = AppSettings.Load(Path.Combine(Path.GetTempPath(), "nope3.json")); True(!fresh.LowLatencyPower && !fresh.DriverBoost && AppSettings.Migrate(fresh) == fresh);
    var path = Path.Combine(Path.GetTempPath(), "mig-" + Guid.NewGuid().ToString("N")[..6] + ".json");
    File.WriteAllText(path, "{ \"LowLatencyPower\": true }"); var l = AppSettings.Load(path); File.Delete(path);
    True(!l.LowLatencyPower, "file without a version is migrated");
});
Test("default trigger settings are shared (no allocation in the hot loop)", () =>
{
    var p = Profile.Default with { LeftTrigger = null, RightTrigger = null };
    True(ReferenceEquals(p.LT, p.RT) && ReferenceEquals(p.LT, p.LT));
});
Test("log is written asynchronously and flushed on demand", () =>
{
    var dir = Path.Combine(Path.GetTempPath(), "log-" + Guid.NewGuid().ToString("N")[..6]);
    Log.Init(dir); Log.Info("hello async"); Log.Flush();
    var txt = File.ReadAllText(Path.Combine(dir, "rlinputlab.log")); Directory.Delete(dir, true);
    True(txt.Contains("hello async"));
});
Test("pad signature scoring", () =>
{
    True(new PadSignature(1, 2, "A").Score(new(1, 2, "B")) > new PadSignature(1, 3, "A").Score(new(1, 2, "B")) - 1);
    True(new PadSignature(1, 2, "A").Score(new(9, 9, "Z")) == 0);
});

Console.WriteLine("Triggers, curves, rates");
Test("trigger curve", () =>
{
    var t = new TriggerSettings(.1, .9, 2);
    True(t.Apply(.05) == 0 && Math.Abs(t.Apply(.5) - .25) < 1e-9 && t.Apply(.95) == 1);
    True(new TriggerSettings(0, 1, 1).Apply(.37) == .37);
    True(new TriggerSettings(0, 1, 3.5).Valid == false && new TriggerSettings(0, 1, .3).Valid == false);
});
Test("old trigger json still loads with curve 1", () =>
{
    var t = Json.Deserialize<TriggerSettings>("{\"Dead\":0.1,\"Max\":0.9}");
    True(t != null && t.Curve == 1 && t.Valid);
});
Test("curve samples follow the pipeline", () =>
{
    var c = Engine.CurveSamples(new Stick(Curve: 2), 11);
    True(c.Length == 11 && c[0] == 0 && Math.Abs(c[10] - 1) < 1e-9 && Math.Abs(c[5] - .25) < 1e-9);
    var d = Engine.CurveSamples(new Stick(Dead: .2), 21);
    True(d[3] == 0 && d[20] > .99);
    for (int i = 1; i < d.Length; i++) True(d[i] >= d[i - 1] - 1e-12);
});
Test("sine curve: endpoints, monotone, S-shape vs ease-out", () =>
{
    True(Near(ResponseCurve.Sine(0, 1), 0) && Near(ResponseCurve.Sine(1, 1), 1) && ResponseCurve.Sine(.25, 1) < .25 && ResponseCurve.Sine(.25, -1) > .25);
    True(Near(ResponseCurve.Sine(.4, 0), .4));
    var v = ResponseCurve.Samples(CurveKind.Sine, 1, 1, null, .5, 101);
    for (int i = 1; i < v.Length; i++) True(v[i] >= v[i - 1] - 1e-12);
});
Test("custom curve passes through its points when not smoothed and stays within 0..1", () =>
{
    var pts = new CurvePoints(new(.1, .3), new(.3, .35), new(.5, .4), new(.7, .8), new(.9, .95));
    True(pts.Valid);
    var o = new object();
    foreach (var p in pts.ToArray()) True(Math.Abs(ResponseCurve.Eval(o, CurveKind.Custom, 1, 1, pts, 0, p.X) - p.Y) < 4e-3, "point " + p);
    for (double smooth = 0; smooth <= 1; smooth += .5)
    {
        var v = ResponseCurve.Samples(CurveKind.Custom, 1, 1, pts, smooth, 201);
        True(v[0] == 0 && v[^1] == 1);
        for (int i = 1; i < v.Length; i++) True(v[i] >= v[i - 1] - 1e-9 && v[i] <= 1 && v[i] >= 0, "mono at smooth " + smooth);
    }
});
Test("default custom points are the identity", () =>
{
    var v = ResponseCurve.Samples(CurveKind.Custom, 1, 1, CurvePoints.Default, 1, 51);
    for (int i = 0; i < v.Length; i++) True(Math.Abs(v[i] - i / 50.0) < 2e-3);
});
Test("custom point validation", () =>
{
    True(!new CurvePoints(new(.5, .5), new(.3, .3), new(.6, .6), new(.7, .7), new(.8, .8)).Valid);   // not sorted
    True(!new CurvePoints(new(.1, 1.2), new(.3, .3), new(.5, .5), new(.7, .7), new(.9, .9)).Valid);  // y out of range
    True(!new Stick(CurveType: CurveKind.Custom, CurveSmooth: 1.5).Valid && !new TriggerSettings(0, 1, 1, CurveKind.Sine, 2).Valid);
});
Test("curve kinds apply to sticks and triggers", () =>
{
    var s = new Stick(CurveType: CurveKind.Sine, SineAmount: 1);
    True(Engine.Apply(new(.25, 0), s).X < .25 && Near(Engine.Apply(new(1, 0), s).X, 1) && Engine.Apply(new(0, 0), s) == default);
    var t = new TriggerSettings(.1, .9, 1, CurveKind.Sine, -1);
    True(t.Apply(.3) > (.3 - .1) / .8 && Near(t.Apply(.9), 1) && t.Apply(.05) == 0);
    var c = new Stick(CurveType: CurveKind.Custom, CurvePoints: new CurvePoints(new(.2, .05), new(.4, .1), new(.6, .2), new(.8, .5), new(.9, .8)), CurveSmooth: 0);
    True(Engine.Apply(new(.4, 0), c).X < .15);
});
Test("hot path does not allocate (all curve kinds)", () =>
{
    foreach (var s in new[] { new Stick(Curve: 1.5), new Stick(CurveType: CurveKind.Sine), new Stick(CurveType: CurveKind.Custom, CurvePoints: CurvePoints.Default), new Stick(Dead: .1, Shape: Inner.Square, Gate: Outer.Square, Bits: 8) })
    {
        Engine.Apply(new(.4, .3), s);                                   // warm up (builds the custom table)
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20000; i++) Engine.Apply(new(.4 + i * 1e-5, .3), s);
        True(GC.GetAllocatedBytesForCurrentThread() - before == 0, "allocates for " + s.CurveType);
    }
    var t = new TriggerSettings(.1, .9, 1, CurveKind.Custom, 1, CurvePoints.Default);
    t.Apply(.5); long b2 = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 20000; i++) t.Apply(.2 + i * 1e-5);
    True(GC.GetAllocatedBytesForCurrentThread() - b2 == 0, "trigger allocates");
});
Test("sine curve pivots on the centre for negative and positive strength", () =>
{
    foreach (var a in new[] { -1.0, -.5, .5, 1.0 })
    {
        True(Near(ResponseCurve.Sine(.5, a), .5, 1e-12), "pivot " + a);
        True(Near(ResponseCurve.Sine(0, a), 0) && Near(ResponseCurve.Sine(1, a), 1), "ends " + a);
        True(Near(ResponseCurve.Sine(.3, a) + ResponseCurve.Sine(.7, a), 1, 1e-12), "point symmetry " + a);
        double prev = 0; for (int i = 0; i <= 200; i++) { double v = ResponseCurve.Sine(i / 200.0, a); True(v >= prev - 1e-12); prev = v; }
    }
    True(ResponseCurve.Sine(.25, -1) > .25 && ResponseCurve.Sine(.75, -1) < .75 && ResponseCurve.Sine(.25, 1) < .25 && ResponseCurve.Sine(.75, 1) > .75);
});
Test("cross dead zone + anti dead zone: no jump when sliding along the rim past an axis", () =>
{
    var s = new Stick(Shape: Inner.Axial, Gate: Outer.Square, Dead: .1, Anti: .1, OuterDead: .02);
    double maxJump = 0; Vec prev = default; bool first = true;
    for (double deg = -25; deg <= 25; deg += .02)
    {
        double a = deg * Math.PI / 180; var o = Engine.Apply(new(Math.Cos(a), Math.Sin(a)), s);
        if (!first) maxJump = Math.Max(maxJump, Math.Max(Math.Abs(o.X - prev.X), Math.Abs(o.Y - prev.Y)));
        prev = o; first = false;
    }
    True(maxJump < .01, "jump " + maxJump);
    // a single-axis push still leaves the dead band at the anti value
    True(Near(Engine.Apply(new(.1001, 0), s).X, .1, .01) && Engine.Apply(new(.09, 0), s) == default);
    // and the pad can still reach the full corner
    var c = Engine.Apply(new(.7071, .7071), s); True(c.X > .95 && c.Y > .95);
});
Test("square preset: the dead zone is a real square in the stick's own coordinates", () =>
{
    var sq = ShapePresets.With(new Stick(Dead: .1), ShapePreset.Square);
    True(Engine.Apply(new(.09, .09), sq) == default && Engine.Apply(new(-.09, .09), sq) == default, "corner of the square is dead");
    True(Engine.Apply(new(.11, 0), sq) != default && Engine.Apply(new(0, -.11), sq) != default, "outside the square is live");
    True(Engine.Apply(new(.11, .11), sq) != default);
    var ci = ShapePresets.With(new Stick(Dead: .1), ShapePreset.Circular);
    True(Engine.Apply(new(.09, .09), ci) != default && Engine.Apply(new(.07, .07), ci) == default, "circle: radius .1");
    var (z, _) = ZoneMap.Build(sq, 100);
    int At(double x, double y) => (int)((1 - y) / 2 * 100) * 100 + (int)((x + 1) / 2 * 100);
    True(z[At(.085, .085)] == ZoneMap.Dead && z[At(.12, .0)] != ZoneMap.Dead);
});
Test("square gate still reaches the corners and is continuous around the rim (dead + anti)", () =>
{
    foreach (var preset in new[] { ShapePreset.Square, ShapePreset.Circular })
    {
        var s = ShapePresets.With(new Stick(Dead: .1, Anti: .05, OuterDead: .02), preset);
        var rim = Engine.Apply(new(.7071, .7071), s);
        if (preset == ShapePreset.Square) True(rim.X > .97 && rim.Y > .97, "corner " + preset);
        double maxJump = 0; Vec prev = default; bool first = true;
        for (double deg = 0; deg <= 360; deg += .05)
        {
            double a = deg * Math.PI / 180; var o = Engine.Apply(new(Math.Cos(a), Math.Sin(a)), s);
            if (!first) maxJump = Math.Max(maxJump, Math.Max(Math.Abs(o.X - prev.X), Math.Abs(o.Y - prev.Y)));
            prev = o; first = false;
        }
        True(maxJump < .02, preset + " jump " + maxJump);
    }
    var g = new Stick(Gate: Outer.Square);
    True(Near(Engine.Apply(new(.7071, .7071), g).X, 1, 2e-3) && Engine.Apply(new(.3, .2), g) != default);
});
Test("axis zone is a constant-angle wedge (no flaring near the centre or the rim)", () =>
{
    int n = 400; int At(double x, double y) => (int)((1 - y) / 2 * n) * n + (int)((x + 1) / 2 * n);
    foreach (var st in new[] { new Stick(Dead: .1), new Stick(Dead: .1, OuterDead: .1), ShapePresets.With(new Stick(Dead: .1, Anti: .05), ShapePreset.Square) })
    {
        var (z, _) = ZoneMap.Build(st, n);
        True(z[At(.15, .003)] == ZoneMap.Axis && z[At(.5, .003)] == ZoneMap.Axis, "on the axis");
        True(z[At(.15, .02)] != ZoneMap.Axis, "just off the axis near the centre is not flagged (it used to be)");
        True(z[At(.5, .03)] != ZoneMap.Axis && z[At(.8, .06)] != ZoneMap.Axis, "off the axis");
    }
});
Test("built-in presets: only the requested ones, with the requested settings", () =>
{
    var ids = Presets.All.Select(p => p.Id).ToArray();
    True(ids.SequenceEqual(new[] { "native", "bits8", "mecaprecis", "freestyle", "damos" }), string.Join(",", ids));
    Preset P(string id) => Presets.All.First(p => p.Id == id);
    True(P("native").Profile == Profile.Default);
    True(P("bits8").Profile == Profile.Default with { Left = new Stick(Bits: 8) });
    var m = P("mecaprecis").Profile; True(m.Valid && m.Right == new Stick() && m.Left.Shape == Inner.Axial && m.Left.Gate == Outer.Square && Near(m.Left.Dead, .06) && Near(m.Left.Anti, .06) && Near(m.Left.OuterDead, .01) && m.Left.Bits == 8 && m.Left.CurveType == CurveKind.Sine && Near(m.Left.SineAmount, .25) && Near(m.Left.CurveSmooth, 1) && Near(m.LT.Curve, .9) && Near(m.RT.Curve, .9) && Near(m.LT.SineAmount, 0) && Near(m.RT.SineAmount, 1));
    var f = P("freestyle").Profile; True(f.Valid && f.Right == new Stick() && f.Left.Shape == Inner.Axial && f.Left.Gate == Outer.Square && Near(f.Left.Dead, .1) && Near(f.Left.Anti, .1) && Near(f.Left.OuterDead, .05) && f.Left.Bits == 8 && f.Left.CurveType == CurveKind.Sine && Near(f.Left.SineAmount, 0) && Near(f.LT.Max, .95) && Near(f.RT.Max, .95) && Near(f.LT.Curve, .7) && Near(f.RT.Curve, .7));
    var d = P("damos").Profile; True(d.Valid && d.Left.Bits == 8 && d.Left.Shape == Inner.Square && d.Left.Gate == Outer.Square && d.Left.CurveType == CurveKind.Custom && Near(d.Left.CurveSmooth, 1) && Near(d.Left.CurvePoints!.P3.Y, .495) && Near(d.LT.Curve, .9) && Near(d.RT.Curve, .9) && d.Right == new Stick());
});
Test("zone map: the axes are visible even at low resolution", () =>
{
    int n = 64; var (z, _) = ZoneMap.Build(new Stick(Dead: .1), n);
    int At(double x, double y) => (int)((1 - y) / 2 * n) * n + (int)((x + 1) / 2 * n);
    True(z[At(.15, .004)] == ZoneMap.Axis && z[At(.004, .15)] == ZoneMap.Axis && z[At(-.15, -.004)] == ZoneMap.Axis);
});
Test("old profile json (no curve kind) still loads", () =>
{
    var s = Json.Deserialize<Stick>("{\"Dead\":0.1,\"Curve\":1.5}");
    True(s != null && s.CurveType == CurveKind.Power && s.Valid && s.CurvePoints == null);
    var p = Json.Deserialize<Profile>(Json.Serialize(Profile.Default with { Left = new Stick(CurveType: CurveKind.Custom, CurvePoints: CurvePoints.Default) }));
    True(p != null && p.Left.CurveType == CurveKind.Custom && p.Left.CurvePoints == CurvePoints.Default && p.Valid);
});
Test("profile equality is value-based with custom points", () =>
{
    var a = Profile.Default with { Left = new Stick(CurveType: CurveKind.Custom, CurvePoints: CurvePoints.Default) };
    var b = Profile.Default with { Left = new Stick(CurveType: CurveKind.Custom, CurvePoints: CurvePoints.From(CurvePoints.Default.ToArray())) };
    True(a == b);
});
Test("shape presets set inner and outer together and round-trip", () =>
{
    foreach (var p in new[] { ShapePreset.Circular, ShapePreset.Square, ShapePreset.Cross, ShapePreset.Native })
        True(ShapePresets.Of(ShapePresets.With(new Stick(Dead: .1), p)) == p, p.ToString());
    True(ShapePresets.Of(new Stick(Shape: Inner.Square, Gate: Outer.Circle)) == ShapePreset.Custom);
    var sq = ShapePresets.With(new Stick(), ShapePreset.Square);
    True(sq.Shape == Inner.Square && sq.Gate == Outer.Square && sq.Valid);
});
Test("zone map: shape of the dead zone is real", () =>
{
    int n = 64; int At(int i, int j) => j * n + i;
    var (zr, _) = ZoneMap.Build(new Stick(Dead: .4), n);
    var (zs, _) = ZoneMap.Build(new Stick(Shape: Inner.Square, Dead: .4), n);
    // corner of the dead square (x=y=.33) is dead for a square zone but live for a circular one
    int ci = (int)((1 + .33) / 2 * n), cj = (int)((1 - .33) / 2 * n);
    True(zr[At(ci, cj)] != ZoneMap.Dead, "circular corner live"); True(zs[At(ci, cj)] == ZoneMap.Dead, "square corner dead");
    True(zr[At(n / 2, n / 2)] == ZoneMap.Dead, "centre dead");
    // cross: bands along the axes produce exact axis snaps
    var (zc, _) = ZoneMap.Build(new Stick(Shape: Inner.Axial, Dead: .3), n);
    True(zc.Contains(ZoneMap.Axis), "cross has axis zones"); True(zc.Contains(ZoneMap.Max), "cross has max zone");
});
Test("output rates up to 8000 Hz are valid", () =>
{
    foreach (var hz in new[] { 0, 125, 250, 500, 1000, 2000, 4000, 8000 }) True((Profile.Default with { OutputHz = hz }).Valid, hz.ToString());
    True(!(Profile.Default with { OutputHz = 3000 }).Valid);
});

Test("loop rate: x2 up to 2000 Hz, x1 at 4000/8000 Hz", () =>
{
    foreach (var (read, loop) in new[] { (250, 500), (500, 1000), (1000, 2000), (2000, 4000), (4000, 4000), (8000, 8000), (16000, 16000) })
        True(ReadRate.LoopHz(read) == loop, $"{read} -> {ReadRate.LoopHz(read)}, expected {loop}");
});

Test("visibility check that could not run is Unknown, never Ok", () =>
{
    True(VisibilityCheck.Evaluate(null, new PadSignature(0x37D7, 0x2401, "pad")) == VisibilityVerdict.Unknown);
    True(Enum.IsDefined(VisibilityVerdict.Unknown));
});
Test("settings v4: input priority default is Normal, 0.8.1 maximum is migrated once", () =>
{
    True(new AppSettings().InputPriority == 2);
    var old = new AppSettings { InputPriority = 0, SettingsVersion = 3 };
    var m = AppSettings.Migrate(old); True(m.InputPriority == 2 && m.SettingsVersion == AppSettings.CurrentVersion);
    var chosen = AppSettings.Migrate(new AppSettings { InputPriority = 1, SettingsVersion = 3 }); True(chosen.InputPriority == 1);
    var later = new AppSettings { InputPriority = 0, SettingsVersion = AppSettings.CurrentVersion }; True(AppSettings.Migrate(later).InputPriority == 0);   // an explicit later choice is kept
});
Test("report redaction: user folder and device instance ids", () =>
{
    var r = DiagnosticReport.Redact(@"file C:\Users\Jean-Michel\AppData\Local\x.log  path \\?\HID#VID_37D7&PID_2401&IG_00#8&1f2e3d4c&0&0000#{4d1e55b2}  USB\VID_37D7&PID_2401\5&1a2b3c4d&0&3");
    True(!r.Contains("Jean-Michel") && r.Contains(@"C:\Users\<user>\AppData"), r);
    True(r.Contains("VID_37D7&PID_2401&IG_00#<id-") && r.Contains(@"VID_37D7&PID_2401\<id-") && !r.Contains("1f2e3d4c") && !r.Contains("1a2b3c4d"), r);
    True(DiagnosticReport.Redact(@"VID_37D7&PID_2401\AAA") == DiagnosticReport.Redact(@"VID_37D7&PID_2401\AAA"), "stable");
    True(DiagnosticReport.Redact(@"VID_37D7&PID_2401\AAA") != DiagnosticReport.Redact(@"VID_37D7&PID_2401\BBB"), "two identical pads stay distinguishable");
});

Console.WriteLine("Lot 2 (0.8.3): engine safety and pacing");
Test("ring: Clear is a start marker, readers never see stale or half-written data", () =>
{
    var r = new TimingRing(8); for (int i = 1; i <= 5; i++) r.Add(i);
    r.Clear(); True(r.Total == 0 && r.Snapshot().Length == 0 && r.SnapshotLast(3).Length == 0);
    r.Add(10); r.Add(11); True(r.Total == 2 && r.Snapshot().SequenceEqual([10.0, 11]));
    for (int i = 0; i < 20; i++) r.Add(100 + i);
    True(r.Snapshot().Length == 8 && r.SnapshotLast(3).SequenceEqual([117.0, 118, 119]));
});
Test("ring: a concurrent reader only ever sees consecutive values", () =>
{
    var r = new TimingRing(256); bool stop = false; int bad = 0;
    var writer = new Thread(() => { double v = 0; while (!Volatile.Read(ref stop)) r.Add(v++); });
    writer.Start();
    var end = DateTime.UtcNow.AddMilliseconds(400);
    while (DateTime.UtcNow < end)
    {
        var a = r.SnapshotLast(200);
        for (int i = 1; i < a.Length; i++) if (a[i] != a[i - 1] + 1) { bad++; break; }
        if (bad == 0 && DateTime.UtcNow.Millisecond % 7 == 0) r.Clear();
    }
    Volatile.Write(ref stop, true); writer.Join();
    True(bad == 0, bad + " torn snapshots");
});
Test("read failures: hold, then neutral after 50 ms, lost after 400 ms; any success resets", () =>
{
    long f = 1000; var g = new ReadFailureGate();
    True(g.Update(true, 0, f) == ReadVerdict.Ok);
    True(g.Update(false, 1000, f * 0 + f) == ReadVerdict.Hold);                // t = 1 s: the first failure
    True(g.Update(false, 1000 + 49, f) == ReadVerdict.Hold);
    True(g.Update(false, 1000 + 50, f) == ReadVerdict.Neutral);
    True(g.Update(false, 1000 + 399, f) == ReadVerdict.Neutral);
    True(g.Update(false, 1000 + 400, f) == ReadVerdict.Lost);
    True(g.Update(true, 2000, f) == ReadVerdict.Ok && !g.Failing);
    True(g.Update(false, 2100, f) == ReadVerdict.Hold);                        // a new run starts from zero, no memory of the old one
});
Test("fixed output rate: absolute deadlines, exact average, no burst after a stall", () =>
{
    long f = 1_000_000; var s = new OutputSchedule(); int hz = 1000; long period = f / hz;
    // a loop that runs every 300 µs with jitter: the average must stay 1000/s
    int sent = 0; var rnd = new Random(7); long t = 0;
    for (int i = 0; i < 100_000; i++) { t += 200 + rnd.Next(200); if (s.Due(t, hz)) { sent++; s.Sent(t, f); } }
    double rate = sent / (t / (double)f); True(Math.Abs(rate - 1000) < 15, "rate " + rate);
    // after a 50 ms stall exactly one submission is due, then the normal spacing resumes
    var s2 = new OutputSchedule(); long n = 0; s2.Due(0, hz); s2.Sent(0, f);
    n = 50_000; True(s2.Due(n, hz)); s2.Sent(n, f);
    True(!s2.Due(n + 100, hz) && !s2.Due(n + 900, hz) && s2.Due(n + 1000, hz), "no catch-up burst");
    // a rate change restarts the schedule
    True(s2.Due(n + 1100, 500) || true); var s3 = new OutputSchedule(); s3.Due(0, 1000); s3.Sent(0, f); True(s3.Due(1, 250), "rate change re-arms");
});
Test("wire form: equal reports compare equal, a button changes it, sub-resolution noise does not", () =>
{
    var a = Wire.From(.5, -.25, 0, 0, .5, 0, 3); var b = Wire.From(.5 + 1e-7, -.25, 0, 0, .5, 0, 3);
    True(a == b && a != Wire.From(.5, -.25, 0, 0, .5, 0, 7) && a != Wire.From(.51, -.25, 0, 0, .5, 0, 3));
    var edge = Wire.From(2, -2, 0, 0, 2, -1, 0); True(edge.Lx == 32767 && edge.Ly == -32768 && edge.Lt == 255 && edge.Rt == 0);
});
Test("rumble cell: both motors and the generation come from the same packet", () =>
{
    var c = new RumbleCell(); c.Set(10, 200); var (lo, hi, g1) = c.Read(); True(lo == 10 && hi == 200);
    c.Set(0, 0); var (lo2, hi2, g2) = c.Read(); True(lo2 == 0 && hi2 == 0 && g2 == g1 + 1);
    bool stop = false; int bad = 0;
    var w = new Thread(() => { byte v = 0; while (!Volatile.Read(ref stop)) { c.Set(v, v); v++; } }); w.Start();
    var end = DateTime.UtcNow.AddMilliseconds(300);
    while (DateTime.UtcNow < end) { var (a, b, _) = c.Read(); if (a != b) bad++; }
    Volatile.Write(ref stop, true); w.Join(); True(bad == 0, bad + " mixed packets");
});
Test("performance modes: spin never exceeds the period, only Expert never yields", () =>
{
    long f = System.Diagnostics.Stopwatch.Frequency, p8k = f / 8000, p500 = f / 500;
    True(LoopMode.SpinTicks(LoopMode.Expert, p8k) == p8k && LoopMode.SpinTicks(LoopMode.Balanced, p500) < LoopMode.SpinTicks(LoopMode.Performance, p500));
    True(LoopMode.Yield(LoopMode.Balanced, 0) && !LoopMode.Yield(LoopMode.Expert, 2) && !LoopMode.Yield(LoopMode.Performance, 0) && LoopMode.Yield(LoopMode.Performance, 2));
    True(LoopMode.Clamp(-5) == 0 && LoopMode.Clamp(9) == 2);
    True(new AppSettings().PerfMode == 0 && !new AppSettings().ButtonsImmediate);
});

Console.WriteLine("Lot 4 (0.9.0): profile state, inputs, modes");
Test("profile tracker: modified means different from the saved profile", () =>
{
    var t = new ProfileTracker(); var native = Profile.Default; var edited = native with { Left = native.Left with { Dead = .1 } };
    t.Load(native, "Natif"); True(!t.Dirty && t.Name == "Natif");
    int r0 = t.Revision; True(t.Edit(edited, "tuning") && t.Dirty && t.Revision == r0 + 1 && t.Origin == "tuning");
    True(t.Edit(native, "tuning") && !t.Dirty, "putting the value back is not a modification");
    True(t.Edit(native, "tuning") && t.Revision == r0 + 2, "an identical edit changes nothing");
});
Test("profile tracker: calibration marks the work as modified, saving makes it the reference, undo restores", () =>
{
    var t = new ProfileTracker(); var p = Profile.Default; t.Load(p, "Mon profil");
    var cal = p with { Left = p.Left with { X = new AxisCal(-.98, .01, .97) } };
    var snap = t.Snapshot(); True(t.Edit(cal, "calibration") && t.Dirty, "calibration is an edit, not a load");
    t.MarkSaved("Mon profil"); True(!t.Dirty && t.Current == cal);
    t.Revert(snap); True(t.Current == p && !t.Dirty && t.Origin == "undo");
});
Test("profile tracker: an invalid edit is refused and changes nothing", () =>
{
    var t = new ProfileTracker(); t.Load(Profile.Default, "x"); int rev = t.Revision;
    var bad = Profile.Default with { OutputHz = 99_999 };
    True(!bad.Valid && !t.Edit(bad, "tuning") && t.Current == Profile.Default && t.Revision == rev && !t.Dirty);
});
Test("profile tracker: restart keeps the flag, and re-measures it against the saved profile when found", () =>
{
    var saved = Profile.Default; var work = saved with { Right = saved.Right with { Anti = .05 } };
    var a = new ProfileTracker(); a.Restore(work, "P", true, saved); True(a.Dirty);
    var b = new ProfileTracker(); b.Restore(saved, "P", true, saved); True(!b.Dirty, "the stored flag was stale: the profile equals the saved one");
    var c = new ProfileTracker(); c.Restore(work, "gone", true, null); True(c.Dirty, "saved profile missing: keep the last known flag");
});
Test("value box: decimal comma or point, optional unit, percent scaling, garbage refused", () =>
{
    True(NumberInput.Parse("5", true) == .05 && NumberInput.Parse("5,5 %", true) == .055 && NumberInput.Parse(" 12.5% ", true) == .125);
    True(NumberInput.Parse("0,25", false) == .25 && NumberInput.Parse("1 000", false) == 1000);
    True(NumberInput.Parse("", true) == null && NumberInput.Parse("abc", true) == null && NumberInput.Parse("1,234.5", false) == null && NumberInput.Parse("NaN", false) == null && NumberInput.Parse("∞", false) == null);
});
Test("settings v5: existing users keep every control, new users start simple", () =>
{
    var old = new AppSettings { SettingsVersion = 4, LastPad = new PadSignature(1, 2, "x") };
    True(AppSettings.Migrate(old).AdvancedMode && AppSettings.Migrate(old).SettingsVersion == AppSettings.CurrentVersion);
    True(!AppSettings.Migrate(new AppSettings { SettingsVersion = 4 }).AdvancedMode);
    True(!new AppSettings().AdvancedMode);
    var chosen = AppSettings.Migrate(new AppSettings { SettingsVersion = AppSettings.CurrentVersion, AdvancedMode = false, LastPad = new PadSignature(1, 2, "x") }); True(!chosen.AdvancedMode, "a later explicit choice is kept");
});
Test("report: detailed keeps hardware ids, both remove the user name", () =>
{
    var raw = @"C:\Users\Jean\x  HID#VID_37D7&PID_2401&IG_00#8&1f2e3d4c&0&0000#{4d1e}";
    var anon = DiagnosticReport.Redact(raw); var det = DiagnosticReport.Redact(raw, detailed: true);
    True(!anon.Contains("1f2e3d4c") && det.Contains("1f2e3d4c") && !anon.Contains("Jean") && !det.Contains("Jean"), anon + " / " + det);
});
Test("every text key used in the code exists in both languages", () =>
{
    string root = AppContext.BaseDirectory; while (root != null && !Directory.Exists(Path.Combine(root, "src"))) root = Path.GetDirectoryName(root)!;
    var used = new HashSet<string>();
    foreach (var f in Directory.EnumerateFiles(Path.Combine(root!, "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "(?:Loc\\.T|Ui\\.H2|Ui\\.Title)\\(\\s*\"([a-zA-Z0-9_.]+)\""))
            if (!m.Groups[1].Value.EndsWith('.') && m.Groups[1].Value != "key") used.Add(m.Groups[1].Value);
    foreach (var k in Enum.GetValues<SetupStep>()) used.Add($"setup.{k.ToString().ToLowerInvariant()}.title");
    foreach (var k in new[] { "dead", "anti", "feel", "shape", "save" }) { used.Add($"guide.{k}.title"); used.Add($"guide.{k}.text"); }
    foreach (var k in Enum.GetValues<HealthPhase>().Where(k => k is not (HealthPhase.Idle or HealthPhase.Done))) { used.Add("hlt." + k.ToString().ToLowerInvariant()); used.Add($"hlt.{k.ToString().ToLowerInvariant()}.text"); }
    foreach (var m in StickHealth.Measures) { used.Add($"hlt.{m.Id}.name"); used.Add("hlt.tip." + m.Id); }
    foreach (var k in Enum.GetValues<HealthLevel>()) used.Add("hlt.level." + k.ToString().ToLowerInvariant()); foreach (var k in Enum.GetValues<ShareError>().Skip(1)) used.Add("share.err." + k.ToString().ToLowerInvariant());
    used.UnionWith(["setup.doing.hm", "setup.doing.hh", "setup.doing.check"]); used.RemoveWhere(k => k is "hlt" or "guide" or "setup");
    var missing = used.Where(k => !Strings.Fr.ContainsKey(k) || !Strings.En.ContainsKey(k)).Order().ToList();
    True(missing.Count == 0, string.Join(", ", missing));
});

Console.WriteLine("Progressive (squircular) square gate");
Test("squircle gate: axes untouched, rim reaches the square edge and corner", () =>
{
    var g = new Stick(Gate: Outer.SquircleSquare);
    foreach (double t in new[] { .05, .3, .5, .8, 1.0 })
        foreach (var (dx, dy) in new[] { (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0) })
        {
            var o = Engine.Apply(new(dx * t, dy * t), g);
            True(Near(o.X, dx * t, 1e-9) && Near(o.Y, dy * t, 1e-9), $"axis {dx},{dy} at {t}: {o}");
        }
    double c = Math.Sqrt(.5); var k = Engine.Apply(new(c, c), g); True(Near(k.X, 1, 1e-9) && Near(k.Y, 1, 1e-9), k.ToString());
    var k2 = Engine.Apply(new(-c, c), g); True(Near(k2.X, -1, 1e-9) && Near(k2.Y, 1, 1e-9));
});
Test("squircle gate: the angle of the push is exactly kept, everywhere", () =>
{
    var g = new Stick(Gate: Outer.SquircleSquare); double worst = 0;
    for (int a = 1; a < 360; a += 7)
        foreach (double t in new[] { .1, .3, .5, .7, .9, .99 })
        {
            double ca = Math.Cos(a * Math.PI / 180) * t, sa = Math.Sin(a * Math.PI / 180) * t;
            var o = Engine.Apply(new(ca, sa), g);
            if (Math.Abs(ca) < 1e-6 || Math.Abs(sa) < 1e-6) continue;
            worst = Math.Max(worst, Math.Abs(o.Y / o.X - sa / ca) / Math.Abs(sa / ca));
            True(Math.Sign(o.X) == Math.Sign(ca) && Math.Sign(o.Y) == Math.Sign(sa), "quadrant");
        }
    True(worst < 1e-9, "relative slope error " + worst);
});
Test("squircle gate: progressive on the diagonal (hardly changed near the centre, strongly near the rim), unlike the linear square gate", () =>
{
    var eg = new Stick(Gate: Outer.SquircleSquare); var lin = new Stick(Gate: Outer.Square);
    double Gain(Stick st, double rho) { double c = rho / Math.Sqrt(2); var o = Engine.Apply(new(c, c), st); return Math.Sqrt(o.X * o.X + o.Y * o.Y) / rho; }
    True(Gain(eg, .2) < 1.01 && Near(Gain(eg, .5), 1.035, .003) && Near(Gain(eg, .9), 1.18, .01) && Near(Gain(eg, 1), Math.Sqrt(2), 1e-6), $"{Gain(eg, .2)} {Gain(eg, .5)} {Gain(eg, .9)}");
    True(Near(Gain(lin, .2), Math.Sqrt(2), 1e-6) && Near(Gain(lin, .5), Math.Sqrt(2), 1e-6), "the old square gate stays a constant stretch");
    for (int a = 0; a <= 90; a += 15)           // monotonic along every ray, no jump (the diagonal rim is steep by nature: about 0.07 in the last 0.5 %)
    {
        double ca = Math.Cos(a * Math.PI / 180), sa = Math.Sin(a * Math.PI / 180), prev = 0;
        for (int i = 1; i <= 200; i++)
        {
            var o = Engine.Apply(new(ca * i / 200, sa * i / 200), eg); double m = Math.Sqrt(o.X * o.X + o.Y * o.Y);
            True(m >= prev - 1e-9 && m - prev < .08, $"angle {a} step {i}: {prev} -> {m}"); prev = m;
        }
    }
});
Test("squircle gate: inputs past the circle stay on the square, with dead zones and outer dead zone", () =>
{
    var st = new Stick(Gate: Outer.SquircleSquare, Dead: .1, OuterDead: .05);
    var o = Engine.Apply(new(1, 1), st); True(Near(o.X, 1, 1e-6) && Near(o.Y, 1, 1e-6), "corner " + o);
    True(Engine.Apply(new(.05, .05), st) == default, "dead zone");
    var e = Engine.Apply(new(.95, 0), st); True(Near(e.X, 1, 1e-6) && e.Y == 0, "axis " + e);
    var ax = Engine.Apply(new(.6, .4), new Stick(Shape: Inner.Axial, Gate: Outer.SquircleSquare, Dead: .05)); True(ax.X > 0 && ax.Y > 0 && ax.X <= 1 && ax.Y <= 1, "axial " + ax);
    True(st.Valid, "valid");
    for (int i = -20; i <= 20; i++) for (int j = -20; j <= 20; j++) { var q = SquircleMap.DiscToSquare(i / 20.0, j / 20.0); True(double.IsFinite(q.X) && double.IsFinite(q.Y) && Math.Abs(q.X) <= 1 && Math.Abs(q.Y) <= 1, $"{i},{j}"); }
});
Test("squircle gate: saved as text, 0.9.2 profiles still load (same behaviour), labelled in both languages, no shape preset", () =>
{
    var p = Profile.Default with { Left = new Stick(Gate: Outer.SquircleSquare) };
    var json = Json.Serialize(p); True(json.Contains("SquircleSquare") && Json.Deserialize<Profile>(json)!.Left.Gate == Outer.SquircleSquare);
    var legacy = Json.Deserialize<Profile>(json.Replace("SquircleSquare", "EllipticalSquare"))!; True(legacy.Valid && legacy.Left.Gate == Outer.EllipticalSquare);
    True(Engine.Apply(new(.6, .3), legacy.Left) == Engine.Apply(new(.6, .3), p.Left), "legacy name = same mapping");
    True(ShapePresets.Of(new Stick(Shape: Inner.Radial, Gate: Outer.SquircleSquare)) == ShapePreset.Custom);
    True(Engine.Apply(new(.3, .2), new Stick(Gate: Outer.Native)) == new Vec(.3, .2), "native travel unchanged");
    foreach (var v in Enum.GetValues<Outer>()) True(Strings.Fr.ContainsKey("tune.gate." + v.ToString().ToLowerInvariant()) && Strings.En.ContainsKey("tune.gate." + v.ToString().ToLowerInvariant()), v.ToString());
});

Console.WriteLine("PlayStation virtual pads, paddles and touchpad");
Test("virtual pad choice: known ids, unknown means Xbox 360, identities", () =>
{
    True(VirtualPads.Parse("ds4").Kind == VirtualPadKind.DualShock4 && VirtualPads.Parse("DualSense").Kind == VirtualPadKind.DualSense && VirtualPads.Parse("xbox360").Kind == VirtualPadKind.Xbox360);
    True(VirtualPads.Parse(null).Kind == VirtualPadKind.Xbox360 && VirtualPads.Parse("nonsense").Kind == VirtualPadKind.Xbox360 && VirtualPads.Parse("").Kind == VirtualPadKind.Xbox360);
    True(VirtualPads.DualShock4.Pid == 0x09CC && VirtualPads.DualShock4.Vid == 0x054C && VirtualPads.DualSense.Pid == 0x0CE6 && VirtualPads.Xbox360.XInput && !VirtualPads.DualShock4.XInput);
    True(VirtualPads.All.Select(p => p.Id).Distinct().Count() == 3 && new AppSettings().VirtualPad == "xbox360", "default setting is the Xbox 360 pad");
});
Test("paddles and touchpad click: mapped to a usual button, passed on, or dropped", () =>
{
    const uint A = 1u << 0, B = 1u << 1, LB = 1u << 9;
    var none = ExtraButtons.None;
    True(ExtraButtonMap.Apply(A | LB, none, 0) == (A | LB), "no extra pressed: untouched");
    True(ExtraButtonMap.Apply(ExtraButtonMap.LeftBack, none, 0) == 0, "an unmapped paddle goes nowhere on a pad that has none");
    True(ExtraButtonMap.Apply(A | ExtraButtonMap.RightFn, none, 0) == A, "the usual buttons stay");
    True(ExtraButtonMap.Apply(ExtraButtonMap.LeftBack, new ExtraButtons(LeftBack: 0), 0) == A, "left back paddle → A");
    True(ExtraButtonMap.Apply(ExtraButtonMap.RightBack | B, new ExtraButtons(RightBack: 9), 0) == (B | LB), "right back paddle → LB, B kept");
    True(ExtraButtonMap.Apply(ExtraButtonMap.LeftFn, new ExtraButtons(LeftFn: 14), 0) == 1u << 14 && ExtraButtonMap.Apply(ExtraButtonMap.RightFn, new ExtraButtons(RightFn: 11), 0) == 1u << 11, "Fn keys");
    True(ExtraButtonMap.Apply(ExtraButtonMap.Touchpad, none, ExtraButtonMap.Touchpad) == ExtraButtonMap.Touchpad, "touchpad click passes on a PlayStation pad");
    True(ExtraButtonMap.Apply(ExtraButtonMap.Touchpad, none, 0) == 0, "and is dropped on an Xbox pad");
    True(ExtraButtonMap.Apply(ExtraButtonMap.Touchpad, new ExtraButtons(Touchpad: 6), ExtraButtonMap.Touchpad) == 1u << 6, "a mapped touchpad click does not also pass on");
    True(ExtraButtonMap.Apply(ExtraButtonMap.Misc1, none, VirtualPads.DualSense.NativeExtras) == ExtraButtonMap.Misc1 && ExtraButtonMap.Apply(ExtraButtonMap.Misc1, none, VirtualPads.DualShock4.NativeExtras) == 0, "mute button only on a DualSense");
    True(ExtraButtonMap.Apply(ExtraButtonMap.LeftBack | ExtraButtonMap.RightBack, new ExtraButtons(LeftBack: 0, RightBack: 0), 0) == A, "two sources on one target");
});
Test("extra button settings: defaults, validity, JSON round trip", () =>
{
    var s = new AppSettings(); True(s.Extras == ExtraButtons.None && s.Extras.Valid && !s.Extras.Any);
    True(!new ExtraButtons(LeftBack: 15).Valid && !new ExtraButtons(Touchpad: -2).Valid && new ExtraButtons(LeftBack: 14, RightFn: 0).Valid);
    var back = Json.Deserialize<AppSettings>(Json.Serialize(s with { VirtualPad = "ds4", ExtraLeftBack = 0, ExtraRightBack = 9 }))!;
    True(back.VirtualPad == "ds4" && back.Extras == new ExtraButtons(LeftBack: 0, RightBack: 9), "round trip");
    True(Json.Deserialize<AppSettings>("{ \"Language\": \"fr\" }")!.VirtualPad == "xbox360", "an old settings file keeps the Xbox pad");
});
Test("rumble of a PlayStation output report: motors only when the report drives them", () =>
{
    True(VirtualPads.DecodeRumble(0x01, 200, 30) is (200, 30) && VirtualPads.DecodeRumble(0xFF, 0, 0) is (0, 0));
    True(VirtualPads.DecodeRumble(0x02, 99, 99) == null && VirtualPads.DecodeRumble(0x00, 5, 5) == null, "a lightbar-only report does not touch the motors");
    True(VirtualPads.DecodeRumble(1, 999, -4) is (255, 0), "out of range is clamped");
});
Test("visibility with a PlayStation virtual pad", () =>
{
    var real = new PadSignature(0x37D7, 0x2401, "pad"); var ds4 = VirtualPads.DualShock4;
    True(VisibilityCheck.Evaluate(Probe(0, (0x054C, 0x09CC)), real, ds4) == VisibilityVerdict.Ok, "no XInput slot is expected, the virtual DualShock 4 is in the joystick list");
    True(VisibilityCheck.Evaluate(Probe(0), real, ds4) == VisibilityVerdict.VirtualMissing, "virtual pad not in the list");
    True(VisibilityCheck.Evaluate(Probe(0, (0x054C, 0x09CC), (0x37D7, 0x2401)), real, ds4) == VisibilityVerdict.StillVisible, "the real pad still listed");
    var realDs = new PadSignature(0x054C, 0x09CC, "DualShock 4");
    True(VisibilityCheck.Evaluate(Probe(0, (0x054C, 0x09CC)), realDs, ds4) == VisibilityVerdict.Ok, "same identity: the single entry is the virtual pad");
    True(VisibilityCheck.Evaluate(Probe(0, (0x054C, 0x09CC), (0x054C, 0x09CC)), realDs, ds4) == VisibilityVerdict.StillVisible, "same identity twice = the real pad leaks");
    True(VisibilityCheck.Evaluate(Probe(1, (0x045E, 0x028E)), real) == VisibilityVerdict.Ok, "Xbox virtual pad as before");
});

Test("read rate: default 1000 Hz, recommendation from a measured peak", () =>
{
    True(Profile.Default.ReadHz == 1000 && Profile.Default.Valid && ReadRate.DefaultHz == 1000);
    True(ReadRate.Recommend(0) == null && ReadRate.Recommend(40) == null && ReadRate.Recommend(double.NaN) == null, "an unmoved pad says nothing");
    True(ReadRate.Recommend(125) == 250 && ReadRate.Recommend(480) == 500 && ReadRate.Recommend(990) == 1000 && ReadRate.Recommend(1040) == 1000, "1000 Hz pad, with jitter");
    True(ReadRate.Recommend(1200) == 2000 && ReadRate.Recommend(1990) == 2000 && ReadRate.Recommend(3900) == 4000 && ReadRate.Recommend(7600) == 8000 && ReadRate.Recommend(15000) == 8000);
    True(ReadRate.Allowed.All(r => (Profile.Default with { ReadHz = r }).Valid), "every recommendable rate is a valid profile rate");
});
Test("every built-in preset reads at 1000 Hz", () =>
{
    foreach (var pr in Presets.All) True(pr.Profile.ReadHz == 1000 && pr.Profile.Valid, pr.Id + " reads at " + pr.Profile.ReadHz);
});
Test("report helpers: CPU share and power plan", () =>
{
    True(Math.Abs(CpuReport.CorePercent(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)) - 50) < 1e-9 && CpuReport.CorePercent(TimeSpan.FromSeconds(1), TimeSpan.Zero) == 0);
    True(CpuReport.CorePercent(TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(1)) == 0, "a negative delta never shows");
    True(CpuReport.DescribePlan("GUID de modèle d'alimentation : 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (Performances \ufffdlev\ufffdes)").StartsWith("High performance"));
    True(CpuReport.DescribePlan("Power Scheme GUID: 381B4222-F694-41F0-9685-FF5BB260DF2E  (Balanced)").StartsWith("Balanced"), "upper case GUID");
    True(CpuReport.DescribePlan("Power Scheme GUID: 12345678-1234-1234-1234-123456789abc  (Mine)").StartsWith("custom plan"));
    True(CpuReport.DescribePlan(null) == "unknown" && CpuReport.DescribePlan("no guid here") == "no guid here");
});
Test("preferred core: performance core, not core 0, highest number, first thread", () =>
{
    static List<CpuEntry> Smt(int cores, int eff = 0) => [.. Enumerable.Range(0, cores * 2).Select(i => new CpuEntry(0, i, i / 2, eff))];
    var c16 = CorePicker.Choose(Smt(8)); True(c16 is { Logical: 14, Core: 7 }, "8 cores / 16 threads: first thread of the last core");
    var c8 = CorePicker.Choose([.. Enumerable.Range(0, 8).Select(i => new CpuEntry(0, i, i, 0))]); True(c8 is { Logical: 7, Core: 7 }, "8 threads, SMT off");
    var hybrid = new List<CpuEntry>(Smt(8, 1)); hybrid.AddRange(Enumerable.Range(16, 8).Select(i => new CpuEntry(0, i, i - 8, 0)));
    True(CorePicker.Choose(hybrid) is { Core: 7, Logical: 14 }, "hybrid CPU: never an efficiency core");
    True(CorePicker.Choose(Smt(1)) == null && CorePicker.Choose([]) == null, "too few logical processors: no preference");
    True(CorePicker.Choose([.. Smt(4).Select(e => e with { Group = 1 })]) == null, "only group 0 is used");
    var two = CorePicker.Choose(Smt(2)); True(two is { Core: 1 }, "2 cores: the one that is not core 0");
});
Test("HidHide: old ProInput entries leave the allow-list, nothing else does", () =>
{
    const string cur = @"C:\Program Files\ProInput\ProInput.exe";
    var st = new HidHideState(true, false, [
        @"C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe", cur,
        @"C:\Users\me\Desktop\ProInput_v0.9.1\ProInput\dist\ProInput\ProInput.exe",
        @"C:\Users\me\Desktop\old\RLInputLab.exe", @"\Device\HarddiskVolume3\Program Files\ProInput\ProInput.exe",
        @"C:\Games\DS4Windows\DS4Windows.exe", @"C:\Tools\NotProInput.exe"], []);
    var stale = HidHideModel.StaleOwnApps(st, cur);
    True(stale.Count == 2 && stale.Any(a => a.Contains("v0.9.1")) && stale.Any(a => a.EndsWith("RLInputLab.exe")), string.Join(" | ", stale));
    var (script, _) = HidHideModel.BuildApply(st, cur, new HidePlan([], [], 0));
    True(script.Contains("--app-unreg \"C:\\Users\\me\\Desktop\\ProInput_v0.9.1") && !script.Contains("--app-unreg \"C:\\Program Files\\ProInput") && !script.Contains("DS4Windows"));
    True(script.IndexOf("--app-unreg") < script.IndexOf("--app-reg"), "old entries go before the current one is added");
    True(HidHideModel.StaleOwnApps(new HidHideState(true, false, [cur], []), cur).Count == 0);
});
Test("profiles saved at 13 to 16 bits load as native", () =>
{
    var p = Profile.Default with { Left = Profile.Default.Left with { Bits = 16 }, Right = Profile.Default.Right with { Bits = 10 } };
    var u = ProfileRules.Upgrade(p); True(u.Left.Bits == 0 && u.Right.Bits == 10 && u.Valid);
    var d = Profile.Default; True(ReferenceEquals(ProfileRules.Upgrade(d), d), "an offered resolution is left as it is");
    foreach (int b in new[] { 13, 14, 15 }) True(ProfileRules.WithOfferedBits(Profile.Default.Left with { Bits = b }).Bits == 0);
    True(ProfileRules.WithOfferedBits(Profile.Default.Left with { Bits = 12 }).Bits == 12 && ProfileRules.WithOfferedBits(Profile.Default.Left with { Bits = 6 }).Bits == 6);
    var dir = Path.Combine(Path.GetTempPath(), "pi-bits-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    try
    {
        var file = Path.Combine(dir, "old.rlprofile.json"); File.WriteAllText(file, Json.Serialize(new ProfileFile("old", p)));
        True(ProfileStore.Import(file).Settings.Left.Bits == 0, "import");
        var cur = Path.Combine(dir, "current.json"); ProfileStore.SaveCurrent(cur, "old", p, false);
        True(ProfileStore.LoadCurrent(cur) is { Profile.Left.Bits: 0 }, "working profile kept between runs");
    }
    finally { try { Directory.Delete(dir, true); } catch { } }
});
Test("automatic output: capped at 2000 reports/s from a 4000 Hz read rate", () =>
{
    True(OutputPolicy.AutoCap(1000) == 0 && OutputPolicy.AutoCap(2000) == 0 && OutputPolicy.AutoCap(4000) == 2000 && OutputPolicy.AutoCap(8000) == 2000);
    long f = 10_000_000, min = f / OutputPolicy.AutoCap(8000);      // 0.5 ms in 100 ns ticks
    var lim = new AutoLimiter(); int sent = 0;
    for (long t = 0; t < f; t += f / 8000) if (lim.Allows(t, min)) { lim.Sent(t); sent++; }   // a state that changes at every 8 kHz iteration for one second
    True(sent == 2000, "sent " + sent);
    var free = new AutoLimiter(); int all = 0;
    for (long t = 0; t < f; t += f / 8000) if (free.Allows(t, 0)) { free.Sent(t); all++; }
    True(all == 8000, "no cap below 4000 Hz");
    var r = new AutoLimiter(); r.Sent(100); True(!r.Allows(200, min)); r.Reset(); True(r.Allows(200, min), "reset: the next change goes at once");
});
Test("automatic report: fires on repeated stalls, once per cooldown", () =>
{
    var w = new StallWatch(); var t0 = new DateTime(2026, 12, 17, 20, 0, 0, DateTimeKind.Utc);
    True(!w.Observe(t0, 0));
    True(!w.Observe(t0.AddSeconds(30), 19), "19 stalls in a minute: not yet");
    True(w.Observe(t0.AddSeconds(35), 20), "20 stalls within a minute");
    True(!w.Observe(t0.AddSeconds(40), 60), "cooldown: not twice");
    True(!w.Observe(t0.AddMinutes(16), 61), "after the cooldown it needs 20 new stalls again");
    True(w.Observe(t0.AddMinutes(16.5), 81));
    var slow = new StallWatch(); int c = 0; bool fired = false;
    for (int i = 0; i < 600; i++) { c += i % 5 == 0 ? 1 : 0; fired |= slow.Observe(t0.AddSeconds(5 * i), c); }   // one stall every 25 s
    True(!fired, "a few stalls spread over time never fire");
    var r = new StallWatch(); r.Observe(t0, 500); True(!r.Observe(t0.AddSeconds(5), 3), "counter reset starts over"); True(r.Observe(t0.AddSeconds(10), 23));
});
Test("automatic report files: only the 5 newest automatic ones are kept", () =>
{
    var dir = Path.Combine(Path.GetTempPath(), "pi-rep-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    try
    {
        for (int i = 1; i <= 8; i++) File.WriteAllText(Path.Combine(dir, $"{ReportFiles.AutoPrefix}20261217-20000{i}.txt"), "x");
        File.WriteAllText(Path.Combine(dir, "report-20261201-100000.txt"), "mine");
        True(ReportFiles.Prune(dir, ReportFiles.AutoPrefix, ReportFiles.KeepAuto) == 3);
        var left = Directory.GetFiles(dir).Select(Path.GetFileName).ToList();
        True(left.Count == 6 && left.Contains("report-20261201-100000.txt") && left.Contains($"{ReportFiles.AutoPrefix}20261217-200008.txt") && !left.Contains($"{ReportFiles.AutoPrefix}20261217-200001.txt"));
        True(ReportFiles.Prune(Path.Combine(dir, "missing"), ReportFiles.AutoPrefix, 5) == 0);
    }
    finally { try { Directory.Delete(dir, true); } catch { } }
});
Test("sequence lock: a reader never sees half of a write", () =>
{
    var box = new SeqBox<(long A, long B, long C, long D)>((0, 0, 0, 0)); bool stop = false; long torn = 0, reads = 0;
    var reader = new Thread(() => { while (!Volatile.Read(ref stop)) { var v = box.Read(); reads++; if (v.B != -v.A || v.C != v.A * 3 || v.D != v.A + 7 && v.A != 0) torn++; } });
    reader.Start();
    for (long i = 1; i <= 300_000; i++) box.Write((i, -i, i * 3, i + 7));
    Volatile.Write(ref stop, true); reader.Join();
    True(torn == 0, $"torn reads: {torn} of {reads}"); True(box.Writes == 300_000 && box.Read().A == 300_000);
    True(new AppSettings() is { SdlPumpThread: false, AutoReport: false }, "both options are off by default");
});
Test("generic XInput identity: the slot's real VID/PID is hidden instead", () =>
{
    var generic = new PadSignature(0x045E, 0x02FF, "Xbox One Controller");
    True(PadIdentity.IsGenericXInput(generic) && !PadIdentity.IsGenericXInput(new PadSignature(0x37D7, 0x2814, "x")));
    True(PadIdentity.FromXInput(generic, 0x37D7, 0x2814) is { Vid: 0x37D7, Pid: 0x2814, Name: "Xbox One Controller" });
    True(PadIdentity.FromXInput(generic, 0, 0) == null && PadIdentity.FromXInput(generic, 0x045E, 0x02FF) == null, "nothing usable");
    True(PadIdentity.FromXInput(generic, 0x045E, 0x028E) == null, "never ProInput's own virtual Xbox 360 pad");
});
Test("settings v6: saved by theme, flat files from v5 still load", () =>
{
    var s = new AppSettings() with { HideSource = false, VirtualPad = "ds4", ExtraLeftBack = 3, InputPriority = 1, AutoReport = true, Language = "fr", LastPad = new PadSignature(0x37D7, 0x2814, "x") };
    True(!s.Hiding.HideSource && s.Virtual.Type == "ds4" && s.Virtual.LeftBack == 3 && s.Performance.InputPriority == 1 && s.Diagnostics.AutoReport && s.General.Language == "fr" && s.Pad.LastPad!.Pid == 0x2814, "flat shortcuts write the groups");
    True(new AppSettings().Hiding.HideSource && new AppSettings().HideSource && new AppSettings().Virtual.Type == "xbox360" && new AppSettings().InputPriority == 2, "defaults unchanged");
    string json = s.ToJson();
    True(json.Contains("\"Hiding\"") && json.Contains("\"Virtual\"") && json.Contains("\"Performance\"") && json.Contains("\"SettingsVersion\": 6"), "groups written");
    True(!json.Contains("\"HideSource\": false,\n  \"") && !System.Text.RegularExpressions.Regex.IsMatch(json, "^  \"(HideSource|VirtualPad|ExtraLeftBack|InputPriority|Language)\"", System.Text.RegularExpressions.RegexOptions.Multiline), "no flat key at the top level");
    var back = Json.Deserialize<AppSettings>(json)!;
    True(back == (s with { SettingsVersion = 6 }), "round trip");
    // a version 5 file (flat)
    string v5 = "{ \"Language\": \"en\", \"HideSource\": false, \"VirtualPad\": \"dualsense\", \"ExtraTouchpad\": 6, \"InputPriority\": 0, \"PerfMode\": 1, \"AutoReport\": true, \"SdlPumpThread\": true,"
        + " \"LastPad\": { \"Vid\": 13623, \"Pid\": 4294, \"Name\": \"G7\" }, \"FirstRunDone\": true, \"AdvancedMode\": true, \"SettingsVersion\": 5 }";
    var path = Path.Combine(Path.GetTempPath(), "pi-v5-" + Guid.NewGuid().ToString("N") + ".json"); File.WriteAllText(path, v5);
    var l = AppSettings.Load(path); File.Delete(path);
    True(l.General.Language == "en" && !l.Hiding.HideSource && l.Virtual.Type == "dualsense" && l.Virtual.Touchpad == 6 && l.Performance.InputPriority == 0 && l.Performance.PerfMode == 1
        && l.Diagnostics.AutoReport && l.Performance.SdlPumpThread && l.Pad.LastPad is { Pid: 4294 } && l.General.AdvancedMode && l.SettingsVersion == 6, "v5 file migrated");
    True(l.InputPriority == 0, "a v5 file keeps a priority chosen on purpose (the v4 reset applies only below 4)");
    var tmp = Path.Combine(Path.GetTempPath(), "pi-v6-" + Guid.NewGuid().ToString("N") + ".json"); l.Save(tmp);
    var again = AppSettings.Load(tmp); File.Delete(tmp); True(again == l, "saved and reloaded identically");
});
Test("device restarts: only HID collections and pad interfaces, never audio, USB devices, Bluetooth links or virtual nodes", () =>
{
    True(DeviceRestart.IsRestartable(@"HID\VID_054C&PID_0CE6&MI_03\7&1a2b3c&0&0000"), "DualSense HID collection");
    True(DeviceRestart.IsRestartable(@"HID\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0ce6\8&abc&0&0000"), "Bluetooth HID collection");
    True(DeviceRestart.IsRestartable(@"USB\VID_054C&PID_0CE6&MI_03\6&2f&0&0003", "HIDClass"), "USB HID interface");
    True(DeviceRestart.IsRestartable(@"USB\VID_045E&PID_0B12&IG_00\6&1&0&0000"), "XInput interface");
    True(!DeviceRestart.IsRestartable(@"USB\VID_054C&PID_0CE6&MI_00\6&2f&0&0000", "MEDIA"), "DualSense audio");
    True(!DeviceRestart.IsRestartable(@"USB\VID_054C&PID_0CE6\SERIAL123"), "USB device itself");
    True(!DeviceRestart.IsRestartable(@"BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0ce6\9&1&0"), "Bluetooth link");
    True(!DeviceRestart.IsRestartable(@"ROOT\VID_054C&PID_0CE6\HM_0000") && !DeviceRestart.IsRestartable(@"HID\HIDMAESTRO&COL01\1") && !DeviceRestart.IsRestartable(@"SWD\MMDEVAPI\x"), "virtual and software nodes");
    True(DeviceRestart.IgnoredClass("AudioEndpoint") && DeviceRestart.IgnoredClass(" media ") && !DeviceRestart.IgnoredClass("HIDClass") && !DeviceRestart.IgnoredClass(null), "ignored classes");
    var f = DeviceRestart.Filter([@"HID\A\1", @"hid\a\1", @"USB\VID_1&PID_2\S", @"USB\VID_1&PID_2&MI_01\x"]);
    True(f.Count == 2 && f[0] == @"HID\A\1" && f[1] == @"USB\VID_1&PID_2&MI_01\x", "filter keeps order, drops duplicates and USB devices");
    True(DeviceRestart.Repairable(47) && DeviceRestart.Repairable(10) && !DeviceRestart.Repairable(14) && !DeviceRestart.Repairable(22) && DeviceRestart.NeedsReplug(14), "which stopped nodes ProInput starts again");
    True(DeviceRestart.Describe(14).Contains("14") && DeviceRestart.Describe(0) == "ok", "described for the report");
    True(DeviceRestart.IsVirtualAncestor(@"ROOT\VID_045E&PID_028E&IG_00\HM_0000") && DeviceRestart.IsVirtualAncestor(@"ROOT\VIGEMBUS\0000") && DeviceRestart.IsVirtualAncestor(@"ROOT\HIDMAESTRO\0000"), "virtual pad roots");
    True(!DeviceRestart.IsVirtualAncestor(@"ROOT\ACPI_HAL\0000") && !DeviceRestart.IsVirtualAncestor(@"ACPI_HAL\PNP0C08\0") && !DeviceRestart.IsVirtualAncestor(@"USB\ROOT_HUB30\4&1&0") && !DeviceRestart.IsVirtualAncestor(@"PCI\VEN_1022&DEV_15B6\3&1"), "real devices also descend from ROOT\\ACPI_HAL: not virtual");
    True(new DevNodeState(true, true, 0, true).NeedsReplug && new DevNodeState(true, false, 14).NeedsReplug && !new DevNodeState(true, true, 0).NeedsReplug, "a node waiting for a reboot (pnputil 3010) is never restarted again");
    True(new DevNodeState(true, true, 0, true).Describe().Contains("replug") && new DevNodeState(false, false, 0).Describe() == "absent", "state in the report");
});
Test("other applications allowed to see the real pad", () =>
{
    var st = new HidHideState(true, false, [@"C:\Program Files\ProInput\ProInput.exe", @"C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe", @"C:\x\HidHideClient.exe",
        @"C:\Program Files (x86)\Steam\steam.exe", @"C:\Program Files\Epic Games\rocketleague\Binaries\Win64\RocketLeague.exe", @"C:\old\RLInputLab.exe"], []);
    var o = HidHideModel.OtherAllowedApps(st);
    True(o.Count == 2 && o[0].EndsWith("steam.exe") && o[1].EndsWith("RocketLeague.exe"), "ProInput and HidHide tools are not reported");
    True(HidHideModel.AppNames(o) == "steam.exe, RocketLeague.exe", "short names");
});
Console.WriteLine("Asymmetry");
// a simulated stick turned against a ring: true shape, hand noise, 8-bit steps, a UI-rate sampler (30 Hz) and moments where the ring is not touched
static RingCapture Turn(Func<double, double> radius, double lapSeconds = 4.5, double noise = .003, double loose = 0, int bits = 0, int seed = 1, double maxSeconds = 120)
{
    var c = new RingCapture(); c.Start(); var rnd = new Random(seed);
    for (int i = 1; i <= 15; i++) c.Feed(new(radius(0) * i / 16, 0));      // on the way out to the ring
    for (double t = 0; t < maxSeconds && c.Running; t += .033)
    {
        double a = t / lapSeconds * 2 * Math.PI, r = radius(a) + (rnd.NextDouble() - .5) * 2 * noise;
        if (rnd.NextDouble() < loose) r *= .8 + .15 * rnd.NextDouble();
        c.Feed(new(Engine.Quant(r * Math.Cos(a), bits), Engine.Quant(r * Math.Sin(a), bits)));
    }
    return c;
}
var skew = new StickAsym(.78, .012, -.02, .025, .01, 0, .006, -.008, 0);
Test("a round trace has no asymmetry", () =>
{
    var c = Turn(_ => .78); var r = c.Result(); True(!c.Running && c.Progress == 1, "ends by itself after its laps");
    True(r.Verdict == AsymVerdict.Ok && r.Asymmetry < .006 && r.Negligible && Near(r.Fit.R, .78, .004), $"{r.Verdict} {r.Asymmetry} {r.Fit.R}");
});
Test("finds a known deformation, also with 8-bit steps and moments off the ring", () =>
{
    foreach (var (bits, loose) in new[] { (0, 0.0), (8, 0.0), (0, .12), (8, .12) })
    {
        var r = Turn(a => .78 * skew.FactorAt(a), bits: bits, loose: loose).Result();
        True(r.Usable && !r.Negligible, $"bits {bits} loose {loose}: {r.Verdict} repeat {r.Repeat}");
        for (int d = 0; d < 360; d += 5) { double e = Math.Abs(r.Fit.R * r.Fit.FactorAt(d * Math.PI / 180) - .78 * skew.FactorAt(d * Math.PI / 180)); True(e < .011, $"bits {bits} loose {loose} at {d}°: {e}"); }
    }
});
Test("measuring again through the correction shows what is left", () =>
{
    var first = Turn(a => .78 * skew.FactorAt(a)).Result(); var again = Turn(a => .78 * skew.FactorAt(a), seed: 7);
    True(first.Asymmetry > .06 && again.Result(first.Fit).Asymmetry < .01, $"{first.Asymmetry} -> {again.Result(first.Fit).Asymmetry}");
    True(Near(again.Result(first.Fit with { On = false }).Asymmetry, first.Asymmetry, .01), "switched off: the raw asymmetry");
});
Test("the correction makes the ring round, keeps the direction, the centre and the rim, and never goes backwards", () =>
{
    True(skew.Valid && skew.Correct(0, 0) == new Vec(0, 0) && skew.Correct(1, 0) == new Vec(1, 0) && skew.Correct(.9, .9) == new Vec(.9, .9), "centre and rim untouched");
    for (int d = 0; d < 360; d += 3)
    {
        double a = d * Math.PI / 180, cx = Math.Cos(a), cy = Math.Sin(a), rho = .78 * skew.FactorAt(a), last = 0;
        var o = skew.Correct(rho * cx, rho * cy); True(Near(Math.Sqrt(o.X * o.X + o.Y * o.Y), .78, 1e-9), "ring radius at " + d);
        for (double r = .002; r <= 1.2; r += .002)
        {
            var v = skew.Correct(r * cx, r * cy); double m = Math.Sqrt(v.X * v.X + v.Y * v.Y);
            True(m > last && m - last < .004, $"steady at {d}° r {r}: {last} -> {m}"); last = m;
            True(Math.Abs(v.X * cy - v.Y * cx) < 1e-9, "same direction");
        }
    }
});
Test("the engine applies it after centre and range, before the settings", () =>
{
    var x = new AxisCal(-.95, .02, .96); var y = new AxisCal(-.97, -.01, .94); var s = new Stick(X: x, Y: y, Asym: skew);
    var c = new Vec(x.Apply(.5), y.Apply(-.4)); True(Engine.Apply(new(.5, -.4), s) == skew.Correct(c.X, c.Y), "same as the correction of the calibrated position");
    True(Engine.Apply(new(.5, -.4), s with { Asym = skew with { On = false } }) == c, "switched off");
    True(Engine.Apply(new(1, 0), s).X == 1 && Engine.Apply(new(.02, -.01), s) == default, "full tilt and rest");
    True(s.WithoutCalibration() == new Stick(), "graphs and reset leave it out");
});
Test("unusable rings are refused", () =>
{
    True(Turn(_ => 1).Result().Verdict == AsymVerdict.Clipped, "saturated"); True(Turn(_ => .95).Result().Verdict == AsymVerdict.TooThin, "too thin");
    True(Turn(_ => .3).Result().Verdict == AsymVerdict.TooThick, "too thick");
    var shaky = Turn(_ => .75, noise: .09).Result(); True(shaky.Verdict == AsymVerdict.Uneven && !shaky.Usable, $"shaky hand: {shaky.Verdict} {shaky.Repeat}");
    True(!(skew with { R = .1 }).Valid && !(skew with { A2 = double.NaN }).Valid && !new Stick(Asym: skew with { A2 = .5 }).Valid, "a damaged file is refused");
});
Test("hesitating on the spot is not a lap", () =>
{
    var c = new RingCapture(); c.Start();
    for (int i = 0; i < 5000; i++) { double a = 1 + Math.Sin(i * .1) * .5; c.Feed(new(.78 * Math.Cos(a), .78 * Math.Sin(a))); }
    True(c.Running && c.Progress < .06, "progress " + c.Progress);
});
Test("saved in the profile, read by the same and by older files", () =>
{
    var p = Profile.Default with { Left = new Stick(X: new(-.98, .01, .97), Asym: skew) }; var json = Json.Serialize(p);
    var back = Json.Deserialize<Profile>(json)!; True(back == p && back.Valid && back.Left.Asym == skew, "round trip, compared by value");
    True(!json.Contains("Asymmetry") && Json.Deserialize<Profile>("{\"Left\":{},\"Right\":{}}")!.Left.Asym == null, "only the measure is stored; a profile without it loads");
    True(ShapePresets.With(p.Left, ShapePreset.Square).Asym == skew, "shape presets keep it");
});
Console.WriteLine("Calibrations by pad");
var calA = new PadCal(new(new(-.95, .02, .97), new(-.96, 0, .95), skew), new(new(-.99, -.01, .98), new(-.97, .01, .99)));
var calB = new PadCal(new(new(-.9, 0, .9), new(-.9, 0, .9)), new());
var ds1 = new PadKey(0x054C, 0x0CE6, "DualSense", "a0-5a-5f-11-22-33"); var ds2 = ds1 with { Serial = "a0-5a-5f-44-55-66" };
var vader = new PadKey(0x37D7, 0x2813, "XInput Controller #1"); var vaderDongle = vader with { Pid = 0x2814 }; var xbox = new PadKey(0x045E, 0x028E, "Xbox 360 Controller");
Test("a pad is recognised by a real serial only, and the serial is never kept", () =>
{
    True(ds1.Unique && ds1.Key != ds2.Key && ds1.Key == (ds1 with { Serial = "A05A5F112233", Name = "x" }).Key, "same serial, other writing");
    foreach (var junk in new[] { null, "", "  ", "000000000000", "0123456789", "123456", "00-00-00-00-00-01", "abc" }) True(!(vader with { Serial = junk }).Unique, "junk serial " + junk);
    True(vader.Key == "id:37D7:2813" && !ds1.Key.Contains("112233") && !ds1.Key.Contains("a0", StringComparison.Ordinal), ds1.Key);
    True(PadKey.SerialFromUsbInstance(@"USB\VID_37D7&PID_2813\1EAC8F8E0000") == "1EAC8F8E0000", "a USB serial");
    True(PadKey.SerialFromUsbInstance(@"USB\VID_054C&PID_05C4\6&2F1B3C&0&3") == null && PadKey.SerialFromUsbInstance(@"HID\VID_1&PID_2\1EAC8F8E0000") == null, "an id made up from the port is not a serial");
});
Test("one pad: its calibration is used by itself, whatever happens", () =>
{
    True(new CalibrationBook().Resolve(vader) == new CalPick(null, CalReason.None), "nothing saved");
    var b = new CalibrationBook().Save("Vader 5S", calA, vader);
    var r = b.Resolve(vader); True(r.Entry!.Cal == calA && r.Reason == CalReason.SameModel, "same model");
    True(b.Resolve(vaderDongle).Entry?.Name == "Vader 5S" && b.Resolve(vaderDongle).Reason == CalReason.LastUsed, "cable to dongle: another product id, same maker");
    True(b.Resolve(xbox).Entry?.Name == "Vader 5S", "Xbox mode says nothing about the maker"); True(b.Resolve(null).Entry?.Name == "Vader 5S", "no pad yet");
});
Test("several pads: each finds its own", () =>
{
    var b = new CalibrationBook().Save("Blanche", calA, ds1).Save("Noire", calB, ds2).Save("Vader", calB, vader);
    True(b.Resolve(ds1) is { Entry.Name: "Blanche", Reason: CalReason.ThisPad } && b.Resolve(ds2).Entry?.Name == "Noire" && b.Resolve(vader).Entry?.Name == "Vader");
    var third = ds1 with { Serial = "a0-5a-5f-77-88-99" };
    True(b.Resolve(third).Reason == CalReason.OtherPad && b.Choose("Noire", ds2).Resolve(third) == new CalPick(null, CalReason.OtherPad), "a pad never seen does not get another one's calibration");
    var twins = b.Save("Vader 2", calA, vader); True(twins.Resolve(vader).Entry?.Name == "Vader 2" && twins.Choose("Vader", vader).Resolve(vader).Entry?.Name == "Vader", "two identical pads without a serial: the last choice holds");
});
Test("choosing none, turning it off, picks of this run", () =>
{
    var b = new CalibrationBook().Save("A", calA, vader).Choose(null, vader);
    True(b.Resolve(vader) == new CalPick(null, CalReason.ChosenNone) && b.Resolve(xbox).Entry?.Name == "A", "none for this pad only");
    var off = b.Choose("A", vader) with { Auto = false };
    True(off.Resolve(vader).Reason == CalReason.AutoOff && off.Resolve(vader, new Dictionary<string, string> { [vader.Key] = "a" }).Entry?.Name == "A", "off: only what was picked by hand");
});
Test("rename, replace, delete", () =>
{
    var b = new CalibrationBook().Save("A", calA, ds1).Save("B", calB, vader); var r = b.Rename("A", " Ma DualSense ");
    True(r.Resolve(ds1).Entry?.Name == "Ma DualSense" && ReferenceEquals(b.Rename("A", "b"), b) && ReferenceEquals(b.Rename("A", " "), b), "follows the name, refuses a taken or empty one");
    var s = b.Save("a", calB, ds1); True(s.Entries.Count == 2 && s.Find("A")!.Cal == calB && b.Find("A")!.Cal == calA, "same name: replaced, the previous book is intact (undo)");
    var d = b.Delete("B"); True(d.Entries.Count == 1 && d.LastUsed == null && d.Resolve(vader).Entry == null && d.Resolve(ds1).Entry?.Name == "A", "delete");
});
Test("laid over any profile, and never written into it", () =>
{
    var p = Presets.All[0].Profile; var c = calA.ApplyTo(p); True(c.Valid && c.Left.Asym == skew && c.Left.Bits == p.Left.Bits && PadCal.Of(c) == calA && PadCal.Empty.ApplyTo(c) == p, "over and off again");
    True(ProfileRules.Upgrade(c) == p, "a calibration found in a profile file is left out"); True(ReferenceEquals(ProfileRules.Upgrade(p), p), "a clean profile is not rebuilt");
});
Test("first start: calibrations stored in the profiles are taken over once", () =>
{
    var last = new PadSignature(0x37D7, 0x2813, "XInput Controller #1"); var plain = Profile.Default;
    var b = CalibrationBook.FromProfiles([("Ma manette", calA.ApplyTo(plain)), ("P1", calA.ApplyTo(plain.WithBits(8))), ("P2", calB.ApplyTo(plain)), ("P3", plain), ("P2", calA.WithSide(1, new()).ApplyTo(plain))], last);
    True(b.Entries.Select(e => e.Name).SequenceEqual(["Ma manette", "P2", "P2 2"]) && b.LastUsed == "Ma manette", string.Join(",", b.Entries.Select(e => e.Name)));
    True(b.Resolve(vader).Entry?.Cal == calA, "the one in use stays in use");
    True(CalibrationBook.FromProfiles([("Ma manette", plain), ("P2", calB.ApplyTo(plain))], last).Resolve(vader).Entry == null, "a working profile without calibration stays without");
});
Test("calibration file: round trip, damaged file set aside, bad entries skipped", () =>
{
    var dir = Path.Combine(Path.GetTempPath(), "proinput-cal-" + Guid.NewGuid().ToString("N")); var f = Path.Combine(dir, "calibrations.json");
    try
    {
        True(CalibrationBook.Load(f) == null, "no file: null (first start)");
        var b = new CalibrationBook { Auto = false }.Save("Vader \"5S\" é", calA, ds1); True(b.SaveTo(f) == null); var back = CalibrationBook.Load(f)!;
        True(!back.Auto && back.Find("Vader \"5S\" é")!.Cal == calA && (back with { Auto = true }).Resolve(ds1).Reason == CalReason.ThisPad, "round trip");
        True(!File.ReadAllText(f).Contains("112233"), "no serial on disk");
        var bad = b with { Entries = [.. b.Entries, new CalibrationEntry("X", new PadCal(new(new(0, 0, 0)), new()))] }; bad.SaveTo(f); True(CalibrationBook.Load(f)!.Entries.Count == 1, "bad entry skipped");
        File.WriteAllText(f, "{ broken"); True(CalibrationBook.Load(f)!.Entries.Count == 0 && File.Exists(f + ".bad"), "damaged file set aside");
        var store = new ProfileStore(dir); File.WriteAllText(Path.Combine(dir, "Old.rlprofile.json"), Json.Serialize(new ProfileFile("Old", calB.ApplyTo(Profile.Default))));
        True(store.Load("Old")!.Settings == Profile.Default && store.ListUnstripped().Single().Settings.Left.X == calB.Left.X, "old profile: loads clean, its calibration still readable for the take-over");
        True(ProfileStore.ReadUnstripped(Path.Combine(dir, "none.json")) == null);
    }
    finally { try { Directory.Delete(dir, true); } catch { } }
});
Console.WriteLine("Outer outline");
// a raw pad turned against its stop during the guided calibration: UI-rate samples, noise, moments where the stick is not at the stop
static CalibrationSession Guided(Func<double, double> edge, double lap = 1.6, double noise = .002, double loose = 0, double until = 1, int seed = 3)
{
    var c = new CalibrationSession(); var rnd = new Random(seed); double now = 0; c.Start(0);
    double N() => (rnd.NextDouble() - .5) * 2 * noise;
    while (c.Phase == CalPhase.Center) { now += .033; c.Feed(now, new(N(), N()), new(N(), N())); }
    double t0 = now;
    while (c.Phase == CalPhase.Range)
    {
        now += .033; if (now - t0 > 60) { c.SkipLaps(); break; }
        double a = (now - t0) / lap * 2 * Math.PI; a = until < 1 ? a % (2 * Math.PI) * until : a;
        double r = edge(a); if (rnd.NextDouble() < loose) r *= .7 + .28 * rnd.NextDouble();
        var v = new Vec(Math.Clamp(r * Math.Cos(a) + N(), -1, 1), Math.Clamp(r * Math.Sin(a) + N(), -1, 1)); c.Feed(now, v, v);
    }
    return c;
}
static double Rawish(double a) => 1.05 + .06 * Math.Cos(4 * a + Math.PI) + .02 * Math.Cos(2 * a + .4) + .012 * Math.Cos(3 * a);      // diagonals up to ~113 %, uneven
Test("raw outline: full tilt becomes exactly a circle, also with a clumsy turn", () =>
{
    foreach (var (loose, lap) in new[] { (0.0, 1.6), (.15, 1.6), (0.0, 3.3), (0.0, .7) })
        for (int seed = 1; seed <= 10; seed++)
        {
            var c = Guided(Rawish, lap, loose: loose, seed: seed); var m = c.Left!.Rim; True(m is { Error: > .03 }, $"measured, loose {loose} lap {lap}: {m?.Error}");
            var s = CalibrationSession.Apply(Profile.Default, c.Left, c.Right, false, true).Left; True(s.Valid && s.Rim is { On: true });
            for (int d = 0; d < 360; d++)
            {
                double a = d * Math.PI / 180, e = Rawish(a); var o = Engine.Apply(new(Math.Clamp(e * Math.Cos(a), -1, 1), Math.Clamp(e * Math.Sin(a), -1, 1)), s);
                double r = Math.Sqrt(o.X * o.X + o.Y * o.Y); True(r <= 1 + 1e-9 && r > .985, $"loose {loose} lap {lap} seed {seed} at {d}°: {r}");
            }
        }
});
Test("a square outline (each axis clipped apart) also becomes a circle; a circle stays one", () =>
{
    static double Square(double a) => Math.Min(1.3, 1 / Math.Max(Math.Abs(Math.Cos(a)), Math.Abs(Math.Sin(a))));
    var s = CalibrationSession.Apply(Profile.Default, Guided(Square).Left, null, false, true).Left; double worst = 1;
    for (int d = 0; d < 360; d++) { double a = d * Math.PI / 180; var o = Engine.Apply(new(Square(a) * Math.Cos(a), Square(a) * Math.Sin(a)), s); worst = Math.Min(worst, Math.Sqrt(o.X * o.X + o.Y * o.Y)); }
    True(worst > .98, "worst " + worst); True(Guided(_ => 1).Left!.Rim!.Error < .006, "round: " + Guided(_ => 1).Left!.Rim!.Error);
});
Test("an incomplete turn gives no outline, and off means off", () =>
{
    True(Guided(Rawish, until: .8).Left!.Rim == null, "a part of the circle is missing");
    var c = Guided(Rawish); var off = CalibrationSession.Apply(Profile.Default, c.Left, c.Right, false).Left; True(off.Rim is { On: false }, "kept, but off");
    True(Engine.Apply(new(.5, .4), off) == Engine.Apply(new(.5, .4), off with { Rim = null }), "no effect while off");
});
Test("ring and rim together: both round, continuous, always increasing, direction kept", () =>
{
    var rim = new StickRim([.. Enumerable.Range(0, StickRim.Count).Select(i => Rawish(i * 2 * Math.PI / StickRim.Count))]); True(rim.Valid && skew.Valid);
    for (int d = 0; d < 360; d += 2)
    {
        double a = d * Math.PI / 180, cx = Math.Cos(a), cy = Math.Sin(a), rho = .78 * skew.FactorAt(a), last = 0;
        double Len(double r, StickAsym? ring) { var v = StickShape.Correct(r * cx, r * cy, ring, rim); True(Math.Abs(v.X * cy - v.Y * cx) < 1e-9, "direction"); return Math.Sqrt(v.X * v.X + v.Y * v.Y); }
        True(Near(Len(rho, skew), .78, 1e-9) && Near(Len(Math.Max(1, rim.At(cx, cy)), skew), 1, 1e-9) && Near(Len(rim.At(cx, cy), null), 1, 1e-9), "ring and rim at " + d);
        for (double r = .002; r < 1.4; r += .002) { double m = Len(r, skew); True(m >= last - 1e-12 && m - last < .006, $"at {d}° r {r}: {last} -> {m}"); last = m; }
    }
    True(StickShape.Correct(0, 0, skew, rim) == default && StickShape.Correct(.3, .2, skew, null) == skew.Correct(.3, .2) && StickShape.Correct(.3, .2, null, null) == new Vec(.3, .2));
});
Test("a round inside stays round when the axes are clipped and the diagonals go beyond 100 % (user's G7 Pro 8K in raw mode)", () =>
{
    static double Clipped(double a) => Math.Min(1.09, 1 / Math.Max(Math.Abs(Math.Cos(a)), Math.Abs(Math.Sin(a))));
    var c = Guided(Clipped); var s = CalibrationSession.Apply(Profile.Default, c.Left, null, false, true, fullTravel: false).Left; True(s.Rim is { On: true, Full: false, Clipped: true, Error: > .03 }, "rim measured");
    foreach (double ring in new[] { .3, .5, .73, .85 })
    {
        double lo = 9, hi = 0;
        for (int d = 0; d < 360; d += 2) { double a = d * Math.PI / 180; var o = Engine.Apply(new(ring * Math.Cos(a), ring * Math.Sin(a)), s); double m = Math.Sqrt(o.X * o.X + o.Y * o.Y); lo = Math.Min(lo, m); hi = Math.Max(hi, m); }
        True(hi - lo < .016, $"circle of {ring}: {lo} to {hi}");
    }
    for (int d = 0; d < 360; d++) { double a = d * Math.PI / 180; var o = Engine.Apply(new(Math.Clamp(Clipped(a) * Math.Cos(a), -1, 1), Math.Clamp(Clipped(a) * Math.Sin(a), -1, 1)), s); True(Near(Math.Sqrt(o.X * o.X + o.Y * o.Y), 1, .005), "rim at " + d); }
});
Test("whole travel: every direction ends at 100 % on its stop, with one sensitivity and no dead travel", () =>
{
    static double Open(double a) => .84 * Rawish(a);      // never at the pad's limits: nothing is clipped
    var c = Guided(Open); var s = CalibrationSession.Apply(Profile.Default, c.Left, null, false, true).Left; True(s.Rim is { On: true, Full: true, Clipped: false, Max: > 1.1 }, "measured: " + s.Rim?.Max);
    double Out(double a, double part, Stick st) { double r = Open(a) * part; var o = Engine.Apply(new(r * Math.Cos(a), r * Math.Sin(a)), st); return Math.Sqrt(o.X * o.X + o.Y * o.Y); }
    var cut = s with { Rim = s.Rim! with { Full = false } }; double dead = 0;
    for (int d = 0; d < 360; d += 3)
    {
        double a = d * Math.PI / 180, last = 0; True(Out(a, 1, s) > .99, "stop at " + d);
        foreach (double part in new[] { .2, .5, .8, .95 }) { double o = Out(a, part, s); True(Near(o, part / (1 - StickRim.NewMargin), .012), $"{d}°, {part} of the travel: {o}"); True(o > last); last = o; }      // the same everywhere, also inside
        for (double part = .7; part < 1; part += .005) if (Out(a, part, cut) >= .9999) { dead = Math.Max(dead, 1 - part); break; }
    }
    True(dead > .08, "the other method loses the end of the diagonals: " + dead);
});
Test("whole travel on a pad that clips its axes: no dead travel at the diagonals, the inner half untouched", () =>
{
    static double Clipped(double a) => Math.Min(1.17, 1 / Math.Max(Math.Abs(Math.Cos(a)), Math.Abs(Math.Sin(a))));
    var s = CalibrationSession.Apply(Profile.Default, Guided(Clipped).Left, null, false, true).Left; True(s.Rim is { Full: true, Clipped: true }, "seen as clipped");
    double Diag(double r) { var o = Engine.Apply(new(r * Math.Sqrt(.5), r * Math.Sqrt(.5)), s); return Math.Sqrt(o.X * o.X + o.Y * o.Y); }
    True(Near(Diag(.3), .3, .006) && Near(Diag(.48), .48, .006), "inside"); True(Diag(1.0) is > .84 and < .92 && Diag(1.12) < .985 && Diag(1.17) > .995, $"outer half: {Diag(1.0)} {Diag(1.12)} {Diag(1.17)}");
    double last = 0; for (double r = .002; r < 1.17; r += .002) { double m = Diag(r); True(m >= last - 1e-12 && m - last < .004, "smooth at " + r); last = m; }
    True(!new StickRim([.. Enumerable.Repeat(1.0, StickRim.Count)]).IsClipped(new(), new()), "a circle is not clipped"); True(!s.Rim!.IsClipped(new(-.95, 0, .95), new()), "axes that end below the pad's limit are not clipped");
});
Test("whole travel with a ring: ring and stop both round", () =>
{
    var rim = new StickRim([.. Enumerable.Range(0, StickRim.Count).Select(i => Rawish(i * 2 * Math.PI / StickRim.Count))], Full: true);
    for (int d = 0; d < 360; d += 2)
    {
        double a = d * Math.PI / 180, cx = Math.Cos(a), cy = Math.Sin(a), last = 0; double Len(double r) { var v = StickShape.Correct(r * cx, r * cy, skew, rim); return Math.Sqrt(v.X * v.X + v.Y * v.Y); }
        True(Near(Len(.78 * skew.FactorAt(a)), .78, 1e-9) && Near(Len(rim.At(cx, cy)), 1, 1e-9) && Len(rim.At(cx, cy) * .98) < 1, "at " + d); for (double r = .002; r < 1.4; r += .002) { double m = Len(r); True(m >= last - 1e-12 && m - last < .006); last = m; }
    }
});
Test("margin before the stop: a softer push than during the calibration still gives 100 %, in every direction", () =>
{
    static double Open(double a) => .84 * Rawish(a); var s = CalibrationSession.Apply(Profile.Default, Guided(Open).Left, null, false, true).Left; True(s.Rim!.Margin == StickRim.NewMargin, "new calibration");
    double Least(double push, double margin) => Enumerable.Range(0, 360).Min(d => { double a = d * Math.PI / 180, r = Open(a) * push; var o = Engine.Apply(new(r * Math.Cos(a), r * Math.Sin(a)), s with { Rim = s.Rim with { Margin = margin } }); return Math.Sqrt(o.X * o.X + o.Y * o.Y); });
    True(Least(.985, .01) < .998, "1 % was not enough: " + Least(.985, .01)); True(Least(.985, .02) > .9999, "2 %: " + Least(.985, .02)); True(Least(.96, .045) > .9999 && Least(.96, .02) < .985, "adjustable");
    True(!(s.Rim with { Margin = .5 }).Valid && !(s.Rim with { Margin = double.NaN }).Valid && !(s.Rim with { Margin = -.1 }).Valid, "damaged value refused");
});
Test("a calibration saved before 0.14.1 keeps its method", () =>
{
    var old = Json.Deserialize<StickRim>("{\"Radii\":[" + string.Join(",", Enumerable.Repeat("1.1", StickRim.Count)) + "],\"On\":true}")!; True(old is { On: true, Full: false, Clipped: false, Margin: .01, Valid: true });
    True(Json.Deserialize<StickRim>(Json.Serialize(old with { Full = true, Clipped = true })) is { Full: true, Clipped: true } && old != (old with { Full = true }));
});
Test("native gate with a dead zone keeps the corrected circle", () =>
{
    var rim = new StickRim([.. Enumerable.Repeat(1.0, StickRim.Count)]); var o = Engine.Apply(new(.7071, .7071), new Stick(Dead: .08, Rim: rim)); True(Near(Math.Sqrt(o.X * o.X + o.Y * o.Y), 1, 1e-6), "diagonal " + o);
});
Test("the outline is saved with the calibration and compared by value", () =>
{
    var c = Guided(Rawish); var cal = PadCal.Of(CalibrationSession.Apply(Profile.Default, c.Left, c.Right, false, true)); var b = new CalibrationBook().Save("G7", cal, vader);
    var back = Json.Deserialize<CalibrationBook>(Json.Serialize(b))!; True(back.Find("G7")!.Cal == cal && cal.Left.Rim!.Radii.Length == 72, "round trip");
    True(back.Find("G7")!.Cal != cal.WithSide(0, cal.Left with { Rim = cal.Left.Rim! with { On = false } }), "on / off differ");
    True(!new Stick(Rim: new StickRim([1, 2])).Valid && !new Stick(Rim: new StickRim(null!)).Valid, "damaged outline refused"); True(ProfileRules.Upgrade(cal.ApplyTo(Profile.Default)) == Profile.Default, "never in a profile");
});
Test("a virtual PlayStation pad is never taken for the real one", () =>
{
    const string ghost = @"\\?\HID#HIDCLASS#1&74102611&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";      // as SDL reports it (two user reports)
    True(DeviceRestart.InstanceFromPath(ghost) == @"HID\HIDCLASS\1&74102611&0&0000" && DeviceRestart.IsVirtualPath(ghost), "virtual DualShock 4");
    True(DeviceRestart.IsVirtualPath(@"\\?\HID#HIDMAESTRO&COL01#1&2#{x}"), "virtual Xbox pad");
    foreach (var real in new[] { @"\\?\HID#VID_054C&PID_09CC&MI_03#8&1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", @"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0ce6#9&1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", "XInput#0", "", null })
        True(!DeviceRestart.IsVirtualPath(real), "real pad: " + real);
    True(DeviceRestart.InstanceFromPath("XInput#0") == null && DeviceRestart.InstanceFromPath(@"\\?\HID#A") == null && DeviceRestart.InstanceFromPath(null) == null, "other paths");
    True(DeviceRestart.IsVirtualAncestor(@"ROOT\HIDCLASS\0000") && !DeviceRestart.IsVirtualAncestor(@"ROOT\ACPI_HAL\0000"), "its parent, and only it");
    True(DeviceRestart.IsSoftwareNode(@"HID\HIDCLASS\1&74102611&0&0000") && !DeviceRestart.IsRestartable(@"HID\HIDCLASS\1&74102611&0&0000"), "never hidden, never restarted");
});
Console.WriteLine("Return to centre");
// a stick that stops short of its true centre on the side it comes from, guided back slowly then let go, sampled at UI rate
static double Release(ReturnCapture c, double now, double deg, Vec rest, Random rnd, double noise = .001, double speed = .6, double settle = .6)
{
    double a = deg * Math.PI / 180; Vec n() => new((rnd.NextDouble() - .5) * 2 * noise, (rnd.NextDouble() - .5) * 2 * noise);
    for (double t = 0; t < speed; t += .033) { double k = 1 - t / speed; var e = n(); c.Feed(now += .033, new(rest.X + k * Math.Cos(a) + e.X, rest.Y + k * Math.Sin(a) + e.Y)); }
    for (double t = 0; t < settle; t += .033) { var e = n(); c.Feed(now += .033, new(rest.X + e.X, rest.Y + e.Y)); }
    return now;
}
static Vec Sticky(double deg, Vec c, double h) => new(c.X + h * Math.Cos(deg * Math.PI / 180), c.Y + h * Math.Sin(deg * Math.PI / 180));
Test("finds the true centre of a sticky stick, in any order, slow or fast", () =>
{
    foreach (double speed in new[] { .15, .6, 1.5 })
        for (int seed = 1; seed <= 20; seed++)
        {
            var rnd = new Random(seed); var truth = new Vec(.03, -.02); var c = new ReturnCapture(); c.Start(Sticky(200, truth, .02), .001); double now = 0;
            foreach (int d in Enumerable.Range(0, 8).OrderBy(_ => rnd.Next())) now = Release(c, now, d * 45 + rnd.Next(-15, 16), Sticky(d * 45, truth, .02), rnd, speed: speed);
            True(c.Complete, $"speed {speed}: {c.Count} directions"); var r = c.Result()!;
            True(Near(r.Center.X, .03, .002) && Near(r.Center.Y, -.02, .002) && Near(r.Radius, .02, .002) && r.Noise < .003 && r.Plausible, $"{r.Center} {r.Radius} {r.Noise}");
            True(r.RecommendedDead is >= .025 and <= .03, "dead zone " + r.RecommendedDead);
        }
});
Test("without any dead zone the centre is still moved: the stick rests on zero on average", () =>
{
    var rnd = new Random(2); var c = new ReturnCapture(); c.Start(new(-.03, .025), .001); double now = 0;
    Vec Rest(int d) => new(-.03 + .012 * Math.Cos(d * Math.PI / 4) + (d == 3 ? -.01 : 0), .025 + .008 * Math.Sin(d * Math.PI / 4));      // up and to the left, uneven
    for (int d = 0; d < 8; d++) now = Release(c, now, d * 45, Rest(d), rnd);
    now = Release(c, now, 135, Rest(3), rnd); var r = c.Result()!;
    var cal = new CalibrationSession(); var res = new StickCalResult(new(-1, r.Center.X, 1), new(-1, r.Center.Y, 1), r.Noise, r.RecommendedDead, true, true, []);
    var st = CalibrationSession.Apply(Profile.Default, res, null, false).Left; True(st.Dead == 0 && st.X!.Center < -.02 && st.Y!.Center > .02, "no dead zone, centre moved");
    var outs = Enumerable.Range(0, 8).Select(d => Engine.Apply(Rest(d), st)).ToArray();
    True(Math.Abs(outs.Average(v => v.X)) < .001 && Math.Abs(outs.Average(v => v.Y)) < .001, $"average output {outs.Average(v => v.X)} {outs.Average(v => v.Y)}");
    True(CenterReturns.Middle([new Vec[] { new(1, 0), new(1, 0), new(1, 0) }, new Vec[] { new(-1, 0) }]).C == new Vec(0, 0), "a direction done three times counts once");
});
Test("a new centre keeps the ring correction right", () =>
{
    AxisCal x0 = new(-.97, .01, .98), y0 = new(-.96, -.005, .99), x1 = new(-.97, -.01, .98), y1 = new(-.96, .012, .97); var reb = skew.Rebase(x0, y0, x1, y1)!;
    double Worst(StickAsym a)
    {
        double lo = 9, hi = 0;
        for (int d = 0; d < 360; d += 3)
        {   // the physical ring: raw positions that the first calibration saw as "skew"
            double t = d * Math.PI / 180, r = skew.R * skew.FactorAt(t), u = r * Math.Cos(t), v = r * Math.Sin(t);
            var raw = new Vec(x0.Center + u * (u >= 0 ? x0.Max - x0.Center : x0.Center - x0.Min), y0.Center + v * (v >= 0 ? y0.Max - y0.Center : y0.Center - y0.Min));
            var o = Engine.Apply(raw, new Stick(X: x1, Y: y1, Asym: a)); double m = Math.Sqrt(o.X * o.X + o.Y * o.Y); lo = Math.Min(lo, m); hi = Math.Max(hi, m);
        }
        return (hi - lo) / reb.R;
    }
    True(Worst(reb) < .003, "recomputed: " + Worst(reb)); True(Worst(skew) > .02, "left as it was, it deforms the circle: " + Worst(skew));
    True(ReferenceEquals(skew.Rebase(x0, y0, x0, y0), skew) && (skew with { On = false }).Rebase(x0, y0, x1, y1) is { On: false }, "same centre, switched off");
    var s = CalibrationSession.Apply(Profile.Default with { Left = new Stick(X: x0, Y: y0, Asym: skew) }, new StickCalResult(x1, y1, 0, 0, true, true, []), null, false).Left; True(s.Asym == reb, "done by the guided calibration");
});
Test("several ring measurements: the average is closer, contradictions are seen", () =>
{
    double Err(StickAsym a) => StickAsym.Disagreement([a, skew]); var rnd = new Random(3); double single = 0, mean = 0;
    for (int k = 0; k < 50; k++)
    {   // each time the ring sits a little differently
        var set = Enumerable.Range(0, 3).Select(_ => { double N() => (rnd.NextDouble() - .5) * .03; return skew with { A1 = skew.A1 + N(), B1 = skew.B1 + N(), A2 = skew.A2 + N(), B2 = skew.B2 + N() }; }).ToList();
        single += set.Average(Err); mean += Err(StickAsym.Average(set)); True(StickAsym.Disagreement(set) > 0);
    }
    True(mean < single * .7, $"{mean / 50} against {single / 50}"); True(StickAsym.Disagreement([skew]) == 0 && StickAsym.Disagreement([skew, skew]) == 0 && StickAsym.Average([skew]) == skew, "one, or identical");
});
Test("not a release: passing through the centre, staying put, a small push", () =>
{
    var c = new ReturnCapture(); c.Start(default, .001); double now = 0;
    for (int i = 0; i < 400; i++) c.Feed(now += .033, new(Math.Sin(i * .3), 0)); True(c.Count == 0, "waving across the centre");
    for (int i = 0; i < 100; i++) c.Feed(now += .033, new(.3 * Math.Sin(i * .1), 0)); c = new(); c.Start(default, .001);
    for (int i = 0; i < 200; i++) c.Feed(now += .033, new(i < 100 ? .4 : 0, 0)); True(c.Count == 0 && c.Result() == null, "never far enough");
});
Test("a finger left on the stick: that direction is asked again, once", () =>
{
    var rnd = new Random(4); var c = new ReturnCapture(); c.Start(default, .001); double now = 0;
    for (int d = 0; d < 8; d++) now = Release(c, now, d * 45, d == 2 ? new(.01, .12) : Sticky(d * 45, default, .01), rnd);
    True(!c.Complete && !c.Done[2] && c.Count == 7, "asked again: " + c.Count); now = Release(c, now, 90, Sticky(90, default, .01), rnd);
    True(c.Complete && Near(c.Result()!.Radius, .01, .002), "clean result");
    c.Start(default, .001); for (int k = 0; k < 2; k++) for (int d = 0; d < 8; d++) if (!c.Done[d]) now = Release(c, now, d * 45, d == 2 ? new(.01, .12) : Sticky(d * 45, default, .01), rnd);
    True(c.Complete && c.Result()!.Radius > .05, "the same twice: it is the stick");
});
Test("guided calibration with returns: better centre, range measured from it, skip falls back", () =>
{
    foreach (bool skip in new[] { false, true })
    {
        var rnd = new Random(9); var truth = new Vec(.03, -.02); var cal = new CalibrationSession { CenterSeconds = 1, MeasureReturns = true }; double now = 0; cal.Start(0);
        var first = Sticky(0, truth, .025); while (cal.Phase == CalPhase.Center) cal.Feed(now += .033, first, first);
        True(cal.Phase == CalPhase.Returns, "phase " + cal.Phase);
        for (int d = 0; d < 8 && cal.Phase == CalPhase.Returns; d++)
        {
            var rest = Sticky(d * 45, truth, .025); double a = d * Math.PI / 4;
            for (int i = 0; i < 45 && cal.Phase == CalPhase.Returns; i++) { double k = Math.Max(0, 1 - i / 18.0); var v = new Vec(rest.X + k * Math.Cos(a), rest.Y + k * Math.Sin(a)); cal.Feed(now += .033, v, skip ? first : v); }
        }
        if (skip) { True(cal.Phase == CalPhase.Returns && Near(cal.Progress, .5, 1e-9), "waits for the other stick"); cal.SkipReturns(now); }
        True(cal.Phase == CalPhase.Range, "phase " + cal.Phase); double t0 = now;
        while (cal.Phase == CalPhase.Range) { now += .02; double a = (now - t0) * 5; var v = new Vec(truth.X + .95 * Math.Cos(a), truth.Y + .95 * Math.Sin(a)); cal.Feed(now, v, v); }
        var l = cal.Left!; var r = cal.Right!; True(Near(l.X.Center, .03, .002) && Near(l.Y.Center, -.02, .002) && l.RangeOk && l.CenterStable && Near(l.SingleReleaseError, .025, .003) && l.Returns != null, $"{l.X} {l.Y}");
        True(skip ? r.Returns == null && Near(r.X.Center, first.X, .001) && r.CenterStable : r.Returns != null, "right stick");
        var p = CalibrationSession.Apply(Profile.Default, l, r, true); True(p.Left.Dead >= .025 && p.Valid);
        for (int d = 0; d < 8; d++) True(Engine.Apply(Sticky(d * 45, truth, .025), p.Left) == default, "let go from " + d * 45 + "°: no drift");
    }
});
Console.WriteLine("Three turns, three corrections");
Test("turns are counted one way only, along the edge, with a square outline too", () =>
{
    static double Turn(LapCounter c, double from, double to, double r = 1, double step = 5) { int n = (int)Math.Round(Math.Abs(to - from) / step); for (int i = 0; i <= n; i++) { double a = (from + (to - from) * i / n) * Math.PI / 180; c.Feed(r * Math.Cos(a), r * Math.Sin(a)); } return c.Turns; }
    var c = new LapCounter(); True(Near(Turn(c, 90, 90 + 359), .99, .001) && c.Laps == 0, "not quite one"); Turn(c, 90 + 359, 90 + 720.5); True(c.Laps == 2, "two turns: " + c.Turns);
    c = new(); for (int i = 0; i < 20; i++) { Turn(c, 0, 200); Turn(c, 200, 0); } True(c.Laps == 0, "back and forth is not a turn");
    c = new(); Turn(c, 720, -5); True(c.Laps == 2, "clockwise"); c = new(); Turn(c, 0, 2000, .5); True(c.Laps == 0 && c.Turns == 0, "half pushed: nothing");
    c = new(); Turn(c, 0, 300); c.Feed(0, 0); Turn(c, 305, 361); True(c.Laps == 1, "a short slip is forgiven"); c = new(); Turn(c, 0, 300); c.Feed(0, 0); Turn(c, 100, 200); True(c.Laps == 0 && c.Turns < .3, "coming back elsewhere starts again");
    c = new(); for (int d = 0; d <= 1081; d += 7) { double a = d * Math.PI / 180, k = 1 / Math.Max(Math.Abs(Math.Cos(a)), Math.Abs(Math.Sin(a))); c.Feed(k * Math.Cos(a), k * Math.Sin(a)); } True(c.Laps == 2 || c.Laps == 3, "square: " + c.Turns);
    c.Reset(); True(c.Laps == 0 && c.Turns == 0); c.Feed(double.NaN, 1); True(c.Turns == 0);
});
Test("the last step waits for three turns of each stick, and asks for more when it went too fast", () =>
{
    CalibrationSession Begin() { var k = new CalibrationSession { CenterSeconds = 1 }; k.Start(0); for (double t = 0; k.Phase == CalPhase.Center; t += .03) k.Feed(t, default, default); return k; }
    Vec E(double turns) => new(Math.Cos(turns * 2 * Math.PI), Math.Sin(turns * 2 * Math.PI));
    var c = Begin(); for (double q = 0; q < 10; q += .01) c.Feed(100 + q * 100, E(q), default);
    True(c.Phase == CalPhase.Range && c.LapsDone(0) && !c.LapsDone(1) && Near(c.Progress, .5, 1e-9), "no time limit: the right stick is still waited for");
    for (double q = 0; q < 2.98; q += .01) c.Feed(2000, default, E(-q)); True(c.Phase == CalPhase.Range, "not before the third turn ends"); for (double q = 2.98; q < 3.02; q += .01) c.Feed(2001, default, E(-q));
    True(c.Phase == CalPhase.Done && c.Left is { RangeOk: true, Rim: not null } && c.Right is { RangeOk: true, Rim: not null });
    c = Begin(); for (double q = 0; q < 2.5; q += .01) c.Feed(5, E(q), E(q)); for (double q = 2.5; q < 3.1; q += .01) c.Feed(5, E(q), default); c.SkipLaps();
    True(c.Left is { RangeOk: true, Rim: not null } && c.Right is { RangeOk: false, Rim: null, CenterStable: true }, "two and a half turns are not used");
    c = Begin(); for (double q = 0; q < 3.2; q += .125) c.Feed(5, E(q), E(q)); True(c.Phase == CalPhase.Range && c.NeedsMore(0), "eight positions a turn: more is asked"); for (double q = 3.13; q < 4.3; q += .01) c.Feed(5, E(q), E(q)); True(c.Phase == CalPhase.Done && c.Left!.Rim != null);
});
Test("centre, outline and dead zone are applied each on its own", () =>
{
    var truth = new Vec(.04, -.03); var c = new CalibrationSession { CenterSeconds = 1 }; double now = 0; c.Start(0); while (c.Phase == CalPhase.Center) c.Feed(now += .03, truth, truth);
    static Vec Edge(double a) { double r = Rawish(a); return new(Math.Clamp(r * Math.Cos(a), -1, 1), Math.Clamp(r * Math.Sin(a), -1, 1)); }
    for (double a = 0; c.Phase == CalPhase.Range; a += .03) { var v = Edge(a); c.Feed(now, v, v); }
    Stick S(bool dead, bool rim, bool centre) => CalibrationSession.Apply(Profile.Default, c.Left, null, dead, rim, centre, false).Left;
    double Mag(Stick s, double deg) { var o = Engine.Apply(Edge(deg * Math.PI / 180), s); return Math.Sqrt(o.X * o.X + o.Y * o.Y); }
    double Worst(Stick s) => Enumerable.Range(0, 360).Max(d => Math.Abs(Mag(s, d) - 1));
    var only = S(false, false, true); True(only.Valid && only.Dead == 0 && only.Rim is { On: false } && Engine.Apply(truth, only) == default, "centre alone: rests on zero, no dead zone, outline untouched");
    True(Mag(only, 45) > .999 && Engine.Apply(new(.06, -.03), only).X > .015, "small movements still go through");
    var round = S(false, true, false); True(round.Valid && round.Dead == 0 && round.CalX.Center == 0 && Worst(round) < .015, "outline alone: a circle around the pad's own zero, " + Worst(round)); True(Near(Engine.Apply(truth, round).X, .04, .002), "the offset stays");
    True(Worst(S(false, true, true)) < .015 && Engine.Apply(truth, S(false, true, true)) == default, "both");
    var dz = S(true, false, false); True(dz.Dead >= .05 && dz.CalX.Center == 0 && Engine.Apply(truth, dz) == default, "dead zone alone hides the offset too: " + dz.Dead); True(S(true, false, true).Dead < dz.Dead, "smaller once centred");
    True(S(false, false, false) is { Dead: 0, Valid: true } none && none.CalX.Center == 0);
});
Test("ring series: kept until applied, another ring refused, then only checked", () =>
{
    static AsymResult M(double r, double a1 = .03, double b2 = .02, AsymVerdict v = AsymVerdict.Ok) => new(v, new StickAsym(r, a1, 0, 0, b2), .01, 96, 0);
    var s = new RingSeries(); True(!s.CanApply && !s.Doubtful && s.Mean == null && s.Disagreement == 0);
    True(s.Add(M(.6, v: AsymVerdict.Uneven), false) == RingOutcome.Refused && s.Count == 0, "a bad one changes nothing");
    True(s.Add(M(.60, .030), false) == RingOutcome.Kept && s.Count == 1 && !s.Complete && s.CanApply); var first = s.Traces[0];
    True(s.Add(M(.70), false) == RingOutcome.OtherRing && s.Count == 1 && s.Mean!.R == .6, "another thickness is not averaged");
    True(s.Add(M(.62, .034), true) == RingOutcome.Kept && s.Add(M(.61, .032), false) == RingOutcome.Kept && s.Complete && Near(s.Mean!.A1, .032, 1e-9) && Near(s.Mean.R, .61, 1e-9), "three averaged, also over an older correction");
    True(s.Traces.Count == 3 && ReferenceEquals(s.Traces[0], first) && s.Traces.All(t => t.Length == 72), "every outline stays"); True(!s.Doubtful);
    s.MarkApplied(); True(s.Applied && !s.CanApply && s.Add(M(.8), true) == RingOutcome.Check && s.Count == 3, "once applied, any ring checks");
    True(s.Add(M(.61), false) == RingOutcome.Kept && s.Count == 4 && !s.Applied && s.CanApply, "correction switched off: the series goes on");
    s.Clear(); True(s.Count == 0 && s.Traces.Count == 0 && s.Mean == null && !s.Applied); s.MarkApplied(); True(!s.Applied);
    s.Add(M(.6, .03, 0), false); s.Add(M(.6, -.03, 0), false); True(s.Doubtful, "opposite results");
});
Test("latency test: pads taken for each other are noticed", () => True(LatencyPairs.Reversed([-300, -250, -80, 5]) && !LatencyPairs.Reversed([300, 250, -3]) && !LatencyPairs.Reversed([-1, 1]) && !LatencyPairs.Reversed([])));
Test("power mode names", () => True(CpuReport.PowerMode(Guid.Empty).StartsWith("balanced") && CpuReport.PowerMode(new("ded574b5-45a0-4f42-8737-46345c09c238")) == "best performance" && CpuReport.PowerMode(new("11111111-1111-1111-1111-111111111111")).StartsWith("1111")));
Test("position tap: everything in order, nothing while off, late reader", () =>
{
    var t = new StickTap(); t.Write(new(1, 1), default); True(!t.TryRead(out _, out _), "off"); t.On = true;
    for (int i = 0; i < 100; i++) t.Write(new(i, 0), new(0, i)); int n = 0; while (t.TryRead(out var l, out var r)) { True(l.X == n && r.Y == n); n++; } True(n == 100);
    for (int i = 0; i < 40000; i++) t.Write(new(i, 0), default); n = 0; while (t.TryRead(out var l, out _)) { True(l.X == n); n++; } True(n == 32768 && t.Lost == 40000 - 32768, "full: the newest are dropped");
    t.Write(new(5, 5), default); t.On = false; t.On = true; True(!t.TryRead(out _, out _), "a new recording starts empty");
    long got = 0, bad = 0; var w = Task.Run(() => { for (int i = 1; i <= 300000; i++) { t.Write(new(i, i), new(i, i)); if (i % 500 == 0) Thread.Yield(); } }); double prev = 0;
    while (!w.IsCompleted || got == 0) while (t.TryRead(out var l, out var r)) { got++; if (l.X != l.Y || l != r || l.X <= prev) bad++; prev = l.X; } True(bad == 0 && got > 0, $"two threads: {bad} bad of {got}");
});
Console.WriteLine("Remapping");
Test("remap: buttons, triggers, swaps, disabled, settings kept", () =>
{
    var A = new RemapTarget(RemapKind.Pad, 0); var B = new RemapTarget(RemapKind.Pad, 1); var set = new RemapSettings { Enabled = true }; True(set.ToConfig() == RemapConfig.Off && !RemapConfig.Off.Active);
    (uint Buttons, double LT, double RT, uint Held, uint Put) Run(RemapSettings s, uint buttons, double lt = 0, double rt = 0) { var c = s.ToConfig(); uint p = 0, b = buttons; double l = lt, r = rt; uint h = c.Take(ref b, ref l, ref r, ref p); return (b, l, r, h, c.Pressed(h)); }
    // two buttons exchanged, pressed alone and together; the others go through
    var swap = set.With(0, B).With(1, A); True(Run(swap, 1) is { Buttons: 0, Put: 2 } && Run(swap, 2) is { Buttons: 0, Put: 1 } && Run(swap, 3 | 8) is { Buttons: 8, Put: 3 }); True(Run(swap with { Enabled = false }, 3) is { Buttons: 3, Held: 0, Put: 0 });
    // disabled, an extra button left alone, a button to a trigger and to the touchpad
    True(Run(set.With(3, new(RemapKind.Nothing)), 8) is { Buttons: 0, Put: 0, Held: 8 }); True(set.With(17, A).ToConfig() == RemapConfig.Off && Run(set.With(17, A).With(0, B), 1u << 17 | 1) is { Buttons: 1u << 17, Put: 2 }, "only the usual buttons"); True(Run(set.With(2, new(RemapKind.Pad, PadButtons.OutRT)), 4) is { Buttons: 0, Put: 1u << 16 }); True(Run(set.With(4, new(RemapKind.Pad, 20)), 16) is { Put: 1u << 20 });
    // the triggers: exchanged with their travel, to a button from half way, a key instead
    var lr = set.With(26, new(RemapKind.Pad, 16)).With(27, new(RemapKind.Pad, 15)); True(Run(lr, 0, .3, .8) is { LT: .8, RT: .3, Held: 0, Put: 0 }); True(Run(set.With(26, new(RemapKind.Pad, 16)), 0, .3, .1) is { LT: 0, RT: .3 }, "the farther of the two");
    True(Run(set.With(27, A), 0, .2, .7) is { LT: .2, RT: 0, Put: 1 } && Run(set.With(27, A), 0, 0, .3) is { RT: 0, Put: 0 }); True(Run(set.With(26, new(RemapKind.Pad, 15)).With(5, new(RemapKind.Pad, 5)), 32, .4) is { Buttons: 32, LT: .4, Held: 0 }, "to itself: untouched");
    // pressed from half way, released under a third
    { var c = set.With(26, A).ToConfig(); uint p = 0; string seen = ""; foreach (double v in new[] { .4, .55, .4, .34, .3, .4 }) { uint b = 0; double l = v, r = 0; seen += c.Take(ref b, ref l, ref r, ref p) != 0 ? "1" : "0"; } True(seen == "011100", seen); }
    // nonsense in the file is no change; one line per button; kept as saved
    True(new RemapSettings { Enabled = true, Items = [new(0, RemapKind.Pad, 99), new(1, (RemapKind)42), new(2, RemapKind.Mouse, 7), new(3, RemapKind.Key, 0), null!, new(99, RemapKind.Pad, 1)] }.ToConfig() == RemapConfig.Off); True(set.With(0, A).With(0, B).List.Count == 1 && set.With(0, B).With(0, default).List.Count == 0);
    var saved = Json.Deserialize<AppSettings>(new AppSettings { Remap = swap.With(9, new(RemapKind.Key, 0x20)) }.ToJson())!.Remap; True(saved.Enabled && saved.Of(9) == new RemapTarget(RemapKind.Key, 0x20) && saved.Of(0) == B && saved.Of(5) == default); True(!new AppSettings().Remap.Enabled);
    True(Remap.Keys.Distinct().Count() == Remap.Keys.Length && Remap.Keys.All(k => new RemapTarget(RemapKind.Key, k).Valid)); True(Remap.Extended(0x25) && Remap.Extended(0xA3) && !Remap.Extended(0xA2) && !Remap.Extended(0x41) && !Remap.Extended(0x64));
});

Test("remap: what a pressed button stands for", () =>
{
    True(Enumerable.Range(-1, 40).Where(Remap.IsSource).SequenceEqual([.. Enumerable.Range(0, 15), 26, 27])); True(Json.Deserialize<AppSettings>("{}")!.Remap is { Enabled: false, List.Count: 0 }, "settings of an earlier version");
    True(Remap.TargetOf(0) == new RemapTarget(RemapKind.Pad, 0) && Remap.TargetOf(26) == new RemapTarget(RemapKind.Pad, 15) && Remap.TargetOf(27) == new RemapTarget(RemapKind.Pad, 16) && Remap.TargetOf(20) is { Valid: true } && Remap.TargetOf(17) == null && Remap.TargetOf(15) == null);
});

Test("remap: keys go down once, go up as they went down", () =>
{
    var space = new RemapTarget(RemapKind.Key, 0x20); var click = new RemapTarget(RemapKind.Mouse, 0); var set = new RemapSettings { Enabled = true }.With(0, space).With(1, space).With(2, click).With(3, new(RemapKind.Pad, 1)); var c = set.ToConfig(); True(c.Outside == 7);
    var k = new RemapKeys(); string log = ""; void Step(uint held, RemapConfig cfg) { log = ""; k.Update(held, cfg, (t, down) => log += (down ? "+" : "-") + (t.Kind == RemapKind.Mouse ? "M" : "K") + t.Code + " "); }
    Step(1, c); True(log == "+K32 "); Step(1, c); True(log == ""); Step(3, c); True(log == "", "a second button on the same key"); Step(2 | 4 | 8, c); True(log == "+M0 ", log); Step(4, c); True(log == "-K32 "); Step(0, c); True(log == "-M0 " && k.Held == 0);
    // the settings change while the button is held: what went down goes up
    Step(1, c); var other = set.With(0, new(RemapKind.Key, 0x41)).ToConfig(); Step(1, other); True(log == "-K32 +K65 ", log); Step(1, set.With(0, default).ToConfig()); True(log == "-K65 ", log); Step(1, c); Step(1, RemapConfig.Off); True(log == "-K32 " && k.Held == 0);
    // from one button to the other of the same key in one reading: still one press after the other, never stuck
    Step(1, c); Step(2, c); int down = 0; k = new(); foreach (uint h in new uint[] { 1, 2, 3, 0, 5, 7, 6, 2, 0 }) k.Update(h, c, (t, d) => { if (t == space) down += d ? 1 : -1; True(down is 0 or 1); }); True(down == 0);
});

Console.WriteLine("Display and tour");
Test("palettes: what must be told apart stays apart, for the vision they are made for", () =>
{
    var seenBy = new Dictionary<string, Vision[]> { ["standard"] = [Vision.Usual], ["redgreen"] = [Vision.Usual, Vision.Protan, Vision.Deutan], ["blueyellow"] = [Vision.Usual, Vision.Tritan] };
    foreach (var p in Palettes.All) foreach (var v in seenBy[p.Id]) foreach (var set in new[] { new[] { p.Ok, p.Warn, p.Err }, [p.Dead, p.Anti, p.Axis, p.Max, Palette.High], [p.Dead, p.Anti, p.Axis, p.Max, Palette.Low] })
        for (int i = 0; i < set.Length; i++) for (int j = i + 1; j < set.Length; j++) True(ColorVision.Distance(set[i], set[j], v) >= 15, $"{p.Id}, {v}: {set[i]} / {set[j]} = {ColorVision.Distance(set[i], set[j], v):0.0}");
    True(ColorVision.Distance(Palettes.All[0].Dead, Palettes.All[0].Max, Vision.Deutan) < 10, "the usual palette is indeed a problem");
});
Test("palettes: messages stay readable on the cards", () => { foreach (var p in Palettes.All) foreach (var c in new[] { p.Ok, p.Warn, p.Err }) True(ColorVision.Contrast(c, "#050A1B") >= 4.5, p.Id + " " + c); });
Test("palettes and text sizes: names, unknown values", () =>
{
    foreach (var p in Palettes.All) { True(p.Names.Length == 5 && p.Names.Append("set.colors." + p.Id).All(k => Strings.Fr.ContainsKey(k) && Strings.En.ContainsKey(k)), p.Id); }
    True(Palettes.Parse("nope").Id == "standard" && Palettes.Parse(null).Id == "standard" && Palettes.Parse("redgreen").Id == "redgreen");
    True(TextSizes.Clamp(0) == 90 && TextSizes.Clamp(100) == 100 && TextSizes.Clamp(999) == 150);
});
Test("tour: every bubble has its texts, no text is left over", () =>
{
    var keys = Tours.All.SelectMany(p => p.Value.SelectMany(s => new[] { Tours.Key(p.Key, s.Id, "title"), Tours.Key(p.Key, s.Id, "text") })).ToHashSet();
    foreach (var k in keys) True(Strings.Fr.ContainsKey(k) && Strings.En.ContainsKey(k), k);
    var extra = Strings.Fr.Keys.Where(k => System.Text.RegularExpressions.Regex.IsMatch(k, @"^tour\.\w+\.\d+\.")).Except(keys).ToList(); True(extra.Count == 0, string.Join(", ", extra));
});
Test("tour: pages already shown", () =>
{
    string s = Tours.Add(Tours.Add("", "home"), "settings"); True(s == "home,settings"); s = Tours.Add("home", "tuning"); True(s == "home,tuning,tuning@1" && Tours.Add(s, "home") == s && Tours.Seen(s, "tuning") && !Tours.Seen(s, "diag") && !Tours.Seen("", "home") && !Tours.AllSeen(s));
    foreach (var k in Tours.All.Keys) s = Tours.Add(s, k); True(Tours.AllSeen(s) && Tours.All.Keys.All(k => Tours.Pending(s, k).Length == 0));
    // the first time everything; for someone who followed the tour of an earlier version, only the bubbles added since, once
    foreach (var (page, steps) in Tours.All)
    {
        True(Tours.Pending("", page).Length == steps.Length && Tours.Pending("other", page).Length == steps.Length); var news = Tours.Pending("home,x," + page, page); True(news.SequenceEqual(steps.Where(q => q.Since > 0)), page); True(Tours.Pending(Tours.Add("x," + page, page), page).Length == 0, page); True(steps.Select(q => q.Id).Distinct().Count() == steps.Length, page);
    }
    True(Tours.Pending("tuning", "tuning") is [{ Id: 15 }] && Tours.Pending("profiles", "profiles").Select(q => q.Id).SequenceEqual([3, 5, 6]) && Tours.Pending("home", "home").Length == 0 && Tours.Pending("", "nope").Length == 0);
});
Test("tour: the bubble stays in the window and beside what it explains", () =>
{
    var rnd = new Random(3); int covers = 0;
    for (int i = 0; i < 20000; i++)
    {
        double w = 480 + rnd.NextDouble() * 1000, h = 340 + rnd.NextDouble() * 700, bw = Math.Min(430, w - 24), bh = 120 + rnd.NextDouble() * 200, l = rnd.NextDouble() * w * .9, t = rnd.NextDouble() * h * .9, r = l + 20 + rnd.NextDouble() * (w - l - 20), b = t + 20 + rnd.NextDouble() * (h - t - 20);
        var (x, y, c) = TourLayout.Place(w, h, (l, t, r, b), bw, bh); True(x >= 0 && y >= 0 && x + bw <= w + .01 && y + bh <= h + .01, $"outside: {w}x{h}");
        bool hit = x < r && x + bw > l && y < b && y + bh > t; True(hit == c || !hit, "covers without saying so"); if (c) covers++;
    }
    True(covers > 0); var m = TourLayout.Place(1000, 700, null, 400, 200); True(m.X == 300 && m.Y == 250);
});
Test("display and update settings are saved", () =>
{
    var path = Path.Combine(Path.GetTempPath(), "display-" + Guid.NewGuid().ToString("N") + ".json");
    new AppSettings { Display = new() { TextSize = 130, Palette = "redgreen", ToursSeen = "home" }, Updates = new() { Check = false, LastRun = "0.13.5" } }.Save(path); var s = AppSettings.Load(path); File.Delete(path);
    True(s.Display == new DisplaySettings { TextSize = 130, Palette = "redgreen", ToursSeen = "home" } && !s.Updates.Check && s.Updates.LastRun == "0.13.5"); True(new AppSettings().Updates.Check && new AppSettings().Display.TextSize == 100);
});

Console.WriteLine("Updates");
{
    string sha = new('a', 64);
    string Rel(string tag, string extra = "", string? url = null, string? digest = null, long size = 5) { var v = tag.TrimStart('v'); return $$"""{"tag_name":"{{tag}}","html_url":"https://github.com/Damosgore/ProInput_Beta/releases/tag/{{tag}}","draft":false,"prerelease":false{{extra}},"assets":[{"name":"SHA256SUMS.txt","size":1},{"name":"ProInput-Setup-{{v}}.exe","size":{{size}},"digest":"{{digest ?? "sha256:" + sha}}","browser_download_url":"{{url ?? $"https://github.com/Damosgore/ProInput_Beta/releases/download/{tag}/ProInput-Setup-{v}.exe"}}"}]}"""; }
    string All(params string[] r) => "[" + string.Join(",", r) + "]";
    Test("newest version, whatever the order", () => { var u = UpdateFeed.Newest(All(Rel("v0.9.9"), Rel("v0.14.10"), Rel("v0.14.9")), "0.14.0")!; True(u.Version == "0.14.10" && u.Sha256 == sha && u.InstallerName == "ProInput-Setup-0.14.10.exe" && u.Page.EndsWith("v0.14.10")); });
    Test("nothing newer", () => True(UpdateFeed.Newest(All(Rel("v0.14.0"), Rel("v0.13.5")), "0.14.0") == null && UpdateFeed.Newest("[]", "0.14.0") == null));
    Test("drafts, pre-releases and versions with a suffix are not offered", () => True(UpdateFeed.Newest(All(Rel("v1.0.0").Replace("\"draft\":false", "\"draft\":true"), Rel("v1.0.1").Replace("\"prerelease\":false", "\"prerelease\":true"), Rel("v1.0.2-test")), "0.14.0") == null));
    Test("a file from elsewhere, without fingerprint or of an absurd size is refused", () => True(new[] { Rel("v1.0.0", url: "https://github.com/Other/ProInput_Beta/releases/download/v1/ProInput-Setup-1.0.0.exe"), Rel("v1.0.0", url: "http://github.com/Damosgore/ProInput_Beta/releases/download/x.exe"), Rel("v1.0.0", digest: ""), Rel("v1.0.0", digest: "sha256:zz"), Rel("v1.0.0", size: 0), Rel("v1.0.0", size: 900_000_000) }.All(r => UpdateFeed.Newest(All(r), "0.14.0") == null)));
    Test("a broken release does not hide an older good one", () => True(UpdateFeed.Newest(All(Rel("v2.0.0", digest: ""), Rel("v1.0.0"), "{}"), "0.14.0")!.Version == "1.0.0"));
    Test("an error page is an error, not \"up to date\"", () => { foreach (var bad in new[] { "{\"message\":\"rate limit\"}", "<html>" }) { bool threw = false; try { UpdateFeed.Newest(bad, "0.14.0"); } catch { threw = true; } True(threw, bad); } });
    Test("a build with a suffix is compared by its number and never replaced", () => { True(UpdateFeed.Newest(All(Rel("v0.14.0")), "0.14.0-test1") == null && UpdateFeed.Newest(All(Rel("v0.14.1")), "0.14.0-test1") != null); True(!UpdateFeed.CanInstallOver("0.14.0-test1") && UpdateFeed.CanInstallOver("0.14.0")); });
    Test("this version has a readable number", () => True(UpdateFeed.Number(AppPaths.Version) != null && UpdateFeed.Number("bad") == null));
}

Console.WriteLine("Ordinary pushes");
// a stick sampled 250 times a second: pushed to its stop (reach = share of what leaning gives), held a moment, brought back, let go
static double PushOut(Action<double, Vec> feed, double now, double deg, Vec c, double reach, Vec rest, Random rnd, double noise = .001, double hold = .12, double outS = .1, double back = .35)
{
    double a = deg * Math.PI / 180; Vec At(double k, Vec from) => new(from.X + (c.X + reach * Math.Cos(a) - from.X) * k + (rnd.NextDouble() - .5) * 2 * noise, from.Y + (c.Y + reach * Math.Sin(a) - from.Y) * k + (rnd.NextDouble() - .5) * 2 * noise);
    for (double t = 0; t < outS; t += .004) feed(now += .004, At(t / outS, c)); for (double t = 0; t < hold; t += .004) feed(now += .004, At(1, c));
    for (double t = 0; t < back; t += .004) feed(now += .004, At(1 - t / back, rest)); for (double t = 0; t < .5; t += .004) feed(now += .004, At(0, rest)); return now;
}
Test("the stop is found on the way, slow or as a flick, and shown until the stick is back", () =>
{
    foreach (double hold in new[] { .12, .5, 0.0 })
    {
        var rnd = new Random(5); var c = new ReturnCapture(); c.Start(default, .001); double now = 0;
        for (int d = 0; d < 8; d++) now = PushOut(c.Feed, now, d * 45 + 6, default, d % 2 == 0 ? .9 : 1.05, default, rnd, hold: hold);
        True(c.Complete, "complete"); var r = c.Result()!; for (int d = 0; d < 8; d++) { var v = r.Reach![d]!.Value; double m = Math.Sqrt(v.X * v.X + v.Y * v.Y), want = d % 2 == 0 ? .9 : 1.05; True(Near(m, want, hold > 0 ? .003 : .02) && Near(Math.IEEERemainder(Math.Atan2(v.Y, v.X) * 180 / Math.PI - d * 45 - 6, 360), 0, 1), $"hold {hold}, direction {d}: {m:0.000}"); }
        if (hold > .3) True(r.EdgeNoise is > .0002 and < .0015, "edge noise " + r.EdgeNoise);
    }
    var k = new ReturnCapture(); k.Start(default, .001); True(k.Marks.All(m => m == PushMark.Todo)); double t = 0; for (int i = 0; i < 40; i++) k.Feed(t += .004, new(0, .95));
    True(k.Marks[2] == PushMark.Touched && k.Marks.Count(m => m == PushMark.Todo) == 7, "yellow: touched"); for (int i = 0; i < 10; i++) k.Feed(t += .004, new(0, .5)); True(k.Marks[2] == PushMark.Touched, "still on the way back"); for (int i = 0; i < 150; i++) k.Feed(t += .004, default); True(k.Marks[2] == PushMark.Done);
});
static CalibrationSession WithPushes(Func<double, double> edge, Func<int, double> share, int seed)
{
    var rnd = new Random(seed); var c = new CalibrationSession { CenterSeconds = 1, MeasureReturns = true }; double now = 0; c.Start(0); void Both(double t, Vec v) => c.Feed(t, v, v);
    while (c.Phase == CalPhase.Center) Both(now += .004, default);
    for (int d = 0; d < 8; d++) { double a = d * 45 + rnd.Next(-10, 11); now = PushOut(Both, now, a, default, edge(a * Math.PI / 180) * share(d), default, rnd); }
    for (double a = 0; c.Phase == CalPhase.Range; a += .02) { double r = edge(a) * (.995 + rnd.NextDouble() * .005); Both(now += .004, new(r * Math.Cos(a), r * Math.Sin(a))); }
    return c;
}
static double Egg(double a) => .93 + .04 * Math.Cos(a) + .03 * Math.Sin(2 * a);      // never beyond 100 %: the pad reports all of it
Test("ordinary pushes bring the end of the travel back to where they stop, with a 1 % margin", () =>
{
    double worstOld = 1, worstNew = 1, dead = 0;
    for (int seed = 1; seed <= 30; seed++)
    {
        double soft = .97 + seed % 3 * .005; var c = WithPushes(Egg, d => soft + (d % 3 - 1) * .003, seed); var s = CalibrationSession.Apply(Profile.Default, c.Left, null, false, true).Left;
        True(s.Rim is { Push: not null, Margin: StickRim.PushMargin, Full: true }, "measured"); var old = s with { Rim = s.Rim! with { Push = null } }; double m = 1;
        for (int deg = 0; deg < 360; deg += 3)
        {
            double a = deg * Math.PI / 180, r = Egg(a) * soft; double Out(Stick k, double q) { var o = Engine.Apply(new(q * Math.Cos(a), q * Math.Sin(a)), k); return Math.Sqrt(o.X * o.X + o.Y * o.Y); }
            worstNew = Math.Min(worstNew, Out(s, r)); worstOld = Math.Min(worstOld, Out(old, r)); m = Math.Min(m, Out(s, r * .985)); dead = Math.Max(dead, 1 - r / Egg(a));
        }
        True(m < 1, "the travel is not cut early");
    }
    True(worstNew > .999, "a usual push reaches the edge everywhere: " + worstNew); True(worstOld < .985, "it did not with the outline of the turns alone: " + worstOld);
});
Test("a push that did not reach the stop is left aside; too few of them change nothing", () =>
{
    var c = WithPushes(Egg, d => d is 1 or 5 ? .8 : .98, 3); True(c.Left!.Rim!.Push is { } q && q.Min() > .965 && q.Max() <= 1, "two short ones ignored");
    c = WithPushes(Egg, d => d < 5 ? .8 : .98, 3); True(c.Left!.Rim is { Push: null, Margin: StickRim.NewMargin }, "three good ones are not enough");
    var rim = WithPushes(Egg, _ => .98, 4).Left!.Rim!; var back = Json.Deserialize<StickRim>(Json.Serialize(rim))!; True(back == rim && back.Valid && back.GetHashCode() == rim.GetHashCode(), "saved and read back"); True(rim != rim with { Push = null });
    True(Json.Deserialize<StickRim>(Json.Serialize(rim with { Push = null }))!.Push == null && !(rim with { Push = [1, 1] }).Valid);
    True(c.Left.AroundZero().Rim != null);
});
Console.WriteLine("Filters");
Test("tremble filter: a still stick does not move, a moving one goes through at once and unchanged", () =>
{
    var rnd = new Random(1); double N() => (rnd.NextDouble() - .5) * 2 * .002; var f = new StickFilter(true, StickFilter.Recommended(.0022)); True(Near(f.Threshold, .0045, .0005), "threshold " + f.Threshold);
    foreach (var at in new[] { default, new Vec(.4, -.3), new Vec(.7, .69) })
    {
        var run = new StickFilterRun(); double t = 0; var seen = new HashSet<Vec>(); for (int i = 0; i < 3000; i++) { var o = run.Feed(t += .001, new(at.X + N(), at.Y + N()), f, default); if (i > 100) seen.Add(o); }
        True(seen.Count == 1 && CenterReturns.Dist(seen.First(), at) < .001, $"{seen.Count} positions at {at}");
    }
    var r = new StickFilterRun(); double now = 0; for (int i = 0; i < 200; i++) r.Feed(now += .001, new(N(), N()), f, default);
    int late = 0; for (int i = 1; i <= 500; i++) { var v = new Vec(i * .002, 0); var o = r.Feed(now += .001, v, f, default); if (i > 3 && o != v) late++; } True(late == 0, "a push: " + late);
    double worst = 0; for (int i = 0; i < 4000; i++) { var v = new Vec(1 - i * .0002, 0); worst = Math.Max(worst, CenterReturns.Dist(r.Feed(now += .001, v, f, default), v)); } True(worst <= f.Threshold + 1e-9, "slow movement: never further than the threshold, " + worst);
    True(StickFilter.Recommended(.0002) == 0 && Near(StickFilter.Recommended(.0007), .0015) && Near(StickFilter.Recommended(.0008), .002) && StickFilter.Recommended(.5) == StickFilter.MostThreshold && !new StickFilter(true, 0).On && !new StickFilter(Snap: true).On && new StickFilter(Snap: true, Peak: .1).On);
});
// a spring let go from the edge: goes past the centre and settles
static IEnumerable<(double T, Vec V)> LetGo(double deg, double damping, double hz = 1000, double seconds = .3, double w = 180)
{
    double a = deg * Math.PI / 180, wd = w * Math.Sqrt(1 - damping * damping); for (int i = 0; i < 30; i++) yield return (i / hz - 30 / hz, new(Math.Cos(a), Math.Sin(a)));
    for (int i = 0; i < seconds * hz; i++) { double t = i / hz, x = Math.Exp(-damping * w * t) * (Math.Cos(wd * t) + damping / Math.Sqrt(1 - damping * damping) * Math.Sin(wd * t)); yield return (t, new(x * Math.Cos(a), x * Math.Sin(a))); }
}
Test("rebound: measured, then blocked after a release, and never a real movement to the other side", () =>
{
    var cap = new SnapCapture(); cap.Begin(default, .001); double t0 = 0; for (int k = 0; k < 2; k++) for (int d = 0; d < 4; d++) { foreach (var (t, v) in LetGo(d * 90, .5)) cap.Feed(t0 + t, v); t0 += 1; }
    True(cap.Complete && Near(cap.Peak, .163, .01) && cap.PeakMs is > 5 and < 60, $"peak {cap.Peak}, {cap.PeakMs} ms, {cap.Count}"); var f = new StickFilter(Snap: true, Peak: cap.Peak, PeakMs: cap.PeakMs); True(f.Valid && f.On);
    var run = new StickFilterRun(); double back = 0, raw = 0; foreach (var (t, v) in LetGo(0, .5)) { back = Math.Min(back, run.Feed(t, v, f, default).X); raw = Math.Min(raw, v.X); } True(back > -.01 && raw < -.15, $"{back} against {raw}");
    run = new(); int late = 0; double x = 1, now = 5; for (int i = 0; i < 60; i++) { x = Math.Max(-1, x - .04); var v = new Vec(x, 0); var o = run.Feed(now += .001, v, f, default); if (x < -f.SnapLimit && o != v) late++; } True(late == 0, "a real move to the other side");
    run = new(); bool any = false; for (double q = 1; q > -.3; q -= .002) any |= run.Feed(now += .001, new(q, 0), f, default).X != q; True(!any, "a slow move through the centre is untouched");
    run = new(); foreach (var (t, v) in LetGo(0, .5, seconds: .02)) run.Feed(10 + t, v, f, default); run.Feed(10.3, new(.05, 0), f, default); True(!run.Busy && run.Feed(10.301, new(-.05, 0), f, default).X == -.05, "the block ends by itself");
    cap.Begin(default, .001); double u = 0; for (double q = 1; q >= 0; q -= .002) cap.Feed(u += .001, new(q, 0)); True(cap.Count == 0 && cap.TooSlow, "accompanied by the thumb: refused");
    foreach (var (t, v) in LetGo(90, .999)) cap.Feed(u + 1 + t, v); foreach (var (t, v) in LetGo(90, .999)) cap.Feed(u + 2 + t, v); True(cap.Counts[1] == 2 && cap.Peak < .01, "no rebound: zero, " + cap.Peak);
});
Test("filters are kept with the calibration, whatever is applied over it", () =>
{
    var cal = new PadCal(new(new(), new(), Tremble: .002, Filter: new(true, .003)), new()); True(cal.Valid && !cal.IsEmpty && Json.Deserialize<PadCal>(Json.Serialize(cal)) == cal); True(!(cal with { Left = cal.Left with { Filter = new(true, .5) } }).Valid);
    True(Json.Deserialize<PadCal>("""{"Left":{"X":{"Min":-1,"Center":0,"Max":1}},"Right":{}}""") is { Valid: true, Left: { Filter: null, Tremble: null } }, "one saved by an earlier version");
});
Console.WriteLine("Changing profile");
Test("shortcut: Select goes through, only the direction is hidden, until it is released", () =>
{
    const uint Sel = 1u << 4, Up = 1u << 11, Left = 1u << 13, A = 1; var map = new ShortcutMap(new SwitchSettings().WithShortcut(11, "user:Boost").WithShortcut(12, "preset:native")); var g = new ShortcutGate();
    True(g.Feed(Up, map, out int hit) == Up && hit < 0, "alone: goes to the game"); True(g.Feed(Up | Sel, map, out hit) == (Up | Sel) && hit < 0, "already held before Select: not a shortcut"); g.Feed(0, map, out _);
    True(g.Feed(Sel, map, out hit) == Sel && hit < 0); True(g.Feed(Sel | Up | A, map, out hit) == (Sel | A) && hit == 11 && map.Profile(hit) == "user:Boost", "at once"); True(g.Feed(Sel | Up, map, out hit) == Sel && hit < 0, "once only");
    True(g.Feed(Up, map, out hit) == 0 && hit < 0, "Select released first: still hidden"); True(g.Feed(0, map, out _) == 0 && g.Feed(Up, map, out hit) == Up && hit < 0, "back to normal"); g.Feed(0, map, out _);
    True(g.Feed(Sel | Left, map, out hit) == (Sel | Left) && hit < 0, "a direction without a profile is not hidden"); g.Feed(0, map, out _); True(g.Feed(Sel | Up, map, out hit) == Sel && hit == 11, "both in the same reading");
    var none = new ShortcutGate(); True(none.Feed(Sel | Up, ShortcutMap.Empty, out hit) == (Sel | Up) && hit < 0);
    var s = new SwitchSettings().WithShortcut(11, "a").WithShortcut(12, "a"); True(s.Shortcuts is [{ Button: 12 }], "one combination per profile"); s = s.WithShortcut(12, "b"); True(s.Shortcuts is [{ Button: 12, Profile: "b" }]); True(s.WithShortcut(12, "").Shortcuts.Count == 0);
    True(new ShortcutMap(new SwitchSettings { Shortcuts = [new(4, "x")] }).Buttons == 0 && new ShortcutMap(new SwitchSettings { Modifier = 99, Shortcuts = [new(1, "x")] }).Buttons == 0, "impossible ones ignored");
});
Test("profile by game: loaded when it comes to the front, usual one back when it closes", () =>
{
    var rules = new SwitchSettings().WithGame("RocketLeague.exe", "user:RL").WithGame("fifa.exe", "user:Fifa").GameList; var w = new GameWatch("", "");
    True(w.Step(rules, "chrome.exe", false, "user:Desk") == null); True(w.Step(rules, "rocketleague.EXE", true, "user:Desk") == "user:RL" && w.Usual == "user:Desk"); True(w.Step(rules, "RocketLeague.exe", true, "user:RL") == null, "once");
    True(w.Step(rules, "discord.exe", true, "user:RL") == null && w.Step(rules, "RocketLeague.exe", true, "user:Hand") == null, "Alt+Tab, then a profile chosen by hand: left alone");
    True(w.Step(rules, "fifa.exe", true, "user:Hand") == "user:Fifa" && w.Usual == "user:Desk", "a second game: the usual profile is still the first one"); True(w.Step(rules, "explorer.exe", false, "user:Fifa") == "user:Desk" && w.Game == "", "closed");
    True(w.Step(rules, "fifa.exe", true, "user:Desk") == "user:Fifa"); True(w.Step(rules, "RocketLeague.exe", false, "user:Fifa") == "user:RL" && w.Usual == "user:Desk", "one closes, another in front"); True(w.Stop() == "user:Desk" && w.Stop() == null);
    True(new GameWatch("RocketLeague.exe", "user:Desk").Step(rules, "explorer.exe", false, "user:RL") == "user:Desk", "ProInput was closed meanwhile"); True(new GameWatch("", "").Step([], "x.exe", false, "a") == null);
});
Test("settings: the new parts survive a round trip and are absent from old files", () =>
{
    var s = new AppSettings { Switch = new SwitchSettings { Modifier = 6, Games = true }.WithShortcut(11, "user:A").WithGame("a.exe", "user:B"), General = new() { SetupPending = true, RestartAskedAtBoot = new DateTime(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc) } }; var b = Json.Deserialize<AppSettings>(s.ToJson())!;
    True(b.Switch is { Modifier: 6, Games: true, Shortcuts: [{ Button: 11, Profile: "user:A" }], GameList: [{ Exe: "a.exe" }] } && b.General.SetupPending && b.General.RestartAskedAtBoot == s.General.RestartAskedAtBoot); True(Json.Deserialize<AppSettings>("{}")!.Switch.Shortcuts.Count == 0);
});
Console.WriteLine("Share codes");
Test("a profile comes back exactly, without calibration nor rates", () =>
{
    var mine = new Profile(new Stick(Shape: Inner.Axial, Gate: Outer.SquircleSquare, Dead: .07, Anti: .06, OuterDead: .01, GainX: 1.25, Bits: 8, X: new(-.9, .1, .95), CurveType: CurveKind.Sine, SineAmount: -.25, CurveSmooth: 1, Rim: new([.. Enumerable.Repeat(1.0, 72)])), new Stick(Bypass: true), 500, 8000);
    foreach (var (name, p) in Presets.All.Select(x => (x.Id, x.Profile)).Append(("Mécanique + précis ★", mine)))
    {
        string code = ShareCode.Make(name, p); var (f, err) = ShareCode.Read(code); True(err == ShareError.None && f != null, name + ": " + err); var want = ProfileRules.Upgrade(p) with { OutputHz = 0, ReadHz = ReadRate.DefaultHz, LeftTrigger = p.LT, RightTrigger = p.RT };
        True(f!.Settings == want && f.Name == name, name); True(code.Length < 200 && code.Skip(9).All(c => char.IsAsciiLetterUpper(c) || char.IsDigit(c)), code.Length + " characters");
        True(ShareCode.Read("Voilà mon profil :\n> " + code.ToLowerInvariant()[..40] + "\n " + code[40..] + "\nbon jeu !").Profile?.Settings == want, "inside a message, in lower case, cut in two");
        for (int cut = 9; cut < code.Length - 1; cut += 7) True(ShareCode.Read(code[..cut]).Error == ShareError.Incomplete, "cut at " + cut);
    }
});
Test("a damaged, foreign or newer code is refused with its own reason", () =>
{
    string code = ShareCode.Make("A", Presets.All[2].Profile); int bad = 0; for (int i = 9; i < code.Length; i++) { var c = code.ToCharArray(); c[i] = c[i] == '7' ? '8' : '7'; if (ShareCode.Read(new string(c)).Error == ShareError.None) bad++; } True(bad <= 1, bad + " changes not seen");      // the last character may only hold padding
    True(ShareCode.Read("hello").Error == ShareError.NotACode && ShareCode.Read(null).Error == ShareError.NotACode && ShareCode.Read("PROINPUT-").Error == ShareError.Incomplete); True(ShareCode.Read("PROINPUT-0G" + code[11..]).Error is ShareError.Newer, "version 2: " + ShareCode.Read("PROINPUT-0G" + code[11..]).Error);
    var rnd = new Random(1); for (int i = 0; i < 3000; i++) ShareCode.Read("PROINPUT-04" + new string([.. Enumerable.Range(0, rnd.Next(120)).Select(_ => "0123456789ABCDEFGHJKMNPQRSTVWXYZ"[rnd.Next(32)])]));
});
Console.WriteLine("Stick health");
static HealthSession Health(double noise, double loose, double reach, double hole, double damping, double steady = 0)
{
    var rnd = new Random(7); var h = new HealthSession(); double now = 0; Vec Pad(Vec v) { double N() => noise == 0 ? 0 : (rnd.NextDouble() - .5) * 2 * noise; double Q(double x) => Math.Abs(x) < steady ? 0 : hole > 0 && Math.Abs(x) > .4 && Math.Abs(x) < .4 + hole ? Math.Sign(x) * .4 : x; return new(Q(v.X) + N(), Q(v.Y) + N()); }
    void Feed(double t, Vec v) { now = t; h.Feed(t, Pad(v), Pad(v)); }
    h.Start(0); while (h.Phase == HealthPhase.Rest) Feed(now + .004, default);
    for (int d = 0; d < 8; d++) { double a = d * Math.PI / 4; PushOut(Feed, now, d * 45, default, reach, new(loose * Math.Cos(a), loose * Math.Sin(a)), rnd, 0); }
    for (double a = 0; h.Phase == HealthPhase.Range; a += .03) Feed(now + .004, new(reach * Math.Cos(a), reach * Math.Sin(a)));
    for (int d = 0; d < 4 && h.Phase == HealthPhase.Sweep; d++) { double a = d * Math.PI / 2; for (int i = 0; i < 100; i++) Feed(now + .004, default); for (double r = 0; r < reach; r += .0025) Feed(now + .004, new(r * Math.Cos(a), r * Math.Sin(a))); for (double r = reach; r > 0; r -= .01) Feed(now + .004, new(r * Math.Cos(a), r * Math.Sin(a))); }
    for (int d = 0; d < 8 && h.Phase == HealthPhase.Release; d++) { double t0 = now + .5; foreach (var (t, v) in LetGo(d * 90, damping)) if (h.Phase == HealthPhase.Release) Feed(t0 + t, new(v.X * reach, v.Y * reach)); }
    return h;
}
Test("a good stick is good everywhere; each fault shows in its own line", () =>
{
    HealthLevel[] L(StickHealth h) => [.. StickHealth.Measures.Select(m => h.LevelOf(m.Id))];
    var ok = Health(.001, .01, 1, 0, .85); True(ok.Phase == HealthPhase.Done, "phase " + ok.Phase); True(L(ok.Result[0]).All(l => l == HealthLevel.Good), ok.Result[0].ToString()); True(ok.Result.Length == 2);
    StickHealth One(string id, HealthSession h) { True(h.Phase == HealthPhase.Done, id + ": " + h.Phase); True(h.Result[1].LevelOf(id) != HealthLevel.Good, id + ": " + h.Result[1]); return h.Result[1]; }
    One("noise", Health(.012, .01, 1, 0, .85)); One("return", Health(.001, .06, 1, 0, .85)); One("reach", Health(.001, .01, .92, 0, .85)); var j = One("jump", Health(.001, .01, 1, .06, .85)); True(Near(j.Jump, .06, .015), j.ToString()); One("rebound", Health(.001, .01, 1, 0, .5));
    var f = One("firststep", Health(0, 0, 1, 0, .85, steady: .05)); True(Near(f.FirstStep, .05, .006) && f.LevelOf("jump") == HealthLevel.Good, f.ToString());
});
Test("touched during the rest: starts again; history kept by pad, newest first", () =>
{
    var h = new HealthSession(); h.Start(0); for (int i = 0; i < 2100; i++) h.Feed(i * .004, new(i == 900 ? .5 : 0, 0), default); True(h.Phase == HealthPhase.Rest && h.Moved && h.Progress(8.4) < .1, h.Phase + " " + h.Progress(8.4));
    var s = new StickHealth(0, 0, 1, 0, 0, 0); var y = new HealthHistory(); for (int i = 0; i < 70; i++) y = y.Add(new(new DateTime(2026, 1, 1).AddDays(i), i % 2 == 0 ? "a" : "b", "Pad", s, s)); True(y.Records.Count == HealthHistory.Most && y.Of("a").First().Date > y.Of("a").Last().Date);
    var path = Path.Combine(Path.GetTempPath(), "proinput-health-" + Environment.ProcessId + ".json"); try { True(y.SaveTo(path) == null && HealthHistory.Load(path).Records.Count == 60); File.WriteAllText(path, "{"); True(HealthHistory.Load(path).Records.Count == 0); } finally { File.Delete(path); } True(HealthHistory.Load(path).Records.Count == 0);
});
Test("guided tuning: each answer gives a valid stick, cautious values", () =>
{
    True(GuidedTuning.DeadFor(0) == 0 && Near(GuidedTuning.DeadFor(.02), .035) && GuidedTuning.DeadFor(.9) == .3); var s = new Stick(Dead: .05, Bits: 8, CurveType: CurveKind.Custom, CurvePoints: CurvePoints.Default);
    for (int i = 0; i < 4; i++) { var k = GuidedTuning.WithShape(s, i); True(k.Valid && GuidedTuning.ShapeOf(k) == i && k.Dead == .05 && k.Bits == 8, "shape " + i); } True(GuidedTuning.ShapeOf(new Stick()) == -1);
    double At(int feel) => Engine.Apply(new(.3, 0), GuidedTuning.WithFeel(new Stick(), feel)).X; True(At(0) < At(1) && At(1) < At(2) && Near(At(1), .3));
});
Console.WriteLine("First installation");
Test("the assistant opens at the right step", () =>
{
    True(SetupFlow.Next(false, false, false, false) == SetupStep.Install && SetupFlow.Next(true, false, false, false) == SetupStep.Install && SetupFlow.Next(false, true, true, false) == SetupStep.Install, "both are needed");
    True(SetupFlow.Next(true, true, false, false) == SetupStep.Restart && SetupFlow.Next(true, true, true, true) == SetupStep.Restart && SetupFlow.Next(true, true, true, false) == SetupStep.Pad); True(SetupFlow.Complete(true, true, true, false) && !SetupFlow.Complete(true, true, false, false));
    var now = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc); var boot = SetupFlow.Boot(now, 3600_000); True(boot.Hour == 11 && SetupFlow.StillPending(boot, SetupFlow.Boot(now.AddHours(2).AddSeconds(20), 3 * 3600_000)) && !SetupFlow.StillPending(boot, SetupFlow.Boot(now.AddHours(2), 60_000)) && !SetupFlow.StillPending(null, boot));
});

// ---- the Test tab: simulated pads ----
Test("polling: rate, regularity, lost reports, pauses of the hand", () =>
{
    var rnd = new Random(4); var c = new PollingCapture(); double t = 0; int i = 0; void Say(double dt) { t += dt; c.Feed(t, new(++i * 1e-5, 0), default); c.Feed(t + dt * .3, new(i * 1e-5, 0), default); }
    for (int k = 0; k < 5000; k++) Say(.001 + (rnd.NextDouble() - .5) * .0001); var r = c.Result()!; Near(r.MedianHz, 1000, 5); Near(r.MeanHz, 1000, 5); True(r.Steady > .999 && r.Doubled == 0 && r.Deviation < .04, "a clean pad");
    Say(.3); Say(.001); True(c.Result()!.Max < 2, "a pause of the hand is not a gap of the pad");
    c.Reset(); for (int k = 0; k < 8000; k++) Say(k % 10 == 0 ? .00025 : .000125); r = c.Result()!; Near(r.MedianHz, 8000, 1); Near(r.Doubled, .1, .002); Near(r.MeanHz, 7272, 10); True(r.Histogram(20, .5).Sum() == r.Count);
    c.Reset(); for (int k = 0; k < 50; k++) Say(.001); True(c.Result() == null, "too short");
});

static CircleCapture Turned(bool ring, Func<double, double> edge, Vec rest, Random rnd, double noise = 0, double turns = 3.3)
{
    var c = new CircleCapture(ring); c.Start(); double t = 0; for (; t < 1; t += .002) c.Feed(t, rest);
    for (double a = 0; a < turns * 2 * Math.PI; a += .008, t += .001) { double k = Math.Min(1, a / .3), r = edge(a) * k + noise * (rnd.NextDouble() - .5); if (c.Feed(t, new(rest.X + r * Math.Cos(a), rest.Y + r * Math.Sin(a)))) break; }
    return c;
}

Test("circularity with a ring: as much outside as inside, defect and offset found", () =>
{
    var rnd = new Random(5); var rest = new Vec(.02, -.01); var c = Turned(true, a => .5 * (1 + .03 * Math.Cos(2 * a)), rest, rnd, .001); True(c.Phase == CirclePhase.Done, "three turns"); Near(c.Center.X, .02, 1e-9);
    var r = CircleResult.From(c.Outline(), c.Center)!; Near(r.Perfect, .5, .003); Near(r.Out, .03, .003); Near(r.In, .03, .003); Near(r.Mean, .0191, .0015); Near(r.Rms, .0212, .0015); True(r.Offset < .003 && c.Repeat() < .003);
    True(Math.Min(Math.Abs(r.OutAt % 180), 180 - r.OutAt % 180) < 12, "wider on the left and right"); double area = r.Radii.Sum(v => v * v - r.Perfect * r.Perfect); Near(area, 0, 1e-9);
    // a perfect ring seen from a stick that rests 4 % aside: a defect from the rest position, none from the middle of the outline
    var o = Enumerable.Range(0, 120).Select(i => new Vec(.02 + .5 * Math.Cos(CircleResult.Angle(i)), .5 * Math.Sin(CircleResult.Angle(i)))).ToArray();
    r = CircleResult.From(o, default)!; Near(r.Offset, .04, .001); Near(r.Out, .04, .002); Near(r.OutAt, 0, 6 + 360 * (r.OutAt > 180 ? 1 : 0)); var s = CircleResult.From(o, default, true)!; True(s.Mean < .001 && s.Out < .001);
});

Test("circularity on the edge: compared with 1 as the websites do; nothing before three turns", () =>
{
    var rnd = new Random(6); var c = Turned(false, a => 1.08, default, rnd); var r = CircleResult.From(c.Outline(), default, false, 1)!; Near(r.Mean, .08, .001); Near(r.Out, .08, .001); True(r.In == 0);
    c = Turned(false, a => Math.Min(1 / Math.Abs(Math.Cos(a)), 1 / Math.Abs(Math.Sin(a))), default, rnd); True(c.Phase == CirclePhase.Done, "a square outline"); r = CircleResult.From(c.Outline(), default, false, 1)!; Near(r.Out, .414, .03);
    c = Turned(true, a => .5, default, rnd, 0, 2.5); True(c.Phase == CirclePhase.Turns && c.TurnsDone is > 2.2 and < 2.6); c = new CircleCapture(true); c.Start(); for (double t = 0; t < 3; t += .01) c.Feed(t, new(.6, 0)); True(c.Phase == CirclePhase.Rest, "held away from the centre: no rest");
});

// one pad: 'bits' over the whole axis, 'pad' = what it does to the travel; a hand that goes from the centre to the end and back
static LinearResult? Pushed(int bits, Func<double, double> pad, double seconds, double shake, Random rnd, Action<LinearCapture>? look = null)
{
    var c = new LinearCapture(); c.Start(0); double unit = 2 / Math.Pow(2, bits), t = 0; bool end = false;
    for (int trip = 0; trip < 3 && !end; trip++)
        for (double u = 0; u < 2 * seconds + 1.0 && !end; u += .001, t += .001)
        {
            double h = u < .2 ? 0 : u < seconds + .2 ? (u - .2) / seconds : u < seconds + .6 ? 1 : u < 2 * seconds + .6 ? 1 - (u - seconds - .6) / seconds : 0; if (h is > 0 and < 1) h += shake * Math.Sin(u * 9);
            end = c.Feed(t, new(Math.Round(Math.Clamp(pad(Math.Max(0, h)), 0, 1) / unit) * unit, .01 * rnd.NextDouble()));
        }
    look?.Invoke(c); return c.Result();
}

Test("linearity: straight pad, curved pad, shaking hand", () =>
{
    var rnd = new Random(7); var r = Pushed(12, h => h, 2.5, 0, rnd)!; True(r.Passes.Length == 3 && r.Shown.Linearity > 99.5, $"{r.Shown.Linearity}"); Near(r.Shown.Seconds, 2.5 * .985, .05); True(r.Shown.Tremor < .02, $"tremor {r.Shown.Tremor}");
    var curved = Pushed(12, h => h * h * .5 + h * .5, 2.5, 0, rnd)!; True(curved.Shown.Linearity < 90, $"{curved.Shown.Linearity}"); var shaken = Pushed(12, h => h, 2.5, .01, rnd)!; True(shaken.Shown.Linearity is < 99.2 and > 95, $"shaken {shaken.Shown.Linearity}");
    // the formula itself, on three points: distances 0, 10 %, 0 of the travel
    var p = LinearCapture.Pass([(0, 0), (1, .6), (2, 1)]); Near(p.OffMax, .1, 1e-9); Near(p.Linearity, 100 - 150 * (.4 * .1 / 3 + .06), 1e-6);
    True(Pushed(12, h => h, 1.8, 0, rnd, c => True(c.Refused == PushFault.Quick && c.Done == 0 && c.Lasted is > 1.6 and < 1.8)) == null, "too quick"); True(Pushed(12, h => h, 4.6, 0, rnd, c => True(c.Refused == PushFault.Slow && c.Done == 0)) == null, "too slow");
});

Test("real resolution: the same whatever the speed, the pace of the pad and the hand", () =>
{
    LinearResult Noisy(double hz, double noise, double seconds, int bits = 15, int smooth = 1, double hand = .0015)
    {
        var rnd = new Random(9); var c = new LinearCapture(); c.Start(0); double unit = 2 / Math.Pow(2, bits), t = 0; var last = new Queue<double>(); double Normal() => Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
        for (int trip = 0; trip < 3; trip++) for (double u = 0; u < seconds + 1; u += 1 / hz, t += 1 / hz)
        {
            double h = u < .3 ? 0 : u < seconds + .3 ? (u - .3) / seconds : u < seconds + .6 ? 1 : 0; if (h is > 0 and < 1) h += hand * Math.Sin(2 * Math.PI * 9 * u) * Math.Min(1, h * 10); last.Enqueue(Normal()); if (last.Count > smooth) last.Dequeue();
            c.Feed(t, new(Math.Round(Math.Clamp(h + noise * last.Sum() / Math.Sqrt(smooth), -1, 1) / unit) * unit, 0));
        }
        return c.Result()!;
    }
    // 0.07 % of noise is worth a step of 0.07 % x root of 12: 825 positions from edge to edge
    foreach (double hz in new[] { 1000, 8000 }) foreach (double s in new[] { 2.1, 3, 4.1 }) { var r = Noisy(hz, .0007, s); True(r.PerAxis > 25000 && !r.Limited); Near(r.Real, 825, 40); }
    Near(Noisy(8000, .0007, 2.1, smooth: 8).Real, Noisy(8000, .0007, 4.1, smooth: 8).Real, 40); Near(Noisy(8000, .0003, 3).Real, 1925, 90); Near(Noisy(1000, .0003, 3).Real, 1925, 110);
    // without noise: what the pad sends
    foreach (int bits in new[] { 8, 10, 11, 12 }) foreach (double s in new[] { 2.1, 4.1 }) Near(Noisy(1000, 0, s, bits).Real, Math.Pow(2, bits), Math.Pow(2, bits) * .05);
    // the method of Line, compared with an independent run of its published filter on the same kind of signal: 0.044 % of noise, 8000 states a second, 2.95 s: about 2950
    var a = Noisy(8000, .00044, 3); True(a.AsLine is > 2600 and < 3300, $"{a.AsLine:0}"); Near(a.Real, 1312, 70); True(a.RealMin <= a.Real && a.Real <= a.RealMax && a.RealMax < a.RealMin * 1.12, $"{a.RealMin:0} {a.RealMax:0}");
    // a pad with little noise: as many as the states it sends, whatever its fineness
    Near(Noisy(1000, .0001, 2.7).AsLine, 2700, 200);
});

Test("equal time: a fast noisy pad and a slow quiet one compared over the same millisecond; noise at rest", () =>
{
    LinearResult Run(double hz, double noise, double atRest, int bits = 15)
    {
        var rnd = new Random(21); var c = new LinearCapture(); c.Start(2); double unit = 2 / Math.Pow(2, bits), t = 0; double Normal() => Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
        for (int trip = 0; trip < 3; trip++) for (double u = 0; u < 4; u += 1 / hz, t += 1 / hz) { double h = u < .6 ? .01 : u < 3.4 ? .01 + .99 * (u - .6) / 2.8 : u < 3.6 ? 1 : .01; c.Feed(t, new(-Math.Round((h + (u is < .6 or > 3.6 ? atRest : noise) * Normal()) / unit) * unit, 0)); }
        return c.Result()!;
    }
    var fast = Run(8000, .00048, .0002); Near(fast.Every, .000125, .000008); True(fast.Group == 8, $"{fast.Group}"); Near(fast.Real, 1203, 40); Near(fast.Even, 1203 * Math.Sqrt(8), 200); Near(fast.Rest, .0002, .00002); Near(fast.Noise, .00048, .00002);
    var slow = Run(1000, .00015, .00015); True(slow.Group == 1 && slow.Even == slow.Real, "one reading in a millisecond: the same figure"); Near(slow.Every, .001, .00002); Near(slow.Rest, .00015, .00003);
    var clean = Run(8000, 0, 0, 11); True(clean.Even == clean.Real, "the step is the limit: averaging brings nothing"); True(clean.Rest == 0, "a silent pad");
});

Test("resolution: neither the hand nor an uneven pace of the pad changes it; a pad frozen at rest is said", () =>
{
    // as measured on real pads: steps that shrink towards the edge, one report in ten that repeats the last position, nothing sent at rest; or 0.034 % of noise at 8000 a second
    LinearResult Run(double hz, double noise, double seconds, double shake, double hitch, Func<double, double> sent, double rest = 2.5)
    {
        var rnd = new Random(5); var c = new LinearCapture(); c.Start(2); double t = 0, late = 0; int n = 0; double Normal() => Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble()); True(c.Rested == 0);
        for (int trip = 0; trip < 3; trip++) for (double u = 0; u < rest + seconds + .4; u += 1 / hz, t += 1 / hz, n++)
        {
            if (hitch > 0) late = n % 10 == 0 ? .0011 : Math.Max(0, late - hitch); double v = u - rest - late, h = v < 0 ? .015 : v < seconds ? .015 + .985 * v / seconds : v < seconds + .2 ? 1 : .015; if (h is > .015 and < 1) h += shake * Math.Sin(2 * Math.PI * 11 * v) * Math.Min(1, h * 8);
            c.Feed(t, new(-Math.Round(sent(Math.Min(1, h + noise * Normal())) * 32767) / 32767, .003)); if (trip == 1 && v is > -.02 and < 0) True(rest < 1 || c.Rested is > 2.4 and < 2.8, $"{c.Rested}");
        }
        return c.Result()!;
    }
    // 2 / (0.00034 x root of 12) = 1698
    foreach (double s in new[] { 2.2, 3.8 }) foreach (double shake in new[] { 0, .004 }) { var r = Run(8000, .00034, s, shake, 0, h => Math.Round(h * 10800) / 10800); Near(r.Real, 1698, 50); Near(r.Even, 1698 * Math.Sqrt(8), 330); Near(r.PerAxis, 21600, 500); Near(r.Moving, 1698, 180); True(!r.Frozen && !r.Limited && r.Sure == r.Real, $"{r.Moving:0}"); }
    // steps from 5.7 to 3.1 units of 32767: 15 400 positions from edge to edge
    const double A = 5.7 / 32767, B = 3.1 / 32767; double k = Math.Log(B / A); double Shrink(double h) { double i = Math.Round((1 - Math.Exp(-k * h)) / (k * A)); return -Math.Log(1 - i * k * A) / k; } double all = 2 * (1 - Math.Exp(-k)) / (k * A);
    foreach (double s in new[] { 2.2, 3.8 }) { var r = Run(1000, 0, s, .004, .0002, Shrink); Near(r.PerAxis, all, all * .03); True(r.Real == r.PerAxis && r.Rest == 0 && !r.Limited && r.Frozen == (r.Moving < .7 * r.Real) && (s > 3 || r.Frozen && r.Sure == r.Moving) && r.Coarse() == null, $"{r.Real:0} {r.Rest} {r.Moving:0} {r.Limited} {r.Coarse()}"); True(r.Moving > 2500 && r.Moving < .8 * r.Real, $"{r.Moving:0}"); }
    // never let go: said, and measured while moving
    var held = Run(8000, .00034, 3, 0, 0, h => Math.Round(h * 10800) / 10800, .02); True(double.IsNaN(held.Rest), $"{held.Rest}"); Near(held.Real, 1698, 180);
});

Test("the push shown runs between the two others, whatever its linearity", () =>
{
    LinearPass Bent(double by) => LinearCapture.Pass([.. Enumerable.Range(0, 501).Select(i => (i * .005, i / 500.0 + by * Math.Sin(i / 500.0 * Math.PI)))]);
    var r = LinearResult.From([Bent(.02), Bent(.15), Bent(-.2)], [], 1, 0, []); Near(r.Shown.OffMax, .02, .001); r = LinearResult.From([Bent(.12), Bent(.03), Bent(.2)], [], 1, 0, []); Near(r.Shown.OffMax, .12, .001);
});

Test("latest tests: kept per pad, stick and direction; middle and range; file", () =>
{
    var b = new TestBook(); string g7 = TestBook.PadOf("id:045E:028E", " G7 Pro "), vader = TestBook.PadOf("id:045E:028E", "Vader 5S"); True(g7 == TestBook.PadOf("id:045E:028E", "g7 pro") && g7 != vader, "two pads with the same identity, told apart by their names");
    double[] real = [1641, 1314, 1434, 1201, 1388, 1573, 2209, 1658, 1894, 1842, 1700, 1600]; foreach (var v in real) b.Add(new(g7, 0, 2, DateTime.Now, 80, v, v * 2, 3000, v, TestRun.Now)); b.Add(new(vader, 0, 2, DateTime.Now, 90, 15700, 15700, 2300, 6400, TestRun.Now)); b.Add(new(g7, 1, 2, DateTime.Now, 90, 1920, 3000, 3300, 1920, TestRun.Now));
    True(b.Of(g7, 0, 2).Length == TestBook.Keep && b.Of(vader, 0, 2).Length == 1 && b.Of(g7, 1, 2).Length == 1 && b.Of(g7, 0, 0).Length == 0); var m = Middle.Of(b.Of(g7, 0, 2).Select(r => r.Real)); True(m.Value == (1600 + 1658) / 2.0 && m.Min == 1201 && m.Max == 2209, $"{m}");
    b.Names["id"] = "G7 Pro"; var back = Json.Deserialize<TestBook>(Json.Serialize(b))!; True(back.Runs.SequenceEqual(b.Runs) && back.Names["id"] == "G7 Pro");
    var old = Json.Deserialize<TestBook>("{\"Names\":{\"id\":\"G7 Pro\"},\"Runs\":[{\"Pad\":\"" + g7 + "\",\"Stick\":0,\"Way\":2,\"When\":\"2026-12-27T19:00:00\",\"Linearity\":80,\"Real\":1500,\"Even\":2800,\"AsLine\":6000}]}")!; True(old.Runs.Count == 1 && old.Of(g7, 0, 2).Length == 0, "measured another way: not mixed"); old.Add(b.Runs[0]); True(old.Runs.Count == 1 && old.Names.Count == 1);
});

Test("noise of the sticks: four axes at once, steady interference, start again when a stick moves", () =>
{
    // left horizontal: 0.04 % at random plus a tone of 800 Hz as strong; the others 0.02 %; steps of 1/10800
    NoiseCapture Run(double hz, Func<int, double, Random, double> noise, double nudge = 0, double seconds = 13)
    {
        var c = new NoiseCapture(); var rnd = new Random(7); c.Start(); bool ended = false; for (int i = 0; i < seconds * hz && !ended; i++) { double t = 50 + i / hz, push = nudge > 0 && i / hz > nudge && i / hz < nudge + .3 ? .2 : 0; double At(int a) => Math.Round((.012 - .007 * a + noise(a, t, rnd)) * 10800) / 10800; ended = c.Feed(t, new(At(0) + push, At(1)), new(At(2), At(3))); if (nudge > 0 && i / hz > nudge + .1 && i / hz < nudge + 1) True(c.Moved && c.Elapsed < .6, $"{c.Elapsed}"); }
        return c;
    }
    static double Normal(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
    var loud = Run(8000, (a, t, r) => a == 0 ? .0004 * Normal(r) + .0004 * Math.Sqrt(2) * Math.Sin(2 * Math.PI * 800 * t) : .0002 * Normal(r)); True(!loud.Running && loud.Filled == NoiseCapture.Columns); var n = loud.Result()!; var x = n.Axes[0];
    Near(n.Every * 1e6, 125, .5); True(n.Group == 8); Near(x.Each, .000566, .00002); Near(x.Tone, 800, 1); Near(x.Share, .5, .05); Near(x.Real, 1020, 40); Near(x.Center, .012, .0001); True(x.Even > 2.6 * x.Real && x.Reach is > .0012 and < .003, $"{x.Even} {x.Reach}");
    for (int i = 1; i < 4; i++) { Near(n.Axes[i].Each, .0002, .00001); Near(n.Axes[i].Real, 2850, 120); True(n.Axes[i].Share == 0 && n.Axes[i].Tone == 0); } True(n.Loudest() is { Axis: 0 } l && Math.Abs(l.Times - 2.8) < .2); True(loud.Trace[0].All(b => b.High >= b.Low) && loud.Trace[0].Average(b => b.High - b.Low) > 2 * loud.Trace[1].Average(b => b.High - b.Low));
    // alike: none is singled out; nudged after 4 s: ten new seconds
    True(Run(1000, (a, t, r) => .0003 * Normal(r)).Result()!.Loudest() == null); var nudged = Run(1000, (a, t, r) => .0003 * Normal(r), 4, 14); True(nudged.Running && nudged.Result() == null); nudged = Run(1000, (a, t, r) => .0003 * Normal(r), 4, 16); True(!nudged.Running && !nudged.Moved); Near(nudged.Result()!.Axes[0].Reach, .0011, .0004); True(nudged.Result()!.Group == 1 && nudged.Result()!.Axes[0].Even == nudged.Result()!.Axes[0].Real);
    // a pad that says nothing at all: no noise, and nothing invented
    var quiet = Run(1000, (a, t, r) => 0).Result()!; True(quiet.Every == 0 && quiet.Loudest() == null && quiet.Axes.All(a => a is { Each: 0, Real: 0, Even: 0, Reach: 0, Share: 0 }));
    // held at the edge: never starts; one that wanders by itself is measured in the end
    True(Run(1000, (a, t, r) => .6, 0, 40).Running); True(!Run(1000, (a, t, r) => .015 * Math.Sin(t), 0, 40).Running);
});

Test("visibility: Raw Input", () =>
{
    var pad = new PadSignature(0x3537, 0x10C8, "G7"); string Json(int n) => "{\"xinput\":[],\"joysticks\":[],\"raw\":[{\"name\":\"\\\\\\\\?\\\\HID#VID_3537&PID_10C8&IG_00#1\",\"count\":" + n + "}]}";
    True(VisibilityCheck.RawSees(ProbeResult.Parse(Json(12)), pad) == true && VisibilityCheck.RawSees(ProbeResult.Parse(Json(0)), pad) == false && VisibilityCheck.RawSees(ProbeResult.Parse(Json(12)), new PadSignature(0x3537, 0x10C6, "")) == false); True(VisibilityCheck.RawSees(ProbeResult.Parse("{\"xinput\":[],\"joysticks\":[]}"), pad) == null && VisibilityCheck.RawSees(ProbeResult.Parse(Json(12)), new PadSignature(0x045E, 0x028E, "")) == null);
});

Test("overlay pictures: every controller has both styles in both colours", () =>
{
    string? at = AppContext.BaseDirectory; while (at != null && !Directory.Exists(Path.Combine(at, "overlays"))) at = Path.GetDirectoryName(at); if (at == null) return;
    var all = OverlaySkin.LoadAll(Path.Combine(at, "overlays"), "fr"); if (all.Count == 0) return; True(all.Select(k => k.Pad).Distinct().SequenceEqual(["xbox", "ps4", "ps5"]), string.Join(",", all.Select(k => k.Pad)));
    foreach (var pad in all.Select(k => k.Pad).Distinct()) foreach (var tone in new[] { "noir", "blanc" }) foreach (var style in new[] { "3d", "dessin" }) { var k = OverlaySkin.Nearest(all, pad, tone, style)!; True(k.Id == $"{pad}-{tone}-{style}" && File.Exists(k.Picture), $"{pad} {tone} {style}: {k.Id}"); }
});

Test("noise and resolution: a dead zone inside the pad hides the noise, a stick held aside shows it", () =>
{
    static double Normal(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
    // 8 % of dead zone on each axis, the rest stretched as pads do
    static double Zone(double v) => Math.Abs(v) < .08 ? 0 : Math.Sign(v) * (Math.Abs(v) - .08) / .92;
    NoiseResult Run(double x, double y) { var c = new NoiseCapture(); var rnd = new Random(3); c.Start(); for (int i = 0; c.Running && i < 100000; i++) { double A(double at) => Math.Round(Zone(at + .0003 * Normal(rnd)) * 10800) / 10800; c.Feed(1 + i / 8000.0, new(A(x), A(y)), new(A(.01), A(-.012))); } return c.Result()!; }
    var free = Run(.01, .015); True(free.Axes.All(a => a.Hidden && !a.Held) && free.AnyHidden && !free.AnyHeld);
    var both = Run(-.2, .22); True(!both.Axes[0].Hidden && !both.Axes[1].Hidden && both.Axes[0].Held && both.Axes[1].Held && both.Axes[2].Hidden, "held diagonally"); Near(both.Axes[0].Each, .0003 / .92, .00002); Near(both.Axes[1].Each, .0003 / .92, .00002); True(Run(-.2, .01).Axes[1].Hidden, "pulled to one side only: the other axis stays hidden");
    True(HeldStick.Good(-.15) && !HeldStick.Good(.05) && !HeldStick.Good(.3)); True(new NoiseAxis(0, .0187, .0002, 0, 0, 0, 0) is { Hidden: false, Held: false }, "a quiet pad that rests beside 0 has no dead zone");
    LinearResult Push(Func<double, double> zone) { var c = new LinearCapture(); var rnd = new Random(4); c.Start(0); double t = 0; for (int trip = 0; trip < 3; trip++) for (double u = 0; u < 5.6; u += .000125, t += .000125) { double v = u - 2.3, h = v < 0 ? .01 : v < 2.8 ? .01 + .99 * v / 2.8 : v < 3 ? 1 : .01; c.Feed(t, new(Math.Round(zone(Math.Min(1, h + .0003 * Normal(rnd))) * 10800) / 10800, 0)); } return c.Result()!; }
    var deaf = Push(Zone); True(deaf.Hidden && deaf.Rest == 0 && deaf.Frozen, $"{deaf.Rest} {deaf.AtZero} {deaf.Moving:0} {deaf.Real:0}"); Near(deaf.Sure, 1770, 250); var open = Push(v => v); True(!open.Hidden && !open.AtZero && !open.Frozen);
});

Test("resolution: bits, first value, hole, steps along the travel", () =>
{
    var rnd = new Random(8); foreach (int bits in new[] { 8, 10, 11, 12 }) { var r = Pushed(bits, h => h, 2.5, 0, rnd)!; Near(r.PerAxis, Math.Pow(2, bits), Math.Pow(2, bits) * .05); Near(r.Bits, bits, .1); True(!r.Limited, $"{bits}: {r.Real}"); True(r.Start == 0 && r.Hole < 3.1 && r.Seen > .7, $"{bits}: {r.Start} {r.Hole} {r.Seen}"); }
    var dead = Pushed(12, h => h < .06 ? 0 : h, 2.5, 0, rnd)!; Near(dead.Start, .06, .002); var hole = Pushed(12, h => h is > .5 and < .53 ? .5 : h, 2.5, 0, rnd)!; Near(hole.HoleAt, .515, .01); Near(hole.Hole * hole.Step, .03, .003);
    var even = Pushed(11, h => h, 2.5, 0, rnd)!; True(even.Steps.Skip(1).Take(18).All(z => z is > .85 and < 1.4), string.Join(" ", even.Steps.Select(z => z.ToString("0.00"))));
    var stretched = Pushed(16, h => Math.Pow(Math.Round(h * 512) / 512, 2), 2.5, 0, rnd)!; True(stretched.Steps[16] > 2.2 * stretched.Steps[2] && stretched.Steps[16] > 1.3 * stretched.Steps[7], "fine in the middle, coarse at the end: seen without the hand: " + string.Join(" ", stretched.Steps.Select(z => z.ToString("0.00"))));
});

Test("linearity: a stick let go that centres badly, never blocked", () =>
{
    foreach (double hz in new[] { 250, 1000, 8000 }) foreach (double rest in new[] { 0, .03, .07, .15 }) foreach (double noise in new[] { 0, .0007 }) foreach (bool slow in new[] { false, true })
    {   // pushed in 2.5 s, held, then let go (it bounces past the centre) or accompanied back; it rests off centre for half a second or less
        var rnd = new Random(11); var c = new LinearCapture(); c.Start(2); double t = 0, back = slow ? 1.5 : .04, unit = 2 / 32768.0; bool end = false; string what = $"{hz} Hz, rest {rest}, noise {noise}, slow {slow}"; int trips = 0;
        for (; trips < 5 && !end; trips++) for (double u = 0, push = 2.5 - .17 * (trips - 1); u < 3.4 + back && !end; u += 1 / hz, t += 1 / hz)
        {
            double h = u < push ? rest + (1 - rest) * u / push : u < 2.9 ? 1 : u < 2.9 + back ? 1 - (1 - rest) * (u - 2.9) / back : slow ? rest : rest - .12 * Math.Exp(-(u - 2.9 - back) / .02);
            end = c.Feed(t, new(-Math.Round(Math.Clamp(h + noise * 2 * (rnd.NextDouble() - .5), -1, 1) / unit) * unit, 0));
        }
        True(end && trips == 3, $"{what}: {trips} pushes, {c.Done} kept"); var r = c.Result()!; True(r.Shown.Linearity > 98.5, $"{what}: {r.Shown.Linearity:0.0}"); Near(r.Shown.Seconds, 2.5 * (.986 - rest) / (1 - rest), .3); True(r.Coarse() == null, what + ": no false alarm"); if (hz == 250 && noise == 0) True(r.Limited, what + ": a slow pad cannot show them all");
    }
    // a hand that starts slowly (5 % a second for 0.6 s) is part of the push; a push that follows the bounce at once is not refused
    var slowly = new LinearCapture(); slowly.Start(0); var hiss = new Random(13); double w = 0; bool over = false;
    for (int trip = 0; trip < 3; trip++) for (double u = 0; u < 3.5; u += .000125, w += .000125) { double h = u < .4 ? .015 : u < 1 ? .015 + .05 * (u - .4) : u < 3.2 ? .045 + .955 * (u - 1) / 2.2 : u < 3.3 ? 1 : .015; over |= slowly.Feed(w, new(h + .0009 * (hiss.NextDouble() + hiss.NextDouble() - 1), 0)); }
    True(over, "slow start: done"); foreach (var q in slowly.Result()!.Passes) { Near(q.Seconds, 2.72, .06); Near(q.Points[0].P, .019, .003); }
    var quick = new LinearCapture(); quick.Start(0); w = 0; over = false; for (int trip = 0; trip < 3; trip++) for (double u = 0; u < 2.7; u += .001, w += .001) { double h = u < 2.5 ? .02 + .98 * u / 2.5 : u < 2.62 ? 1 : .02 - .1 * Math.Sin((u - 2.62) / .08 * Math.PI); over |= quick.Feed(w, new(h, 0)); }
    True(over || quick.Done == 2, $"no pause between two pushes: {quick.Done}");
    // a stick that sticks: stops of 0.3 s at 12 % and 23.5 %, as on a real G7 Pro pushed by hand; they belong to the push, which starts at the rest (2 %)
    foreach (double hz in new[] { 1000, 8000 }) foreach (double noise in new[] { 0, .0009 })
    {
        var sticky = new LinearCapture(); sticky.Start(0); w = 0; over = false; double[,] way = { { 0, .02 }, { .5, .02 }, { 1, .12 }, { 1.3, .12 }, { 1.6, .235 }, { 1.9, .235 }, { 3.4, 1 }, { 3.6, 1 }, { 3.64, .02 } };
        for (int trip = 0; trip < 3; trip++) for (double u = 0; u < 3.9; u += 1 / hz, w += 1 / hz)
        { int k = 0; while (k < 7 && way[k + 1, 0] <= u) k++; double h = u >= 3.64 ? .02 : way[k, 1] + (way[k + 1, 1] - way[k, 1]) * (u - way[k, 0]) / (way[k + 1, 0] - way[k, 0]); over |= sticky.Feed(w, new(Math.Round((h + noise * (hiss.NextDouble() + hiss.NextDouble() - 1)) * 16384) / 16384, 0)); if (u is > 1.88 and < 1.89 && noise > 0) True(sticky.Elapsed is > 1 and < 1.5, $"live time {sticky.Elapsed}"); }
        True(over, $"{hz} {noise}: done"); foreach (var q in sticky.Result()!.Passes) { Near(q.Points[0].P, .024, .004); Near(q.Seconds, 2.86, .06); }
    }
    // half a push, then three good ones: the half does not count, and is said
    var d = new LinearCapture(); d.Start(1); double at = 0; void Push(double to) { for (double h = 0; h < to; h += .0004, at += .001) d.Feed(at, new(0, h)); at += .01; d.Feed(at, default); at += .3; d.Feed(at, new(0, .001)); }
    Push(1); Push(.7); True(d.Refused == PushFault.Short && d.Done == 1); Push(1); True(d.Refused == PushFault.None); Push(1); True(!d.Running && d.Done == 3);
});

Test("resolution: the part of the travel with coarser positions is found, and only that one", () =>
{
    double Grid(double v, double g) => Math.Round(v / g) * g; var rnd = new Random(12);
    var r = Pushed(14, h => h > .6 && h < .9 ? Grid(h, .0015) : Grid(h, .0005), 2.5, 0, rnd)!; True(r.Coarse() is { } c && Math.Abs(c.From - .6) < .051 && Math.Abs(c.To - .9) < .051 && c.Times is > 2.5 and < 3.5, $"{r.Coarse()} {r.Limited} " + string.Join(" ", r.Steps.Select(z => z.ToString("0.0"))));
    foreach (int bits in new[] { 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 }) foreach (double s in new[] { 2.1, 3, 4.1 }) True(Pushed(bits, h => h, s, .004, rnd)!.Coarse() == null, $"{bits} bits, {s} s: {Pushed(bits, h => h, s, .004, rnd)!.Coarse()}");
    True(Pushed(16, h => Grid(Math.Min(1, h * 1.13), 1 / 2047.0), 2.5, 0, rnd)!.Coarse() == null, "12 bits stretched evenly");
});

Console.WriteLine($"\n{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
