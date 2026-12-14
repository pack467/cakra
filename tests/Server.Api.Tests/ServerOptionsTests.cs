using FluentAssertions;
using Microsoft.Extensions.Options;
using Server.Api.Configuration;

namespace Server.Api.Tests;

public sealed class ServerOptionsTests
{
    [Fact]
    public void DefaultsMatchBlueprintSpecifications()
    {
        var options = new ServerOptions();

        options.CafeName.Should().NotBeNullOrWhiteSpace();
        options.HttpsPort.Should().Be(5443);
        options.HttpPort.Should().Be(5080);
        options.EnableHttpsRedirection.Should().BeTrue();
        options.OfflinePolicy.Should().Be(OfflinePolicy.GraceThenLock);
        options.RecoveryWindowMinutes.Should().Be(3);
        options.OfflineGraceMinutes.Should().Be(10);
        options.AutoMigrate.Should().BeTrue();
        options.SeedDefaultData.Should().BeTrue();

        IValidateOptions<ServerOptions> validator = new ServerOptionsValidator();
        validator.Validate(null, options).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData("", 5443, 5080, 3, 10)]
    [InlineData("   ", 5443, 5080, 3, 10)]
    [InlineData("Cakra Net", 0, 5080, 3, 10)]
    [InlineData("Cakra Net", 65536, 5080, 3, 10)]
    [InlineData("Cakra Net", 5443, 0, 3, 10)]
    [InlineData("Cakra Net", 5443, 5443, 3, 10)]
    [InlineData("Cakra Net", 5443, 5080, 0, 10)]
    [InlineData("Cakra Net", 5443, 5080, 61, 10)]
    [InlineData("Cakra Net", 5443, 5080, 3, -1)]
    [InlineData("Cakra Net", 5443, 5080, 3, 1441)]
    public void InvalidServerOptionsFailValidation(
        string cafeName,
        int httpsPort,
        int httpPort,
        int recoveryMinutes,
        int offlineGraceMinutes)
    {
        var options = new ServerOptions
        {
            CafeName = cafeName,
            HttpsPort = httpsPort,
            HttpPort = httpPort,
            RecoveryWindowMinutes = recoveryMinutes,
            OfflineGraceMinutes = offlineGraceMinutes,
        };

        IValidateOptions<ServerOptions> validator = new ServerOptionsValidator();
        validator.Validate(null, options).Failed.Should().BeTrue();
    }

    [Fact]
    public void ResolveLogDirectoryUsesOverrideOrDefaultProgramDataBillingLogs()
    {
        var overridden = new ServerOptions { LogDirectory = @"C:\custom\logs" };
        overridden.ResolveLogDirectory().Should().Be(@"C:\custom\logs");

        var defaults = new ServerOptions();
        var resolved = defaults.ResolveLogDirectory();
        resolved.Should().EndWith(Path.Combine("Billing", "logs"));
    }
}
