using AxonDrive.Domain.Entities;
using AxonDrive.Domain.Enums;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace AxonDrive.API;

internal static class TripReadinessEndpoints
{
    internal sealed record Check(string Area, string State, string Detail);
    internal static void MapTripReadinessEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/connectivity/readiness")
            .RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(p => p.RequireRole("Administrator"));
        group.MapGet("/options", async (FleetProDbContext db, CancellationToken ct) => Results.Ok(new
        {
            vehicles = await db.Vehicles.AsNoTracking().OrderBy(v => v.RegistrationNumber)
                .Select(v => new { v.VehicleId, v.RegistrationNumber, v.Brand, v.Model }).ToListAsync(ct),
            drivers = await db.Drivers.AsNoTracking().OrderBy(d => d.FullName)
                .Select(d => new { d.DriverId, d.FullName, d.EmployeeNumber }).ToListAsync(ct)
        }));
        group.MapGet("/vehicles/{vehicleId:int}", async Task<IResult> (int vehicleId, int driverId, FleetProDbContext db, CancellationToken ct) =>
        {
            if (vehicleId <= 0 || driverId <= 0) return Results.BadRequest(new { message = "Select a vehicle and driver." });
            // All checks are read-only and evaluated together. No assignment, ECU or status writes.
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var now = DateTimeOffset.UtcNow;
            var today = now.UtcDateTime.Date;
            var date = DateOnly.FromDateTime(today);
            var v = await db.Vehicles.AsNoTracking().Where(x => x.VehicleId == vehicleId)
                .Select(x => new { x.VehicleId, x.RegistrationNumber, x.Brand, x.Model, x.Status, x.BranchId, x.CurrentMileage, branchActive = x.Branch.IsActive }).SingleOrDefaultAsync(ct);
            var d = await db.Drivers.AsNoTracking().Where(x => x.DriverId == driverId)
                .Select(x => new { x.DriverId, x.EmployeeNumber, x.FullName, x.Status, x.BranchId, x.LicenseExpiryDate, x.LicenseCategory, branchActive = x.Branch.IsActive }).SingleOrDefaultAsync(ct);
            if (v is null || d is null) return Results.NotFound();
            var checks = new List<Check>();
            void Add(string area, string state, string detail) => checks.Add(new(area, state, detail));
            Add("Driver status", d.Status == DriverStatus.Active ? "pass" : "block", $"Recorded status: {d.Status}.");
            if (d.LicenseExpiryDate is not DateTime expiry) Add("License expiry", "review", "No expiry date recorded; verify the original license.");
            else if (expiry.Date < today) Add("License expiry", "block", $"Recorded license expired {expiry:yyyy-MM-dd}.");
            else Add("License expiry", (expiry.Date - today).TotalDays <= 30 ? "review" : "pass", $"Recorded expiry: {expiry:yyyy-MM-dd}. UTC date comparison; verify the original license.");
            Add("License category", string.IsNullOrWhiteSpace(d.LicenseCategory) ? "review" : "pass", string.IsNullOrWhiteSpace(d.LicenseCategory) ? "No category recorded. Verify license and vehicle class manually." : $"Recorded category: {d.LicenseCategory}. Vehicle class compatibility must be verified manually.");
            var active = await db.Set<VehicleAssignment>().AsNoTracking().Where(a => a.Status == AssignmentStatus.Active && (a.VehicleId == vehicleId || a.DriverId == driverId))
                .Select(a => new { a.AssignmentId, a.VehicleId, a.DriverId, a.StartDate }).Take(3).ToListAsync(ct);
            var matches = active.Count == 1 && active[0].VehicleId == vehicleId && active[0].DriverId == driverId && active[0].StartDate.Date <= today;
            var conflict = active.Count > 0 && !matches;
            Add("Active assignment", conflict ? "block" : matches ? "pass" : "review", conflict ? "Conflicting or future active assignment detected." : matches ? $"Matching active assignment #{active[0].AssignmentId}." : "No active assignment for the selected pair; use Driver Operations if an assignment is required.");
            var statusOk = (v.Status == VehicleStatus.Available && active.All(a => a.VehicleId != vehicleId)) || (v.Status == VehicleStatus.Assigned && matches);
            Add("Vehicle status", statusOk ? "pass" : "block", $"Recorded status: {v.Status}. Assigned vehicles require the matching active driver.");
            Add("Branch", v.BranchId == d.BranchId && v.branchActive && d.branchActive ? "pass" : "block", v.BranchId == d.BranchId && v.branchActive && d.branchActive ? "Same active branch." : "Different or inactive branch; current assignment workflow requires the same active branch.");
            var owned = await db.Set<VehicleOwnership>().AnyAsync(o => o.VehicleId == vehicleId, ct);
            if (owned) Add("Ownership scope", "review", "Allocated vehicle: current global assignment and device workflows do not support owner-scoped operations.");
            var schedules = await db.Set<MaintenanceSchedule>().AsNoTracking().Where(s => s.VehicleId == vehicleId && !s.Closed)
                .Select(s => new { s.Id, s.Title, s.BaselineDate, s.BaselineMileage, s.IntervalDays, s.IntervalKm }).ToListAsync(ct);
            var due = schedules.Select(s => {
                var days = s.IntervalDays is int n ? (long)s.BaselineDate.DayNumber + n - date.DayNumber : s.IntervalKm is null ? s.BaselineDate.DayNumber - date.DayNumber : (long?)null;
                var km = s.IntervalKm is decimal m ? s.BaselineMileage + m - v.CurrentMileage : (decimal?)null;
                var state = days is < 0 || km is < 0 ? "Overdue" : days is 0 || km is 0 ? "Due" : days is <= 30 || km is <= 500 ? "Upcoming" : "Scheduled";
                return new { s.Id, s.Title, daysLeft = days, kmLeft = km, state };
            }).ToList();
            var outstanding = due.Count(s => s.state is "Due" or "Overdue");
            var upcoming = due.Count(s => s.state == "Upcoming");
            Add("Maintenance", schedules.Count == 0 || outstanding > 0 || upcoming > 0 ? "review" : "pass", schedules.Count == 0 ? "No open schedules recorded; verify maintenance requirements independently." : $"{outstanding} due/overdue and {upcoming} upcoming of {schedules.Count} open schedules. Review due items before travel.");
            var devices = await db.Set<VehicleDevice>().AsNoTracking().Where(x => x.VehicleId == vehicleId && x.RevokedAt == null && x.PairedAt != null)
                .Select(x => new { x.Id, x.Label, x.Kind, x.LastSeenAt, x.LastSampleAt }).ToListAsync(ct);
            var hardware = devices.Where(x => x.Kind == "ObdGateway").ToList();
            bool Fresh(DateTimeOffset? value, int seconds) => value is DateTimeOffset t && t <= now && t >= now.AddSeconds(-seconds);
            var online = hardware.Count(x => Fresh(x.LastSeenAt, 45));
            var fresh = hardware.Count(x => Fresh(x.LastSampleAt, 45));
            var hardwareIds = hardware.Select(x => x.Id).ToArray();
            var allIds = devices.Select(x => x.Id).ToArray();
            var scans = await db.Set<DiagnosticScan>().AsNoTracking().Where(s => hardwareIds.Contains(s.DeviceId) && s.SourceKind == "ObdGateway" && s.ReceivedAt >= now.AddMinutes(-5) && s.ReceivedAt <= now)
                .Select(s => s.DeviceId).Distinct().ToListAsync(ct);
            var anyOpen = await db.Set<DiagnosticFault>().AnyAsync(f => hardwareIds.Contains(f.DeviceId) && f.State != "Resolved", ct);
            var faultRows = await (from f in db.Set<DiagnosticFault>().AsNoTracking() join device in db.Set<VehicleDevice>().AsNoTracking() on f.DeviceId equals device.Id
                where allIds.Contains(f.DeviceId) && f.State != "Resolved" orderby f.LastReportedAt descending
                select new { f.DeviceId, f.Code, f.State, f.LastReportedAt, sourceKind = device.Kind }).Take(101).ToListAsync(ct);
            // Open hardware faults are checked independently of the bounded display window.
            Add("Device connectivity", !owned && hardware.Count > 0 && online == hardware.Count ? "pass" : "review", $"{online}/{hardware.Count} paired hardware gateways contacted within 45 seconds. {devices.Count(x => x.Kind == "Simulator")} simulator(s); synthetic data cannot satisfy this check.");
            Add("Telemetry freshness", !owned && hardware.Count > 0 && fresh == hardware.Count ? "pass" : "review", $"{fresh}/{hardware.Count} hardware gateways reported a sample within 45 seconds. Freshness is not sensor accuracy.");
            Add("Diagnostics", !owned && hardware.Count > 0 && scans.Count == hardware.Count && !anyOpen ? "pass" : "review", $"{scans.Count}/{hardware.Count} hardware gateways have a supported scan within 5 minutes. {(anyOpen ? "Hardware-reported open codes require investigation." : "No open codes recorded for paired hardware gateways; this is not a full ECU inspection.")} Simulator codes are demonstration evidence only.");
            await tx.CommitAsync(ct);
            return Results.Ok(new { schemaVersion = 1, assessedAt = now, vehicle = new { v.VehicleId, v.RegistrationNumber, v.Brand, v.Model, status = v.Status.ToString(), v.CurrentMileage },
                driver = new { d.DriverId, d.EmployeeNumber, d.FullName }, checks, maintenance = new { total = due.Count, items = due.OrderBy(s => s.state == "Overdue" ? 0 : s.state == "Due" ? 1 : s.state == "Upcoming" ? 2 : 3).ThenBy(s => s.Id).Take(100), truncated = due.Count > 100 },
                faults = new { items = faultRows.Take(100), truncated = faultRows.Count > 100 },
                disclaimer = "Administrative decision support only. Not a roadworthiness certificate, legal authorization, or permission to drive. Recheck evidence and physically inspect the vehicle before departure. UTC date rules; hardware reports are not independently verified." });
        });
    }
}
