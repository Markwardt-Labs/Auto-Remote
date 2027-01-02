namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class HandshakeTests
{
    private static async Task<(HandshakeOutcome outcome, string reply)> Run(string sent, string key)
    {
        using DuplexStream stream = new(Encoding.UTF8.GetBytes(sent));
        HandshakeOutcome outcome = await new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3")).Perform(stream, key, CancellationToken.None);
        return (outcome, Encoding.UTF8.GetString(stream.Written.ToArray()));
    }

    [Fact]
    public async Task Perform_AcceptsCorrectKey()
    {
        (HandshakeOutcome outcome, string reply) = await Run("{\"accessKey\":\"secret\"}\r\n", "secret");

        Assert.Equal(HandshakeOutcome.Accepted, outcome);
        Assert.Equal("{\"accepted\":true,\"version\":\"1.2.3\"}\n", reply);
    }

    [Theory]
    [InlineData("{\"accessKey\":\"wrong\"}\n", true)]
    [InlineData("{\"accessKey\":\"secre\"}\n", true)]
    [InlineData("{\"accessKey\":\"secret\"}", false)]
    [InlineData("secret\n", false)]
    [InlineData("{}\n", false)]
    [InlineData("\n", false)]
    public async Task Perform_DeniesIncorrectOrIncompleteKeyAndSaysWhy(string sent, bool wrongKey)
    {
        (HandshakeOutcome outcome, string reply) = await Run(sent, "secret");

        Assert.Equal(wrongKey ? HandshakeOutcome.WrongKey : HandshakeOutcome.Invalid, outcome);
        Assert.Equal("{\"accepted\":false}\n", reply);
    }

    [Fact]
    public async Task Perform_DeniesOverlongLine()
    {
        (HandshakeOutcome outcome, _) = await Run("{\"accessKey\":\"" + new string('a', 5000) + "\"}\n", "secret");

        Assert.Equal(HandshakeOutcome.Invalid, outcome);
    }

    [Theory]
    [InlineData("{\"accessKey\":\"\",\"guestKey\":\"ar1.good\"}\n")]
    [InlineData("{\"accessKey\":\"\",\"link\":\"app\",\"token\":\"at1.kept\"}\n")]
    public async Task Perform_DeniesWhatEarlierReleasesTookInPlaceOfTheAccessKey(string sent)
    {
        (HandshakeOutcome outcome, string reply) = await Run(sent, "secret");

        Assert.Equal(HandshakeOutcome.WrongKey, outcome);
        Assert.Equal("{\"accepted\":false}\n", reply);
    }

    [Theory]
    [InlineData(true, "Accepted")]
    [InlineData(false, "WrongKey")]
    [InlineData(null, "Throttled")]
    public async Task Perform_LeavesTheKeyToTheThrottleAndAnswersNoAddressThatGuessedTooOften(bool? tried, string expected)
    {
        IPAddress address = IPAddress.Parse("192.0.2.1");
        Mock<IKeyThrottle> throttle = new();
        throttle.Setup(x => x.Try(address, It.IsAny<Func<bool>>())).Returns(tried);
        using DuplexStream stream = new(Encoding.UTF8.GetBytes("{\"accessKey\":\"secret\"}\n"));

        HandshakeOutcome outcome = await new Handshake(Mock.Of<IAppInfo>(), throttle.Object).Perform(stream, "secret", CancellationToken.None, address);

        Assert.Equal(expected, outcome.ToString());
        Assert.Equal(tried is null, stream.Written.Length == 0);
    }
}
