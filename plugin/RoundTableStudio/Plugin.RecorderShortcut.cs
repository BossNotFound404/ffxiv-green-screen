using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Ipc;

namespace RoundTableStudio;

public sealed partial class Plugin
{
    private readonly ICallGateProvider<bool> studioTransition;
    private readonly ICallGateProvider<(bool, System.Numerics.Vector3)> freeCameraPlace;
    private readonly ICallGateProvider<System.Numerics.Vector3, bool> moveFreeCamera;
    private readonly ICallGateProvider<float, bool> moveCharacterHeight;
    private readonly ICallGateProvider<System.Numerics.Vector3, bool> moveCharacter;
    private readonly ICallGateSubscriber<bool> recorderSceneUsage;

    private bool RecorderLoaded => pi.InstalledPlugins.Any(plugin => plugin.InternalName == "VfxRecorder" && plugin.IsLoaded);

    // The recorder may have a character of its own in the scene (the far end of a tether). It
    // removes it here, while the scene still exists. An older recorder does not listen.
    private void AnnounceSceneChange()
    {
        try
        {
            var leaving = pi.GetIpcSubscriber<object>("VfxRecorder.SceneLeaving");
            if (leaving.HasAction) leaving.InvokeAction();
        }
        catch (Exception e) { log.Warning(e, "The recorder could not prepare for the scene change"); }
    }

    // The recorder's batch stands the character where an effect was tried. It asks while it uses the scene
    // itself, so that does not count as busy here; everything else the button asks for does.
    private bool SetCharacterHeight(float height) =>
        !disposed && framework.IsInFrameworkUpdateThread && objects.LocalPlayer is { } actor && MoveCharacter(actor.Position with { Y = height });

    // The whole place. Nothing asks for it yet: the recorder keeps the place with each view, for scenes where it matters.
    private bool MoveCharacter(System.Numerics.Vector3 target)
    {
        static bool Near(float value) => float.IsFinite(value) && Math.Abs(value) <= 1000;
        if (disposed || !framework.IsInFrameworkUpdateThread || !Near(target.X) || !Near(target.Y) || !Near(target.Z) || objects.LocalPlayer == null) return false;
        try
        {
            if (localMap is { } capture)
            {
                if (!CanShootInLocalMap(capture.Run)) return false;
                travel.MoveWithinLocalMap(capture.Host, capture.Territory, capture.Layout, target);
            }
            else
            {
                if (config.Pending is not { } run || !CanShootInStudio(run)) return false;
                travel.MoveWithinStudio(run.Inn, run.Character, target);
            }
            return true;
        }
        catch (Exception e)
        {
            log.Warning(e, "The recorder could not move the character to {Place}", target);
            return false;
        }
    }

    // Set while a loaded recorder cannot say whether it is capturing.
    private string? recorderFault;

    // Absent (not installed, or too old for this question) means free. A recorder that is there but
    // cannot answer counts as busy: switching the set could spoil a running capture.
    private bool RecorderUsingScene
    {
        get
        {
            if (!recorderSceneUsage.HasFunction) { recorderFault = null; return false; }
            try
            {
                var capturing = recorderSceneUsage.InvokeFunc();
                recorderFault = null;
                return capturing;
            }
            catch (Exception e)
            {
                if (recorderFault == null) log.Warning(e, "The recorder did not answer");
                recorderFault = "特效录制器没有正常响应，暂停切换棚色和拍摄设置，仍可退棚。请稍后再试，或在插件列表里重新加载录制器。";
                return true;
            }
        }
    }

    // A recorder that cannot answer never keeps the user in the studio.
    private bool RecorderBlocksLeaving => RecorderUsingScene && recorderFault == null;

    private bool IsStudioTransitioning()
    {
        if (disposed || import.HasValue || switchRequested.HasValue || returnAfterModelRestore != null ||
            journey is Journey.AwaitEnable or Journey.Entering or Journey.Returning ||
            LocalMapReturning || localMapFrame != null || export != null || targetModel.IsRedrawing)
            return true;

        if (ShotReturning) return true;
        if (config.Pending is not { ShelfReleased: false } run) return false;
        if (!run.SeenStudio && !run.Closing && journey == Journey.Ready) return true;
        if (!OwnsStudioLayout(run)) return false;

        if (run.Closing)
            return run.Last.HasValue || run.MutedAmbient || run.OriginalLamps.Count > 0 || journey == Journey.Ready;

        return applyFirstColor || positionOnEntry ||
            run.Last is byte requested && Stage.Target() == requested && Stage.Displayed() != requested;
    }

    private void RequireSceneAvailable()
    {
        if (RecorderUsingScene) throw new InvalidOperationException(recorderFault ?? "特效采集正在使用游戏画面。请等采集完成。");
    }

    // The recorder replaced the two capture buttons of v0.8: it exports layers and transparent
    // pictures from the game's own drawing, without freezing a preview or photographing it.
    private void DrawCaptureHint() => ImGui.TextWrapped(RecorderLoaded
        ? "要导出特效素材或透明图，请点上面的「打开特效采集」。"
        : "要导出特效素材或透明图，请安装并启用特效录制器（VFX Recorder）。");

    private void DrawRecorderShortcut()
    {
        if (RecorderLoaded && ImGui.Button("打开特效采集"))
            FromPanel(() => commands.ProcessCommand("/vfxrec"));
        // Step 10: choosing and playing an effect, and opening VFXEditor, moved to the recorder.
        if (RecorderLoaded && ImGui.IsItemHovered()) ImGui.SetTooltip("选特效、播放特效、打开 VFXEditor 都在特效录制器里。");
        if (recorderFault is { } fault) ImGui.TextWrapped(fault);
    }
}
