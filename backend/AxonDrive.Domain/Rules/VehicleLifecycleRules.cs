using AxonDrive.Domain.Enums;

namespace AxonDrive.Domain.Rules;

public static class VehicleLifecycleRules
{
    // Assigned is owned by the driver assignment workflow. Sold and Retired are terminal.
    // Retiring a maintenance vehicle is deliberately forbidden, matching the legacy rule.
    public static IReadOnlyList<VehicleStatus> AllowedFrom(VehicleStatus status) => status switch
    {
        VehicleStatus.Available => new[] { VehicleStatus.UnderMaintenance, VehicleStatus.Accident, VehicleStatus.Inactive, VehicleStatus.Retired },
        VehicleStatus.UnderMaintenance => new[] { VehicleStatus.Available, VehicleStatus.Accident, VehicleStatus.Inactive },
        VehicleStatus.Accident => new[] { VehicleStatus.UnderMaintenance, VehicleStatus.Inactive },
        VehicleStatus.Inactive => new[] { VehicleStatus.Available, VehicleStatus.UnderMaintenance, VehicleStatus.Retired, VehicleStatus.Sold },
        _ => Array.Empty<VehicleStatus>()
    };
}
