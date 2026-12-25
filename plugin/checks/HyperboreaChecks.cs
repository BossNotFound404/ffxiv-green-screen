using System.Numerics;
using RoundTableStudio;

// Stand-ins with only what the studio uses, and builds that each differ in one thing.
#pragma warning disable CS0649, CS0169, CA2211
internal static class HyperboreaChecks
{
    private class Main { public static Main? P; public bool Enabled, Bypass, AllowedOperation; }
    private class MainRenamed { public static MainRenamed? P; public bool Active, Bypass, AllowedOperation; }
    private class MainRetyped { public static MainRetyped? P; public int Enabled; public bool Bypass, AllowedOperation; }
    private static class Utils
    {
        public static bool CanUse() => true;
        public static bool IsInInnInternal() => true;
        public static void Revert() { }
        public static void LoadZone(uint territory, bool setPosition, bool setPhase, int a3, int a4, int a5, int a6, int cfcOverride) { }
    }
    private static class UtilsSwapped
    {
        public static bool CanUse() => true;
        public static bool IsInInnInternal() => true;
        public static void Revert() { }
        public static void LoadZone(uint territory, bool setPhase, bool setPosition, int a3, int a4, int a5, int a6, int cfcOverride) { }
    }
    private static class UtilsNewArgument
    {
        public static bool CanUse() => true;
        public static bool IsInInnInternal() => true;
        public static void Revert(bool facing) { }
        public static void LoadZone(uint territory, bool setPosition, bool setPhase, int a3, int a4, int a5, int a6, int cfcOverride) { }
    }
    private class Zone(uint zoneId, Vector3 position) { public uint ZoneId = zoneId; public Vector3 Position = position; }
    private class ZoneMore(uint zoneId, Vector3 position, float rotation) { public uint ZoneId = zoneId; public Vector3 Position = position; public float Rotation = rotation; }
    private record struct Place(Vector3 Position, float Rotation);
    private static class Ui { public static Zone? SavedZoneState; public static Place? SavedPos; }
    private static class UiOlder { public static Zone? SavedZoneState; public static Vector3? SavedPos; }
    private static class UiZone { public static ZoneMore? SavedZoneState; public static Place? SavedPos; }
    private static class UiPlace { public static Zone? SavedZoneState; public static Quaternion? SavedPos; }

    internal static void Run(Action<bool, string> check)
    {
        static string? Of(Type? main, Type? utils, Type? ui) => HyperboreaShape.Mismatch(name => name switch
        {
            "Hyperborea.Hyperborea" => main, "Hyperborea.Utils" => utils, "Hyperborea.Gui.UI" => ui, _ => null,
        });
        check(Of(typeof(Main), typeof(Utils), typeof(Ui)) == null && Of(typeof(Main), typeof(Utils), typeof(UiOlder)) == null,
            "a Hyperborea build with everything the studio uses fits");
        check(Of(null, typeof(Utils), typeof(Ui)) != null && Of(typeof(Main), null, typeof(Ui)) != null && Of(typeof(Main), typeof(Utils), null) != null,
            "a missing type does not fit");
        check(Of(typeof(MainRenamed), typeof(Utils), typeof(Ui)) == "Enabled" && Of(typeof(MainRetyped), typeof(Utils), typeof(Ui)) == "Enabled",
            "a renamed or retyped switch does not fit");
        check(Of(typeof(Main), typeof(UtilsSwapped), typeof(Ui)) == "LoadZone", "swapped parameters of the same type do not fit");
        check(Of(typeof(Main), typeof(UtilsNewArgument), typeof(Ui)) == "Revert", "a new parameter does not fit");
        check(Of(typeof(Main), typeof(Utils), typeof(UiZone)) == "SavedZoneState" && Of(typeof(Main), typeof(Utils), typeof(UiPlace)) == "SavedPos",
            "a changed return record does not fit");
    }
}
