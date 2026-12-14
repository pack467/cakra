using System.Globalization;
using System.Net;
using FluentValidation;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Serilog;
using Server.Api.Configuration;
using Server.Api.Endpoints;
using Server.Api.Infrastructure;
using Server.Api.Modules;
using Server.Api.Modules.Auth;
using Server.Api.Modules.Sessions;
using Server.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService();

var serverOptions = builder.Configuration
    .GetSection(ServerOptions.SectionName)
    .Get<ServerOptions>() ?? new ServerOptions();

builder.Host.UseSerilog((context, _, loggerConfig) =>
{
    var opts = context.Configuration
        .GetSection(ServerOptions.SectionName)
        .Get<ServerOptions>() ?? new ServerOptions();

    loggerConfig
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture);

    if (opts.EnableFileLogging)
    {
        var logDirectory = opts.ResolveLogDirectory();
        Directory.CreateDirectory(logDirectory);
        loggerConfig.WriteTo.File(
            path: Path.Combine(logDirectory, "billing-.log"),
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 14,
            shared: true);
    }
});

if (serverOptions.ConfigureKestrelEndpoints
    && string.IsNullOrWhiteSpace(builder.Configuration["ASPNETCORE_URLS"])
    && string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
{
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        kestrel.Listen(IPAddress.Any, serverOptions.HttpPort);
        kestrel.Listen(IPAddress.Any, serverOptions.HttpsPort, listenOptions => listenOptions.UseHttps());
    });
}

builder.Services
    .AddOptions<ServerOptions>()
    .BindConfiguration(ServerOptions.SectionName)
    .ValidateOnStart();

builder.Services.AddSingleton<IValidateOptions<ServerOptions>, ServerOptionsValidator>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ServerUptime>();
builder.Services.AddScoped<DatabaseStartupInitializer>();

builder.Services.AddBillingData(builder.Configuration);
builder.Services.AddBillingModules();
builder.Services.AddBillingDataProtection(serverOptions);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddValidatorsFromAssemblyContaining<Program>();

builder.Services.Configure<HttpsRedirectionOptions>(options =>
{
    options.HttpsPort = serverOptions.HttpsPort;
    options.RedirectStatusCode = StatusCodes.Status307TemporaryRedirect;
});

builder.Services
    .AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddOpenApi();
}

var app = builder.Build();

// Capture server boot timestamp immediately rather than lazily on the first HTTP request.
_ = app.Services.GetRequiredService<ServerUptime>();

await using (var scope = app.Services.CreateAsyncScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseStartupInitializer>();
    await initializer.InitializeAsync().ConfigureAwait(false);

    var recoveryService = scope.ServiceProvider.GetRequiredService<ISessionRecoveryService>();
    await recoveryService.MarkActiveSessionsRecoveringOnStartupAsync().ConfigureAwait(false);
}

app.UseExceptionHandler();

if (serverOptions.EnableHttpsRedirection)
{
    app.UseHttpsRedirection();
}

app.UseSerilogRequestLogging();

var webRoot = ResolveWebRootPath(app.Environment);
if (webRoot is not null)
{
    var fileProvider = new PhysicalFileProvider(webRoot);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });
}

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<SetupRequiredMiddleware>();
app.UseAuthorization();
app.UseMiddleware<ApiAntiforgeryMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "Cakra Billing API v1");
        options.RoutePrefix = "swagger";
    });
}

app.MapSystemEndpoints();
app.MapBillingModules();

if (webRoot is not null)
{
    app.MapFallback("{*path:nonfile}", async context =>
    {
        if (IsReservedNonSpaPath(context.Request.Path))
        {
            await WriteNotFoundProblemAsync(context).ConfigureAwait(false);
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(Path.Combine(webRoot, "index.html"), context.RequestAborted).ConfigureAwait(false);
    }).ExcludeFromDescription();
}
else
{
    app.MapFallback("{*path}", WriteNotFoundProblemAsync).ExcludeFromDescription();
}

await app.RunAsync().ConfigureAwait(false);

static string? ResolveWebRootPath(IWebHostEnvironment environment)
{
    if (!string.IsNullOrWhiteSpace(environment.WebRootPath)
        && File.Exists(Path.Combine(environment.WebRootPath, "index.html")))
    {
        return environment.WebRootPath;
    }

    var outputWebRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
    if (File.Exists(Path.Combine(outputWebRoot, "index.html")))
    {
        return outputWebRoot;
    }

    return null;
}

static bool IsReservedNonSpaPath(PathString path) =>
    path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase);

static async Task WriteNotFoundProblemAsync(HttpContext context)
{
    context.Response.StatusCode = StatusCodes.Status404NotFound;
    var problemService = context.RequestServices.GetRequiredService<IProblemDetailsService>();
    await problemService.WriteAsync(new ProblemDetailsContext
    {
        HttpContext = context,
        ProblemDetails = new ProblemDetails
        {
            Status = StatusCodes.Status404NotFound,
            Title = "Resource not found.",
            Instance = context.Request.Path,
        },
    }).ConfigureAwait(false);
}

public partial class Program;
