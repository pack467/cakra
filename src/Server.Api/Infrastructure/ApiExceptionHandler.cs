using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Server.Api.Modules.Pricing;
using Server.Data;

namespace Server.Api.Infrastructure;

public sealed partial class ApiExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService problemDetailsService;
    private readonly IHostEnvironment environment;
    private readonly ILogger<ApiExceptionHandler> logger;

    public ApiExceptionHandler(
        IProblemDetailsService problemDetailsService,
        IHostEnvironment environment,
        ILogger<ApiExceptionHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(problemDetailsService);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(logger);

        this.problemDetailsService = problemDetailsService;
        this.environment = environment;
        this.logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is ValidationException validationException)
        {
            var errors = validationException.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            var validationProblem = new HttpValidationProblemDetails(errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "One or more validation errors occurred.",
                Instance = httpContext.Request.Path,
            };

            return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                Exception = exception,
                ProblemDetails = validationProblem,
            }).ConfigureAwait(false);
        }

        var (statusCode, title, detail) = MapException(exception);
        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            LogUnhandledException(exception, httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = statusCode;
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path,
        };

        if (exception is PricingTariffUnavailableException tariffEx)
        {
            problem.Extensions["code"] = "pricing_rule_missing_for_pc_class";
            problem.Extensions["pcClass"] = tariffEx.PcClass.ToString();
        }

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = problem,
        }).ConfigureAwait(false);
    }

    private (int StatusCode, string Title, string Detail) MapException(Exception exception) =>
        exception switch
        {
            BadHttpRequestException badHttp => (
                badHttp.StatusCode,
                "Invalid HTTP request payload.",
                badHttp.InnerException is JsonException jsonEx ? jsonEx.Message : badHttp.Message),

            JsonException jsonEx => (
                StatusCodes.Status400BadRequest,
                "Invalid JSON payload.",
                jsonEx.Message),

            ArgumentException argEx => (
                StatusCodes.Status400BadRequest,
                "Invalid request parameter.",
                argEx.Message),

            AppendOnlyViolationException appendEx => (
                StatusCodes.Status409Conflict,
                "Append-only resource cannot be modified or deleted.",
                appendEx.Message),

            DbUpdateConcurrencyException => (
                StatusCodes.Status409Conflict,
                "Concurrency conflict.",
                "The resource was modified by another request. Please reload and retry."),

            PricingTariffUnavailableException tariffEx => (
                StatusCodes.Status422UnprocessableEntity,
                "Pricing tariff unavailable.",
                tariffEx.Message),

            InvalidOperationException invalidOp when IsMissingPricingRateError(invalidOp) => (
                StatusCodes.Status422UnprocessableEntity,
                "Pricing tariff unavailable.",
                invalidOp.Message),

            _ => (
                StatusCodes.Status500InternalServerError,
                "An unexpected error occurred.",
                environment.IsDevelopment()
                    ? exception.Message
                    : "An internal server error occurred. Please check server logs."),
        };

    private static bool IsMissingPricingRateError(InvalidOperationException exception) =>
        string.Equals(exception.Source, "Server.Pricing", StringComparison.Ordinal)
        || exception.Message.Contains("No hourly rate is configured", StringComparison.OrdinalIgnoreCase);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception during {Method} {Path}.")]
    private partial void LogUnhandledException(Exception exception, string method, string path);
}
