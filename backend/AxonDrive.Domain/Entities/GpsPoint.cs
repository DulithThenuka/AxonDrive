namespace AxonDrive.Domain.Entities;

public sealed class GpsPoint
{
    public long Id { get; set; }
    public Guid DeviceId { get; set; }
    public Guid TripId { get; set; }
    public int Ordinal { get; set; }
    public int Sequence { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public string SourceKind { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double SegmentMeters { get; set; }
}
