namespace AxonDrive.EdgeGateway;

internal sealed record PidReading(string Pid, string Name, double Value, string Unit, string Raw);
internal sealed record DiagnosticScanUpload(bool Complete, string[] Confirmed, string[] Pending);
internal sealed record DtcScanResult(bool Complete, IReadOnlyList<string> Codes);
internal sealed record TelemetryUpload(
    int Sequence,
    double? SpeedKph,
    double? EngineRpm,
    double? CoolantCelsius,
    double? BatteryVolts,
    DiagnosticScanUpload? Diagnostics = null);
internal sealed record EdgeSnapshot(
    DateTimeOffset TimestampUtc,
    string Source,
    string Adapter,
    string Protocol,
    IReadOnlyList<PidReading> Readings,
    IReadOnlyList<string> ConfirmedDtcs,
    IReadOnlyList<string> PendingDtcs);
internal sealed record PairResponse(Guid DeviceId, string DeviceToken, string Kind, int NextSequence);
internal sealed record HeartbeatResponse(bool Accepted, DateTimeOffset ReceivedAt, int LastSequence);
internal sealed record TelemetryResponse(bool Accepted, DateTimeOffset ReceivedAt, int LastSequence);
internal sealed record GatewayState(int NextSequence);
