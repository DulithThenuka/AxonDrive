namespace AxonDrive.Domain.Entities;

// Latest-sample storage only; time-series persistence belongs to the next phase.
public sealed class VehicleDevice
{
    public Guid Id { get; set; }
    public int VehicleId { get; set; }
    public string Label { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string? PairingHash { get; set; }
    public DateTimeOffset? PairingExpiresAt { get; set; }
    public string? TokenHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? PairedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public DateTimeOffset? LastSampleAt { get; set; }
    public int LastSequence { get; set; }
    public double? SpeedKph { get; set; }
    public double? EngineRpm { get; set; }
    public double? CoolantCelsius { get; set; }
    public double? BatteryVolts { get; set; }
}
