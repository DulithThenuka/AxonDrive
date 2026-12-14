using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace AxonDrive.EdgeGateway;

internal sealed class AxonGatewayApi : IDisposable
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public AxonGatewayApi(string baseUrl, string? token = null)
    {
        _http = new HttpClient { BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) };
        if (!string.IsNullOrWhiteSpace(token)) _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task<PairResponse> PairAsync(Guid deviceId, string code, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync($"api/device-gateway/{deviceId:D}/pair", new { code }, Json, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PairResponse>(Json, ct)
            ?? throw new InvalidOperationException("Pairing response was empty.");
    }

    public async Task<int> GetLastSequenceAsync(Guid deviceId, CancellationToken ct)
    {
        using var response = await _http.PostAsync($"api/device-gateway/{deviceId:D}/heartbeat", null, ct);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<HeartbeatResponse>(Json, ct)
            ?? throw new InvalidOperationException("Heartbeat response was empty.");
        return body.LastSequence;
    }

    public async Task SendSampleAsync(Guid deviceId, TelemetryUpload sample, CancellationToken ct)
    {
        var lastSequence = await GetLastSequenceAsync(deviceId, ct);
        // A lost HTTP response can make an accepted sample look failed. Reconcile using the
        // authenticated heartbeat before retrying, so the API's monotonic sequence rule is respected.
        if (lastSequence >= sample.Sequence) return;
        using var response = await _http.PostAsJsonAsync($"api/device-gateway/{deviceId:D}/telemetry", sample, Json, ct);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var reconciled = await GetLastSequenceAsync(deviceId, ct);
            if (reconciled >= sample.Sequence) return;
        }
        response.EnsureSuccessStatusCode();
    }

    public void Dispose() => _http.Dispose();
}
