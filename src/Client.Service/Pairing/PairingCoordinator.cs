using System.Net;
using Client.Service.Configuration;
using Client.Service.Security;
using Microsoft.Extensions.Logging;

namespace Client.Service.Pairing;

public sealed record PairedDeviceCredentials(
    Guid DeviceId,
    string DeviceSecret,
    string ServerUrl,
    string? ServerCertThumbprint,
    MachineIdentity Identity);

public sealed partial class PairingCoordinator
{
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
    ];

    private readonly ClientOptions options;
    private readonly ClientConfigStore store;
    private readonly IPairingClient pairingClient;
    private readonly MachineIdentityProvider identityProvider;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<PairingCoordinator> logger;

    private volatile bool isWaitingForRetry;

    public PairingCoordinator(
        ClientOptions options,
        ClientConfigStore store,
        IPairingClient pairingClient,
        MachineIdentityProvider identityProvider,
        TimeProvider timeProvider,
        ILogger<PairingCoordinator> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(pairingClient);
        ArgumentNullException.ThrowIfNull(identityProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.options = options;
        this.store = store;
        this.pairingClient = pairingClient;
        this.identityProvider = identityProvider;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public bool IsWaitingForRetry => isWaitingForRetry;

    public async Task<PairedDeviceCredentials> EnsurePairedAsync(CancellationToken cancellationToken)
    {
        var identity = identityProvider.GetIdentity();
        var config = await store.LoadConfigAsync(cancellationToken).ConfigureAwait(false);
        var existingSecret = await store.TryLoadSecretAsync(cancellationToken).ConfigureAwait(false);

        var effectiveServerUrl = ResolveServerUrl(options.ServerUrl, config.ServerUrl);
        if (config.DeviceId.HasValue
            && config.DeviceId.Value != Guid.Empty
            && !string.IsNullOrWhiteSpace(existingSecret)
            && !string.IsNullOrWhiteSpace(effectiveServerUrl))
        {
            LogUsingStoredCredentials(logger, config.DeviceId.Value, effectiveServerUrl);
            return new PairedDeviceCredentials(
                config.DeviceId.Value,
                existingSecret,
                effectiveServerUrl,
                config.ServerCertThumbprint ?? options.ServerCertThumbprint,
                identity);
        }

        var attempt = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            config = await store.LoadConfigAsync(cancellationToken).ConfigureAwait(false);
            effectiveServerUrl = ResolveServerUrl(options.ServerUrl, config.ServerUrl);
            var effectiveToken = !string.IsNullOrWhiteSpace(options.PairingToken)
                ? options.PairingToken.Trim()
                : config.PairingToken?.Trim();

            if (string.IsNullOrWhiteSpace(effectiveServerUrl) || string.IsNullOrWhiteSpace(effectiveToken))
            {
                var delay = GetRetryDelay(attempt++);
                LogMissingPairingInputs(logger, delay.TotalSeconds);
                await WaitRetryDelayAsync(delay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var request = new PairRequest(
                Token: effectiveToken,
                Mac: identity.MacAddress,
                Hostname: identity.Hostname,
                ClientVersion: options.ClientVersion,
                MachineFingerprint: identity.MachineFingerprint);

            var result = await pairingClient
                .PairAsync(new Uri(effectiveServerUrl), request, cancellationToken)
                .ConfigureAwait(false);

            if (result.IsSuccess && result.Response is not null)
            {
                var paired = result.Response;
                await store.SaveSecretAsync(paired.DeviceSecret, cancellationToken).ConfigureAwait(false);

                config.ServerUrl = effectiveServerUrl;
                config.DeviceId = paired.DeviceId;
                config.ServerCertThumbprint = string.IsNullOrWhiteSpace(paired.ServerCertThumbprint)
                    ? options.ServerCertThumbprint
                    : ServerCertificatePinning.NormalizeThumbprint(paired.ServerCertThumbprint);
                config.PairingToken = null;
                config.OfflinePolicy = config.OfflinePolicy;
                config.OfflineGraceMinutes = config.OfflineGraceMinutes > 0 ? config.OfflineGraceMinutes : options.OfflineGraceMinutes;

                await store.SaveConfigAsync(config, cancellationToken).ConfigureAwait(false);

                LogPairingSucceeded(logger, paired.DeviceId, effectiveServerUrl, paired.IsRePaired, paired.CloneDetected);

                return new PairedDeviceCredentials(
                    paired.DeviceId,
                    paired.DeviceSecret,
                    effectiveServerUrl,
                    config.ServerCertThumbprint,
                    identity);
            }

            var retryDelay = GetRetryDelay(attempt++, result.StatusCode);
            LogPairingAttemptFailed(logger, result.StatusCode, result.ErrorMessage ?? "Unknown error", retryDelay.TotalSeconds);
            await WaitRetryDelayAsync(retryDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string? ResolveServerUrl(string? optionUrl, string? configUrl)
    {
        var raw = !string.IsNullOrWhiteSpace(optionUrl) ? optionUrl : configUrl;
        return string.IsNullOrWhiteSpace(raw) ? null : ClientConfigStore.NormalizeServerUrl(raw);
    }

    private static TimeSpan GetRetryDelay(int attempt, HttpStatusCode? statusCode = null)
    {
        if (statusCode == HttpStatusCode.TooManyRequests)
        {
            return TimeSpan.FromSeconds(30);
        }

        var index = Math.Min(attempt, RetryDelays.Length - 1);
        return RetryDelays[index];
    }

    private async Task WaitRetryDelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var reg = cancellationToken.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), tcs);
        await using var timer = timeProvider.CreateTimer(
            static state => ((TaskCompletionSource)state!).TrySetResult(),
            tcs,
            dueTime: delay,
            period: Timeout.InfiniteTimeSpan);

        isWaitingForRetry = true;
        try
        {
            await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            isWaitingForRetry = false;
        }
    }

    [LoggerMessage(EventId = 9010, Level = LogLevel.Information, Message = "Using existing paired credentials for DeviceId={DeviceId} against {ServerUrl}.")]
    private static partial void LogUsingStoredCredentials(ILogger logger, Guid deviceId, string serverUrl);

    [LoggerMessage(EventId = 9011, Level = LogLevel.Warning, Message = "Client is not paired and SERVER or TOKEN is missing. Retrying in {DelaySeconds:F0}s.")]
    private static partial void LogMissingPairingInputs(ILogger logger, double delaySeconds);

    [LoggerMessage(EventId = 9012, Level = LogLevel.Information, Message = "Device paired successfully. DeviceId={DeviceId}, ServerUrl={ServerUrl}, IsRePaired={IsRePaired}, CloneDetected={CloneDetected}.")]
    private static partial void LogPairingSucceeded(ILogger logger, Guid deviceId, string serverUrl, bool isRePaired, bool cloneDetected);

    [LoggerMessage(EventId = 9013, Level = LogLevel.Warning, Message = "Device pairing failed (Status={StatusCode}): {Error}. Retrying in {DelaySeconds:F0}s.")]
    private static partial void LogPairingAttemptFailed(ILogger logger, HttpStatusCode? statusCode, string error, double delaySeconds);
}
