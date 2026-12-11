namespace AgriMunim.Core.Security;

/// <summary>
/// Delay that follows each wrong owner PIN, so a 4-digit PIN cannot be guessed quickly.
/// The first wrong entry waits half a second and every further one doubles the wait, capped at 8 seconds.
/// </summary>
public static class PinThrottle
{
    public const int MaxDelaySeconds = 8;
    private const int StepMilliseconds = 500;

    public static TimeSpan DelayFor(int failures)
    {
        if (failures <= 0) return TimeSpan.Zero;

        var step = Math.Min(failures - 1, 5);
        var milliseconds = Math.Min(StepMilliseconds * (1 << step), MaxDelaySeconds * 1000);
        return TimeSpan.FromMilliseconds(milliseconds);
    }

    public static int RemainingSeconds(DateTimeOffset lockedUntil, DateTimeOffset now)
    {
        var left = lockedUntil - now;
        return left <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(left.TotalSeconds);
    }
}
