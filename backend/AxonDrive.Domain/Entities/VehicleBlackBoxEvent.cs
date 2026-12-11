namespace AxonDrive.Domain.Entities;

public sealed class VehicleBlackBoxEvent
{
    public long Id { get; set; }
    public Guid DeviceId { get; set; }
    public string SourceKind { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public DateTimeOffset ObservedAt { get; set; }
    public int? Sequence { get; set; }
    public int? PreviousSequence { get; set; }
    public DateTimeOffset? ContactAnchor { get; set; }
    public double? Value { get; set; }
    public string? Unit { get; set; }
    public string Detail { get; set; } = string.Empty;
}
