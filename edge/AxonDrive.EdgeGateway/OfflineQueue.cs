using System.Text.Json;

namespace AxonDrive.EdgeGateway;

internal sealed class OfflineQueue(string path)
{
    private const int MaxQueuedSamples = 5000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Enqueue(TelemetryUpload sample)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>();
        if (lines.Length >= MaxQueuedSamples)
            throw new InvalidOperationException("Offline queue reached its 5,000-sample safety limit. Gateway stopped to avoid silently discarding vehicle data.");
        File.AppendAllText(path, JsonSerializer.Serialize(sample, Json) + Environment.NewLine);
    }

    public async Task<int> FlushAsync(Guid deviceId, AxonGatewayApi api, CancellationToken ct)
    {
        if (!File.Exists(path)) return 0;
        var lines = File.ReadAllLines(path);
        var sent = 0;
        for (var index = 0; index < lines.Length; index++)
        {
            ct.ThrowIfCancellationRequested();
            var sample = JsonSerializer.Deserialize<TelemetryUpload>(lines[index], Json);
            if (sample is null) continue;
            try
            {
                await api.SendSampleAsync(deviceId, sample, ct);
                sent++;
            }
            catch
            {
                File.WriteAllLines(path, lines.Skip(index));
                throw;
            }
        }
        File.Delete(path);
        return sent;
    }
}
