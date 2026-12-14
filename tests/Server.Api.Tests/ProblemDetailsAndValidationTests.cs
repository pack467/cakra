using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Server.Api.Infrastructure;
using Server.Core.Devices;
using Server.Data;
using Server.Pricing;
using Shared;
using Shared.Protocol;

namespace Server.Api.Tests;

public sealed class ProblemDetailsAndValidationTests
{
    private sealed record SampleMoneyRequest(string Label, Money Amount);

    private sealed class SampleMoneyRequestValidator : AbstractValidator<SampleMoneyRequest>
    {
        public SampleMoneyRequestValidator()
        {
            RuleFor(x => x.Label).NotEmpty();
            RuleFor(x => x.Amount.Rupiah).GreaterThan(0).WithMessage("Amount must be positive.");
        }
    }

    [Fact]
    public async Task MapsDomainValidationPricingAndConcurrencyExceptionsToProblemDetails()
    {
        using var app = await CreateTestAppAsync(Environments.Production);
        using var client = app.GetTestClient();

        // 1. FluentValidation.ValidationException -> 400 ValidationProblemDetails
        var valRes = await client.GetAsync("/test/throw/validation");
        valRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var valJson = JsonDocument.Parse(await valRes.Content.ReadAsStringAsync());
        valJson.RootElement.GetProperty("errors").GetProperty("Amount").GetArrayLength().Should().Be(1);

        // 2. PowerCommandPolicy invalid DelaySeconds (ArgumentOutOfRangeException) -> 400
        var delayRes = await client.GetAsync("/test/throw/delay");
        delayRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var delayJson = JsonDocument.Parse(await delayRes.Content.ReadAsStringAsync());
        delayJson.RootElement.GetProperty("status").GetInt32().Should().Be(400);

        // 3. Missing PC class rate (Console) from PricingEngine -> 422 (NOT 500)
        var pricingRes = await client.GetAsync("/test/throw/missing-rate");
        pricingRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var pricingJson = JsonDocument.Parse(await pricingRes.Content.ReadAsStringAsync());
        pricingJson.RootElement.GetProperty("status").GetInt32().Should().Be(422);
        pricingJson.RootElement.GetProperty("detail").GetString().Should().Contain("Console");

        // 4. AppendOnlyViolationException -> 409 Conflict
        var appendRes = await client.GetAsync("/test/throw/append-only");
        appendRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 5. DbUpdateConcurrencyException -> 409 Conflict
        var concRes = await client.GetAsync("/test/throw/concurrency");
        concRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 6. Unexpected exception in Production -> 500 without leaking internal message
        var errRes = await client.GetAsync("/test/throw/unexpected");
        errRes.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var errBody = await errRes.Content.ReadAsStringAsync();
        errBody.Should().NotContain("SECRET-INTERNAL-DETAIL");
    }

    [Fact]
    public async Task ValidationFilterAndMoneyJsonRejectInvalidPayloadsWith400AndRoundTripValidMoney()
    {
        using var app = await CreateTestAppAsync(Environments.Production);
        using var client = app.GetTestClient();

        // Valid integer Money payload passes validation and round-trips as integer JSON.
        using var validContent = new StringContent("""{"label":"TopUp","amount":12500}""", Encoding.UTF8, "application/json");
        var okRes = await client.PostAsync("/test/money", validContent);
        okRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var okBody = await okRes.Content.ReadAsStringAsync();
        using var okDoc = JsonDocument.Parse(okBody);
        okDoc.RootElement.GetProperty("amount").GetInt64().Should().Be(12_500);

        // Invalid DTO (Amount <= 0, empty Label) rejected by ValidationFilter -> 400.
        using var badRuleContent = new StringContent("""{"label":"","amount":0}""", Encoding.UTF8, "application/json");
        var badRuleRes = await client.PostAsync("/test/money", badRuleContent);
        badRuleRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var badRuleDoc = JsonDocument.Parse(await badRuleRes.Content.ReadAsStringAsync());
        badRuleDoc.RootElement.GetProperty("errors").TryGetProperty("Label", out _).Should().BeTrue();

        // Invalid Money JSON formats (object, string, decimal, null) -> 400 (never silently 0, never 500).
        foreach (var invalidPayload in new[]
        {
            """{"label":"TopUp","amount":{"rupiah":12500}}""",
            """{"label":"TopUp","amount":"12500"}""",
            """{"label":"TopUp","amount":12.5}""",
            """{"label":"TopUp","amount":null}""",
        })
        {
            using var content = new StringContent(invalidPayload, Encoding.UTF8, "application/json");
            var res = await client.PostAsync("/test/money", content);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"payload {invalidPayload} harus ditolak dengan 400");
        }
    }

    private static async Task<WebApplication> CreateTestAppAsync(string environmentName)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environmentName,
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddSingleton<IValidator<SampleMoneyRequest>, SampleMoneyRequestValidator>();

        var app = builder.Build();
        app.UseExceptionHandler();

        app.MapGet("/test/throw/validation", IResult () =>
            throw new ValidationException([new ValidationFailure("Amount", "Must be positive")]));

        app.MapGet("/test/throw/delay", () =>
        {
            PowerCommandPolicy.EnsureValid(new Shutdown(Guid.CreateVersion7(), DateTimeOffset.UnixEpoch, -5));
            return Results.Ok();
        });

        app.MapGet("/test/throw/missing-rate", () =>
        {
            var engine = new PricingEngine();
            var ctx = new PricingContext(PcClass.Console, [new HourlyRate(1, 0, PcClass.Regular, Money.FromRupiah(5_000))]);
            _ = engine.Estimate(ctx, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(1));
            return Results.Ok();
        });

        app.MapGet("/test/throw/append-only", IResult () =>
            throw new AppendOnlyViolationException("LedgerEntry is append-only."));

        app.MapGet("/test/throw/concurrency", IResult () =>
            throw new DbUpdateConcurrencyException("Concurrent update detected."));

        app.MapGet("/test/throw/unexpected", IResult () =>
            throw new IOException("SECRET-INTERNAL-DETAIL"));

        app.MapPost("/test/money", (SampleMoneyRequest req) => Results.Ok(req))
            .WithValidation<SampleMoneyRequest>();

        await app.StartAsync();
        return app;
    }
}
