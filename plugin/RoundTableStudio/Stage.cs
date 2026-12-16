using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Graphics.Environment;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Layer;
using RenderLight = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Light;

namespace RoundTableStudio;

internal static unsafe class Stage
{
    public const uint Territory = 448;
    // Panel order. Weather and command selection use the ID paired with each name.
    public static readonly (string Name, byte Id)[] Colors =
        [("黑", 47), ("白", 46), ("中灰", 44), ("红", 45), ("绿", 48), ("蓝", 56)];
    private static readonly (byte Weather, uint Instance)[] Backdrops =
        [(47, 5837159), (45, 5837160), (48, 5837161), (56, 6051359)];
    // The overhead spots of each color, then the lamps that stay on with the floor in
    // every color: the cyan-green center spot, eight red spots and eight cyan plane lights.
    // The two floor plane lights come first. Their neutral is off, as in v0.3: the
    // green one under the center (80 x 80) was meant to stay at zero gain in mid-gray.
    public static readonly uint[] NeutralLamps =
        [5912930, 5909895, 5912939, 5912803, 5939535, 5939539, 6068901, 5759859,
         5898090, 5898092, 5898093, 5898094, 5898095, 5898097, 5898166, 5898167,
         5898544, 5898549, 5898552, 5898553, 5898556, 5898557, 5898558, 5898559];
    // v0.3 also blacked out the two floor uplights. Restore covers all of them.
    public static readonly uint[] LegacyLamps = NeutralLamps;

    public static uint LoadedTerritory() => LoadedLayout().Territory;

    public static (uint Territory, nint Address) LoadedLayout()
    {
        var world = LayoutWorld.Instance();
        var layout = world == null ? null : world->ActiveLayout;
        return layout != null && layout->InitState == 7 ? (layout->TerritoryTypeId, (nint)layout) : default;
    }

    // Anamnesis uses the third local ServerWeather record in normal camera mode.
    // Read the renderer separately: a changed target does not prove a changed scene.
    public static byte? Target()
    {
        var weather = WeatherManager.Instance();
        return weather == null ? null : weather->Weathers[2].NextWeatherId;
    }

    public static byte? Displayed()
    {
        var env = EnvManager.Instance();
        return env == null ? null : env->ActiveWeather;
    }

    public static bool TryReplace(byte expected, byte next)
    {
        if (LoadedTerritory() != Territory) return false;
        var weather = WeatherManager.Instance();
        if (weather == null || weather->Weathers[2].NextWeatherId != expected) return false;
        weather->Weathers[2].NextWeatherId = next;
        return weather->Weathers[2].NextWeatherId == next;
    }

    public const float QuickFade = 0.05f;

    public static float? Fade()
    {
        var env = EnvManager.Instance();
        return env != null && env->EnvScene != null && float.IsFinite(env->TransitionTime)
            ? env->TransitionTime : null;
    }

    public static bool TryQuickReplace(byte expected, byte next)
    {
        if (LoadedTerritory() != Territory) return false;
        var weather = WeatherManager.Instance();
        var env = EnvManager.Instance();
        if (weather == null || env == null || env->EnvScene == null) return false;
        ref var slot = ref weather->Weathers[2];
        if (slot.NextWeatherId != expected || slot.VirtualTable == null) return false;
        slot.SetNextWeather(next, QuickFade, disablesOverride: false);
        if (slot.NextWeatherId != next) return false;
        // Match the renderer-facing pair used by Brio when changing the weather.
        env->ActiveWeather = next;
        env->TransitionTime = QuickFade;
        return true;
    }

    public static void RestoreFade(float? prior)
    {
        if (LoadedTerritory() != Territory) return;
        var env = EnvManager.Instance();
        if (prior.HasValue && env != null && env->TransitionTime == QuickFade)
            env->TransitionTime = prior.Value;
    }

    public static void SwitchBackdrops(byte weather)
    {
        if (LoadedTerritory() != Territory) return;
        var world = LayoutWorld.Instance();
        // Resolve the whole set before changing any placement. During loading,
        // the ordinary weather-driven object groups handle the transition.
        ILayoutInstance** hosts = stackalloc ILayoutInstance*[Backdrops.Length];
        int selected = -1;
        for (int i = 0; i < Backdrops.Length; i++)
        {
            hosts[i] = world->GetLayoutInstance(InstanceType.Vfx, Backdrops[i].Instance);
            if (hosts[i] == null || hosts[i]->Layout != world->ActiveLayout) return;
            if (Backdrops[i].Weather == weather) selected = i;
        }
        // White and mid-gray use weather-controlled stage models for floor and sky.
        if (selected < 0 && weather is not (44 or 46)) return;
        if (selected >= 0 && !hosts[selected]->IsActive) hosts[selected]->SetActive(true);
        for (int i = 0; i < Backdrops.Length; i++)
            if (i != selected && hosts[i]->IsActive) hosts[i]->SetActive(false);
    }

    // v0.3 recorded renderer colors in its session journal. These accessors
    // only restore those records. New recordings get their lights from the pack.
    private static RenderLight* FindLegacyLamp(uint id)
    {
        if (LoadedTerritory() != Territory) return null;
        var world = LayoutWorld.Instance();
        var lamp = (LightLayoutInstance*)world->GetLayoutInstance(InstanceType.Light, id);
        if (lamp == null || lamp->Layout != world->ActiveLayout || lamp->GraphicsObject == null) return null;
        return lamp->GraphicsObject->RenderLight;
    }

    private static LightLayoutInstance* FindLayoutLamp(uint id)
    {
        if (LoadedTerritory() != Territory) return null;
        var world = LayoutWorld.Instance();
        var lamp = (LightLayoutInstance*)world->GetLayoutInstance(InstanceType.Light, id);
        return lamp == null || lamp->Layout != world->ActiveLayout ? null : lamp;
    }

    // The layout instance keeps its own copy of the color, which the game may copy to the
    // renderer again. Runtime only: it disappears with the loaded studio.
    private static readonly Dictionary<uint, (System.Numerics.Vector4 Original, System.Numerics.Vector4 Applied)> layoutColors = new();

    public static void NeutralizeLayoutLamp(uint id)
    {
        var lamp = FindLayoutLamp(id);
        if (lamp == null) return;
        var c = lamp->Color;
        if (layoutColors.TryGetValue(id, out var known) && c.Equals(known.Applied)) return;
        var gray = new LampColor(c.X, c.Y, c.Z).LegacyNeutral(id);
        var applied = new System.Numerics.Vector4(gray.R, gray.G, gray.B, c.W);
        if (applied.Equals(c)) return;
        layoutColors[id] = (c, applied);
        lamp->Color = applied;
    }

    public static void RestoreLayoutLamps()
    {
        foreach (var (id, (original, applied)) in layoutColors.ToArray())
        {
            var lamp = FindLayoutLamp(id);
            if (lamp == null) continue;   // not loaded now: its color is kept for the next try
            if (lamp->Color.Equals(applied)) lamp->Color = original;
            layoutColors.Remove(id);
        }
    }

    public static void ForgetLayoutLamps() => layoutColors.Clear();

    public static string DescribeLamp(uint id)
    {
        var layout = FindLayoutLamp(id);
        if (layout == null) return $"{id} 未载入";
        var render = layout->GraphicsObject == null ? null : layout->GraphicsObject->RenderLight;
        var l = layout->Color;
        if (render == null) return $"{id} 类型{(int)layout->LightType} 布局色({l.X:0.###},{l.Y:0.###},{l.Z:0.###},{l.W:0.###}) 无渲染对象";
        var c = render->Color;
        return $"{id} 类型{(int)layout->LightType} 布局色({l.X:0.###},{l.Y:0.###},{l.Z:0.###},{l.W:0.###}) " +
            $"渲染色({c.X:0.###},{c.Y:0.###},{c.Z:0.###}) 强度{render->Intensity:0.###} 范围{render->Range:0.#} 标志{(int)render->LightFlags}";
    }

    public static LampColor? ReadLegacyLamp(uint id)
    {
        var lamp = FindLegacyLamp(id);
        if (lamp == null) return null;
        var c = lamp->Color;
        return float.IsFinite(c.X) && float.IsFinite(c.Y) && float.IsFinite(c.Z)
            ? new LampColor(c.X, c.Y, c.Z) : null;
    }

    public static void RestoreLegacyLamp(uint id, LampColor color)
    {
        var lamp = FindLegacyLamp(id);
        if (lamp != null) lamp->Color = new(color.R, color.G, color.B);
    }

    // This one placed ambient emitter shares its SCD with other maps. Only
    // touch the instance belonging to the loaded studio, never the shared file.
    private static ILayoutInstance* AmbientEmitter()
    {
        if (LoadedTerritory() != Territory) return null;
        var world = LayoutWorld.Instance();
        var instance = world->GetLayoutInstance(InstanceType.Sound, 5941210);
        return instance != null && instance->Layout == world->ActiveLayout ? instance : null;
    }

    public static bool? AmbientActive()
    {
        var instance = AmbientEmitter();
        return instance == null ? null : instance->IsActive;
    }

    public static void ToggleAmbient(bool enabled)
    {
        var instance = AmbientEmitter();
        if (instance != null && instance->IsActive != enabled) instance->SetActive(enabled);
    }
}
