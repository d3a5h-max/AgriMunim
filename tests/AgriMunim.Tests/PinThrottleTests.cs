using AgriMunim.Core.Security;
using Xunit;

namespace AgriMunim.Tests;

public sealed class PinThrottleTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 500)]
    [InlineData(2, 1_000)]
    [InlineData(3, 2_000)]
    [InlineData(4, 4_000)]
    [InlineData(5, 8_000)]
    [InlineData(9, 8_000)]
    public void Delay_doubles_after_each_wrong_pin_and_stops_at_eight_seconds(int failures, int milliseconds)
        => Assert.Equal(milliseconds, PinThrottle.DelayFor(failures).TotalMilliseconds);

    [Fact]
    public void Remaining_seconds_counts_a_part_second_as_a_whole_one()
    {
        var now = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

        Assert.Equal(2, PinThrottle.RemainingSeconds(now.AddMilliseconds(1_400), now));
        Assert.Equal(0, PinThrottle.RemainingSeconds(now, now));
        Assert.Equal(0, PinThrottle.RemainingSeconds(now.AddSeconds(-5), now));
    }
}
