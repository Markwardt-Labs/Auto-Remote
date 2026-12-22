namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class CertificateProviderTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly CertificateProvider provider = new();

    public void Dispose() => temp.Dispose();

    private X509Certificate2 Issue(string name, X509Certificate2? issuer, bool authority)
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = new($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(authority, false, 0, true));
        DateTimeOffset start = issuer is null ? DateTimeOffset.UtcNow.AddDays(-2) : issuer.NotBefore;
        DateTimeOffset end = issuer is null ? DateTimeOffset.UtcNow.AddDays(2) : issuer.NotAfter;

        if (issuer is null)
        {
            return request.CreateSelfSigned(start, end);
        }

        using X509Certificate2 signed = request.Create(issuer, start, end, RandomNumberGenerator.GetBytes(8));
        return signed.CopyWithPrivateKey(key);
    }

    [Fact]
    public async Task Load_CreatesASelfSignedCertificateInTheDataFolderAndReusesIt()
    {
        ServerConfig config = new() { Port = 1, Key = "k", DataFolder = temp.Combine("data") };

        X509Certificate2 first = Assert.Single(await provider.Load(config, CancellationToken.None));
        X509Certificate2 second = Assert.Single(await provider.Load(config, CancellationToken.None));

        Assert.True(first.HasPrivateKey);
        Assert.True(File.Exists(temp.Combine("data/certificate.pfx")));
        Assert.Equal(first.Thumbprint, second.Thumbprint);
    }

    [Fact]
    public async Task Load_UsesTheConfiguredCertificate()
    {
        using X509Certificate2 mine = Issue("Mine", null, false);
        await File.WriteAllBytesAsync(temp.Combine("mine.pfx"), mine.Export(X509ContentType.Pfx, "pw"));

        X509Certificate2Collection loaded = await provider.Load(new ServerConfig { Port = 1, Key = "k", CertificateFile = temp.Combine("mine.pfx"), CertificatePassword = "pw" }, CancellationToken.None);

        Assert.Equal(mine.Thumbprint, Assert.Single(loaded).Thumbprint);
    }

    [Fact]
    public async Task Load_FailsForAMissingConfiguredCertificate() => await Assert.ThrowsAsync<InvalidDataException>(() => provider.Load(new ServerConfig { Port = 1, Key = "k", CertificateFile = temp.Combine("none.pfx") }, CancellationToken.None));

    [Fact]
    public async Task Load_FailsForAFileWithoutAPrivateKey()
    {
        using X509Certificate2 mine = Issue("Mine", null, false);
        await File.WriteAllBytesAsync(temp.Combine("mine.pfx"), new X509Certificate2Collection(X509CertificateLoader.LoadCertificate(mine.RawData)).Export(X509ContentType.Pfx)!);

        await Assert.ThrowsAsync<InvalidDataException>(() => provider.Load(new ServerConfig { Port = 1, Key = "k", CertificateFile = temp.Combine("mine.pfx") }, CancellationToken.None));
    }

    [Fact]
    public async Task TheServer_SendsTheIntermediateCertificateOfTheFile()
    {
        using X509Certificate2 root = Issue("Root", null, true);
        using X509Certificate2 intermediate = Issue("Intermediate", root, true);
        using X509Certificate2 leaf = Issue("localhost", intermediate, false);
        X509Certificate2Collection file = [X509CertificateLoader.LoadCertificate(intermediate.RawData), leaf];
        await File.WriteAllBytesAsync(temp.Combine("chain.pfx"), file.Export(X509ContentType.Pfx)!);
        using CancellationTokenSource stopping = new();
        ConnectionServer server = new(new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3")), new IMessageChannel.Factory(), new WebSocketUpgrade(new WebPage(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"))), provider, Mock.Of<IRequestHandler>(), new EventHub(), Mock.Of<ILog>());
        TaskCompletionSource<int> listening = new();
        string fingerprint = string.Empty;
        server.Listening += port => listening.SetResult(port);
        server.Certified += value => fingerprint = value;
        Task running = server.Run(new ServerConfig { Port = 0, Key = "k", CertificateFile = temp.Combine("chain.pfx") }, stopping.Token);
        List<string> sent = [];

        using (TcpClient client = new())
        {
            await client.ConnectAsync(IPAddress.Loopback, await listening.Task);
            using SslStream secure = new(client.GetStream(), false, (_, certificate, chain, _) =>
            {
                sent.Add(certificate!.Subject);
                sent.AddRange(chain!.ChainPolicy.ExtraStore.Select(extra => extra.Subject));
                return true;
            });
            await secure.AuthenticateAsClientAsync("localhost");
        }

        await stopping.CancelAsync();
        await running;

        Assert.Contains("CN=localhost", sent);
        Assert.Contains("CN=Intermediate", sent);
        Assert.DoesNotContain("CN=Root", sent);
        Assert.Equal(Convert.ToHexString(leaf.GetCertHash(HashAlgorithmName.SHA256)), fingerprint);
    }
}
