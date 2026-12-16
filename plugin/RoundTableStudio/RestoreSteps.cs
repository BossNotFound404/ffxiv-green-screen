namespace RoundTableStudio;

// Restores several independent settings: one that fails never keeps the others from being
// restored. The caller decides what a failure may delay, then reports them all at once.
internal sealed class RestoreSteps
{
    private readonly List<Exception> errors = [];

    internal bool Try(Action step)
    {
        try { step(); return true; }
        catch (Exception e) { errors.Add(e); return false; }
    }

    internal void ThrowIfFailed()
    {
        if (errors.Count == 0) return;
        var message = string.Join(" ", errors.Select(e => e.GetBaseException().Message).Distinct());
        throw new InvalidOperationException(message, errors.Count == 1 ? errors[0] : new AggregateException(errors));
    }
}

// The scene's own colors and weather disappear with the studio. They are worth waiting a
// moment for, not worth keeping the player there.
internal sealed class ScenePatience
{
    internal const long Limit = 5000;
    private long? since;

    internal bool MayLeave(bool restored, long now)
    {
        if (restored) { since = null; return true; }
        since ??= now;
        return now - since >= Limit;
    }

    internal void Forget() => since = null;
}
