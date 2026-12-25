using System.Numerics;

namespace RoundTableStudio;

// How the free camera moves, kept free of game pointers so the offline checks can run it.
internal static class FreeFlight
{
    internal const float MetresPerSecond = 20, FastFactor = 10;
    internal const float SlowestSpeed = 0.05f, FastestSpeed = 10;
    private const float LeastTilt = 0.17f;      // 10 degrees: flatter than this it would end up far away
    private const float FromAbove = 1.4f;       // 80 degrees down
    private const float LongestFrame = 0.1f;   // a stutter must not throw the camera away

    // Ahead is where the camera looks, right is level, up is the world's.
    internal static Vector3 Step(Vector3 place, float horizontal, float vertical, float ahead, float right, float up,
        float speed, bool fast, float seconds)
    {
        var (sinH, cosH) = MathF.SinCos(horizontal);
        var (sinV, cosV) = MathF.SinCos(vertical);
        var wish = new Vector3(-sinH * cosV, sinV, -cosH * cosV) * ahead + new Vector3(cosH, 0, -sinH) * right + Vector3.UnitY * up;
        if (wish.LengthSquared() > 1) wish = Vector3.Normalize(wish);
        var next = place + wish * (MetresPerSecond * speed * (fast ? FastFactor : 1) * Math.Clamp(seconds, 0, LongestFrame));
        return float.IsFinite(next.X) && float.IsFinite(next.Y) && float.IsFinite(next.Z) ? next : place;
    }

    // Where the camera has to be, as high as it is and looking the same way, to have the target in the
    // middle of the picture. Null when it looks too level or away from the target's height.
    internal static Vector3? Centered(Vector3 place, float horizontal, float vertical, Vector3 target)
    {
        var (sinH, cosH) = MathF.SinCos(horizontal);
        var (sinV, cosV) = MathF.SinCos(vertical);
        var away = (target.Y - place.Y) / sinV;
        if (!(MathF.Abs(sinV) >= LeastTilt) || !(away > 0)) return null;
        var next = new Vector3(target.X + sinH * cosV * away, place.Y, target.Z + cosH * cosV * away);
        return float.IsFinite(next.X) && float.IsFinite(next.Z) ? next : null;
    }

    // Straight down is never quite straight down, so turning or rising in place would move the target
    // out of the middle. Null once the camera no longer looks from above: there, turning is looking around.
    internal static Vector3? KeptCentered(Vector3 place, float horizontal, float vertical, Vector3 target) =>
        vertical <= -FromAbove ? Centered(place, horizontal, vertical, target) : null;

    internal static float Faster(float speed, int notches) =>
        Math.Clamp(speed * MathF.Pow(1.2f, Math.Clamp(notches, -10, 10)), SlowestSpeed, FastestSpeed);
}

// Where the free camera is. The game follows one point, and turns the camera by itself, up to 4.5 degrees
// a frame, when that point moves while no mouse button is held. Keeping something in the middle must
// therefore not move the point: the finished picture is moved instead, after the game has turned.
internal sealed class FlightPlace(Vector3 start)
{
    private Vector3 shift;
    private Vector3? middle;    // what stays in the middle of a picture taken from above

    internal Vector3 Followed { get; private set; } = start;
    internal Vector3 Shown => Followed + shift;

    internal void Fly(Vector3 followed, bool elsewhere)
    {
        Followed = followed;
        if (elsewhere) middle = null;
    }

    internal bool MoveTo(Vector3 to)
    {
        if (!float.IsFinite(to.X) || !float.IsFinite(to.Y) || !float.IsFinite(to.Z)) return false;
        (Followed, shift, middle) = (to, default, null);
        return true;
    }

    // Moves level until the target is in the middle. From above it stays there while the camera turns
    // and rises, until it is flown elsewhere.
    internal bool Center(float horizontal, float vertical, Vector3 target)
    {
        if (FreeFlight.Centered(Followed, horizontal, vertical, target) is not { } to) return false;
        (shift, middle) = (to - Followed, target);
        return true;
    }

    // Once the game knows where this picture looks.
    internal void Turned(float horizontal, float vertical)
    {
        if (middle is not { } target) return;
        if (FreeFlight.KeptCentered(Followed, horizontal, vertical, target) is { } to) shift = to - Followed;
        else middle = null;
    }

    // The two are 6 cm apart, and their difference is the direction: it has to survive the rounding.
    internal void Put(ref Vector3 lookAt, ref Vector3 position)
    {
        if (shift == default) return;
        var apart = position - lookAt;
        lookAt += shift;
        position = lookAt + apart;
    }
}

// The keys that walk the character move the camera instead. Locked: the camera stays and the
// character walks again. The numbers are the game's own (InputId).
internal static class FreeFlightKeys
{
    internal const int Forward = 321, Back = 322, Left = 323, Right = 324, StrafeLeft = 325, StrafeRight = 326,
        ForwardAndSteer = 327, Jump = 348, AutoRun = 349, AutoRunPad = 350, Descend = 448, Ascend = 449,
        Lock = 366, BothButtonsLeft = 36, BothButtonsRight = 37;
    internal const int StickSideways = 3, StickAhead = 4;

    internal static bool Takes(int id, bool locked) => id == Lock || !locked && id is >= Forward and <= ForwardAndSteer
        or Jump or AutoRun or AutoRunPad or Descend or Ascend;
    internal static bool TakesStick(int axis, bool locked) => !locked && axis is StickSideways or StickAhead;
}
