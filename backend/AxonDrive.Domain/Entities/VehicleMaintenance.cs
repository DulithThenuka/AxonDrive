namespace AxonDrive.Domain.Entities;

public sealed class MaintenanceSchedule
{
    public int Id { get; set; }
    public int VehicleId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? DiagnosticCode { get; set; }
    public int? IntervalDays { get; set; }
    public decimal? IntervalKm { get; set; }
    public DateOnly BaselineDate { get; set; }
    public decimal BaselineMileage { get; set; }
    public decimal? EstimatedCost { get; set; }
    public string? Currency { get; set; }
    public bool Closed { get; set; }
    public int CreatedByUserId { get; set; }
}

public sealed class MaintenanceRecord
{
    public Guid Id { get; set; }
    public int VehicleId { get; set; }
    public int? ScheduleId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateOnly ServiceDate { get; set; }
    public decimal Mileage { get; set; }
    public string? Parts { get; set; }
    public string? Notes { get; set; }
    public decimal? Cost { get; set; }
    public string? Currency { get; set; }
    public int ActorUserId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
