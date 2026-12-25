using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using StudioActor = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RoundTableStudio;

// Public managed members used by the 1.0.1.2 / 1.0.1.3 Load Zone and Revert
// controls. 1.0.1.3 only changed UI.SavedPos from Vector3? to
// PositionAndRotation? (Revert now also restores the facing); LoadZone,
// CanUse, IsInInnInternal and CanEnablePlugin are unchanged.
// Resolve the loaded plugin per operation so a reload cannot leave
// us holding a delegate, configuration, or instance from its old context.
internal sealed class HyperboreaStudio(IDalamudPluginInterface pi, IObjectTable objects,
    IPlayerState player, IClientState client, ICondition condition, Func<Guid?> accepted)
{
    // Exact builds whose members were checked: 1.0.1.2 and 1.0.1.3.
    private static readonly Guid[] SupportedModules =
    [
        new("224fefb0-3833-4c36-a9a8-82c3a374062b"),
        new("9142a09c-13ff-4b7b-a40d-db0d35c79e77"),
    ];
    private const string Incompatible = "当前 Hyperborea 版本未适配，请使用它的 Load Zone 或 Revert。";

    private (uint Inn, ulong Character)? entered;
    private WeakReference<Assembly>? hostAssembly;
    private WeakReference<object>? originRecord;
    private Vector3? arrivalPosition;

    internal sealed class EnableRequired() : InvalidOperationException("请在旅馆勾选 Enable Hyperborea，录制棚会继续进棚。") { }

    // A build that has everything the studio uses, but was never tested. The user decides, once per build.
    internal sealed class UntestedBuild(Guid module, Version? version) : InvalidOperationException(
        $"Hyperborea {version} 是新版本，还没有实测过。需要的功能都在，但不能保证行为没有变。确认使用后，要由你在它的面板里勾选和取消 Enable Hyperborea。")
    {
        internal Guid Module { get; } = module;
    }

    // Its own switch is only operated in a build that was tested.
    public bool MaySwitch => hostAssembly != null && hostAssembly.TryGetTarget(out var known) && IsTested(known);

    private static bool IsTested(Assembly assembly) => SupportedModules.Contains(assembly.ManifestModule.ModuleVersionId);

    public bool IsReady()
    {
        try { Resolve(); return true; }
        catch (EnableRequired) { return false; }
    }

    // Whether this build can take the player there and back, before anything is changed for it.
    public void RequireCompatible()
    {
        var host = FindHost();
        _ = Method(host.Utils, "LoadZone", typeof(uint), typeof(bool), typeof(bool),
            typeof(int), typeof(int), typeof(int), typeof(int), typeof(int));
        foreach (var name in new[] { "Revert", "CanUse", "IsInInnInternal" }) _ = Method(host.Utils, name);
        _ = Method(host.Utils, "CanEnablePlugin", typeof(List<string>).MakeByRefType());
        if (MaySwitch) _ = Method(host.Ui, "DrawNeo");
        _ = (Field(host.Ui, "SavedPos"), host.SavedZone);
    }

    // ImGui queues a named widget for the following frame. Only draw the host's
    // control if the same session still needs the change when that frame arrives.
    public bool DrawSwitch(Capture run, bool enable, ref int queuedFrame, Action save)
    {
        RequireOrdinaryView();
        if (player.ContentId != run.Character || client.TerritoryType != run.Inn || Stage.LoadedTerritory() != run.Inn)
            throw new InvalidOperationException("正在等待本角色回到原旅馆。");
        var host = FindHost();
        if (!MaySwitch) throw new InvalidOperationException("这个版本的 Hyperborea 没有实测过，请在它的面板里自己切换。");
        bool before = host.Enabled;
        if (before == enable || !enable && (run.HyperOwner != host.Identity
            || run.HyperOrigin.HasValue && run.HyperOrigin != host.OriginIdentity))
            return true;
        if (!host.Call<bool>("IsInInnInternal"))
            throw new InvalidOperationException("Hyperborea 未确认已在实际旅馆。");
        object?[] args = [null];
        var allowed = (bool)Method(host.Utils, "CanEnablePlugin", typeof(List<string>).MakeByRefType()).Invoke(null, args)!;
        if (!allowed || condition[ConditionFlag.Mounted])
            throw new InvalidOperationException("Hyperborea 暂不允许切换，请下坐骑并等旅馆恢复普通状态。");

        var flags = ImGuiWindowFlags.NoMouseInputs | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoDocking;
        ImGui.SetNextWindowSize(new Vector2(310, 84));
        var visible = ImGui.Begin(enable ? "正在启用 Hyperborea###RoundTableHyperOn" : "正在还原 Hyperborea###RoundTableHyperOff", flags);
        try
        {
            if (!visible) return false;
            var frame = ImGui.GetFrameCount();
            if (queuedFrame != frame)
            {
                ImGui.TextUnformatted(enable ? "正在准备摄影棚…" : "正在还原旅馆设置…");
                ImGuiP.ActivateItem(ImGui.GetID("Enable Hyperborea"));
                queuedFrame = frame + 1;
                return false;
            }
            if (enable)
            {
                run.HyperOwner = host.Identity;
                try { save(); } catch { run.HyperOwner = null; throw; }
            }
            try
            {
                Method(host.Ui, "DrawNeo").Invoke(null, null);
                if (host.Enabled != enable)
                    throw new InvalidOperationException("Hyperborea 开关未生效，请检查其原面板状态。");
            }
            catch
            {
                if (enable && !host.Enabled) { run.HyperOwner = null; save(); }
                throw;
            }
            return true;
        }
        finally { ImGui.End(); }
    }

    public void Enter(uint inn, Vector3 currentPosition, Vector3? spawn = null)
    {
        if (entered.HasValue) throw new InvalidOperationException("本次进棚已经提交。");
        RequireOrdinaryView();
        if (inn == 0 || client.TerritoryType != inn || Stage.LoadedTerritory() != inn || !Finite(currentPosition))
            throw new InvalidOperationException("请在原旅馆内站稳后再进棚。");
        if (spawn.HasValue && !Finite(spawn.Value)) throw InvalidPosition();
        var host = Resolve();
        if (!host.Call<bool>("IsInInnInternal"))
            throw new InvalidOperationException("Hyperborea 未确认当前位于实际旅馆。");
        var origin = host.SavedZone.GetValue(null);
        if (origin != null && (uint)Field(origin.GetType(), "ZoneId").GetValue(origin)! != inn)
            throw new InvalidOperationException("Hyperborea 已保存另一处返回地点，请先在其面板完成返回。");
        if (SavedPosition(Field(host.Ui, "SavedPos").GetValue(null)) is not Vector3 savedPosition || !Finite(savedPosition))
            throw new InvalidOperationException("Hyperborea 尚未保存旅馆站位，请在旅馆重新启用后再进棚。");

        var loader = Method(host.Utils, "LoadZone", typeof(uint), typeof(bool), typeof(bool),
            typeof(int), typeof(int), typeof(int), typeof(int), typeof(int));
        // Match the native button's SavedZoneState ??=, also on a partial
        // load: Revert needs the original inn to recover.
        if (origin == null)
        {
            origin = Activator.CreateInstance(host.SavedZone.FieldType, inn, currentPosition)!;
            host.SavedZone.SetValue(null, origin);
        }
        var character = player.ContentId;
        // The host samples its optional default spawn during loading.
        // A studio-selected position is applied only after the layout is ready.
        // The host's optional phase switch would overwrite the studio weather.
        loader.Invoke(null, [Stage.Territory, !spawn.HasValue, false, 0, 0, 1, 1, 0]);
        entered = (inn, character);
        originRecord = new(origin);
        arrivalPosition = spawn;
    }

    public int? OriginIdentity => originRecord != null && originRecord.TryGetTarget(out var origin)
        ? RuntimeHelpers.GetHashCode(origin) : null;

    internal sealed class LocalMap(uint inn, object plugin, object origin)
    {
        private readonly WeakReference<object> pluginIdentity = new(plugin);
        private readonly WeakReference<object> originIdentity = new(origin);
        internal uint Inn { get; } = inn;

        internal bool Matches(object plugin, object origin) =>
            pluginIdentity.TryGetTarget(out var owner) && ReferenceEquals(owner, plugin)
            && originIdentity.TryGetTarget(out var saved) && ReferenceEquals(saved, origin);
    }

    public LocalMap? DetectLocalMap(uint layout, LocalMap? previous = null)
    {
        // Load Zone updates Dalamud's territory, so comparison with it alone does
        // not establish ownership. The host also needs its original inn record.
        if (layout is 0 or Stage.Territory || client.TerritoryType != layout) return null;
        try
        {
            var host = Resolve();
            var origin = host.SavedZone.GetValue(null);
            if (origin == null || Field(origin.GetType(), "ZoneId").GetValue(origin) is not uint inn
                || inn is 0 or Stage.Territory || inn == layout)
                return null;
            return previous?.Matches(host.Instance, origin) == true ? previous : new(inn, host.Instance, origin);
        }
        catch (InvalidOperationException) { return null; }
        catch (TargetInvocationException) { return null; }
    }

    public void MoveWithinLocalMap(LocalMap map, uint territory, nint layout, Vector3 target)
    {
        RequireLocalMap(map, territory, layout);
        MoveLocalActor(target);
    }

    public void ReturnFromLocalMap(LocalMap map, uint territory, nint layout)
    {
        var host = RequireLocalMap(map, territory, layout);
        Method(host.Utils, "Revert").Invoke(null, null);
    }

    private Host RequireLocalMap(LocalMap map, uint territory, nint layout)
    {
        RequireOrdinaryView();
        if (territory is 0 or Stage.Territory || client.TerritoryType != territory
            || Stage.LoadedLayout() != (territory, layout))
            throw new InvalidOperationException("本地地图已更换，请等载入完成后重试。");
        var host = Resolve();
        var origin = host.SavedZone.GetValue(null);
        if (origin == null || !map.Matches(host.Instance, origin)
            || Field(origin.GetType(), "ZoneId").GetValue(origin) is not uint inn || inn != map.Inn || inn == territory)
            throw new InvalidOperationException("Hyperborea 的原旅馆记录已更换，请在原面板确认。");
        return host;
    }

    public void CompleteArrival(uint inn, ulong character)
    {
        if (arrivalPosition is not { } target) return;
        MoveWithinStudio(inn, character, target);
        arrivalPosition = null;
    }

    public void MoveWithinStudio(uint inn, ulong character, Vector3 target)
    {
        if (!Finite(target)) throw InvalidPosition();
        if (entered != (inn, character) || !player.IsLoaded || player.ContentId != character)
            throw new InvalidOperationException("原地调整站位需要由录制棚从本角色的旅馆进棚。");
        InStudio(inn);
        MoveLocalActor(target);
    }

    private unsafe void MoveLocalActor(Vector3 target)
    {
        if (!Finite(target)) throw InvalidPosition();
        var actor = objects.LocalPlayer;
        if (actor == null || actor.Address == 0) throw new InvalidOperationException("棚内角色尚未载入。");
        // The same actor operation as the Hyperborea Compass position button.
        ((StudioActor*)actor.Address)->SetPosition(target.X, target.Y, target.Z);
    }

    public bool MatchesStudio(uint inn, int? expectedOrigin)
    {
        try { InStudio(inn, expectedOrigin, requireOrdinaryView: false); return true; }
        catch (InvalidOperationException) { return false; }
        catch (TargetInvocationException) { return false; }
    }

    public void Return(uint inn, int? expectedOrigin = null)
    {
        try
        {
            var host = InStudio(inn, expectedOrigin);
            Method(host.Utils, "Revert").Invoke(null, null);
        }
        catch (Exception e)
        {
            throw new InvalidOperationException($"{e.GetBaseException().Message} 请打开 Hyperborea，点 Revert 返回原旅馆。", e);
        }
        Forget();
    }

    public void Forget() { entered = null; originRecord = null; arrivalPosition = null; }

    private Host InStudio(uint inn, int? expectedOrigin = null, bool requireOrdinaryView = true)
    {
        if (requireOrdinaryView) RequireOrdinaryView();
        if (inn is 0 or Stage.Territory || Stage.LoadedTerritory() != Stage.Territory)
            throw new InvalidOperationException("请等本地 448 摄影棚载入完成。");
        var host = Resolve();
        var origin = host.SavedZone.GetValue(null);
        if (origin == null || (uint)Field(origin.GetType(), "ZoneId").GetValue(origin)! != inn)
            throw new InvalidOperationException("Hyperborea 的返程记录与本次旅馆不符，请使用原面板确认。");
        if (expectedOrigin is int identity && RuntimeHelpers.GetHashCode(origin) != identity)
            throw new InvalidOperationException("Hyperborea 的返程记录已经更换，请使用原面板确认。");
        if (originRecord != null && (!originRecord.TryGetTarget(out var owned) || !ReferenceEquals(origin, owned)))
            throw new InvalidOperationException("Hyperborea 的会话已更换，请使用原面板确认返程地点。");
        return host;
    }

    private void RequireOrdinaryView()
    {
        if (!client.IsLoggedIn || !player.IsLoaded || player.ContentId == 0 || client.IsGPosing
            || condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56]
            || condition[ConditionFlag.BoundByDuty95] || condition[ConditionFlag.BetweenAreas]
            || condition[ConditionFlag.BetweenAreas51])
            throw new InvalidOperationException("请在本角色的普通视角下，等过图结束后再操作。");
    }

    private Host Resolve()
    {
        var host = FindHost();
        if (!host.Enabled) throw new EnableRequired();
        if (!host.Call<bool>("CanUse"))
            throw new InvalidOperationException("Hyperborea 尚未允许载入，请检查原面板状态。");
        return host;
    }

    private Host FindHost()
    {
        if (hostAssembly != null && hostAssembly.TryGetTarget(out var known) && GetHost(known) is { } active)
            return active;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name != "Hyperborea" || !IsLoaded(assembly)) continue;
            if (!IsTested(assembly))
            {
                string? missing;
                try { missing = HyperboreaShape.Mismatch(name => assembly.GetType(name)); }
                catch (Exception e) when (e is TypeLoadException or IOException or BadImageFormatException) { missing = e.GetType().Name; }
                var version = assembly.GetName().Version;
                if (missing != null)
                    throw new InvalidOperationException($"Hyperborea {version} 和绿幕对不上（{missing}），没有改动任何东西。请等绿幕更新，或用它自己的 Load Zone 和 Revert。");
                var module = assembly.ManifestModule.ModuleVersionId;
                if (accepted() != module) throw new UntestedBuild(module, version);
            }
            if (GetHost(assembly) is not { } host) continue;
            hostAssembly = new(assembly);
            return host;
        }
        throw new InvalidOperationException("没有找到已加载的 Hyperborea，请检查它是否已安装并启用。");
    }

    private bool IsLoaded(Assembly assembly) => pi.GetPlugin(assembly) is { InternalName: "Hyperborea", IsLoaded: true };

    private Host? GetHost(Assembly assembly)
    {
        if (!IsLoaded(assembly)) return null;
        var main = assembly.GetType("Hyperborea.Hyperborea", true)!;
        var plugin = Field(main, "P").GetValue(null);
        if (plugin == null || !(bool)Field(main, "AllowedOperation").GetValue(plugin)!)
            throw new InvalidOperationException("Hyperborea 尚未就绪，请检查其原面板状态。");
        if ((bool)Field(main, "Bypass").GetValue(plugin)!)
            throw new InvalidOperationException("请在 Hyperborea 关闭调试限制绕过选项，再使用录制棚。");
        return new Host(assembly, plugin);
    }

    // 1.0.1.2 stores Vector3?; 1.0.1.3 stores PositionAndRotation? (a record
    // struct with a Vector3 Position property). A boxed Nullable is either null
    // or the underlying value.
    private static Vector3? SavedPosition(object? saved) => saved switch
    {
        null => null,
        Vector3 position => position,
        _ => saved.GetType().GetProperty("Position", BindingFlags.Public | BindingFlags.Instance)?.GetValue(saved) is Vector3 p
            ? p : throw new InvalidOperationException(Incompatible),
    };

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    private static InvalidOperationException InvalidPosition() => new("摄影站位的 X、Y、Z 均须为有限数值。");
    private static MethodInfo Method(Type type, string name, params Type[] parameters)
        => type.GetMethod(name, BindingFlags.Public | BindingFlags.Static, parameters)
           ?? throw new InvalidOperationException(Incompatible);
    private static FieldInfo Field(Type type, string name)
        => type.GetField(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
           ?? throw new InvalidOperationException(Incompatible);

    private sealed class Host(Assembly assembly, object plugin)
    {
        public object Instance => plugin;
        public bool Enabled => (bool)Field(plugin.GetType(), "Enabled").GetValue(plugin)!;
        public int Identity => RuntimeHelpers.GetHashCode(plugin);
        public int? OriginIdentity => SavedZone.GetValue(null) is { } origin ? RuntimeHelpers.GetHashCode(origin) : null;
        public Type Utils { get; } = assembly.GetType("Hyperborea.Utils", true)!;
        public Type Ui { get; } = assembly.GetType("Hyperborea.Gui.UI", true)!;
        public FieldInfo SavedZone => Field(Ui, "SavedZoneState");

        public T Call<T>(string name) => (T)Method(Utils, name).Invoke(null, null)!;
    }
}
