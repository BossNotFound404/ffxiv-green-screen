using System.Numerics;
using System.Reflection;

namespace RoundTableStudio;

// Whether a Hyperborea build that was never tested still has everything the studio uses, with the same
// names, parameters and types. It cannot tell whether those members still do the same: that takes the user.
internal static class HyperboreaShape
{
    private const BindingFlags Static = BindingFlags.Public | BindingFlags.Static, Instance = BindingFlags.Public | BindingFlags.Instance;
    private static readonly string[] LoadZone = ["territory", "setPosition", "setPhase", "a3", "a4", "a5", "a6", "cfcOverride"];

    // The first thing that does not match, or null.
    internal static string? Mismatch(Func<string, Type?> find)
    {
        if (find("Hyperborea.Hyperborea") is not { } main) return "Hyperborea";
        if (find("Hyperborea.Utils") is not { } utils) return "Utils";
        if (find("Hyperborea.Gui.UI") is not { } ui) return "UI";
        if (main.GetField("P", Static)?.FieldType != main) return "P";
        foreach (var name in new[] { "Enabled", "Bypass", "AllowedOperation" })
            if (main.GetField(name, Instance)?.FieldType != typeof(bool)) return name;
        foreach (var name in new[] { "CanUse", "IsInInnInternal" })
            if (utils.GetMethod(name, Static, [])?.ReturnType != typeof(bool)) return name;
        if (utils.GetMethod("Revert", Static, [])?.ReturnType != typeof(void)) return "Revert";
        var load = utils.GetMethod("LoadZone", Static, [typeof(uint), typeof(bool), typeof(bool),
            typeof(int), typeof(int), typeof(int), typeof(int), typeof(int)]);
        if (load?.ReturnType != typeof(void) || !load.GetParameters().Select(p => p.Name).SequenceEqual(LoadZone)) return "LoadZone";
        if (ui.GetField("SavedZoneState", Static)?.FieldType is not { IsClass: true } zone || zone.IsAbstract
            || zone.GetField("ZoneId", Instance)?.FieldType != typeof(uint)
            || zone.GetField("Position", Instance)?.FieldType != typeof(Vector3)
            || zone.GetConstructor([typeof(uint), typeof(Vector3)]) == null) return "SavedZoneState";
        if (ui.GetField("SavedPos", Static) is not { } saved || Nullable.GetUnderlyingType(saved.FieldType) is not { } place
            || place != typeof(Vector3) && place.GetProperty("Position", Instance)?.PropertyType != typeof(Vector3)) return "SavedPos";
        return null;
    }
}
