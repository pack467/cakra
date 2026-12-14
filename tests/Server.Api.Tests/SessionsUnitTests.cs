using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Members;
using Server.Api.Modules.Sessions;
using Server.Core.Sessions;
using Shared;

namespace Server.Api.Tests;

public sealed class SessionsUnitTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public void MemberPinRateLimiterBlocksSixthFailureWithinOneMinuteAndUnblocksAfterWindow()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 2, 0, 0, TimeSpan.Zero));
        var limiter = new MemberPinRateLimiter(clock);
        var deviceA = Guid.CreateVersion7();
        var deviceB = Guid.CreateVersion7();

        for (var i = 1; i <= 5; i++)
        {
            limiter.IsRateLimited(deviceA).Should().BeFalse();
            limiter.RecordFailure(deviceA).Should().Be(i);
        }

        // 6th attempt within 1 minute is rate-limited on deviceA, unaffected on deviceB.
        limiter.IsRateLimited(deviceA).Should().BeTrue();
        limiter.IsRateLimited(deviceB).Should().BeFalse();

        // Still blocked at 59 seconds, unblocked at 60 seconds.
        clock.Advance(TimeSpan.FromSeconds(59));
        limiter.IsRateLimited(deviceA).Should().BeTrue();

        clock.Advance(TimeSpan.FromSeconds(1));
        limiter.IsRateLimited(deviceA).Should().BeFalse();

        // Reset clears recorded failures immediately.
        limiter.RecordFailure(deviceA);
        limiter.Reset(deviceA);
        limiter.IsRateLimited(deviceA).Should().BeFalse();
    }

    [Fact]
    public void SessionAndMemberDtosRoundTripMoneyAsIntegerJsonAndRejectInvalidFormats()
    {
        var startReq = new StartSessionRequest(
            Guid.CreateVersion7(),
            SessionType.PrepaidGuest,
            PrepaidAmount: Money.FromRupiah(15_000));
        var startJson = JsonSerializer.Serialize(startReq, WebJson);
        startJson.Should().Contain("\"prepaidAmount\":15000");
        var startParsed = JsonSerializer.Deserialize<StartSessionRequest>(startJson, WebJson);
        startParsed!.PrepaidAmount.Should().Be(Money.FromRupiah(15_000));

        var extendReq = new ExtendSessionRequest(AdditionalAmount: Money.FromRupiah(5_000));
        var extendJson = JsonSerializer.Serialize(extendReq, WebJson);
        extendJson.Should().Contain("\"additionalAmount\":5000");
        JsonSerializer.Deserialize<ExtendSessionRequest>(extendJson, WebJson)!.AdditionalAmount.Should().Be(Money.FromRupiah(5_000));

        var topUpReq = new TopUpWalletRequest(Money.FromRupiah(50_000), "cash");
        var topUpJson = JsonSerializer.Serialize(topUpReq, WebJson);
        topUpJson.Should().Contain("\"amount\":50000");
        JsonSerializer.Deserialize<TopUpWalletRequest>(topUpJson, WebJson)!.Amount.Should().Be(Money.FromRupiah(50_000));

        // Non-integer Money payloads must throw JsonException (never silently become 0).
        var invalidPayloads = new[]
        {
            """{"deviceId":"01900000-0000-7000-8000-000000000001","type":"PrepaidGuest","prepaidAmount":"5000"}""",
            """{"deviceId":"01900000-0000-7000-8000-000000000001","type":"PrepaidGuest","prepaidAmount":5000.5}""",
            """{"deviceId":"01900000-0000-7000-8000-000000000001","type":"PrepaidGuest","prepaidAmount":{"rupiah":5000}}""",
        };

        foreach (var bad in invalidPayloads)
        {
            var act = () => JsonSerializer.Deserialize<StartSessionRequest>(bad, WebJson);
            act.Should().Throw<JsonException>();
        }
    }
}
