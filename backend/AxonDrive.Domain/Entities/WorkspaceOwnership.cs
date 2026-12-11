namespace AxonDrive.Domain.Entities;

public sealed class FleetOrganization
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class OrganizationMembership
{
    public int OrganizationId { get; set; }
    public int UserId { get; set; }
    public string Role { get; set; } = "Member";
    public int AddedByUserId { get; set; }
    public DateTimeOffset AddedAt { get; set; }
}

// Exactly one owner per vehicle. Missing row = legacy, unallocated fleet asset.
public sealed class VehicleOwnership
{
    public int VehicleId { get; set; }
    public int? OwnerUserId { get; set; }
    public int? OrganizationId { get; set; }
    public int AssignedByUserId { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
}

public sealed class OrganizationInvitation
{
    public int Id { get; set; }
    public int OrganizationId { get; set; }
    public int UserId { get; set; }
    public int InvitedByUserId { get; set; }
    public string Role { get; set; } = "Member";
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class OwnershipTransferEvent
{
    public long Id { get; set; }
    public int VehicleId { get; set; }
    public int? PreviousOwnerUserId { get; set; }
    public int? PreviousOrganizationId { get; set; }
    public int? NewOwnerUserId { get; set; }
    public int? NewOrganizationId { get; set; }
    public int ActorUserId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
}
