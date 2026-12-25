using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace RoundTableStudio;

// The studio's own free camera. The game asks its camera where to look from; while this is on, the
// answer is our place instead of the character's. Everything is taken over when it opens and given
// back when it closes. Framework thread, except for the hooks, which the game calls.
internal sealed unsafe class GameFreecam(IGameInteropProvider interop, ISigScanner scanner, IPluginLog log) : IDisposable
{
    private const float Reach = 0.06f;          // the camera sits this close to the place it looks at
    private const float PitchLimit = 1.559f;

    private delegate void AdjustLookAt(Camera* camera, Vector3* lookAt, Vector3* position, Vector3* unused);
    private delegate void FindPlace(Camera* camera, GameObject* target, Vector3* place, byte swapped);
    private delegate byte MayChangeView(Camera* camera);
    private delegate byte ReadKey(InputData* input, int id);
    private delegate int ReadStick(InputData* input, int axis);

    // The three camera functions, each found by its code and then compared with the camera's own table.
    private static readonly (int Slot, string Code)[] CameraCode =
    [
        (15, "40 53 48 83 EC 30 44 8B 89 ?? ?? ?? ?? 48 8B DA 41 83 E9 01"),
        (16, "48 8B C4 44 88 48 20 55 56 57 41 55 48 8D A8 ?? ?? ?? ?? 48 81 EC ?? ?? ?? ?? 0F 29 70 ?? 48 8B F1"),
        (23, "40 53 48 83 EC 20 48 8B D9 48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 84 C0 75 10 38 83 ?? ?? ?? ?? 75 08 B0 01"),
    ];
    // Reads a number that lies right before the game's count of reasons for the character not to walk.
    private const string MovementCode = "F3 0F 10 05 ?? ?? ?? ?? 0F 2E C7";

    private sealed record Saved(float Distance, float Minimum, float Maximum, float PitchMinimum, float PitchMaximum, FoVRange Angle);

    private Hook<AdjustLookAt>? lookAt;
    private Hook<FindPlace>? findPlace;
    private Hook<MayChangeView>? mayChangeView;
    private Hook<ReadKey>? down, pressed, held, released;
    private Hook<ReadStick>? stick;
    private readonly List<(IDisposable Hook, Action Enable, Action Disable)> hooks = [];
    private int* standStill;
    private bool prepared, holding;
    private Saved? saved;
    private volatile Camera* camera;
    private Vector3 place;
    private Vector3? middle;                    // what stays in the middle of a picture taken from above
    private volatile bool locked;

    internal bool Active => camera != null;
    internal bool Locked => locked;
    internal Vector3 Place => place;
    internal float Speed { get; private set; } = 1;
    // Why it cannot be used with this version of the game.
    internal string? Problem { get; private set; }

    internal void Open()
    {
        if (Active) return;
        var world = World() ?? throw new InvalidOperationException("请切回普通第三人称镜头，再打开自由镜头。");
        Prepare(world.Pointer);
        if (Problem != null) throw new InvalidOperationException(Problem);
        var target = world.Pointer;
        var angle = new FoVRange(target->FoV, target->MinFoV, target->MaxFoV);
        var start = (Vector3)target->CameraBase.SceneCamera.Object.Position;
        if (!angle.Valid || !float.IsFinite(target->Distance) || !float.IsFinite(start.X + start.Y + start.Z))
            throw new InvalidOperationException("当前镜头的数值尚未就绪，请稍后再试。");
        if (*standStill is < 0 or > 16) throw new InvalidOperationException("读不到角色的移动状态，自带的自由镜头没有打开。");
        saved = new(target->Distance, target->MinDistance, target->MaxDistance, target->DirVMin, target->DirVMax, angle);
        (place, middle, Speed, locked) = (start, null, 1, false);
        try
        {
            foreach (var hook in hooks) hook.Enable();
            camera = target;
            target->MinDistance = target->MaxDistance = target->Distance = target->InterpDistance = Reach;
            (target->DirVMin, target->DirVMax) = (-PitchLimit, PitchLimit);
            // The angle follows the distance between its limits; equal limits hold it.
            target->MinFoV = target->MaxFoV = angle.Current;
            Hold(true);
        }
        catch { Close(); throw; }
        log.Information("The studio's free camera is on at {Place}", start);
    }

    // Without giving values back when another free camera has just taken the same camera.
    internal void Close(bool giveBack = true)
    {
        var last = camera;
        camera = null;
        Hold(false);
        foreach (var hook in hooks)
            try { hook.Disable(); }
            catch (Exception e) { log.Warning(e, "Could not turn off a hook of the free camera"); }
        if (saved is not { } before) return;
        saved = null;
        if (!giveBack || last == null || Current() != last) return;
        (last->MinDistance, last->MaxDistance) = (before.Minimum, before.Maximum);
        last->Distance = last->InterpDistance = before.Distance;
        (last->DirVMin, last->DirVMax) = (before.PitchMinimum, before.PitchMaximum);
        (last->MinFoV, last->MaxFoV, last->FoV) = (before.Angle.Minimum, before.Angle.Maximum, before.Angle.Current);
        log.Information("The studio's free camera is off");
    }

    // Once a frame. Still: the camera keeps its place whatever is pressed. Returns false when it had to close.
    internal bool Fly(bool still, float seconds)
    {
        if (!Active) return false;
        var world = World();
        if (world?.Pointer != camera || holding && *standStill <= 0)
        {
            log.Information("The studio's free camera closes: the game changed its camera or let the character walk");
            if (*standStill <= 0) holding = false;   // already given back by the game
            Close();
            return false;
        }
        var input = (InputData*)UIInputData.Instance();
        if (input == null) return true;
        if (still) return true;
        if (pressed!.Original(input, FreeFlightKeys.Lock) != 0) SetLocked(!locked);
        if (locked) { KeepMiddle(); return true; }
        bool Down(int id) => down!.Original(input, id) != 0;
        float Way(bool more, bool less) => (more ? 1 : 0) - (less ? 1 : 0);
        var ahead = Way(Down(FreeFlightKeys.Forward) || Down(FreeFlightKeys.ForwardAndSteer)
                || Down(FreeFlightKeys.BothButtonsLeft) && Down(FreeFlightKeys.BothButtonsRight), Down(FreeFlightKeys.Back))
            + stick!.Original(input, FreeFlightKeys.StickAhead) / 100f;
        var right = Way(Down(FreeFlightKeys.Right) || Down(FreeFlightKeys.StrafeRight), Down(FreeFlightKeys.Left) || Down(FreeFlightKeys.StrafeLeft))
            + stick.Original(input, FreeFlightKeys.StickSideways) / 100f;
        var up = Way(Down(FreeFlightKeys.Jump) || Down(FreeFlightKeys.Ascend), Down(FreeFlightKeys.Descend));
        var io = ImGui.GetIO();
        if (!io.WantCaptureMouse && input->UIFilteredCursorInputs.MouseWheel is not 0 and var notches) Speed = FreeFlight.Faster(Speed, notches);
        if (ahead != 0 || right != 0 || up != 0)
            place = FreeFlight.Step(place, camera->DirH, camera->DirV, ahead, right, up, Speed, io.KeyShift, seconds);
        if (ahead != 0 || right != 0) middle = null;
        KeepMiddle();
        return true;
    }

    // The recorder puts the camera back where an effect was tried.
    internal bool MoveTo(Vector3 to)
    {
        if (!Active || !float.IsFinite(to.X) || !float.IsFinite(to.Y) || !float.IsFinite(to.Z)) return false;
        (place, middle) = (to, null);
        return true;
    }

    // Moves level until the target is in the middle of the picture. From above it stays there while the
    // camera turns and rises, until it is flown elsewhere.
    internal bool Center(Vector3 target)
    {
        if (!Active || FreeFlight.Centered(place, camera->DirH, camera->DirV, target) is not { } to || !MoveTo(to)) return false;
        middle = target;
        return true;
    }

    private void KeepMiddle()
    {
        if (middle is not { } target) return;
        if (FreeFlight.KeptCentered(place, camera->DirH, camera->DirV, target) is { } to) place = to;
        else middle = null;
    }

    internal void SetLocked(bool value)
    {
        if (!Active || locked == value) return;
        Hold(!value);
        locked = value;
    }

    public void Dispose()
    {
        Close(giveBack: false);
        DropHooks();
    }

    // Several tools can hold the character at once, so this is a count.
    private void Hold(bool on)
    {
        if (on == holding || standStill == null) return;
        holding = on;
        if (on) ++*standStill;
        else if (*standStill > 0) --*standStill;
    }

    private Hook<T> Take<T>(nint address, T answer) where T : Delegate
    {
        var hook = interop.HookFromAddress(address, answer);
        hooks.Add((hook, hook.Enable, hook.Disable));
        return hook;
    }

    // The fields stay: a call already under way may still need the original.
    private void DropHooks()
    {
        foreach (var hook in hooks) hook.Hook.Dispose();
        hooks.Clear();
    }

    private void Prepare(Camera* world)
    {
        if (prepared) return;
        prepared = true;
        try
        {
            var table = *(nint**)world;
            var code = new nint[CameraCode.Length];
            for (int i = 0; i < code.Length; i++)
                if ((code[i] = scanner.ScanText(CameraCode[i].Code)) != table[CameraCode[i].Slot])
                    throw new InvalidOperationException($"camera function {CameraCode[i].Slot} is not where it was");
            var movement = scanner.ScanText(MovementCode);
            standStill = (int*)(movement + 8 + *(int*)(movement + 4) + 4);
            nint Key(nint address) => address != 0 ? address : throw new InvalidOperationException("an input function was not found");
            findPlace = Take<FindPlace>(code[1], OnFindPlace);
            lookAt = Take<AdjustLookAt>(code[0], OnAdjustLookAt);
            mayChangeView = Take<MayChangeView>(code[2], OnMayChangeView);
            down = Take<ReadKey>(Key((nint)InputData.Addresses.IsInputIdDown.Value), (i, id) => Taken(id) ? (byte)0 : down!.OriginalDisposeSafe(i, id));
            pressed = Take<ReadKey>(Key((nint)InputData.Addresses.IsInputIdPressed.Value), (i, id) => Taken(id) ? (byte)0 : pressed!.OriginalDisposeSafe(i, id));
            held = Take<ReadKey>(Key((nint)InputData.Addresses.IsInputIdHeld.Value), (i, id) => Taken(id) ? (byte)0 : held!.OriginalDisposeSafe(i, id));
            released = Take<ReadKey>(Key((nint)InputData.Addresses.IsInputIdReleased.Value), (i, id) => Taken(id) ? (byte)0 : released!.OriginalDisposeSafe(i, id));
            stick = Take<ReadStick>(Key((nint)InputData.Addresses.GetAxisInput.Value),
                (i, axis) => camera != null && FreeFlightKeys.TakesStick(axis, locked) ? 0 : stick!.OriginalDisposeSafe(i, axis));
        }
        catch (Exception e)
        {
            log.Warning(e, "The studio's free camera does not fit this version of the game");
            Problem = "自带的自由镜头和这个版本的游戏对不上，没有启用。可以在下面改用 Cammy。";
            DropHooks();
        }
    }

    private bool Taken(int id) => camera != null && FreeFlightKeys.Takes(id, locked);

    private void OnFindPlace(Camera* asked, GameObject* target, Vector3* answer, byte swapped)
    {
        if (asked != null && asked == camera) *answer = place;
        else findPlace!.OriginalDisposeSafe(asked, target, answer, swapped);
    }

    // The game raises the view to the character's shoulders here.
    private void OnAdjustLookAt(Camera* asked, Vector3* at, Vector3* position, Vector3* unused)
    {
        if (asked == null || asked != camera) lookAt!.OriginalDisposeSafe(asked, at, position, unused);
    }

    // This close the wheel would otherwise switch to first person.
    private byte OnMayChangeView(Camera* asked) => asked != null && asked == camera ? (byte)0 : mayChangeView!.OriginalDisposeSafe(asked);

    private readonly struct Live(Camera* pointer) { internal readonly Camera* Pointer = pointer; }

    private static Live? World()
    {
        var manager = Control.Addresses.Instance.Value == 0 ? null : CameraManager.Instance();
        return manager == null || manager->ActiveCameraIndex != 0 || manager->Camera == null || manager->Camera->ZoomMode != CameraZoomMode.ThirdPerson
            ? null : new Live(manager->Camera);
    }

    private static Camera* Current()
    {
        var manager = Control.Addresses.Instance.Value == 0 ? null : CameraManager.Instance();
        return manager == null ? null : manager->Camera;
    }
}
