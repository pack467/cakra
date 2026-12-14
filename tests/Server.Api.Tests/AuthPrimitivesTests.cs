using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Auth;
using Server.Core.Auth;
using Shared;

namespace Server.Api.Tests;

public sealed class AuthPrimitivesTests
{
    [Fact]
    public void PasswordHashingServiceHashesWithRandomSaltAndVerifiesCorrectly()
    {
        var hasher = new PasswordHashingService();
        var user = new User { Username = "owner", Role = UserRole.Owner };

        var hash1 = hasher.HashPassword(user, "SangatRahasia!123");
        var hash2 = hasher.HashPassword(user, "SangatRahasia!123");

        hash1.Should().NotBeNullOrWhiteSpace();
        hash1.Should().NotContain("SangatRahasia!123");
        hash1.Should().NotBe(hash2, "setiap hash harus memakai salt acak berbeda");

        hasher.VerifyPassword(user, hash1, "SangatRahasia!123")
            .Should().Be(PasswordVerificationStatus.Success);
        hasher.VerifyPassword(user, hash1, "SalahPassword!123")
            .Should().Be(PasswordVerificationStatus.Failed);

        // Dummy verification for timing mitigation must not throw.
        FluentActions.Invoking(() => hasher.VerifyDummyPassword("ApaSaja!123"))
            .Should().NotThrow();
    }

    // Official RFC 6238 Appendix B SHA-1 test vectors (seed = ASCII "12345678901234567890").
    [Theory]
    [InlineData(59L, "94287082", "287082")]
    [InlineData(1_111_111_109L, "07081804", "081804")]
    [InlineData(1_111_111_111L, "14050471", "050471")]
    [InlineData(1_234_567_890L, "89005924", "005924")]
    [InlineData(2_000_000_000L, "69279037", "279037")]
    [InlineData(20_000_000_000L, "65353130", "353130")]
    public void TotpServiceMatchesOfficialRfc6238Sha1TestVectors(
        long unixSeconds,
        string expectedEightDigits,
        string expectedSixDigits)
    {
        var service = new TotpService();
        var seedBytes = Encoding.ASCII.GetBytes("12345678901234567890");
        var base32Seed = TotpService.EncodeBase32(seedBytes);
        var timestamp = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        var step = service.GetTimeStep(timestamp);

        service.ComputeCode(seedBytes, step, digits: 8).Should().Be(expectedEightDigits);
        service.ComputeCode(seedBytes, step, digits: 6).Should().Be(expectedSixDigits);
        service.ComputeCodeBase32(base32Seed, timestamp, digits: 6).Should().Be(expectedSixDigits);
    }

    [Fact]
    public void TotpServiceEnforcesPlusMinusOneStepWindowAndPreventsReplay()
    {
        var service = new TotpService();
        var secret = service.GenerateSecretBase32();
        var now = new DateTimeOffset(2026, 12, 14, 14, 0, 15, TimeSpan.Zero);
        var currentStep = service.GetTimeStep(now);

        var codePrev2 = service.ComputeCodeBase32(secret, now.AddSeconds(-60));
        var codePrev1 = service.ComputeCodeBase32(secret, now.AddSeconds(-30));
        var codeCurrent = service.ComputeCodeBase32(secret, now);
        var codeNext1 = service.ComputeCodeBase32(secret, now.AddSeconds(30));
        var codeNext2 = service.ComputeCodeBase32(secret, now.AddSeconds(60));

        // ±1 step accepted; ±2 step rejected.
        service.VerifyCode(secret, codePrev2, now, lastUsedTimeStep: null).Outcome.Should().Be(TotpVerificationOutcome.Invalid);
        service.VerifyCode(secret, codeNext2, now, lastUsedTimeStep: null).Outcome.Should().Be(TotpVerificationOutcome.Invalid);
        service.VerifyCode(secret, "12345", now, lastUsedTimeStep: null).Outcome.Should().Be(TotpVerificationOutcome.Invalid);
        service.VerifyCode(secret, "abcdef", now, lastUsedTimeStep: null).Outcome.Should().Be(TotpVerificationOutcome.Invalid);

        var prev1Result = service.VerifyCode(secret, codePrev1, now, lastUsedTimeStep: null);
        prev1Result.Outcome.Should().Be(TotpVerificationOutcome.Valid);
        prev1Result.MatchedTimeStep.Should().Be(currentStep - 1);

        // Same code at same step cannot be replayed.
        var replayPrev1 = service.VerifyCode(secret, codePrev1, now, lastUsedTimeStep: prev1Result.MatchedTimeStep);
        replayPrev1.Outcome.Should().Be(TotpVerificationOutcome.Replayed);

        // Advancing to current step succeeds, then current AND older step are both blocked from replay.
        var currentResult = service.VerifyCode(secret, codeCurrent, now, lastUsedTimeStep: prev1Result.MatchedTimeStep);
        currentResult.Outcome.Should().Be(TotpVerificationOutcome.Valid);
        currentResult.MatchedTimeStep.Should().Be(currentStep);

        service.VerifyCode(secret, codeCurrent, now, lastUsedTimeStep: currentResult.MatchedTimeStep)
            .Outcome.Should().Be(TotpVerificationOutcome.Replayed);
        service.VerifyCode(secret, codePrev1, now, lastUsedTimeStep: currentResult.MatchedTimeStep)
            .Outcome.Should().Be(TotpVerificationOutcome.Replayed);

        // Next step (+1) still succeeds if not yet used.
        var next1Result = service.VerifyCode(secret, codeNext1, now, lastUsedTimeStep: currentResult.MatchedTimeStep);
        next1Result.Outcome.Should().Be(TotpVerificationOutcome.Valid);
        next1Result.MatchedTimeStep.Should().Be(currentStep + 1);
    }

    [Fact]
    public void TotpServiceBuildsStandardOtpAuthUriAndRoundTripsBase32()
    {
        var service = new TotpService();
        var secret = service.GenerateSecretBase32();

        var decoded = TotpService.DecodeBase32(secret);
        decoded.Length.Should().Be(20);
        TotpService.EncodeBase32(decoded).Should().Be(secret);

        var uri = service.BuildOtpAuthUri("Cakra Net", "owner", secret);
        uri.Should().StartWith("otpauth://totp/");
        uri.Should().Contain($"secret={secret}");
        uri.Should().Contain("issuer=Cakra%20Net");
        uri.Should().Contain("digits=6");
        uri.Should().Contain("period=30");
    }

    [Fact]
    public void LoginLockoutPolicyLocksAtFifthAttemptForFifteenMinutesUsingFakeTimeProvider()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 14, 0, 0, TimeSpan.Zero));
        var user = new User { Username = "operator1", Role = UserRole.Operator };

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var justLocked = LoginLockoutPolicy.RecordFailedAttempt(user, clock.GetUtcNow());
            justLocked.Should().BeFalse($"percobaan ke-{attempt} belum boleh mengunci akun");
            user.FailedAttempts.Should().Be(attempt);
            user.LockedUntil.Should().BeNull();
            LoginLockoutPolicy.IsLockedOut(user, clock.GetUtcNow()).Should().BeFalse();
        }

        // Exact 5th attempt triggers 15-minute lockout.
        var fifthLocked = LoginLockoutPolicy.RecordFailedAttempt(user, clock.GetUtcNow());
        fifthLocked.Should().BeTrue();
        user.FailedAttempts.Should().Be(5);
        user.LockedUntil.Should().Be(clock.GetUtcNow().AddMinutes(15));
        LoginLockoutPolicy.IsLockedOut(user, clock.GetUtcNow()).Should().BeTrue();

        // Still locked 14m59s later.
        clock.Advance(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(59));
        LoginLockoutPolicy.IsLockedOut(user, clock.GetUtcNow()).Should().BeTrue();
        LoginLockoutPolicy.GetRemainingLockoutSeconds(user, clock.GetUtcNow()).Should().Be(1);

        // Unlocked at exact 15m00s.
        clock.Advance(TimeSpan.FromSeconds(1));
        LoginLockoutPolicy.IsLockedOut(user, clock.GetUtcNow()).Should().BeFalse();
        LoginLockoutPolicy.GetRemainingLockoutSeconds(user, clock.GetUtcNow()).Should().Be(0);

        // Next failure after expiry restarts counter at 1 instead of immediately re-locking.
        var afterExpiryLocked = LoginLockoutPolicy.RecordFailedAttempt(user, clock.GetUtcNow());
        afterExpiryLocked.Should().BeFalse();
        user.FailedAttempts.Should().Be(1);
        user.LockedUntil.Should().BeNull();

        // Successful login resets counter and lockout.
        LoginLockoutPolicy.ResetOnSuccess(user);
        user.FailedAttempts.Should().Be(0);
        user.LockedUntil.Should().BeNull();
    }
}
