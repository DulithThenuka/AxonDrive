namespace AxonDrive.Domain.Entities;

// Server-received time, immutable sequence and source; no credential material.
public sealed class TelemetrySample
{
    public long Id { get; set; }
    public Guid DeviceId { get; set; }
    public int Sequence { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public string SourceKind { get; set; } = string.Empty;
    public double? SpeedKph { get; set; }
    public double? EngineRpm { get; set; }
    public double? CoolantCelsius { get; set; }
    public double? BatteryVolts { get; set; }
}
