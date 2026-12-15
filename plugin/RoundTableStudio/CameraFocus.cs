using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace RoundTableStudio;

// Writes the same three world-camera fields as Cammy's presets. Nothing is saved to the
// game or Cammy configuration, and Cammy is not required.
internal sealed unsafe class CameraFocus
{
    private readonly FocalLength focal = new();
    // Only compare this identity to the live world camera. Never follow a saved pointer.
    private nint owner;

    internal bool HasChanges => focal.Active;
    internal float? Applied => focal.Applied;

    internal static FoVRange? Read()
    {
        var camera = WorldCamera(activeOnly: true);
        return camera != null && Range(camera) is { Valid: true } range ? range : null;
    }

    internal float Magnification(FoVRange live) => focal.Magnification(live);

    internal float FoVFor(float magnification)
    {
        var camera = ForChange();
        return focal.FoVFor(Range(camera), magnification);
    }

    internal void Set(float value)
    {
        var camera = ForChange();
        var next = focal.Apply(Range(camera), value);
        owner = (nint)camera;
        Write(camera, next);
    }

    // Points the camera straight down. Cammy's free camera stops at 89.3 degrees, so its
    // lower limit is widened as well; Cammy restores its own limits when it closes.
    internal static void LookStraightDown(bool freeCamera)
    {
        var camera = WorldCamera(activeOnly: true);
        if (camera == null || !float.IsFinite(camera->DirVMin) || !float.IsFinite(camera->DirV))
            throw new InvalidOperationException("请切回普通第三人称镜头或自由镜头。");
        if (freeCamera && camera->DirVMin > -CameraDistance.PitchLimit) camera->DirVMin = -CameraDistance.PitchLimit;
        camera->DirV = camera->DirVMin;
    }

    internal void Observe() => Reconcile(WorldCamera(activeOnly: false));

    internal void Restore()
    {
        if (!HasChanges) return;
        var camera = WorldCamera(activeOnly: false);
        Reconcile(camera);
        if (HasChanges && focal.Restore(Range(camera)) is { } original) Write(camera, original);
    }

    internal void Forget()
    {
        owner = 0;
        focal.Forget();
    }

    private Camera* ForChange()
    {
        var camera = WorldCamera(activeOnly: true);
        if (camera == null || !Range(camera).Valid)
            throw new InvalidOperationException("请切回普通第三人称镜头，再调整焦距。");
        Reconcile(camera);
        return camera;
    }

    private void Reconcile(Camera* camera)
    {
        if (!HasChanges) return;
        if (camera == null || owner != (nint)camera) Forget();
        else if (focal.Observe(Range(camera)) is { } clamped) camera->FoV = clamped;
    }

    private static FoVRange Range(Camera* camera) => new(camera->FoV, camera->MinFoV, camera->MaxFoV);

    private static void Write(Camera* camera, FoVRange range)
    {
        camera->MinFoV = range.Minimum;
        camera->MaxFoV = range.Maximum;
        camera->FoV = range.Current;
    }

    // Cammy's free camera also uses the third-person world camera.
    private static Camera* WorldCamera(bool activeOnly)
    {
        if (Control.Addresses.Instance.Value == 0) return null;
        var manager = CameraManager.Instance();
        if (manager == null || manager->Camera == null) return null;
        if (activeOnly && (manager->ActiveCameraIndex != 0 || manager->Camera->ZoomMode != CameraZoomMode.ThirdPerson))
            return null;
        return manager->Camera;
    }
}
