namespace RoundTableStudio;

internal readonly record struct FoVRange(float Current, float Minimum, float Maximum)
{
    internal bool Valid => float.IsFinite(Current) && float.IsFinite(Minimum) && float.IsFinite(Maximum)
        && Current is > 0 and < MathF.PI && Minimum > 0 && Maximum < MathF.PI && Minimum <= Maximum;
}

// Field-of-view arithmetic and ownership, kept free of game pointers so the offline
// checks can run it. Angles are vertical radians, the unit of the game camera.
internal sealed class FocalLength
{
    // About 8x from the default 0.78.
    internal const float NarrowestFoV = 0.1f;

    private FoVRange? original;
    private float applied;

    internal bool Active => original.HasValue;
    internal float? Applied => Active ? applied : null;

    // Magnification is relative to the angle found before this class changed it.
    internal float BaseFoV(FoVRange live) => original?.Current ?? live.Current;
    internal float Magnification(FoVRange live) => HalfTangent(BaseFoV(live)) / HalfTangent(live.Current);

    internal float FoVFor(FoVRange live, float magnification)
    {
        var limit = HalfTangent(BaseFoV(live)) / HalfTangent(NarrowestFoV);
        if (!float.IsFinite(magnification) || magnification < 1 || magnification > limit)
            throw new InvalidOperationException($"放大倍率可填 1 至 {MathF.Floor(limit * 10) / 10:0.0}。");
        return 2 * MathF.Atan(HalfTangent(BaseFoV(live)) / magnification);
    }

    // Equal limits hold the angle, as Cammy does for its free camera.
    internal FoVRange Apply(FoVRange live, float value)
    {
        if (!live.Valid) throw new InvalidOperationException("当前镜头的焦距尚未就绪。");
        if (!float.IsFinite(value) || value < NarrowestFoV || value >= MathF.PI)
            throw new InvalidOperationException("焦距数值超出可用范围。");
        Observe(live);
        original ??= live;
        applied = value;
        return new(value, value, value);
    }

    // Another tool, a Cammy preset or a closing free camera replaced the limits.
    // Its values win, and ours must not be restored over them later. Cammy can put our
    // angle back under wider limits; the result is the angle to write in that case.
    internal float? Observe(FoVRange live)
    {
        if (!Active || live.Minimum == applied && live.Maximum == applied) return null;
        Forget();
        return live.Valid && live.Current == applied && (applied < live.Minimum || applied > live.Maximum)
            ? Math.Clamp(applied, live.Minimum, live.Maximum) : null;
    }

    internal FoVRange? Restore(FoVRange live)
    {
        Observe(live);
        var result = original;
        Forget();
        return result;
    }

    internal void Forget() => original = null;

    internal static float HalfTangent(float fov) => MathF.Tan(fov / 2);
}

// Keeps the subject the same size on screen while the angle changes. The requested size
// survives a clamped distance, so returning to 1x also returns to the first distance.
internal sealed class Framing
{
    private float height;
    private float? lastDistance;

    internal (float Distance, bool Limited) DistanceFor(float distance, float fov, float nextFoV, float minimum, float maximum)
    {
        if (lastDistance != distance) height = distance * FocalLength.HalfTangent(fov);
        var wanted = height / FocalLength.HalfTangent(nextFoV);
        var next = Math.Clamp(wanted, minimum, maximum);
        lastDistance = next;
        return (next, MathF.Abs(next - wanted) > 0.01f);
    }

    internal void Forget() => lastDistance = null;
}
