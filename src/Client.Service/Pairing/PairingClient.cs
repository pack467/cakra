using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Client.Service.Pairing;

public sealed record PairRequest(
    string Token,
    string Mac,
    string Hostname,
    string ClientVersion,
    string MachineFingerprint);

public sealed record PairResponse(
    Guid DeviceId,
    string DeviceSecret,
    string? ServerCertThumbprint,
    bool IsRePaired,
    bool CloneDetected);

public sealed record PairingAttemptResult(
    bool IsSuccess,
    HttpStatusCode? StatusCode,
    PairResponse? Response,
    string? ErrorMessage);

public interface IPairingClient
{
    Task<PairingAttemptResult> PairAsync(
        Uri serverBaseUri,
        PairRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class HttpPairingClient : IPairingClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient httpClient;

    public HttpPairingClient(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        this.httpClient = httpClient;
    }

    public async Task<PairingAttemptResult> PairAsync(
        Uri serverBaseUri,
        PairRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serverBaseUri);
        ArgumentNullException.ThrowIfNull(request);

        var endpoint = new Uri(serverBaseUri, "/api/devices/pair");
        try
        {
            using var response = await httpClient
                .PostAsJsonAsync(endpoint, request, JsonOptions, cancellationToken)
                .ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content
                    .ReadFromJsonAsync<PairResponse>(JsonOptions, cancellationToken)
                    .ConfigureAwait(false);

                if (body is null || body.DeviceId == Guid.Empty || string.IsNullOrWhiteSpace(body.DeviceSecret))
                {
                    return new PairingAttemptResult(
                        false,
                        response.StatusCode,
                        null,
                        "Server returned an incomplete pairing response.");
                }

                return new PairingAttemptResult(true, response.StatusCode, body, null);
            }

            return new PairingAttemptResult(
                false,
                response.StatusCode,
                null,
                $"Server rejected pairing with HTTP {(int)response.StatusCode} ({response.StatusCode}).");
        }
        catch (HttpRequestException ex)
        {
            return new PairingAttemptResult(false, null, null, $"Network error during pairing: {ex.Message}");
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new PairingAttemptResult(false, null, null, $"Pairing request timed out: {ex.Message}");
        }
    }
}
