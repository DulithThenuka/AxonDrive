using AxonDrive.Domain.Enums;

namespace AxonDrive.Domain.Entities;

public sealed class VehicleLifecycleEvent
{
    public long Id { get; set; }
    public int VehicleId { get; set; }
    public VehicleStatus PreviousStatus { get; set; }
    public VehicleStatus NewStatus { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int ActorUserId { get; set; }
    public string ActorUsername { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
}
