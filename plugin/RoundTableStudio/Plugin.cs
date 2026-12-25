using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Config;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Numerics;
using TerritoryType = Lumina.Excel.Sheets.TerritoryType;

namespace RoundTableStudio;

[Serializable]
public sealed class StudioConfig : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public Capture? Pending { get; set; }
    public byte LastColor { get; set; } = 47;
    public bool UseSpawn { get; set; }
    public float SpawnX { get; set; }
    public float SpawnY { get; set; }
    public float SpawnZ { get; set; }
    public bool MuteEnvironmentSound { get; set; } = true;
    // Version 2 turned both neutral options on, including for settings saved while they were off.
    public bool NeutralEnvironment { get; set; } = true;
    public bool NeutralLamps { get; set; } = true;
    // The skill and ground preview captures of v0.8; the recorder replaces them.
    public bool ShowLegacyCapture { get; set; }
    // The free camera of Cammy instead of the studio's own.
    public bool UseCammy { get; set; }
    // The untested Hyperborea build the user agreed to use.
    public Guid? AcceptedHyperborea { get; set; }
}

public sealed partial class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly IObjectTable objects;
    private readonly ICondition condition;
    private readonly IDataManager data;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly IGameConfig gameConfig;
    private readonly Shelf shelf;
    private readonly StudioConfig config;
    private readonly ActorOpacity opacity;
    private readonly NameplateVisibility nameplate;
    private readonly StudioFreecam freecam;
    private readonly StudioTargetModel targetModel;
    private IReadOnlyList<(string Name, int ModelId)>? bossModels;
    private string? shownTarget;
    private int requestedModel;
    private Capture? returnAfterModelRestore;
    private readonly HyperboreaStudio travel;
    private HyperboreaStudio.UntestedBuild? untested;   // waits for the user to agree
    private readonly CameraDistance camera = new();
    private readonly CameraFocus focus = new();
    private readonly Framing framing = new();
    private CameraRange? shownCamera;
    private FoVRange? shownFoV;
    private bool? shownFreecam;
    private bool keepFraming;
    private bool applyFirstColor;
    private bool resumeExtendedRange;
    private float? resumeDistance;
    private float? resumeFoV;
    private long freecamSeen;
    private bool setPitchOnEntry;
    private readonly ScenePatience scenePatience = new();
    private bool positionOnEntry;
    private long positionDeadline;
    private float? shownOpacity;
    private Vector3 requestedPosition;
    private Vector3 entryPosition;
    private Vector3? shownPosition;
    private enum Journey { Ready, AwaitEnable, Entering, EntryHelp, Returning, ReturnHelp, RestoreHelp }
    private Journey journey;
    private bool? switchRequested;
    private int switchFrame = -1;
    private long switchDeadline;
    private long drawnAt;
    private long observeAt;
    private long travelDeadline;
    private bool open;
    private bool neutralToplights;
    private long lampReportAt;
    private bool verified;
    private long verifyUntil;
    private long nextTick;
    private bool showColors;
    private bool showShooting;
    private byte? selectedColor;
    private string cameraNotice = "";
    private uint? shownLight;
    private bool disposed;
    private (uint Inn, ulong Character, long Deadline)? import;
    private long importDeadline;
    private static readonly long ProcessStart = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks;
    private string status = "在旅馆点击「进入摄影棚」。";
    private uint Layout => client.IsLoggedIn ? Stage.LoadedTerritory() : 0;
    private ulong Character => player.IsLoaded ? player.ContentId : 0;
    private bool InDuty => condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56]
        || condition[ConditionFlag.BoundByDuty95];

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IClientState client,
        IPlayerState player, IObjectTable objects, ICondition condition, IDataManager data, IFramework framework, IPluginLog log, IGameConfig gameConfig, INamePlateGui plates,
        ITextureProvider textures, ITextureReadbackProvider readback, ITargetManager targets,
        IGameInteropProvider interop, ISigScanner scanner)
    {
        this.pi = pi;
        this.commands = commands;
        this.client = client;
        this.player = player;
        this.objects = objects;
        opacity = new ActorOpacity(objects);
        exportOpacity = new ActorOpacity(objects);
        frameReader = new StudioFrameReader(textures, readback);
        previewFreeze = new PreviewFreeze(pi);
        targetModel = new StudioTargetModel(pi, targets, objects, data);
        nameplate = new NameplateVisibility(plates, objects, player);
        travel = new HyperboreaStudio(pi, objects, player, client, condition, () => config!.AcceptedHyperborea);
        this.condition = condition;
        this.data = data;
        this.framework = framework;
        this.log = log;
        this.gameConfig = gameConfig;
        shelf = new Shelf(pi);
        config = (StudioConfig?)pi.GetPluginConfig() ?? new();
        freecam = new StudioFreecam(pi, commands, CanControlCamera, new GameFreecam(interop, scanner, log), () => config.UseCammy);
        if (config.Version < 2)
        {
            (config.NeutralEnvironment, config.NeutralLamps, config.Version) = (true, true, 2);
            try { Save(); }
            catch (Exception e) { log.Warning(e, "Could not save the studio settings"); }
        }
        entryPosition = new(config.SpawnX, config.SpawnY, config.SpawnZ);
        requestedPosition = entryPosition;
        if (config.Pending is { } recovery)
        {
            recovery.Closing = true;
            if (recovery.ProcessStart != ProcessStart)
            {
                recovery.EntryRequestedAt = 0;
                recovery.HyperOwner = recovery.HyperOrigin = null;
                recovery.StudioLayout = 0;
                recovery.Original = recovery.Last = null;
                recovery.PriorFade = null;
                recovery.MutedAmbient = false;
                recovery.OriginalLamps.Clear();
            }
            open = true;
            status = "正在恢复上次录制。如果仍在棚内，将尝试返回原旅馆。";
        }
        commands.AddHandler("/rtstudio", new CommandInfo((_, argument) => StudioCommand(argument.Trim()))
            { HelpMessage = "打开 Green Screen / 绿幕。可加 进棚、退棚 或 黑、红、绿、蓝、白、中灰。" });
        recorderSceneUsage = pi.GetIpcSubscriber<bool>("VfxRecorder.IsUsingScene");
        studioTransition = pi.GetIpcProvider<bool>("RoundTableStudio.IsTransitioning");
        studioTransition.RegisterFunc(IsStudioTransitioning);
        // Whether the studio's own free camera is on, and where. The recorder asks.
        freeCameraPlace = pi.GetIpcProvider<(bool, Vector3)>("RoundTableStudio.FreeCamera");
        freeCameraPlace.RegisterFunc(() => (freecam.Own.Active, freecam.Own.Place));
        moveFreeCamera = pi.GetIpcProvider<Vector3, bool>("RoundTableStudio.MoveFreeCamera");
        moveFreeCamera.RegisterFunc(to => !disposed && framework.IsInFrameworkUpdateThread && freecam.Own.MoveTo(to));
        moveCharacterHeight = pi.GetIpcProvider<float, bool>("RoundTableStudio.SetCharacterHeight");
        moveCharacterHeight.RegisterFunc(SetCharacterHeight);
        moveCharacter = pi.GetIpcProvider<Vector3, bool>("RoundTableStudio.MoveCharacter");
        moveCharacter.RegisterFunc(MoveCharacter);
        pi.UiBuilder.Draw += Draw;
        pi.UiBuilder.OpenMainUi += Show;
        framework.Update += Tick;
    }

    private void Show() => open = true;
    private void Save() => pi.SavePluginConfig(config);

    private void StudioCommand(string argument)
    {
        if (argument.Length == 0) { Show(); return; }
        if (argument == "取消导出") { FromPanel(() => StopExport("已取消透明导出。")); return; }
        if (LocalMapsEnabled && argument == "截帧")
        {
            FromPanel(() =>
            {
                if (localMap is not { } capture)
                    throw new InvalidOperationException("请先在 Hyperborea 中载入本地地图。");
                TakeLocalMapFrame(capture);
            });
            return;
        }
        if (argument == "进棚") { Show(); FromPanel(Begin); return; }
        if (argument == "退棚")
        {
            Show();
            FromPanel(() =>
            {
                if (localMap is { } capture) ReturnFromLocalMap(capture);
                else if (config.Pending is { } run) End(run);
                else if (import.HasValue) { import = null; status = "已取消本次进棚。"; }
            });
            return;
        }
        foreach (var (name, id) in Stage.Colors)
        {
            if (argument != name) continue;
            FromPanel(() =>
            {
                if (localMap != null) throw new InvalidOperationException(LocalMapColorsUnavailable);
                if (config.Pending is not { } run)
                    throw new InvalidOperationException("请先在旅馆准备进棚。");
                Color(run, id);
            });
            return;
        }
        Show();
        status = "可用命令包括 /rtstudio 进棚、/rtstudio 退棚 和 /rtstudio 白。";
    }

    private bool IsInn(uint id)
    {
        var sheet = data.GetExcelSheet<TerritoryType>();
        return id != 0 && sheet.TryGetRow(id, out var row)
            && row.TerritoryIntendedUse.RowId == sheet.GetRow(177).TerritoryIntendedUse.RowId;
    }

    private void Begin()
    {
        RequireSceneAvailable();
        var inn = Layout;
        var character = Character;
        if (config.Pending != null || import.HasValue) return;
        if (LocalMapsEnabled && travel.DetectLocalMap(inn) != null)
            throw new InvalidOperationException("请在 Hyperborea 中点 Revert 回到原旅馆，再进入 448 摄影棚。");
        if (client.IsGPosing || InDuty || ChangingArea || character == 0 || client.TerritoryType != inn || !IsInn(inn))
            throw new InvalidOperationException("请先返回实际旅馆，等载入完成后再进棚。");
        // Before the set is imported or enabled: with another build there would be nothing but a mess to undo.
        untested = null;
        try { travel.RequireCompatible(); }
        catch (HyperboreaStudio.UntestedBuild build) { untested = build; throw; }
        var installed = shelf.Find();
        if (installed == null)
        {
            if (Environment.TickCount64 >= importDeadline)
            {
                shelf.Import();
                importDeadline = Environment.TickCount64 + 60000;
            }
            import = (inn, character, importDeadline);
            status = "正在首次导入棚包，完成后会自动继续。";
            nextTick = 0;
            return;
        }
        Prepare(inn, character, installed.Value);
    }

    private void WaitForImport()
    {
        if (import is not { } request) return;
        if (Layout != request.Inn || client.TerritoryType != request.Inn || Character != request.Character
            || InDuty || !client.IsLoggedIn || client.IsGPosing || Environment.TickCount64 >= request.Deadline)
        {
            import = null;
            throw new InvalidOperationException("本次进棚等待已结束。回到原旅馆再点「进入摄影棚」即可复用已导入的棚包。");
        }
        var installed = shelf.Find();
        if (installed == null) return;
        import = null;
        Prepare(request.Inn, request.Character, installed.Value);
    }

    private void Prepare(uint inn, ulong character, (Guid, string, bool) installed)
    {
        var (collection, mod, supportsMidGray) = installed;
        shelf.CheckAvailable(collection, mod);
        config.Pending = new Capture { Collection = collection, Mod = mod, SupportsMidGray = supportsMidGray,
            Inn = inn, Character = character, ProcessStart = ProcessStart };
        verified = false;
        applyFirstColor = true;
        exportNotice = "";
        exportDirectory = null;
        ForgetSavedShot();
        setPitchOnEntry = true;
        if (config.UseSpawn) requestedPosition = entryPosition;
        journey = Journey.Ready;
        showColors = false;
        cameraNotice = "";
        try { Save(); } catch { config.Pending = null; throw; }
        try { shelf.Enable(collection, mod, neutralToplights, config.NeutralEnvironment); }
        catch
        {
            config.Pending.Closing = true;
            Save();
            throw;
        }
        verifyUntil = Environment.TickCount64 + 5000;
        status = "正在准备摄影棚…";
    }

    private void VerifyResources(Capture run)
    {
        try { shelf.Verify(run.Mod, run.SupportsMidGray); }
        catch (Exception) when (Environment.TickCount64 < verifyUntil) { return; }
        catch
        {
            run.Closing = true;
            Save();
            throw;
        }
        verified = true;
        if (Layout == run.Inn) EnterStudio(run);
    }

    private void EnterStudio(Capture run)
    {
        if (!ReferenceEquals(config.Pending, run) || !verified || run.Closing || journey == Journey.Entering) return;
        journey = Journey.EntryHelp;
        if (Layout != run.Inn || client.TerritoryType != run.Inn || Character != run.Character
            || !IsInn(run.Inn) || ChangingArea || InDuty || client.IsGPosing || objects.LocalPlayer is not { } actor)
            throw new InvalidOperationException("请等原旅馆的角色和场景载入，再点「继续进棚」。");
        Vector3? spawn = config.UseSpawn ? entryPosition : null;
        run.EntryRequestedAt = Environment.TickCount64;
        Save();
        AnnounceSceneChange();
        try { travel.Enter(run.Inn, actor.Position, spawn); }
        catch (HyperboreaStudio.EnableRequired)
        {
            run.EntryRequestedAt = 0;
            Save();
            journey = Journey.AwaitEnable;
            if (!travel.MaySwitch)
            {
                status = "请在 Hyperborea 面板里勾选 Enable Hyperborea，勾上后会自动进棚。退棚后要自己取消勾选。";
                return;
            }
            RequestSwitch(true);
            status = "正在启用 Hyperborea，随后自动进棚。";
            return;
        }
        catch (InvalidOperationException)
        {
            // A readiness check rejected the operation before the host loader ran.
            run.EntryRequestedAt = 0;
            Save();
            throw;
        }
        journey = Journey.Entering;
        if (LocalMapsEnabled || run.HyperOwner.HasValue)
        {
            run.HyperOrigin = travel.OriginIdentity;
            Save();
        }
        travelDeadline = Environment.TickCount64 + 30000;
        status = "正在进入摄影棚…";
    }

    private void ReturnToInn(Capture run)
    {
        if (!OwnsStudioLayout(run) || InDuty || client.IsGPosing || ChangingArea) return;
        journey = Journey.ReturnHelp;
        AnnounceSceneChange();
        travel.Return(run.Inn, LocalMapsEnabled ? run.HyperOrigin : null);
        journey = Journey.Returning;
        travelDeadline = Environment.TickCount64 + 30000;
        run.SeenStudio = true;
        run.EntryRequestedAt = 0;
        Save();
        status = "正在返回进棚前的旅馆…";
    }

    private void RetryEntry(Capture run)
    {
        RequireSceneAvailable();
        if (journey != Journey.EntryHelp || !ReferenceEquals(config.Pending, run) || run.SeenStudio || run.Closing
            || Layout != run.Inn || client.TerritoryType != run.Inn || Character != run.Character
            || ChangingArea || InDuty || client.IsGPosing) return;
        travel.Forget();
        EnterStudio(run);
    }

    private bool Release(Capture run)
    {
        // Each on its own: a failure leaves the session open, so that only the rest is retried.
        var settings = new RestoreSteps();
        if (localMap == null)
        {
            // The camera and the target belong to the scene that has been left: not worth holding the session.
            try { RestoreShot(); }
            catch (Exception e) { log.Warning(e, "Could not restore every camera setting"); }
        }
        settings.Try(() => RestoreLight(run));
        settings.Try(() => RestoreEnvironmentSound(run));
        if (!run.ShelfReleased) settings.Try(() =>
        {
            shelf.Release(run.Collection, run.Mod);
            run.ShelfReleased = true;
            run.Closing = true;
            Save();
        });
        settings.ThrowIfFailed();
        if (run.HyperOwner.HasValue && run.ProcessStart == ProcessStart && client.IsLoggedIn
            && (Character == run.Character || Character == 0))
        {
            if (disposed) return false;
            if (Layout != run.Inn || client.TerritoryType != run.Inn || Character == 0 || InDuty || ChangingArea || client.IsGPosing)
            {
                if (localMap == null) status = "棚包已还原。回到原旅馆的普通视角后会恢复 Hyperborea 开关。";
                return false;
            }
            if (journey == Journey.RestoreHelp)
            {
                // The user may have finished recovery from the original panel.
                try { if (travel.IsReady()) return false; }
                catch (InvalidOperationException) { return false; }
                run.HyperOwner = run.HyperOrigin = null;
            }
            else
            {
                if (switchRequested != false)
                {
                    RequestSwitch(false);
                    status = "正在还原进棚前的 Hyperborea 开关。";
                }
                return false;
            }
        }
        switchRequested = null;
        config.Pending = null;
        try { Save(); }
        catch { config.Pending = run; throw; }
        travel.Forget();
        Stage.ForgetLayoutLamps();   // that studio is gone; the next one starts with its own colors
        scenePatience.Forget();
        verified = false;
        showColors = false;
        journey = Journey.Ready;
        return true;
    }

    private void RequestSwitch(bool enabled)
    {
        switchRequested = enabled;
        switchFrame = -1;
        switchDeadline = Environment.TickCount64 + 8000;
    }

    private void SwitchFailed(bool enable, Exception error)
    {
        switchRequested = null;
        journey = enable ? Journey.EntryHelp : Journey.RestoreHelp;
        status = error.GetBaseException().Message + (enable ? " 可重试进棚或打开 Hyperborea。" : " 可点「重试还原」或在原面板关闭。");
        log.Warning(error, "Hyperborea switch failed");
    }

    private void DrawSwitch()
    {
        if (switchRequested is not bool enable || config.Pending is not { } run || disposed) return;
        if (run.Closing == enable) { switchRequested = null; return; }
        try
        {
            if (!travel.DrawSwitch(run, enable, ref switchFrame, Save)) return;
            switchRequested = null;
            if (!enable)
            {
                run.HyperOwner = run.HyperOrigin = null;
                Save();
            }
            journey = Journey.Ready;
            nextTick = 0;
        }
        catch (Exception e) { SwitchFailed(enable, e); }
    }

    private void RestoreInStudio(Capture run)
    {
        if (InDuty || !OwnsStudioLayout(run)) return;
        if (LocalMapsEnabled && !CanRestoreStudioScene(run)) return;
        var scene = new RestoreSteps();
        if (run.OriginalLamps.Count > 0) scene.Try(() =>
            run.RestoreLegacyLamps(Stage.LegacyLamps, Stage.ReadLegacyLamp, Stage.RestoreLegacyLamp, Save));
        scene.Try(Stage.RestoreLayoutLamps);
        if (run.MutedAmbient) scene.Try(() =>
        {
            Stage.ToggleAmbient(true);
            run.MutedAmbient = false;
            Save();
        });
        if (run.Last.HasValue) scene.Try(() =>
        {
            if (client.IsGPosing) throw new InvalidOperationException("请退出合影模式，恢复普通视角的天气。");
            var current = Stage.Target() ?? throw new InvalidOperationException("天气尚未就绪，稍后重试。");
            if (current == run.Last) Stage.RestoreFade(run.PriorFade);
            run.Restore(current, Stage.TryReplace);
            run.PriorFade = null;
            Save();
        });
        scene.ThrowIfFailed();
    }

    private bool OwnsStudioLayout(Capture run)
    {
        if (!client.IsLoggedIn || Character != run.Character || Layout != Stage.Territory) return false;
        return !LocalMapsEnabled || !run.ShelfReleased && run.ProcessStart == ProcessStart &&
            (run.StudioLayout == 0 || run.StudioLayout == (long)Stage.LoadedLayout().Address);
    }

    private bool LostStudioLayout(Capture run, uint layout) => LocalMapsEnabled && !ChangingArea && Character != 0 && layout == Stage.Territory &&
        (!OwnsStudioLayout(run) || !travel.MatchesStudio(run.Inn, run.HyperOrigin));

    private void End(Capture run)
    {
        if (!ReferenceEquals(run, config.Pending) || localMap != null) return;
        if (journey == Journey.Returning || journey == Journey.Entering) return;
        if (RecorderBlocksLeaving) RequireSceneAvailable();
        StopExport("已结束本次透明导出。");
        if (targetModel.IsActive || targetModel.IsRedrawing)
        {
            // Without Penumbra the model cannot be redrawn; it disappears with the scene anyway.
            try { targetModel.Restore(); }
            catch (Exception e) { log.Warning(e, "Could not restore the target model"); }
            if (targetModel.IsRedrawing)
            {
                returnAfterModelRestore = run;
                status = "正在还原目标模型，完成后自动退棚。";
                return;
            }
        }
        returnAfterModelRestore = null;
        if (switchRequested == true) switchRequested = null;
        if (journey == Journey.RestoreHelp) journey = Journey.Ready;
        run.Closing = true;
        var steps = new RestoreSteps();
        bool settled = RestoreEverything(run, steps);
        if (run.ShouldRelease(Layout, Character) || LostStudioLayout(run, Layout))
            steps.Try(() => { if (Release(run)) status = "录制已结束，棚包已恢复到进棚前的设置。"; });
        else if (Layout == Stage.Territory && scenePatience.MayLeave(settled, Environment.TickCount64))
            steps.Try(() => ReturnToInn(run));
        steps.ThrowIfFailed();
    }

    // The player's own settings come first. Returns whether the scene is back as it was.
    private bool RestoreEverything(Capture run, RestoreSteps steps)
    {
        steps.Try(() => RestoreEnvironmentSound(run));
        steps.Try(() => RestoreLight(run));
        steps.Try(RestoreShot);
        steps.Try(Save);
        return steps.Try(() => RestoreInStudio(run));
    }

    private void Tick(IFramework _)
    {
        if (disposed || framework.IsFrameworkUnloading) return;
        if (condition[ConditionFlag.Unconscious]) freecam.Own.Close();
        if (freecam.Own.Active) Act(() => freecam.Fly(() => RecorderUsingScene, (float)framework.UpdateDelta.TotalSeconds));
        if (LocalMapsEnabled)
        {
            Act(ObserveLocalMap);
            PollLocalMapFrame();
        }
        if (!targetModel.HasReleasedPlayerModel && (targetModel.IsActive || targetModel.IsRedrawing)) Act(() =>
        {
            var notice = targetModel.Tick();
            if (notice != null) status = notice;
        });
        if (returnAfterModelRestore is { } exiting && !targetModel.IsRedrawing)
        {
            returnAfterModelRestore = null;
            if (ReferenceEquals(exiting, config.Pending)) Act(() => End(exiting));
        }
        TickExport();
        if (export?.SceneReleased != false && exportOpacity.Active) exportOpacity.Observe(Character);
        // The switch is an ImGui control: while the game's interface is hidden it waits for it to come back.
        if (switchRequested.HasValue && Environment.TickCount64 - drawnAt > 500) switchDeadline = Environment.TickCount64 + 8000;
        if (switchRequested is bool switching && Environment.TickCount64 >= switchDeadline)
            SwitchFailed(switching, new InvalidOperationException("Hyperborea 开关操作超时。"));
        if (Environment.TickCount64 >= observeAt &&
            (opacity.Active || camera.HasChanges || focus.HasChanges || nameplate.Hidden || freecam.Owned || targetModel.IsActive))
        {
            // Its own pause after a failure: it must not put off leaving the studio below.
            var due = nextTick;
            nextTick = 0;
            Act(ObserveShot);
            (observeAt, nextTick) = (nextTick, due);
        }
        if ((config.Pending == null && import == null && localMap == null) || Environment.TickCount64 < nextTick) return;
        nextTick = Environment.TickCount64 + (showShooting && open ? 80 : 350);
        if (import.HasValue) { Act(WaitForImport); return; }
        Act(() =>
        {
            var layout = Layout;
            var character = Character;
            var run = config.Pending;
            showColors = run != null && CanShootInStudio(run);
            showShooting = showColors || localMap != null && !LocalMapReturning && !client.IsGPosing;
            selectedColor = showColors ? Stage.Target() : null;
            shownLight = showShooting && gameConfig.TryGet(SystemConfigOption.CharaLight, out uint value) ? value : null;
            shownFreecam = showShooting ? freecam.Read() : null;
            shownCamera = showShooting && shownFreecam != true ? CameraDistance.Read() : null;
            shownFoV = showShooting ? CameraFocus.Read() : null;
            if (shownFreecam == true) freecamSeen = Environment.TickCount64;
            shownOpacity = showShooting ? opacity.Read(character) : null;
            shownPosition = showShooting ? objects.LocalPlayer?.Position : null;
            shownTarget = showShooting ? targetModel.CurrentTargetName : null;
            if (showShooting && localMap != null) ApplyCameraSettings();
            if (run == null) return;
            if (journey == Journey.Entering && layout == Stage.Territory) journey = Journey.Ready;
            if (journey is Journey.Entering or Journey.Returning && Environment.TickCount64 >= travelDeadline)
            {
                journey = journey == Journey.Entering ? Journey.EntryHelp : Journey.ReturnHelp;
                status = "暂未读到目标场景。载入完成后可重试，或打开 Hyperborea。";
            }
            if (!client.IsLoggedIn || InDuty || run.ShouldRelease(layout, character) || LostStudioLayout(run, layout))
            {
                if (client.IsLoggedIn && !InDuty && run.Closing && character == run.Character
                    && run.AwaitingArrival(layout, Environment.TickCount64)) return;
                bool returned = run.SeenStudio && layout == run.Inn && character == run.Character && !InDuty;
                if (!Release(run)) return;
                if (localMap != null) return;
                if (returned) status = "已回到原旅馆，本次拍摄设置已还原。";
                else if (!status.Contains("失败") && !status.Contains("未指向"))
                    status = "本次进棚已结束，已撤销录制棚的临时设置。";
                return;
            }
            if (run.Closing)
            {
                // Also what End could not finish: every part is tried again on its own.
                var steps = new RestoreSteps();
                steps.Try(() => RestoreEnvironmentSound(run));
                steps.Try(() => RestoreLight(run));
                bool settled = steps.Try(() => RestoreInStudio(run));
                if (journey == Journey.Ready && scenePatience.MayLeave(settled, Environment.TickCount64))
                    steps.Try(() => ReturnToInn(run));
                steps.ThrowIfFailed();
                return;
            }
            if (!verified) { VerifyResources(run); return; }
            if (!run.SeenStudio && layout == run.Inn && !ChangingArea && !client.IsGPosing)
            {
                if (journey == Journey.AwaitEnable)
                {
                    try { if (!travel.IsReady()) return; }
                    catch { switchRequested = null; journey = Journey.EntryHelp; throw; }
                    switchRequested = null;
                    EnterStudio(run);
                    return;
                }
                if (journey == Journey.Ready) { EnterStudio(run); return; }
            }
            if (!run.SeenStudio && layout == Stage.Territory && character == run.Character &&
                (!LocalMapsEnabled || !ChangingArea && !client.IsGPosing && travel.MatchesStudio(run.Inn, run.HyperOrigin)))
            {
                shelf.Verify(run.Mod, run.SupportsMidGray);
                log.Information("[中性白光] 棚内环境文件：{File}", shelf.ResolvedEnvironment());
                run.SeenStudio = true;
                if (LocalMapsEnabled) run.StudioLayout = (long)Stage.LoadedLayout().Address;
                journey = Journey.Ready;
                positionOnEntry = config.UseSpawn;
                positionDeadline = Environment.TickCount64 + 15000;
                if (!config.UseSpawn && objects.LocalPlayer is { } actor) requestedPosition = actor.Position;
                Save();
                status = "";
            }
            if (showColors) ApplyEntrySettings(run, character);
            if (showColors && Stage.AmbientActive() == true)
            {
                if (!run.MutedAmbient)
                {
                    run.MutedAmbient = true;
                    Save();
                }
                Stage.ToggleAmbient(false);
            }
            if (showColors && config.NeutralLamps) NeutralizeLamps(run);
            if (lampReportAt != 0 && Environment.TickCount64 >= lampReportAt)
            {
                lampReportAt = 0;
                ReportLamps("开关 3 秒后");
            }
            if (showColors && config.MuteEnvironmentSound && !run.EnvironmentSoundChecked
                && gameConfig.TryGet(SystemConfigOption.IsSndEnv, out uint environment))
                run.MuteEnvironmentSound(environment, Save, value => gameConfig.Set(SystemConfigOption.IsSndEnv, value));
        });
    }

    private void ApplyEntrySettings(Capture run, ulong character)
    {
        RestoreExportColor(run);
        if (applyFirstColor && Stage.Target().HasValue && Stage.Fade().HasValue)
        {
            applyFirstColor = false;
            var color = run.SupportsColor(config.LastColor) ? config.LastColor : (byte)47;
            Act(() => Color(run, color, temporary: config.LastColor == 44 && !run.SupportsMidGray));
        }
        ApplyCameraSettings();
        if (positionOnEntry && (shownPosition.HasValue || Environment.TickCount64 >= positionDeadline))
        {
            // The place may not be ready yet: tried again until the deadline, and said only then.
            try
            {
                travel.CompleteArrival(run.Inn, character);
                positionOnEntry = false;
            }
            catch (Exception) when (Environment.TickCount64 < positionDeadline) { }
            catch (Exception e)
            {
                positionOnEntry = false;
                status = "没有站到指定的进棚坐标，请用「调整站位」。" + e.GetBaseException().Message;
                log.Warning(e, "Could not take the place chosen for entering");
            }
        }
    }

    private void ApplyCameraSettings()
    {
        // Cammy applies its own preset on the update after its free camera closes.
        if (Environment.TickCount64 - freecamSeen < 500) return;
        // Never move the camera during a capture; whatever is waiting is applied after it (step 9).
        if ((ShotWaiting || setPitchOnEntry) && RecorderUsingScene) return;
        if (shownCamera.HasValue && shownFreecam != true
            && ShotWaiting)
        {
            var (extended, distance, fov) = (resumeExtendedRange, resumeDistance, resumeFoV);
            ForgetSavedShot();
            Act(() =>
            {
                if (extended || distance > CameraDistance.Read()?.Maximum) camera.Enable();
                if (distance is { } previous) camera.SetDistance(previous);
                if (fov is { } angle) focus.Set(angle);
            });
        }
        if (setPitchOnEntry && shownCamera.HasValue && shownFreecam != true)
        {
            setPitchOnEntry = false;
            Act(camera.EnablePitch);
        }
    }

    // Camera values kept while the free camera is open, to be applied after it closes.
    private bool ShotWaiting => resumeExtendedRange || resumeDistance.HasValue || resumeFoV.HasValue;

    // The free camera has just closed and the normal one is about to move. Limited in time: in a
    // view that cannot take the values (first person), they wait without blocking a capture.
    private bool ShotReturning => ShotWaiting && freecam.Read() != true && Environment.TickCount64 - freecamSeen < 3000;

    private void ForgetSavedShot()
    {
        resumeExtendedRange = false;
        resumeDistance = resumeFoV = null;
    }

    private void Magnify(float magnification)
    {
        var next = focus.FoVFor(magnification);
        if (keepFraming && freecam.Read() != true && CameraFocus.Read() is { } live && CameraDistance.Read() is { } range)
        {
            var (distance, limited) = framing.DistanceFor(range.Current, live.Current, next,
                range.Minimum, Math.Max(CameraDistance.ExtendedMaximum, range.Maximum));
            if (distance > range.Maximum) camera.Enable();
            camera.SetDistance(distance);
            if (limited) cameraNotice = $"镜头已到可用的视距 {distance:0.#}，特效大小会有变化。";
        }
        if (magnification == 1) focus.Restore();
        else focus.Set(next);
    }

    private bool CanShootInStudio(Capture run) => !InDuty && !client.IsGPosing && !ChangingArea && verified
        && run.CanShoot(Layout, Character) && (!LocalMapsEnabled ||
            OwnsStudioLayout(run) && travel.MatchesStudio(run.Inn, run.HyperOrigin));

    private void RequireStudio(Capture run)
    {
        RequireSceneAvailable();
        if (!ReferenceEquals(run, config.Pending) || !CanShootInStudio(run))
            throw new InvalidOperationException(localMap != null ? LocalMapColorsUnavailable : "请在摄影棚的普通视角下操作。");
    }

    private bool CanShootInLocalMap(Capture run) => !client.IsGPosing && !LocalMapReturning && localMap is { } capture
        && ReferenceEquals(capture.Run, run) && SameLocalMap(capture);

    private void RequireShooting(Capture run)
    {
        if (ReferenceEquals(run, config.Pending)) RequireStudio(run);
        else
        {
            RequireSceneAvailable();
            if (!CanShootInLocalMap(run))
                throw new InvalidOperationException("请等 Hyperborea 的本地地图和角色加载完成。");
        }
    }

    private bool ChangingArea => condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51];

    private bool CanControlCamera() => localMap is { } capture ? CanShootInLocalMap(capture.Run)
        : config.Pending is { SeenStudio: true } run && client.IsLoggedIn
            && !InDuty && !ChangingArea && !client.IsGPosing && Character == run.Character
            && (OwnsStudioLayout(run) && (!LocalMapsEnabled || travel.MatchesStudio(run.Inn, run.HyperOrigin))
                || freecam.Owned && Layout == run.Inn && client.TerritoryType == run.Inn);

    private void ObserveShot()
    {
        var character = Character;
        if (client.IsGPosing && config.Pending is { Closing: false, SeenStudio: true } session
            && character == session.Character && Layout == Stage.Territory)
            setPitchOnEntry = true;
        if (localMap is { } capture ? !CanShootInLocalMap(capture.Run)
            : config.Pending is not { } run || !CanShootInStudio(run))
        {
            RestoreShot();
            return;
        }
        if (export?.SceneReleased != false && !exportOpacity.Active) opacity.Observe(character);
        camera.Observe();
        focus.Observe();
        freecam.Observe();
    }

    private void RestoreShot()
    {
        if (LocalMapsEnabled)
        {
            var owner = localMap is { } capture && !SameLocalMap(capture) ? capture.Run
                : localMap == null && config.Pending is { SeenStudio: true } studio && !CanRestoreStudioScene(studio) ? studio : null;
            if (owner != null)
            {
                ReleaseShotOwnership(owner.Character);
                return;
            }
            if (releasedShotOwner != 0)
            {
                RestoreReleasedShot();
                return;
            }
        }
        var steps = new RestoreSteps();
        if (targetModel.IsActive) steps.Try(targetModel.Restore);
        steps.Try(() => nameplate.Restore());
        // Cammy may still hold the world camera while the player is loading or in GPose.
        // Wait for the same character's normal view before releasing an owned camera.
        if (!freecam.Owned || (localMap?.Run ?? config.Pending) is not { } run || !client.IsLoggedIn || InDuty
            || Character != 0 && Character != run.Character
            || !client.IsGPosing && !ChangingArea && Layout != 0 && Character != 0)
            steps.Try(() => freecam.Restore());
        steps.Try(() => opacity.Restore(Character));
        steps.Try(camera.Restore);
        steps.Try(focus.Restore);
        steps.Try(focus.RestoreView);
        framing.Forget();
        steps.ThrowIfFailed();
    }

    private bool CanRestoreStudioScene(Capture run) => !ChangingArea && !InDuty
        && OwnsStudioLayout(run) && travel.MatchesStudio(run.Inn, run.HyperOrigin);

    private void Color(Capture run, byte color, bool temporary = false)
    {
        RequireStudio(run);
        if (!run.SupportsColor(color))
            throw new InvalidOperationException("当前棚包不支持该颜色。中灰棚需要 v0.18 或更新的六色棚包。");
        if (!temporary && export is { SceneReleased: false })
            throw new InvalidOperationException("透明导出正在换棚，请先取消拍摄。");
        applyFirstColor = false;
        var target = Stage.Target() ?? throw new InvalidOperationException("布景正在载入，请稍后再选颜色。");
        var refresh = Stage.Displayed() != color;
        if (target == color && !refresh)
        {
            if (!temporary && config.LastColor != color) { config.LastColor = color; Save(); }
            status = "";
            return;
        }
        var fade = Stage.Fade() ?? throw new InvalidOperationException("场景环境仍在加载。");
        var previous = run.PriorFade;
        if (fade != Stage.QuickFade || previous == null) run.PriorFade = fade;
        try { run.SetColor(target, color, Save, Stage.TryQuickReplace, refresh); }
        catch { run.PriorFade = previous; Save(); throw; }
        Stage.SwitchBackdrops(color);
        if (!temporary) { config.LastColor = color; Save(); }
        nextTick = 0;
        status = "";
    }

    private void SetLight(Capture run, uint? desired)
    {
        RequireShooting(run);
        if (desired.HasValue)
        {
            if (!gameConfig.TryGet(SystemConfigOption.CharaLight, out uint current))
                throw new InvalidOperationException("当前客户端无法读取角色照明。");
            run.SetLight(current, desired.Value, ReferenceEquals(run, config.Pending) ? Save : () => { }, ApplyLight);
        }
        else RestoreLight(run);
        nextTick = 0;
    }

    private void ApplyLight(uint level) => gameConfig.Set(SystemConfigOption.CharaLight, level);

    private void RestoreLight(Capture run)
    {
        if (!run.AppliedLight.HasValue) return;
        if (!gameConfig.TryGet(SystemConfigOption.CharaLight, out uint current))
            throw new InvalidOperationException("正在等待恢复角色照明。");
        run.RestoreLight(current, ApplyLight);
        if (ReferenceEquals(run, config.Pending)) Save();
    }

    private void NeutralizeLamps(Capture run)
    {
        run.NeutralizeLamps(Stage.NeutralLamps, Stage.ReadLegacyLamp, Stage.RestoreLegacyLamp, Save);
        foreach (var id in Stage.NeutralLamps) Stage.NeutralizeLayoutLamp(id);
    }

    // Diagnostic lines for the game test of the neutral light.
    private void ReportLamps(string moment)
    {
        var position = objects.LocalPlayer?.Position.ToString() ?? "未知";
        log.Information("[中性白光] {Moment}，角色位置 {Position}", moment, position);
        foreach (var id in Stage.NeutralLamps) log.Information("[中性白光]   {Lamp}", Stage.DescribeLamp(id));
    }

    private void RestoreEnvironmentSound(Capture run)
    {
        if (!run.PriorEnvironmentSound.HasValue) return;
        if (!gameConfig.TryGet(SystemConfigOption.IsSndEnv, out uint current))
            throw new InvalidOperationException("正在等待恢复游戏环境音。");
        run.RestoreEnvironmentSound(current, value => gameConfig.Set(SystemConfigOption.IsSndEnv, value));
        if (ReferenceEquals(run, config.Pending)) Save();
    }

    private void Act(Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            status = e is InvalidOperationException ? e.Message : $"操作未完成：{e.Message}";
            log.Warning(e, "Studio action: {Status}", status);
            nextTick = Environment.TickCount64 + 3000;
        }
    }

    private void FromPanel(Action action)
    {
        if (framework.IsInFrameworkUpdateThread) Act(action);
        else _ = framework.RunOnFrameworkThread(() => { if (!disposed) Act(action); });
    }

    private void FromCameraPanel(Capture run, Action change)
    {
        FromPanel(() =>
        {
            RequireShooting(run);
            cameraNotice = "";
            if (freecam.Read() == true || !CameraDistance.Read().HasValue) return;
            try { change(); }
            catch (InvalidOperationException e) { cameraNotice = e.Message; }
            nextTick = 0;
        });
    }

    private void Hyper()
    {
        if (!commands.ProcessCommand("/hyper"))
            status = "未找到 /hyper，请在卫月启用 Hyperborea。";
    }

    private void DrawEntrySettings()
    {
        if (!ImGui.TreeNode("进棚设置")) return;
        bool spawn = config.UseSpawn;
        if (ImGui.Checkbox("指定进棚坐标", ref spawn)) { config.UseSpawn = spawn; Save(); }
        if (spawn)
        {
            ImGui.InputFloat3("出生点 X / Y / Z", ref entryPosition);
            if (ImGui.IsItemDeactivatedAfterEdit()) FromPanel(SavePosition);
        }
        var mute = config.MuteEnvironmentSound;
        if (ImGui.Checkbox("棚内静音游戏环境音", ref mute)) { config.MuteEnvironmentSound = mute; Save(); }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("进棚时勾上游戏声音设置里的“环境音”静音，退棚恢复原设置。特效音效不受影响。\n进棚前已经静音的，退棚后保持静音。");
        var environment = config.NeutralEnvironment;
        if (ImGui.Checkbox("中性环境光与反射", ref environment)) { config.NeutralEnvironment = environment; Save(); }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("把原副本烘焙的环境光和反射（偏绿）换成同样亮度的灰色，去掉人物下方和反光里的绿色。\n需要 v0.22 或更新的棚包，进棚时生效。\n会影响受环境光照亮的特效颜色，同一批素材请保持同一设置。");
        ImGui.Checkbox(Shelf.NeutralToplights, ref neutralToplights);
        var singlePassSky = shelf.UseSinglePassSky;
        if (ImGui.Checkbox("试用天幕渐变修正", ref singlePassSky)) FromPanel(() =>
        {
            if (config.Pending != null || import.HasValue) return;
            var inn = Layout;
            if (Character == 0 || ChangingArea || InDuty || client.IsGPosing || client.TerritoryType != inn || !IsInn(inn))
                throw new InvalidOperationException("请回到旅馆后再切换布景选项。");
            shelf.UseSinglePassSky = singlePassSky;
            importDeadline = 0;
        });
        ImGui.TreePop();
    }

    private void SavePosition()
    {
        if (!float.IsFinite(entryPosition.X) || !float.IsFinite(entryPosition.Y) || !float.IsFinite(entryPosition.Z))
            throw new InvalidOperationException("请输入有效的 X、Y、Z 坐标。");
        (config.SpawnX, config.SpawnY, config.SpawnZ) = (entryPosition.X, entryPosition.Y, entryPosition.Z);
        Save();
    }

    private void Draw()
    {
        if (LocalMapsEnabled) localMapViewport = ImGui.GetMainViewport().ID;
        drawnAt = Environment.TickCount64;
        DrawSwitch();
        if (!open) return;
        PanelLook.Push();
        try { DrawWindow(); }
        finally { PanelLook.Pop(); }
    }

    private void DrawWindow()
    {
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(475, 0), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Green Screen / 绿幕###RoundTableStudio", ref open, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.PushTextWrapPos(450);
            if (recorderFault is { } fault) ImGui.TextWrapped(fault);
            if (status.Length != 0)
            {
                ImGui.TextWrapped(status);
                ImGui.Separator();
            }
            if (localMap is { } capture)
            {
                DrawLocalMap(capture);
            }
            else if (config.Pending is not { } run)
            {
                if (import.HasValue)
                {
                    if (ImGui.Button("取消进棚")) FromPanel(() => { import = null; status = "已取消本次进棚。"; });
                }
                else
                {
                    ImGui.BeginDisabled(RecorderUsingScene);
                    if (PanelLook.Primary("进入摄影棚", new Vector2(150, 34))) FromPanel(Begin);
                    if (untested is { } build)
                    {
                        ImGui.SameLine();
                        if (ImGui.Button("确认用这个版本进棚", new Vector2(0, 34))) FromPanel(() =>
                        {
                            config.AcceptedHyperborea = build.Module;
                            Save();
                            Begin();
                        });
                    }
                    ImGui.EndDisabled();
                    DrawEntrySettings();
                }
            }
            else
            {
                var ready = showColors && !run.Closing && run.SeenStudio && returnAfterModelRestore == null;
                var recorderUsingScene = RecorderUsingScene;
                ImGui.BeginDisabled(!ready || recorderUsingScene || export is { SceneReleased: false });
                DrawColors(run);
                ImGui.EndDisabled();
                if (ready)
                {
                    if (shelf.EnvironmentNotice is { } environmentNotice) ImGui.TextWrapped(environmentNotice);
                    if (config.ShowLegacyCapture || export != null)
                    {
                        // A running export keeps its cancel button.
                        ImGui.BeginDisabled(recorderUsingScene && export == null);
                        DrawExport(run);
                        ImGui.EndDisabled();
                    }
                    ImGui.BeginDisabled(recorderUsingScene || export is { SceneReleased: false });
                    DrawShot(run);
                    ImGui.EndDisabled();
                }
                if (journey is Journey.EntryHelp or Journey.ReturnHelp or Journey.RestoreHelp || journey == Journey.AwaitEnable && switchRequested == null)
                {
                    if (journey == Journey.EntryHelp && !run.Closing)
                    {
                        ImGui.BeginDisabled(recorderUsingScene);
                        if (PanelLook.Primary("继续进棚")) FromPanel(() => RetryEntry(run));
                        ImGui.EndDisabled();
                        ImGui.SameLine();
                    }
                    if (ImGui.Button("打开 Hyperborea")) FromPanel(Hyper);
                    ImGui.SameLine();
                }
                ImGui.BeginDisabled(RecorderBlocksLeaving || journey is Journey.Entering or Journey.Returning || switchRequested == false);
                if (ImGui.Button(journey == Journey.RestoreHelp ? "重试还原" : run.Closing ? "重试退棚" : run.SeenStudio ? "退棚" : "取消进棚")) FromPanel(() => End(run));
                ImGui.EndDisabled();
                if (RecorderLoaded) ImGui.SameLine();
            }
            DrawRecorderShortcut();
            ImGui.PopTextWrapPos();
        }
        ImGui.End();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        // Each on its own: whatever fails here, the settings and the hooks below still have to go.
        var detach = new RestoreSteps();
        if (localMapFrame is { } pendingFrame) detach.Try(() => CancelLocalMapFrame(pendingFrame));
        detach.Try(studioTransition.UnregisterFunc);
        detach.Try(freeCameraPlace.UnregisterFunc);
        detach.Try(moveFreeCamera.UnregisterFunc);
        detach.Try(moveCharacterHeight.UnregisterFunc);
        detach.Try(moveCharacter.UnregisterFunc);
        detach.Try(() => framework.Update -= Tick);
        detach.Try(() => pi.UiBuilder.Draw -= Draw);
        detach.Try(() => pi.UiBuilder.OpenMainUi -= Show);
        detach.Try(() => commands.RemoveHandler("/rtstudio"));
        try { detach.ThrowIfFailed(); }
        catch (InvalidOperationException e) { log.Warning(e, "Could not unregister everything"); }
        if (config.Pending is { } closing)
        {
            closing.Closing = true;
            try { Save(); }
            catch (Exception e) { log.Warning(e, "Could not save the closing studio session"); }
        }
        if (framework.IsFrameworkUnloading)
        {
            if (export is { } stopping)
            {
                stopping.Stop.Cancel();
                FinishExport(stopping);
            }
            nameplate.Restore(false);
            targetModel.Detach();
            freecam.Forget();
            freecam.Dispose();
            return;
        }
        try
        {
            if (framework.IsInFrameworkUpdateThread) CleanupOnUnload();
            else framework.RunOnFrameworkThread(CleanupOnUnload).GetAwaiter().GetResult();
        }
        catch (Exception e) { log.Warning(e, "Studio cleanup pending on next load"); }
        finally
        {
            var last = new RestoreSteps();
            last.Try(() => nameplate.Restore(false));
            last.Try(targetModel.Detach);
            last.Try(freecam.Dispose);
            try { last.ThrowIfFailed(); }
            catch (InvalidOperationException e) { log.Warning(e, "Could not take everything down"); }
        }
    }

    private void CleanupOnUnload()
    {
        if (framework.IsFrameworkUnloading || !framework.IsInFrameworkUpdateThread) return;
        var steps = new RestoreSteps();
        steps.Try(() => StopExport("已结束本次透明导出。"));
        if (localMap is { } capture) steps.Try(() => CloseLocalMap(capture, SameLocalMap(capture)));
        steps.Try(targetModel.Dispose);
        steps.Try(RestoreShot);
        if (config.Pending is { } run)
        {
            steps.Try(() => RestoreEnvironmentSound(run));
            steps.Try(() => RestoreLight(run));
            steps.Try(() => LeaveOnUnload(run, steps));
        }
        steps.ThrowIfFailed();
    }

    private void LeaveOnUnload(Capture run, RestoreSteps steps)
    {
        try
        {
            if (run.AwaitingArrival(Layout, Environment.TickCount64) || journey == Journey.Returning && Layout == 0)
            {
                shelf.Release(run.Collection, run.Mod);
                return;
            }
            steps.Try(() => RestoreInStudio(run));
            if (OwnsStudioLayout(run) && !InDuty)
            {
                if (client.IsGPosing || ChangingArea)
                    throw new InvalidOperationException("等待返回原旅馆。");
                if (journey != Journey.Returning && (!LocalMapsEnabled || travel.MatchesStudio(run.Inn, run.HyperOrigin)))
                    {
                        AnnounceSceneChange();
                        travel.Return(run.Inn, LocalMapsEnabled ? run.HyperOrigin : null);
                    }
                // There will be no further framework ticks after unload. The saved
                // journal lets the next load verify the actual return destination.
                shelf.Release(run.Collection, run.Mod);
                return;
            }
        }
        catch
        {
            shelf.Release(run.Collection, run.Mod);
            throw;
        }
        Release(run);
    }
}
