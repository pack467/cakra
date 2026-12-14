using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Client.Service.Configuration;
using Client.Service.Pairing;
using Client.Service.Security;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Client.Service.Tests;

public sealed class PairingAndSecurityTests : IDisposable
{
    private readonly string tempDir;

    public PairingAndSecurityTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-client-pair-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
        {
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Theory]
    [InlineData("aa-bb-cc-dd-ee-ff", true, "AA:BB:CC:DD:EE:FF")]
    [InlineData("AA:BB:CC:DD:EE:01", true, "AA:BB:CC:DD:EE:01")]
    [InlineData("aabbccddeeff", true, "AA:BB:CC:DD:EE:FF")]
    [InlineData("00:00:00:00:00:00", false, "")]
    [InlineData("FF:FF:FF:FF:FF:FF", false, "")]
    [InlineData("invalid-mac", false, "")]
    public void MacAddressNormalizerNormalizesAndValidates(string input, bool expectedValid, string expectedNormalized)
    {
        var ok = MachineIdentityProvider.TryNormalizeMac(input, out var normalized);
        ok.Should().Be(expectedValid);
        if (expectedValid)
        {
            normalized.Should().Be(expectedNormalized);
        }
    }

    [Fact]
    public void MachineIdentityProviderComputesDeterministicSha256Fingerprint()
    {
        var fakeInfo = new FakeMachineInfoProvider("12345678-aaaa-bbbb-cccc-1234567890ab", "aa-bb-cc-dd-ee-01", "PC-01");
        var provider = new MachineIdentityProvider(fakeInfo);

        var id1 = provider.GetIdentity();
        var id2 = provider.GetIdentity();

        id1.MacAddress.Should().Be("AA:BB:CC:DD:EE:01");
        id1.Hostname.Should().Be("PC-01");
        id1.MachineFingerprint.Should().Be(id2.MachineFingerprint);
        id1.MachineFingerprint.Should().HaveLength(64);
        id1.MachineFingerprint.Should().MatchRegex("^[0-9A-F]{64}$");

        var other = new MachineIdentityProvider(new FakeMachineInfoProvider("12345678-aaaa-bbbb-cccc-1234567890ab", "aa-bb-cc-dd-ee-02", "PC-01"));
        other.GetIdentity().MachineFingerprint.Should().NotBe(id1.MachineFingerprint);
    }

    [Fact]
    public void CertificatePinningAcceptsMatchingRejectsMismatchAndFailClosesOnNullUnlessLocalhostDevAllowed()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var sha256Thumbprint = Convert.ToHexString(cert.GetCertHash(HashAlgorithmName.SHA256));
        var colonLowerThumbprint = string.Join(":", Enumerable.Range(0, sha256Thumbprint.Length / 2)
            .Select(i => sha256Thumbprint.Substring(i * 2, 2))).ToLowerInvariant();

        // Exact match (case & colon insensitive) passes even with self-signed chain error.
        ServerCertificatePinning.ValidateServerCertificate(
            cert,
            SslPolicyErrors.RemoteCertificateChainErrors,
            pinnedThumbprint: colonLowerThumbprint,
            targetHost: "192.168.1.2",
            allowUnpinnedLocalhostCertificate: false,
            NullLogger.Instance).Should().BeTrue();

        // Mismatch fails even if SslPolicyErrors.None.
        ServerCertificatePinning.ValidateServerCertificate(
            cert,
            SslPolicyErrors.None,
            pinnedThumbprint: new string('0', 64),
            targetHost: "localhost",
            allowUnpinnedLocalhostCertificate: true,
            NullLogger.Instance).Should().BeFalse();

        // Null certificate always fails.
        ServerCertificatePinning.ValidateServerCertificate(
            certificate: null,
            SslPolicyErrors.None,
            pinnedThumbprint: sha256Thumbprint,
            targetHost: "localhost",
            allowUnpinnedLocalhostCertificate: true,
            NullLogger.Instance).Should().BeFalse();

        // Null pinned thumbprint fails closed by default even on localhost.
        ServerCertificatePinning.ValidateServerCertificate(
            cert,
            SslPolicyErrors.RemoteCertificateChainErrors,
            pinnedThumbprint: null,
            targetHost: "localhost",
            allowUnpinnedLocalhostCertificate: false,
            NullLogger.Instance).Should().BeFalse();

        // Null pinned thumbprint allowed ONLY on localhost/loopback when explicit dev flag is enabled.
        ServerCertificatePinning.ValidateServerCertificate(
            cert,
            SslPolicyErrors.RemoteCertificateChainErrors,
            pinnedThumbprint: null,
            targetHost: "localhost",
            allowUnpinnedLocalhostCertificate: true,
            NullLogger.Instance).Should().BeTrue();

        ServerCertificatePinning.ValidateServerCertificate(
            cert,
            SslPolicyErrors.RemoteCertificateChainErrors,
            pinnedThumbprint: null,
            targetHost: "127.0.0.1",
            allowUnpinnedLocalhostCertificate: true,
            NullLogger.Instance).Should().BeTrue();

        // Non-localhost with null pinned thumbprint MUST still fail even if dev flag is true.
        ServerCertificatePinning.ValidateServerCertificate(
            cert,
            SslPolicyErrors.RemoteCertificateChainErrors,
            pinnedThumbprint: null,
            targetHost: "192.168.1.2",
            allowUnpinnedLocalhostCertificate: true,
            NullLogger.Instance).Should().BeFalse();

        // ValidateForPairing: trusted CA accepted, pre-configured pin enforced, unpinned localhost accepted only with dev flag.
        ServerCertificatePinning.ValidateForPairing(cert, SslPolicyErrors.None, null, "server.lan", false, NullLogger.Instance).Should().BeTrue();
        ServerCertificatePinning.ValidateForPairing(cert, SslPolicyErrors.RemoteCertificateChainErrors, sha256Thumbprint, "server.lan", false, NullLogger.Instance).Should().BeTrue();
        ServerCertificatePinning.ValidateForPairing(cert, SslPolicyErrors.RemoteCertificateChainErrors, null, "localhost", true, NullLogger.Instance).Should().BeTrue();
        ServerCertificatePinning.ValidateForPairing(cert, SslPolicyErrors.RemoteCertificateChainErrors, null, "localhost", false, NullLogger.Instance).Should().BeFalse();
    }

    [Fact]
    public async Task PairingCoordinatorPairsStoresEncryptedSecretClearsTokenAndSkipsRepairOnRestart()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero));
        var protector = new XorSecretProtector();
        var acl = new RecordingFileAclSetter();
        var store = new ClientConfigStore(tempDir, protector, acl);

        // Seed installer config with SERVER + TOKEN.
        await store.SaveConfigAsync(new ClientConfigFile
        {
            ServerUrl = "https://192.168.1.2:5443",
            PairingToken = "ABCD2345",
        });

        var expectedDeviceId = Guid.CreateVersion7();
        const string expectedSecret = "super-secret-device-key-value-32b";
        const string expectedThumbprint = "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789";

        string? capturedPath = null;
        string? capturedBody = null;
        var callCount = 0;

        using var handler = new StubHttpMessageHandler((req, ct) =>
        {
            callCount++;
            capturedPath = req.RequestUri!.AbsolutePath;
            capturedBody = req.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    deviceId = expectedDeviceId,
                    deviceSecret = expectedSecret,
                    serverCertThumbprint = expectedThumbprint,
                    isRePaired = false,
                    cloneDetected = false,
                }),
            };
            return Task.FromResult(resp);
        });

        using var httpClient = new HttpClient(handler);
        var pairingClient = new HttpPairingClient(httpClient);
        var identityProvider = new MachineIdentityProvider(
            new FakeMachineInfoProvider("guid-abc", "aa-bb-cc-dd-ee-11", "PC-GAME-01"));

        var options = new ClientOptions
        {
            DataDirectory = tempDir,
            ClientVersion = "1.0.0",
        };

        var coordinator = new PairingCoordinator(
            options,
            store,
            pairingClient,
            identityProvider,
            clock,
            NullLogger<PairingCoordinator>.Instance);

        var creds = await coordinator.EnsurePairedAsync(CancellationToken.None);

        callCount.Should().Be(1);
        capturedPath.Should().Be("/api/devices/pair");
        capturedBody.Should().NotBeNull();
        using (var doc = JsonDocument.Parse(capturedBody!))
        {
            doc.RootElement.GetProperty("token").GetString().Should().Be("ABCD2345");
            doc.RootElement.GetProperty("mac").GetString().Should().Be("AA:BB:CC:DD:EE:11");
            doc.RootElement.GetProperty("hostname").GetString().Should().Be("PC-GAME-01");
            doc.RootElement.GetProperty("clientVersion").GetString().Should().Be("1.0.0");
            doc.RootElement.GetProperty("machineFingerprint").GetString().Should().HaveLength(64);
        }

        creds.DeviceId.Should().Be(expectedDeviceId);
        creds.DeviceSecret.Should().Be(expectedSecret);
        creds.ServerUrl.Should().Be("https://192.168.1.2:5443");
        creds.ServerCertThumbprint.Should().Be(expectedThumbprint);

        // Verify client.json does NOT contain secret and cleared PairingToken.
        var configJson = await File.ReadAllTextAsync(store.ConfigFilePath);
        configJson.Should().NotContain(expectedSecret);
        configJson.Should().NotContain("ABCD2345");

        // Verify device.secret on disk is encrypted (NOT plaintext) and ACL restricted.
        var secretBytes = await File.ReadAllBytesAsync(store.SecretFilePath);
        secretBytes.Should().NotEqual(Encoding.UTF8.GetBytes(expectedSecret));
        acl.RestrictedPaths.Should().Contain(store.SecretFilePath);

        // Restart simulation: second EnsurePairedAsync reads from disk and does NOT call server again.
        var credsAfterRestart = await coordinator.EnsurePairedAsync(CancellationToken.None);
        callCount.Should().Be(1);
        credsAfterRestart.DeviceId.Should().Be(expectedDeviceId);
        credsAfterRestart.DeviceSecret.Should().Be(expectedSecret);
        credsAfterRestart.ServerCertThumbprint.Should().Be(expectedThumbprint);
    }

    [Fact]
    public async Task PairingCoordinatorRetriesWithBackoffOn409And429And401WithoutCrashLoop()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero));
        var store = new ClientConfigStore(tempDir, new XorSecretProtector(), new RecordingFileAclSetter());
        var expectedDeviceId = Guid.CreateVersion7();

        var attempts = 0;
        var attemptSignals = new[]
        {
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            var current = Interlocked.Increment(ref attempts);
            if (current <= attemptSignals.Length)
            {
                attemptSignals[current - 1].TrySetResult();
            }

            return current switch
            {
                1 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)),
                2 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)),
                3 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)),
                _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        deviceId = expectedDeviceId,
                        deviceSecret = "paired-after-retries-secret",
                        serverCertThumbprint = "AA11BB22",
                        isRePaired = false,
                        cloneDetected = false,
                    }),
                }),
            };
        });

        using var httpClient = new HttpClient(handler);
        var coordinator = new PairingCoordinator(
            new ClientOptions
            {
                DataDirectory = tempDir,
                ServerUrl = "https://localhost:5443",
                PairingToken = "RETRY234",
            },
            store,
            new HttpPairingClient(httpClient),
            new MachineIdentityProvider(new FakeMachineInfoProvider("guid-retry", "AA:BB:CC:DD:EE:22", "PC-RETRY")),
            clock,
            NullLogger<PairingCoordinator>.Instance);

        var pairTask = coordinator.EnsurePairedAsync(CancellationToken.None);

        // Advance FakeTimeProvider deterministically for each retry wait (never Thread.Sleep).
        foreach (var signal in attemptSignals)
        {
            await signal.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => coordinator.IsWaitingForRetry);
            clock.Advance(TimeSpan.FromSeconds(30));
        }

        var creds = await pairTask.WaitAsync(TimeSpan.FromSeconds(5));
        attempts.Should().Be(4);
        creds.DeviceId.Should().Be(expectedDeviceId);
    }

    [Theory]
    [InlineData("192.168.1.2", "https://192.168.1.2:5443")]
    [InlineData("192.168.1.2:5443", "https://192.168.1.2:5443")]
    [InlineData("https://localhost:5443/", "https://localhost:5443")]
    public void NormalizeServerUrlHandlesBareIpAndFullHttpsUrl(string input, string expected)
    {
        ClientConfigStore.NormalizeServerUrl(input).Should().Be(expected);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!predicate() && sw.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(5);
        }

        predicate().Should().BeTrue();
    }

    private sealed class FakeMachineInfoProvider(string machineGuid, string primaryMac, string hostname) : IMachineInfoProvider
    {
        public string GetMachineGuid() => machineGuid;
        public string GetPrimaryMacAddress() => primaryMac;
        public string GetHostname() => hostname;
    }

    private sealed class XorSecretProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext) => plaintext.Select(b => (byte)(b ^ 0x5A)).ToArray();
        public byte[] Unprotect(byte[] ciphertext) => ciphertext.Select(b => (byte)(b ^ 0x5A)).ToArray();
    }

    private sealed class RecordingFileAclSetter : IFileAclSetter
    {
        public List<string> RestrictedPaths { get; } = [];
        public void RestrictToSystemAndAdmins(string filePath) => RestrictedPaths.Add(filePath);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
