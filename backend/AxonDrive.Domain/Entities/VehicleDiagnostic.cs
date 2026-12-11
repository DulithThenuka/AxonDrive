namespace AxonDrive.Domain.Entities;

public sealed class DiagnosticScan
{
    public long Id { get; set; }
    public Guid DeviceId { get; set; }
    public int Sequence { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public string SourceKind { get; set; } = string.Empty;
    public string ConfirmedJson { get; set; } = "[]";
    public string PendingJson { get; set; } = "[]";
}

public sealed class DiagnosticFault
{
    public Guid DeviceId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public DateTimeOffset FirstReportedAt { get; set; }
    public DateTimeOffset LastReportedAt { get; set; }
    public DateTimeOffset StateChangedAt { get; set; }
    public int LastScanSequence { get; set; }
}
