using Dalamud.Plugin;
using System.Security.Cryptography;
using Options = System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>;
using SavedOptions = System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>;

namespace RoundTableStudio;

internal sealed class Shelf(IDalamudPluginInterface pi)
{
    internal bool UseSinglePassSky { get; set; }
    private string PackagePath(string file) => Path.Combine(pi.AssemblyLocation.DirectoryName!, file);
    private StagePackage Package(IEnumerable<string> installed) =>
        StagePackage.Select(UseSinglePassSky, installed, file => File.Exists(PackagePath(file)));
    private const string EnvironmentGroup = "环境反射";
    private const string EnvironmentLocation = "bg/ex1/03_abr_a2/fld/a2fb/level/envl/evl5898207.amb";
    private const string ReflectionLocation = "bg/ex1/03_abr_a2/fld/a2fb/level/envl/evl5898207.tex";
    private StagePackage? found;
    // Set when this visit asked for the neutral baked light; checked by Verify.
    private bool neutralEnvironment;
    // Shown for the whole visit when the option was asked for and this package does not have it.
    internal string? EnvironmentNotice { get; private set; }
    internal const string NeutralFill = "中性补光";
    internal const string NeutralToplights = "四色中性顶灯（试验）";
    private const string Source = "RoundTableStudio";
    private const int Key = -1381258068;
    private const byte DefaultCollection = 224; // Penumbra.Api.Enums.ApiCollectionType.Default
    private static readonly HashSet<string> OtherStageNames = new(StringComparer.Ordinal)
    {
        "Round Table Studio - Floor Probe v0.1", "Round Table Studio - Environment Probe v0.2",
        "Round Table Studio - Stage Light Probe v0.3", "Round Table Studio - Main Group Probe v0.4",
        "Round Table Studio - Center Light Probe v0.5", "Round Table Studio - Light Off Floors v0.6",
        "Round Table Studio - RGB Floor Probe v0.7", "Round Table Studio - Red Depth Probe v0.8",
        "Round Table Studio - Material Pair v0.9", "Round Table Studio - Five Weather Scene Layer v0.10",
        "Round Table Studio - Solid Red Floor v0.11", "Round Table Studio - Projected Floors v0.12",
        "Round Table Studio - Sky and Light v0.13", "Round Table Studio - Quiet Stage v0.14",
        "Round Table Studio - Matched Stage v0.15", StagePackage.LegacyStable.Name,
        StagePackage.LegacyGradient.Name, StagePackage.PreviousStable.Name, StagePackage.PreviousGradient.Name,
        StagePackage.QuietStable.Name, StagePackage.QuietGradient.Name, StagePackage.Stable.Name, StagePackage.Gradient.Name,
    };

    public void Import()
    {
        var package = Package([]);
        var path = PackagePath(package.FileName);
        if (!File.Exists(path)) throw new InvalidOperationException($"缺少 {package.FileName}，请将随附棚包留在插件 DLL 旁。");
        using (var stream = File.OpenRead(path))
        {
            if (!package.MatchesHash(Convert.ToHexStringLower(SHA256.HashData(stream))))
                throw new InvalidOperationException("随附棚包与本次测试版本的校验值不符。");
        }
        Check(pi.GetIpcSubscriber<string, int>("Penumbra.InstallMod.V5").InvokeFunc(path), "提交棚包导入");
    }

    public (Guid Collection, string Directory, bool SupportsMidGray)? Find()
    {
        var list = pi.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList").InvokeFunc();
        var package = Package(list.Values);
        var matches = list.Where(kv => kv.Value == package.Name).Select(kv => kv.Key).ToArray();
        found = package;
        if (matches.Length == 0) return null;
        if (matches.Length != 1)
            throw new InvalidOperationException($"在 Penumbra 中找到了多份「{package.Name}」，请检查重复条目。");
        var collection = pi.GetIpcSubscriber<byte, (Guid Id, string Name)?>("Penumbra.GetCollection").InvokeFunc(DefaultCollection);
        if (collection == null || collection.Value.Id == Guid.Empty)
            throw new InvalidOperationException("Penumbra 的默认场景集合不可用。");
        return (collection.Value.Id, matches[0], package.SupportsMidGray);
    }

    private (int Code, (bool, bool, int, SavedOptions)? Settings, string Source) Query(Guid id, string mod) =>
        pi.GetIpcSubscriber<Guid, string, string, int, (int, (bool, bool, int, SavedOptions)?, string)>(
            "Penumbra.QueryTemporaryModSettings.V5").InvokeFunc(id, mod, "", Key);

    public void CheckAvailable(Guid id, string mod)
    {
        var current = Query(id, mod);
        Check(current.Code, "读取临时设置");
        if (current.Settings != null) throw new InvalidOperationException("该棚包已有临时设置。请先在 Penumbra 核对其来源。");
    }

    public void Enable(Guid id, string mod, bool neutralToplights, bool neutralEnvironment)
    {
        CheckAvailable(id, mod);
        var settings = pi.GetIpcSubscriber<Guid, string, string, bool, bool, int,
            (int, (bool Enabled, int Priority, SavedOptions Settings, bool, bool)?)>(
            "Penumbra.GetCurrentModSettingsWithTemp");
        var (code, current) = settings.InvokeFunc(id, mod, "", false, true, Key);
        Check(code, "读取原有选项");
        var priority = current?.Priority ?? 0;
        var list = pi.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList").InvokeFunc();
        foreach (var (directory, name) in list)
        {
            if (directory == mod || !OtherStageNames.Contains(name)) continue;
            var (priorCode, prior) = settings.InvokeFunc(id, directory, "", false, true, Key);
            Check(priorCode, "读取旧棚包优先级");
            if (prior is not { Enabled: true } active || active.Priority < priority) continue;
            if (active.Priority == int.MaxValue)
                throw new InvalidOperationException("旧棚包已使用最高优先级，请先停用旧棚包。");
            priority = active.Priority + 1;
        }
        var options = current?.Settings.ToDictionary(k => k.Key, k => (IReadOnlyList<string>)k.Value)
            ?? new Dictionary<string, IReadOnlyList<string>>();
        // Always choose a neutral environment. A setting saved for this pack, or kept by
        // Penumbra from an earlier pack, could otherwise select the original green ambient.
        options["人物灯光"] = new[] { neutralToplights ? NeutralToplights : NeutralFill };
        this.neutralEnvironment = neutralEnvironment && found?.SupportsNeutralEnvironment == true;
        EnvironmentNotice = neutralEnvironment && !this.neutralEnvironment
            ? $"正在使用的「{found?.Name}」不含「中性环境光与反射」，这次没有生效。需要 v0.22 或更新的棚包。" : null;
        if (found?.SupportsNeutralEnvironment == true)
            options[EnvironmentGroup] = new[] { this.neutralEnvironment ? "中性" : "原副本" };
        var result = pi.GetIpcSubscriber<Guid, string, string, (bool, bool, int, Options), string, int, int>(
            "Penumbra.SetTemporaryModSettings.V5").InvokeFunc(id, mod, "", (false, true, priority, options), Source, Key);
        Check(result, "临时启用棚包");
        var saved = Query(id, mod);
        Check(saved.Code, "核对本次灯光选项");
        if (saved.Settings == null || !saved.Settings.Value.Item4.TryGetValue("人物灯光", out var selected)
            || !selected.Contains(neutralToplights ? NeutralToplights : NeutralFill))
            throw new InvalidOperationException("中性灯光选项未生效，请核对棚包是否完整。");
        if (this.neutralEnvironment && (!saved.Settings.Value.Item4.TryGetValue(EnvironmentGroup, out var environment)
            || !environment.Contains("中性")))
            throw new InvalidOperationException("中性环境光选项未生效，请核对棚包是否完整。");
    }

    public void Verify(string mod, bool supportsMidGray)
    {
        var root = pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();
        if (!Path.IsPathFullyQualified(root)) throw new InvalidOperationException("无法读取 Penumbra 的模组目录。");
        var directory = Path.GetFullPath(Path.Combine(root, mod)) + Path.DirectorySeparatorChar;
        var resolve = pi.GetIpcSubscriber<string, string>("Penumbra.ResolveDefaultPath");
        const string group = "bgcommon/env/obset/ex1_obset/obset_abr_a2/obset_a2_fld/obset_a2fb_";
        var paths = new List<string> {
            "bgcommon/env/global/ex1_genv/genv_abr_a2/genv_a2_fld/genv_a2fb.envb",
            "bg/ex1/03_abr_a2/fld/a2fb/bgparts/a2fb_a1_boss2.mdl",
            "bg/ex4/05_zon_z5/fld/z5fd/material/z5fd_k6_emv01a.mtrl",
            "bg/ex4/05_zon_z5/fld/z5fd/texture/z5fd_k6_emv01_d.tex",
            "bg/ex1/03_abr_a2/common/vfx/eff/b0673_1cng_y.avfx",
            "bg/ex1/03_abr_a2/common/vfx/eff/b0798_edge_y.avfx",
            "bgcommon/env/sound/abr_a2/a2_fld/sound_a2fb.essb",
            "bgcommon/sound/abr/abr_spot_a2fb_change_start.scd",
            "bgcommon/sound/fst/placednpc_a2fb_circledamagefloor_on.scd"
        };
        if (supportsMidGray)
        {
            paths.Add("bg/ex1/03_abr_a2/fld/a2fb/bgparts/a2fb_a1_boss1.mdl");
            paths.Add("bg/ex4/05_zon_z5/fld/z5fd/material/z5fd_k4_emv01a.mtrl");
        }
        foreach (string name in new[] { "default", "ultimate", "ultimate2", "vfx01", "vfx02", "vfx03", "vfx04", "vfx05" })
            paths.Add(group + name + ".obsb");
        if (neutralEnvironment) { paths.Add(EnvironmentLocation); paths.Add(ReflectionLocation); }
        for (var i = 1; i <= 5; i++)
            paths.Add($"bg/ex1/03_abr_a2/common/vfx/eff/b0673_{i}lnd_y.avfx");
        foreach (var gamePath in paths)
        {
            var mapped = resolve.InvokeFunc(gamePath);
            if (!Path.IsPathFullyQualified(mapped) || !Path.GetFullPath(mapped).StartsWith(directory, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"棚包未生效，请检查 Penumbra 总开关及旧棚包的优先级。（{Path.GetFileName(gamePath)}）");
        }
    }

    // Diagnostic: the file Penumbra serves for the studio environment.
    public string ResolvedEnvironment()
    {
        var resolve = pi.GetIpcSubscriber<string, string>("Penumbra.ResolveDefaultPath");
        return resolve.InvokeFunc("bgcommon/env/global/ex1_genv/genv_abr_a2/genv_a2_fld/genv_a2fb.envb")
            + "；烘焙环境光 " + resolve.InvokeFunc(EnvironmentLocation) + "；反射 " + resolve.InvokeFunc(ReflectionLocation);
    }

    public void Release(Guid id, string mod)
    {
        var current = Query(id, mod);
        // Missing collection/mod or a new owner's lock means our lease is gone.
        if (current.Code is 2 or 3 or 19) return;
        Check(current.Code, "核对临时设置");
        if (current.Settings == null || current.Source != Source) return;
        var code = pi.GetIpcSubscriber<Guid, string, string, int, int>(
            "Penumbra.RemoveTemporaryModSettings.V5").InvokeFunc(id, mod, "", Key);
        if (code is not (0 or 1 or 2 or 3)) Check(code, "撤销棚包");
    }

    private static void Check(int result, string action)
    {
        if (result != 0) throw new InvalidOperationException($"{action}失败，Penumbra 返回 {result}。");
    }
}
