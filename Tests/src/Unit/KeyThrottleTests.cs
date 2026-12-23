namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class KeyThrottleTests
{
    private readonly Mock<TimeProvider> time = new();

    private readonly IPAddress address = IPAddress.Parse("192.0.2.1");

    private DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public KeyThrottleTests() => time.Setup(x => x.GetUtcNow()).Returns(() => now);

    private KeyThrottle Failed(int times)
    {
        KeyThrottle throttle = new(time.Object);

        for (int index = 0; index < times; index++)
        {
            Assert.False(throttle.Try(address, () => false));
        }

        return throttle;
    }

    [Fact]
    public void RightKeys_AreNeverCounted()
    {
        KeyThrottle throttle = new(time.Object);

        for (int index = 0; index < 100; index++)
        {
            Assert.True(throttle.Try(address, () => true));
        }
    }

    [Fact]
    public void TenWrongKeysWithinAMinute_StopFurtherOnesFromBeingTried()
    {
        KeyThrottle throttle = Failed(10);
        bool tried = false;

        bool? outcome = throttle.Try(address, () => tried = true);

        Assert.Null(outcome);
        Assert.False(tried);
        Assert.True(throttle.Try(IPAddress.Parse("192.0.2.2"), () => true));
    }

    [Fact]
    public void AfterAMinute_KeysAreTriedAgain()
    {
        KeyThrottle throttle = Failed(10);

        now = now.AddMinutes(1);

        Assert.True(throttle.Try(address, () => true));
    }

    [Fact]
    public void ManyAddresses_AreForgottenOnceTheirFailuresAreOld()
    {
        KeyThrottle throttle = Failed(10);

        for (int index = 0; index < 1200; index++)
        {
            throttle.Try(new IPAddress([10, 0, (byte)(index / 256), (byte)(index % 256)]), () => false);
        }

        Assert.Null(throttle.Try(address, () => true));
        now = now.AddMinutes(2);
        throttle.Try(IPAddress.Parse("198.51.100.1"), () => false);
        Assert.True(throttle.Try(address, () => true));
    }

    [Fact]
    public void AReservedAttemptStaysCountedUnlessForgiven()
    {
        KeyThrottle throttle = new(time.Object);

        for (int index = 0; index < 50; index++)
        {
            Assert.True(throttle.Reserve(address));
            throttle.Forgive(address);
        }

        for (int index = 0; index < 10; index++)
        {
            Assert.True(throttle.Reserve(address));
        }

        Assert.False(throttle.Reserve(address));
        throttle.Forgive(address);
        Assert.True(throttle.Reserve(address));
    }
}
