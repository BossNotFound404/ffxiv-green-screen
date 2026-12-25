using System.Text.Json;
using RoundTableStudio;

var run = new Capture { Inn = 177, Character = 123, Collection = Guid.NewGuid(), Mod = "test" };
byte target = 44;
int writes = 0;
string journal = "";
void Save() => journal = JsonSerializer.Serialize(run);
bool Replace(byte from, byte to)
{
    if (target != from) return false;
    target = to;
    writes++;
    return true;
}
void Check(bool value, string scenario)
{
    if (!value) throw new Exception(scenario);
    Console.WriteLine("PASS " + scenario);
}

foreach (bool gradient in new[] { false, true })
{
    var newest = gradient ? StagePackage.Gradient : StagePackage.Stable;
    var silent = gradient ? StagePackage.QuietGradient : StagePackage.QuietStable;
    var previous = gradient ? StagePackage.PreviousGradient : StagePackage.PreviousStable;
    var original = gradient ? StagePackage.LegacyGradient : StagePackage.LegacyStable;
    Check(newest.SupportsNeutralEnvironment && !silent.SupportsNeutralEnvironment && !previous.SupportsNeutralEnvironment,
        "only the newest packages offer the neutral environment option");
    Check(StagePackage.Select(gradient, [silent.Name, previous.Name], _ => false) == silent,
        "the silent package stays usable until the neutral one is supplied");
    foreach (var package in new[] { newest, silent, previous, original })
        Check(package.MatchesHash(package.Hash) && package.MatchesHash(package.AlternateHash)
            && !package.MatchesHash(new string('0', 64)), "only the two known archive variants are accepted for " + package.FileName);
    Check(StagePackage.Select(gradient, [original.Name], f => f == newest.FileName) == newest,
        "a bundled current package takes precedence over an installed legacy package");
    Check(StagePackage.Select(gradient, [previous.Name, original.Name], f => f == newest.FileName) == newest
        && StagePackage.Select(gradient, [previous.Name, original.Name], _ => false) == previous
        && previous.SupportsMidGray, "the earlier six-color package stays usable until the silent one is supplied");
    Check(StagePackage.Select(gradient, [newest.Name], _ => false) == newest,
        "an installed current package works without a copy beside the DLL");
    Check(StagePackage.Select(gradient, [original.Name], _ => false) == original &&
        StagePackage.Select(gradient, [], f => f == original.FileName) == original,
        "both installed and bundled legacy packages are supported");
}
var legacyRun = JsonSerializer.Deserialize<Capture>("{}")!;
Check(!legacyRun.SupportsColor(44) && legacyRun.SupportsColor(46), "old recording journals retain five-color mode");
try { legacyRun.SetColor(47, 44, () => {}, (_, _) => true); throw new Exception("legacy pack accepted grey"); }
catch (ArgumentOutOfRangeException) { }
var grayRun = new Capture { SupportsMidGray = true };
grayRun.SetColor(46, 44, () => {}, (old, next) => old == 46 && next == 44);
var resumedGray = JsonSerializer.Deserialize<Capture>(JsonSerializer.Serialize(grayRun))!;
Check(resumedGray.SupportsColor(44) && resumedGray.Last == 44, "mid-gray selection is persisted with package capability");
bool restoredWhite = false;
resumedGray.Restore(44, (old, next) => restoredWhite = old == 44 && next == 46);
Check(restoredWhite && resumedGray.Last == null, "leave mid-gray and restore the original weather after recovery");

Check(!run.CanShoot(448, 123) && !run.ShouldRelease(0, 123) && !run.ShouldRelease(177, 123),
    "waiting for local studio; loading screen is not a return");
run.EntryRequestedAt = 1000;
var inTransit = JsonSerializer.Deserialize<Capture>(JsonSerializer.Serialize(run))!;
Check(inTransit.AwaitingArrival(0, 1050) && inTransit.AwaitingArrival(177, 1050)
    && !inTransit.AwaitingArrival(448, 1050) && !inTransit.AwaitingArrival(178, 1050)
    && !inTransit.AwaitingArrival(177, 31000), "reload preserves an in-flight entry only until arrival or timeout");
run.SeenStudio = true;
Check(!run.AwaitingArrival(177, 1060), "a verified arrival makes the next inn reading a return");
Check(run.CanShoot(448, 123) && !run.CanShoot(437, 123) && !run.CanShoot(448, 456), "character and studio gating");
foreach (byte color in new byte[] { 47, 45, 48, 56, 46, 47 })
    run.SetColor(target, color, Save, Replace);
Check(target == 47 && writes == 6 && run.Original == 44, "all five colors retain the original weather");
run.SetColor(target, 47, Save, Replace);
Check(writes == 6, "repeated selection is idempotent");
int refreshes = 0;
run.SetColor(target, 47, Save, (from, to) => { refreshes++; return from == to; }, refresh: true);
Check(refreshes == 1 && run.Original == 44, "reselecting a lagging renderer preserves the original weather");
try { run.SetColor(target, 45, Save, (_, _) => false); } catch (InvalidOperationException) { }
Check(run.Last == 47 && run.Original == 44 && JsonSerializer.Deserialize<Capture>(journal)!.Last == 47,
    "failed change restores the previous ownership journal");
try { run.SetColor(target, 45, () => throw new IOException(), Replace); } catch (IOException) { }
Check(target == 47 && run.Last == 47 && writes == 6, "journal failure leaves live weather alone");
var recovered = JsonSerializer.Deserialize<Capture>(journal)!;
recovered.Restore(target, Replace);
Check(target == 44 && recovered.Last == null && recovered.Collection == run.Collection, "recover prior weather and collection after reload");
run.SetColor(target, 45, Save, Replace);
target = 56;
run.Restore(target, Replace);
Check(target == 56 && run.Last == null, "keep another tool's newer selection");
run.SetColor(target, 46, Save, Replace);
target = 48;
run.SetColor(target, 47, Save, Replace);
run.Restore(target, Replace);
Check(target == 48, "reacquiring control remembers the external value");
run.Closing = true;
Check(!run.CanShoot(448, 123) && !run.ShouldRelease(448, 123) && !run.ShouldRelease(0, 123) && run.ShouldRelease(177, 123),
    "revert waits for a loaded destination before releasing");
Check(run.ShouldRelease(448, 456) && run.ShouldRelease(437, 123), "release on different character or unexpected scene");
try { run.SetColor(target, 44, Save, Replace); throw new Exception("unsupported weather accepted"); }
catch (ArgumentOutOfRangeException) { Check(target == 48, "only the five studio weathers are writable"); }

uint light = 12;
run.SetLight(light, 60, Save, value => light = value);
run.SetLight(light, 100, Save, value => light = value);
var restored = JsonSerializer.Deserialize<Capture>(journal)!;
restored.RestoreLight(light, value => light = value);
Check(light == 12 && restored.AppliedLight == null, "light presets restore the pre-studio setting across reload");
run.RestoreLight(77, _ => throw new Exception("external light was overwritten"));
Check(run.PriorLight == null, "keep a manual lighting change");
try { run.SetLight(light, 60, () => throw new IOException(), _ => throw new Exception("light changed")); }
catch (IOException) { Check(run.AppliedLight == null, "cannot change lighting without a saved original"); }
run.SetLight(12, 60, Save, _ => { });
run.SetLight(35, 100, Save, _ => { });
run.RestoreLight(100, value => light = value);
Check(light == 35, "reacquiring the light remembers the latest manual value");

uint[] knownIds = [5912930, 5909895, 5912939, 5939535];
void NoLampWork(Capture capture) => capture.RestoreLegacyLamps(knownIds,
    _ => throw new Exception("unexpected lamp read"), (_, _) => throw new Exception("unexpected lamp write"),
    () => throw new Exception("unexpected journal save"));
NoLampWork(new Capture());
Check(true, "a new capture leaves all scene lamps to the resource pack");

// Old saves stored original renderer RGBs and an optional neutral-light toggle.
var recoveredLights = JsonSerializer.Deserialize<Capture>("""
    {"NeutralLamps":true,"OriginalLamps":{
        "5912930":{"R":0.2,"G":0.3,"B":1.0},
        "5909895":{"R":0.4,"G":1.0,"B":0.6},
        "5912939":{"R":0.2,"G":0.3,"B":1.0},
        "5939535":{"R":1.0,"G":0.0,"B":0.0},
        "1234":{"R":1.0,"G":0.0,"B":0.0}
    }}
    """)!;
var externalColor = new LampColor(0.1f, 0.2f, 0.3f);
var legacyGray = new LampColor(0.2126f, 0.2126f, 0.2126f);
var lamps = new Dictionary<uint, LampColor> {
    [5912930] = default, [5909895] = externalColor, [5939535] = legacyGray, [1234] = legacyGray,
};
LampColor? ReadLegacy(uint id) => lamps.TryGetValue(id, out var color) ? color : null;
int lampWrites = 0;
void RestoreLegacy(uint id, LampColor color) { lamps[id] = color; lampWrites++; }
try
{
    recoveredLights.RestoreLegacyLamps(knownIds, ReadLegacy, RestoreLegacy, () => throw new IOException());
    throw new Exception("journal save failure was ignored");
}
catch (IOException) { Check(recoveredLights.OriginalLamps.Count == 5, "failed cleanup save remains recoverable"); }
Check(lamps[5912930] == new LampColor(0.2f, 0.3f, 1) && lamps[5939535] == new LampColor(1, 0, 0),
    "restore both a blacked-out uplight and a desaturated overhead light from a v0.3 journal");
Check(lampWrites == 2 && lamps[5909895] == externalColor && lamps[1234] == legacyGray && !lamps.ContainsKey(5912939),
    "leave edited, unknown and unloaded lamps alone");
recoveredLights.RestoreLegacyLamps(knownIds, ReadLegacy, RestoreLegacy, () => journal = JsonSerializer.Serialize(recoveredLights));
var left = JsonSerializer.Deserialize<Capture>(journal)!;
Check(left.OriginalLamps.Keys.Single() == 5912939, "only the lamp that was not loaded keeps its record");
left.RestoreLegacyLamps(knownIds, ReadLegacy, RestoreLegacy, () => throw new Exception("saved without changes"));
Check(lampWrites == 2, "cleanup retries and subsequent reloads never fight renderer updates");
lamps[5912939] = new LampColor(0.2f, 0.3f, 1).LegacyNeutral(5912939);
left.RestoreLegacyLamps(knownIds, ReadLegacy, RestoreLegacy, () => journal = JsonSerializer.Serialize(left));
Check(lamps[5912939] == new LampColor(0.2f, 0.3f, 1), "a lamp that loads again gets its color back");
NoLampWork(JsonSerializer.Deserialize<Capture>(journal)!);

// Step 9: one failed restore never holds back the others, or the way out.
var order = new List<string>();
var steps = new RestoreSteps();
Check(!steps.Try(() => throw new IOException("照明")) && steps.Try(() => order.Add("环境音"))
    && !steps.Try(() => throw new InvalidOperationException("天气")) && steps.Try(() => order.Add("退棚"))
    && order.SequenceEqual(["环境音", "退棚"]), "every restore step runs whatever the others do");
try { steps.ThrowIfFailed(); throw new Exception("failures were hidden"); }
catch (InvalidOperationException e) { Check(e.Message == "照明 天气", "all failures are reported together afterwards"); }
new RestoreSteps().ThrowIfFailed();
var patience = new ScenePatience();
Check(patience.MayLeave(true, 0) && !patience.MayLeave(false, 1000) && !patience.MayLeave(false, 5999)
    && patience.MayLeave(false, 6000), "a scene that cannot be restored delays leaving by five seconds at most");
Check(patience.MayLeave(true, 6001) && !patience.MayLeave(false, 7000), "a restored scene starts the wait anew");

var quiet = new Capture();
uint envSound = 0;
int envWrites = 0;
void SetEnv(uint value) { envSound = value; envWrites++; }
quiet.MuteEnvironmentSound(envSound, () => journal = JsonSerializer.Serialize(quiet), SetEnv);
Check(envSound == 1 && JsonSerializer.Deserialize<Capture>(journal)!.PriorEnvironmentSound == 0, "environment sound is muted after the journal records the original");
quiet.MuteEnvironmentSound(0, () => { }, SetEnv);
Check(envWrites == 1, "a sound the player turned back on during the visit is not muted again");
var reloaded = JsonSerializer.Deserialize<Capture>(journal)!;
reloaded.RestoreEnvironmentSound(envSound, SetEnv);
Check(envSound == 0 && reloaded.PriorEnvironmentSound == null, "a journal from a crashed session restores the sound");
var alreadyQuiet = new Capture();
alreadyQuiet.MuteEnvironmentSound(1, () => { }, SetEnv);
alreadyQuiet.RestoreEnvironmentSound(1, SetEnv);
Check(envWrites == 2 && envSound == 0, "a mute set before entering is left as it was");
var changed = new Capture();
envSound = 0;
changed.MuteEnvironmentSound(envSound, () => { }, SetEnv);
envSound = 0;
changed.RestoreEnvironmentSound(envSound, SetEnv);
Check(envWrites == 3 && envSound == 0, "a value changed by the player in the studio is kept");
try { new Capture().MuteEnvironmentSound(0, () => throw new IOException(), SetEnv); throw new Exception("unsaved mute applied"); }
catch (IOException) { Check(envWrites == 3, "nothing is muted when the journal cannot be saved"); }

var lit = new Capture();
var scene = new Dictionary<uint, LampColor> { [1] = new(0.71f, 1, 0.99f), [2] = new(0.5f, 0.5f, 0.5f), [5912930] = new(0, 1, 0) };
int sceneWrites = 0;
LampColor? ReadScene(uint id) => scene.TryGetValue(id, out var c) ? c : null;
void WriteScene(uint id, LampColor c) { scene[id] = c; sceneWrites++; }
lit.NeutralizeLamps([1, 2, 3], ReadScene, WriteScene, () => journal = JsonSerializer.Serialize(lit));
var cyan = new LampColor(0.71f, 1, 0.99f);
Check(scene[1] == cyan.LegacyNeutral(1) && scene[1].R == scene[1].G && sceneWrites == 1 && scene[2] == new LampColor(0.5f, 0.5f, 0.5f),
    "a colored lamp turns gray and an already white lamp or an unloaded one is untouched");
Check(MathF.Abs(scene[1].R - (0.2126f * 0.71f + 0.7152f + 0.0722f * 0.99f)) < 1e-5f, "the gray keeps the lamp's luminance");
Check(JsonSerializer.Deserialize<Capture>(journal)!.OriginalLamps[1] == cyan, "the original color is in the journal before the lamp changes");
lit.NeutralizeLamps([1, 2, 3], ReadScene, WriteScene, () => throw new Exception("saved without changes"));
Check(sceneWrites == 1, "repeated ticks do nothing while the lamps stay gray");
var red = new LampColor(1, 0.54f, 0.53f);
scene[1] = red;
lit.NeutralizeLamps([1], ReadScene, WriteScene, () => { });
Check(scene[1] == red.LegacyNeutral(1) && lit.OriginalLamps[1] == red, "a color set again by the game becomes the new original");
lit.RestoreLegacyLamps(new uint[] { 1, 2, 3 }, ReadScene, WriteScene, () => { });
Check(scene[1] == red && lit.OriginalLamps.Count == 0, "turning the option off restores the latest original");
try
{
    new Capture().NeutralizeLamps([1], ReadScene, WriteScene, () => throw new IOException());
    throw new Exception("unsaved lamp changed");
}
catch (IOException) { Check(scene[1] == red, "no lamp changes when the journal cannot be saved"); }

bool Near(float a, float b, float tolerance = 0.01f) => MathF.Abs(a - b) <= tolerance;
void Rejects(Action action, string scenario)
{
    try { action(); }
    catch (InvalidOperationException) { Console.WriteLine("PASS " + scenario); return; }
    throw new Exception(scenario);
}
var normal = new FoVRange(0.78f, 0.69f, 0.78f);
var focal = new FocalLength();
var twice = focal.FoVFor(normal, 2);
Check(Near(twice, 0.4054f) && Near(focal.FoVFor(normal, 4), 0.2048f), "2x and 4x convert to the expected vertical angles");
Check(Near(focal.FoVFor(normal, 1), 0.78f, 0.0001f), "1x is the angle found in the game");
Rejects(() => focal.FoVFor(normal, 0.5f), "magnification below 1x is refused");
Rejects(() => focal.FoVFor(normal, 9), "an angle below the supported limit is refused");
Rejects(() => focal.FoVFor(normal, float.NaN), "a non-number is refused");
Rejects(() => focal.Apply(new(float.NaN, 0.69f, 0.78f), twice), "an unready camera is left alone");
Check(!focal.Active, "refused values never take ownership");
var zoomed = focal.Apply(normal, twice);
Check(zoomed == new FoVRange(twice, twice, twice) && Near(focal.Magnification(zoomed), 2), "apply holds the angle between equal limits");
Check(Near(focal.FoVFor(zoomed, 4), 0.2048f), "a later magnification still counts from the original angle");
var closer = focal.Apply(zoomed, focal.FoVFor(zoomed, 4));
Check(focal.Restore(closer) == normal && !focal.Active, "restore returns all three original values after repeated changes");
Check(focal.Restore(normal) == null, "a second restore has nothing to write");
focal.Apply(normal, twice);
var preset = new FoVRange(0.75f, 0.6f, 0.8f);
Check(focal.Observe(preset) == null && !focal.Active && focal.Restore(preset) == null, "a preset applied by another tool is kept");
focal.Apply(normal, twice);
Check(focal.Observe(normal with { Current = twice }) == 0.69f && !focal.Active,
    "our angle left under another tool's limits is brought back into them");

var shot = new Framing();
var (far, limited) = shot.DistanceFor(20, 0.78f, twice, 1.5f, 100);
Check(Near(far, 40) && !limited, "2x keeps the subject size at twice the distance");
var (farther, _) = shot.DistanceFor(far, twice, 0.2048f, 1.5f, 100);
Check(Near(farther, 80, 0.1f), "4x keeps the subject size at four times the distance");
Check(Near(shot.DistanceFor(farther, 0.2048f, 0.78f, 1.5f, 100).Distance, 20), "returning to 1x returns to the first distance");
var (capped, wasLimited) = shot.DistanceFor(40, 0.78f, 0.2048f, 1.5f, 100);
Check(capped == 100 && wasLimited, "the distance stops at the supported maximum and reports it");
Check(Near(shot.DistanceFor(capped, 0.2048f, 0.78f, 1.5f, 100).Distance, 40), "a capped distance still returns to the first distance");
Check(Near(shot.DistanceFor(30, 0.78f, twice, 1.5f, 100).Distance, 60), "a scrolled distance starts a new framing");

// The free camera.
System.Numerics.Vector3 Fly(float h, float v, float ahead, float right, float up, float speed = 1, bool fast = false, float seconds = 0.05f) =>
    FreeFlight.Step(default, h, v, ahead, right, up, speed, fast, seconds);
bool At(System.Numerics.Vector3 place, float x, float y, float z) => System.Numerics.Vector3.Distance(place, new(x, y, z)) < 0.001f;
Check(At(Fly(0, 0, 1, 0, 0), 0, 0, -1) && At(Fly(MathF.PI / 2, 0, 1, 0, 0), -1, 0, 0), "ahead follows where the camera looks");
Check(At(Fly(0, -MathF.PI / 2, 1, 0, 0), 0, -1, 0), "ahead goes down when the camera looks down");
Check(At(Fly(0, 0, 0, 1, 0), 1, 0, 0) && At(Fly(0, -1.5f, 0, 1, 0), 1, 0, 0) && At(Fly(MathF.PI / 2, 0, 0, 1, 0), 0, 0, -1), "right stays level");
Check(At(Fly(0, -1, 0, 0, 1), 0, 1, 0), "up is the world's");
Check(Near(Fly(0, 0, 1, 1, 0).Length(), 1), "two keys together are not faster");
Check(Near(Fly(0, 0, 1, 0, 0, 2).Length(), 2) && Near(Fly(0, 0, 1, 0, 0, 1, true).Length(), 10) && Near(Fly(0, 0, 1, 0, 0, seconds: 5).Length(), 2), "speed, fast key and a stutter");
Check(FreeFlight.Step(new(1, 2, 3), float.NaN, 0, 1, 0, 0, 1, false, 0.05f) == new System.Numerics.Vector3(1, 2, 3), "a non-number does not move the camera");
foreach (var (h, v) in new[] { (0f, -MathF.PI / 2), (0.7f, -1.559f), (2f, -0.8f), (-2.5f, -0.3f), (1f, 0.5f) })
{
    System.Numerics.Vector3 from = new(12, v < 0 ? 60 : -60, -7), feet = new(100.5f, 0.25f, 99);
    var to = FreeFlight.Centered(from, h, v, feet)!.Value;
    // Flying ahead from there has to come past the target.
    var ahead = Fly(h, v, 1, 0, 0);
    var passed = to + ahead * System.Numerics.Vector3.Dot(feet - to, ahead);
    Check(to.Y == from.Y && System.Numerics.Vector3.Distance(passed, feet) < 0.01f, $"the target is in the middle at {h}, {v}");
}
Check(At(FreeFlight.Centered(new(5, 60, 5), 1, -MathF.PI / 2, new(1, 0, 2))!.Value, 1, 60, 2), "straight down the camera is right above");
Check(FreeFlight.Centered(new(0, 60, 0), 0, -0.1f, default) == null && FreeFlight.Centered(new(0, 60, 0), 0, 0, default) == null
    && FreeFlight.Centered(new(0, 60, 0), 0, 0.8f, default) == null && FreeFlight.Centered(default, 0, -1, default) == null
    && FreeFlight.Centered(new(0, 60, 0), float.NaN, -1, default) == null && FreeFlight.Centered(new(0, 60, 0), 0, float.NaN, default) == null, "too level, or looking away: it stays");
// Seen in the game: centered at 89.9 degrees, then turned, which also brought the camera to 89.3 degrees.
{
    // How far from the middle of a 1440-pixel picture the character is, at the usual angle of view.
    static float Off(System.Numerics.Vector3 place, float h, float v)
    {
        var flat = -place / place.Y;   // from below the camera to the character, per metre of height
        var (sin, cos) = MathF.SinCos(h);
        var ahead = -sin * flat.X - cos * flat.Z - 1 / MathF.Tan(-v);
        var right = cos * flat.X - sin * flat.Z;
        return MathF.Sqrt(ahead * ahead + right * right) * 720 / MathF.Tan(0.39f);
    }
    var there = FreeFlight.Centered(new(3, 77.28f, -2), 0.7f, -1.569f, default)!.Value;
    Check(Off(there, 0.7f, -1.569f) < 0.1f && Off(there, 0.7f + 2.77f, -1.559f) is > 23 and < 25, "turning in place moves the middle, as measured in the game");
    var turned = FreeFlight.KeptCentered(there, 0.7f + 2.77f, -1.559f, default)!.Value;
    var risen = FreeFlight.KeptCentered(turned with { Y = 200 }, 0.7f + 2.77f, -1.559f, default)!.Value;
    Check(Off(turned, 0.7f + 2.77f, -1.559f) < 0.1f && Off(risen, 0.7f + 2.77f, -1.559f) < 0.1f && risen.Y == 200, "kept in the middle while turning and rising");
    Check(FreeFlight.KeptCentered(turned, 1, -1.559f, default) == FreeFlight.KeptCentered(FreeFlight.KeptCentered(turned, 1, -1.559f, default)!.Value, 1, -1.559f, default), "a camera at rest stays at rest");
    Check(FreeFlight.KeptCentered(there, 0.7f, -1.2f, default) == null, "looking from the side it is free again");
}
// The game's own part of a frame: it follows a point, and turns towards where it was when that point moves.
{
    static (float Shake, float Off, float Moved) Watch(bool moveThePoint, System.Numerics.Vector3 feet)
    {
        const float pitch = -1.559f, reach = 0.06f;
        static float Wrap(float a) => MathF.IEEERemainder(a, MathF.Tau);
        static System.Numerics.Vector3 Back(float h) => new System.Numerics.Vector3(MathF.Sin(h) * MathF.Cos(pitch), -MathF.Sin(pitch), MathF.Cos(h) * MathF.Cos(pitch)) * reach;
        var h = 0.7f; var place = new FlightPlace(feet with { Y = 77.28f });
        System.Numerics.Vector3 lastEye = place.Followed + Back(h);
        place.Center(h, pitch, feet);
        if (moveThePoint) place.MoveTo(place.Shown);
        float shake = 0, off = 0; var began = place.Followed;
        for (int frame = 0; frame < 200; frame++)
        {
            bool mouse = frame is >= 20 and < 60;
            if (mouse) h = Wrap(h + 0.03f);
            if (moveThePoint) place.MoveTo(FreeFlight.KeptCentered(place.Followed, h, pitch, feet)!.Value);
            var followed = place.Followed; var before = h;
            if (!mouse)
            {
                var pull = Wrap(MathF.Atan2(lastEye.X - followed.X, lastEye.Z - followed.Z) - h);
                if (MathF.Abs(pull) < 3.1405928f) h = Wrap(h + Math.Clamp(pull, -MathF.PI / 40, MathF.PI / 40));
            }
            var eye = lastEye = followed + Back(h); var at = followed;
            place.Turned(h, pitch); place.Put(ref at, ref eye);
            if (frame > 100) shake = Math.Max(shake, MathF.Abs(Wrap(h - before)));
            // Follow the drawn direction down to the character's height.
            var ahead = at - eye; var ground = eye + ahead * ((feet.Y - eye.Y) / ahead.Y);
            if (!moveThePoint) off = Math.Max(off, System.Numerics.Vector3.Distance(ground, feet));
        }
        return (shake, off, System.Numerics.Vector3.Distance(place.Followed, began));
    }
    Check(Watch(true, default).Shake > 0.07f, "moving the followed point makes the game shake, as seen in the game");
    var calm = Watch(false, default);
    Check(calm.Shake < 1e-4f && calm.Off < 0.01f && calm.Moved == 0, "moving the picture does not, and the middle is exact while turning");
    var away = Watch(false, new(100, 0, 100));
    Check(away.Shake < 1e-3f && away.Off < 0.03f, "nor far from the middle of the map");
    var flown = new FlightPlace(new(0, 50, 0)); flown.Center(0.7f, -1.559f, new(5, 0, 5)); var shown = flown.Shown;
    flown.Fly(flown.Followed + new System.Numerics.Vector3(1, 0, 0), true); flown.Turned(2, -1.559f);
    Check(System.Numerics.Vector3.Distance(flown.Shown, shown + new System.Numerics.Vector3(1, 0, 0)) < 1e-4f, "flying on starts from where the picture was");
    Check(flown.MoveTo(new(1, 2, 3)) && flown.Shown == new System.Numerics.Vector3(1, 2, 3) && !flown.MoveTo(new(float.NaN, 0, 0)), "the recorder's place is taken as it is");
    var side = new FlightPlace(new(0, 20, 0)); side.Center(0, -0.8f, new(3, 0, 3)); shown = side.Shown; side.Turned(1, -0.8f);
    Check(side.Shown == shown, "seen from the side it is centered once");
}
Check(Near(FreeFlight.Faster(1, 1), 1.2f) && FreeFlight.Faster(1, 10) < 10 && FreeFlight.Faster(9, 5) == 10 && FreeFlight.Faster(0.06f, -5) == 0.05f, "the wheel changes the speed within limits");
Check(new[] { 321, 322, 323, 324, 325, 326, 327, 348, 349, 350, 366, 448, 449 }.All(id => FreeFlightKeys.Takes(id, false))
    && !new[] { 0, 1, 2, 5, 36, 37, 320, 328, 347, 351, 365, 367, 447, 450 }.Any(id => FreeFlightKeys.Takes(id, false)), "only the walking keys are taken");
Check(Enumerable.Range(0, 600).Where(id => FreeFlightKeys.Takes(id, true)).SequenceEqual([366]) && FreeFlightKeys.TakesStick(3, false) && FreeFlightKeys.TakesStick(4, false)
    && !FreeFlightKeys.TakesStick(5, false) && !FreeFlightKeys.TakesStick(3, true), "a locked camera gives the keys back");

HyperboreaChecks.Run(Check);
