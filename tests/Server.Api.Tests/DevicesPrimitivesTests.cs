using FluentAssertions;
using Server.Api.Modules.Devices;

namespace Server.Api.Tests;

public sealed class DevicesPrimitivesTests
{
    [Fact]
    public void PairingCodeGeneratorProducesUnambiguousCodesAndValidatesFormat()
    {
        var generated = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 64; i++)
        {
            var code = PairingCodeGenerator.GenerateCode();
            code.Should().HaveLength(8);
            code.Should().NotContainAny("0", "O", "1", "I", "o", "i", "l");
            PairingCodeGenerator.IsValidFormat(code).Should().BeTrue();
            generated.Add(code);
        }

        generated.Count.Should().BeGreaterThan(60, "kode pairing acak harus memiliki entropi tinggi");

        PairingCodeGenerator.GenerateCode(6).Should().HaveLength(6);
        PairingCodeGenerator.NormalizeCode(" abcd-2345 ").Should().Be("ABCD2345");
        PairingCodeGenerator.IsValidFormat(" abcd-2345 ").Should().BeTrue();

        PairingCodeGenerator.IsValidFormat("ABCD0123").Should().BeFalse("karakter ambigu 0/1 harus ditolak");
        PairingCodeGenerator.IsValidFormat("ABCDO234").Should().BeFalse("karakter ambigu O harus ditolak");
        PairingCodeGenerator.IsValidFormat("ABCDI234").Should().BeFalse("karakter ambigu I harus ditolak");
        PairingCodeGenerator.IsValidFormat("ABC23").Should().BeFalse("kurang dari 6 karakter");
        PairingCodeGenerator.IsValidFormat("ABCD23456").Should().BeFalse("lebih dari 8 karakter");
        PairingCodeGenerator.IsValidFormat(null).Should().BeFalse();

        FluentActions.Invoking(() => PairingCodeGenerator.GenerateCode(5)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => PairingCodeGenerator.GenerateCode(9)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void DeviceSecretCryptoGenerates32ByteBase64UrlSecretsAndVerifiesSha256ConstantTime()
    {
        var secret1 = DeviceSecretCrypto.GenerateDeviceSecret();
        var secret2 = DeviceSecretCrypto.GenerateDeviceSecret();

        secret1.Should().HaveLength(43, "32 byte Base64Url tanpa padding menghasilkan 43 karakter");
        secret1.Should().NotContain(":");
        secret1.Should().NotContain("+");
        secret1.Should().NotContain("/");
        secret1.Should().NotContain("=");
        secret1.Should().NotBe(secret2);

        var hash = DeviceSecretCrypto.ComputeSha256Hex(secret1);
        hash.Should().HaveLength(64);
        hash.Should().NotContain(secret1);

        DeviceSecretCrypto.VerifySha256Hex(secret1, hash).Should().BeTrue();
        DeviceSecretCrypto.VerifySha256Hex(secret2, hash).Should().BeFalse();
        DeviceSecretCrypto.VerifySha256Hex(secret1, "not-valid-hex").Should().BeFalse();
        DeviceSecretCrypto.VerifySha256Hex(null, hash).Should().BeFalse();
        DeviceSecretCrypto.VerifySha256Hex(secret1, null).Should().BeFalse();
    }

    [Theory]
    [InlineData("aa:bb:cc:dd:ee:01", "AA:BB:CC:DD:EE:01")]
    [InlineData("AA-BB-CC-DD-EE-02", "AA:BB:CC:DD:EE:02")]
    [InlineData("  aabbccddeeff  ", "AA:BB:CC:DD:EE:FF")]
    [InlineData("12:34:56:78:9a:BC", "12:34:56:78:9A:BC")]
    public void MacAddressNormalizerCanonicalizesValidInputs(string raw, string expected)
    {
        MacAddressNormalizer.TryNormalize(raw, out var normalized).Should().BeTrue();
        normalized.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("AA:BB:CC:DD:EE")]
    [InlineData("AA:BB:CC:DD:EE:GG")]
    [InlineData("00:00:00:00:00:00")]
    [InlineData("FF:FF:FF:FF:FF:FF")]
    [InlineData("ff-ff-ff-ff-ff-ff")]
    public void MacAddressNormalizerRejectsInvalidZeroAndBroadcastAddresses(string? raw)
    {
        MacAddressNormalizer.TryNormalize(raw, out var normalized).Should().BeFalse();
        normalized.Should().BeEmpty();
    }

    [Fact]
    public void DeviceAuthHeaderParserParsesValidHeaderAndRejectsMalformedValues()
    {
        var deviceId = Guid.CreateVersion7();
        var secret = DeviceSecretCrypto.GenerateDeviceSecret();

        DeviceAuthHeaderParser.TryParse($"Device {deviceId:D}:{secret}", out var parsedId, out var parsedSecret)
            .Should().BeTrue();
        parsedId.Should().Be(deviceId);
        parsedSecret.Should().Be(secret);

        // Case-insensitive scheme per RFC 9110.
        DeviceAuthHeaderParser.TryParse($"device {deviceId:D}:{secret}", out var parsedLowerId, out var parsedLowerSecret)
            .Should().BeTrue();
        parsedLowerId.Should().Be(deviceId);
        parsedLowerSecret.Should().Be(secret);

        DeviceAuthHeaderParser.TryParse(null, out _, out _).Should().BeFalse();
        DeviceAuthHeaderParser.TryParse("", out _, out _).Should().BeFalse();
        DeviceAuthHeaderParser.TryParse($"Bearer {deviceId:D}:{secret}", out _, out _).Should().BeFalse();
        DeviceAuthHeaderParser.TryParse($"Device {Guid.Empty:D}:{secret}", out _, out _).Should().BeFalse();
        DeviceAuthHeaderParser.TryParse("Device not-a-guid:secret", out _, out _).Should().BeFalse();
        DeviceAuthHeaderParser.TryParse($"Device {deviceId:D}:", out _, out _).Should().BeFalse();
        DeviceAuthHeaderParser.TryParse($"Device {deviceId:D}:sec:ret", out _, out _).Should().BeFalse();
        DeviceAuthHeaderParser.TryParse($"Device {deviceId:D}:sec ret", out _, out _).Should().BeFalse();
    }
}
