using BelfProctor.Services;
using Xunit;

namespace BelfProctor.UnitTests;

public class TransportBackoffTests
{
    [Theory]
    [InlineData(1, 60_000)]
    [InlineData(2, 120_000)]
    [InlineData(3, 240_000)]
    [InlineData(4, 480_000)]
    [InlineData(5, 900_000)]
    [InlineData(20, 900_000)]
    public void HeartbeatFailuresUseBoundedExponentialBackoff(int failures, int expectedMs)
    {
        var delay = ProctorWorker.CalculateHeartbeatDelayMs(false, 60_000, failures);

        Assert.Equal(expectedMs, delay);
    }

    [Fact]
    public void SuccessfulHeartbeatUsesConfiguredInterval()
    {
        var delay = ProctorWorker.CalculateHeartbeatDelayMs(true, 90_000, 4);

        Assert.Equal(90_000, delay);
    }

    [Theory]
    [InlineData(1, 600_000)]
    [InlineData(2, 900_000)]
    [InlineData(3, 900_000)]
    public void SaaSHeartbeatFailuresBackOffFromFiveMinuteBaseline(int failures, int expectedMs)
    {
        var delay = ProctorWorker.CalculateHeartbeatDelayMs(false, 300_000, failures);

        Assert.Equal(expectedMs, delay);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 8)]
    [InlineData(5, 15)]
    public void SharedRequestBackoffIsBounded(int failures, int expectedMinutes)
    {
        var delay = DataTransmissionService.CalculateRequestBackoffDelay(failures);

        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), delay);
    }
}
