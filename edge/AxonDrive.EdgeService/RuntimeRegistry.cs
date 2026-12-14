using System.Collections.Concurrent;

namespace AxonDrive.EdgeService;

internal sealed record DeviceRuntimeSnapshot(
    Guid DeviceId, string DisplayName, string Port, int StatusPort, string ProcessState,
    int? ProcessId, int RestartCount, DateTimeOffset? LastStartedUtc, DateTimeOffset? LastExitUtc,
    int? LastExitCode, string? LastError, string? VehicleHealth, DateTimeOffset? LastHealthCheckUtc);

internal sealed record ServiceEvent(DateTimeOffset TimestampUtc, string Type, string Severity, string Device, string Message);

internal sealed class RuntimeRegistry
{
    private readonly ConcurrentDictionary<Guid, DeviceRuntimeSnapshot> _devices = new();
    private readonly ConcurrentQueue<ServiceEvent> _events = new();
    public void Configure(EdgeDeviceConfiguration device) => _devices[device.DeviceId] = new(device.DeviceId, device.DisplayName, device.Port, device.StatusPort, device.Enabled ? "Configured" : "Disabled", null, 0, null, null, null, null, null, null);
    public void Started(EdgeDeviceConfiguration device, int pid, int restartCount)
    {
        _devices.AddOrUpdate(device.DeviceId,
            _ => new(device.DeviceId, device.DisplayName, device.Port, device.StatusPort, "Running", pid, restartCount, DateTimeOffset.UtcNow, null, null, null, "Unknown", null),
            (_, old) => old with { ProcessState = "Running", ProcessId = pid, RestartCount = restartCount, LastStartedUtc = DateTimeOffset.UtcNow, LastError = null });
        AddEvent("gateway.process.started", "success", device.DisplayName, $"Gateway process started (PID {pid}).");
    }
    public void Exited(EdgeDeviceConfiguration device, int? exitCode, int restartCount, string? error)
    {
        _devices.AddOrUpdate(device.DeviceId,
            _ => new(device.DeviceId, device.DisplayName, device.Port, device.StatusPort, "Exited", null, restartCount, null, DateTimeOffset.UtcNow, exitCode, error, "Unknown", null),
            (_, old) => old with { ProcessState = "Restarting", ProcessId = null, RestartCount = restartCount, LastExitUtc = DateTimeOffset.UtcNow, LastExitCode = exitCode, LastError = error });
        AddEvent("gateway.process.exited", "warning", device.DisplayName, error ?? $"Gateway exited with code {exitCode}.");
    }
    public void NeedsPairing(EdgeDeviceConfiguration device)
    {
        var wasAlreadyWaiting = _devices.TryGetValue(device.DeviceId, out var previous) && previous.ProcessState == "Needs pairing";
        _devices.AddOrUpdate(device.DeviceId,
            _ => new(device.DeviceId, device.DisplayName, device.Port, device.StatusPort, "Needs pairing", null, 0, null, null, null, "DPAPI device token not found for this Windows account.", "Unknown", null),
            (_, old) => old with { ProcessState = "Needs pairing", ProcessId = null, LastError = "DPAPI device token not found for this Windows account." });
        if (!wasAlreadyWaiting) AddEvent("gateway.device.needs-pairing", "warning", device.DisplayName, "Pair this OBD Gateway under the Windows account configured for the service.");
    }
    public void Failed(EdgeDeviceConfiguration device, string error, int restartCount)
    {
        _devices.AddOrUpdate(device.DeviceId,
            _ => new(device.DeviceId, device.DisplayName, device.Port, device.StatusPort, "Restarting", null, restartCount, null, DateTimeOffset.UtcNow, null, error, "Unknown", null),
            (_, old) => old with { ProcessState = "Restarting", ProcessId = null, RestartCount = restartCount, LastError = error });
        AddEvent("gateway.process.failure", "error", device.DisplayName, error);
    }
    public void Health(EdgeDeviceConfiguration device, string state, string? error)
    {
        _devices.AddOrUpdate(device.DeviceId,
            _ => new(device.DeviceId, device.DisplayName, device.Port, device.StatusPort, "Unknown", null, 0, null, null, null, null, state, DateTimeOffset.UtcNow),
            (_, old) => old with { VehicleHealth = state, LastHealthCheckUtc = DateTimeOffset.UtcNow, LastError = state == "Healthy" ? null : error ?? old.LastError });
    }
    public void AddEvent(string type, string severity, string device, string message)
    {
        var item = new ServiceEvent(DateTimeOffset.UtcNow, type, severity, device, message.Length > 300 ? message[..300] : message);
        _events.Enqueue(item);
        while (_events.Count > 250) _events.TryDequeue(out _);
        EdgeServiceLog.Write(item);
    }
    public object Health() => new { serviceName = "AxonDrive Edge Intelligence", state = "Running", updatedAtUtc = DateTimeOffset.UtcNow, configuredDeviceCount = _devices.Count, runningDeviceCount = _devices.Values.Count(x => x.ProcessState == "Running") };
    public IReadOnlyList<DeviceRuntimeSnapshot> Devices() => _devices.Values.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
    public IReadOnlyList<ServiceEvent> Events() => _events.ToArray();
}

internal static class EdgeServiceLog
{
    private static readonly object Gate = new();
    private static readonly string PathName = Path.Combine(ConfigurationStore.DataRoot, "logs", "edge-service.jsonl");
    public static void Write(object item)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                if (File.Exists(PathName) && new FileInfo(PathName).Length > 5 * 1024 * 1024)
                {
                    var archive = PathName + ".1";
                    if (File.Exists(archive)) File.Delete(archive);
                    File.Move(PathName, archive);
                }
                File.AppendAllText(PathName, System.Text.Json.JsonSerializer.Serialize(item) + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
