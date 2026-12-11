using AxonDrive.Domain.Entities;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AxonDrive.API;

internal static class VehiclePassportEndpoints
{
    private const int Limit = 100;
    private static object Window<T>(List<T> rows) => new { items = rows.Take(Limit), truncated = rows.Count > Limit, limit = Limit };

    internal static void MapVehiclePassportEndpoints(this WebApplication app)
    {
        // Global history contains previous ownership and assignment records. Do not expose to scoped owners.
        var group = app.MapGroup("/api/connectivity/passport")
            .RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(p => p.RequireRole("Administrator"));
        group.MapGet("/vehicles", async (FleetProDbContext db, CancellationToken ct) => Results.Ok(await db.Vehicles.AsNoTracking()
            .OrderBy(v => v.RegistrationNumber).Select(v => new { v.VehicleId, v.RegistrationNumber, v.Brand, v.Model }).ToListAsync(ct)));
        group.MapGet("/vehicles/{id:int}", async Task<IResult> (int id, FleetProDbContext db, CancellationToken ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var since = now.AddDays(-30);
            var vehicle = await db.Vehicles.AsNoTracking().Where(v => v.VehicleId == id).Select(v => new
            {
                v.VehicleId, v.RegistrationNumber, v.Brand, v.Model, v.ManufacturingYear, v.VIN,
                v.Color, v.CurrentMileage, status = v.Status.ToString(), fuelType = v.FuelType.ToString(),
                transmission = v.Transmission.ToString(), v.CreatedAt, v.UpdatedAt,
                branch = v.Branch.BranchName
            }).SingleOrDefaultAsync(ct);
            if (vehicle is null) return Results.NotFound();
            var owner = await db.Set<VehicleOwnership>().AsNoTracking().Where(o => o.VehicleId == id).Select(o => new
            {
                o.OwnerUserId, o.OrganizationId, o.AssignedAt,
                organization = db.Set<FleetOrganization>().Where(f => f.Id == o.OrganizationId).Select(f => f.Name).FirstOrDefault()
            }).SingleOrDefaultAsync(ct);
            var transfers = await db.Set<OwnershipTransferEvent>().AsNoTracking().Where(o => o.VehicleId == id)
                .OrderByDescending(o => o.OccurredAt).ThenByDescending(o => o.Id).Take(Limit + 1)
                .Select(o => new { o.Id, o.OccurredAt, o.PreviousOwnerUserId, o.PreviousOrganizationId, o.NewOwnerUserId, o.NewOrganizationId }).ToListAsync(ct);
            var lifecycle = await db.Set<VehicleLifecycleEvent>().AsNoTracking().Where(e => e.VehicleId == id)
                .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(Limit + 1)
                .Select(e => new { e.Id, e.OccurredAt, previousStatus = e.PreviousStatus.ToString(), newStatus = e.NewStatus.ToString(), e.Reason }).ToListAsync(ct);
            var assignments = await db.Set<VehicleAssignment>().AsNoTracking().Where(a => a.VehicleId == id)
                .OrderByDescending(a => a.StartDate).ThenByDescending(a => a.AssignmentId).Take(Limit + 1)
                .Select(a => new { a.AssignmentId, a.DriverId, a.StartDate, a.EndDate, a.StartMileage, a.EndMileage, status = a.Status.ToString() }).ToListAsync(ct);
            var services = await db.Set<MaintenanceRecord>().AsNoTracking().Where(s => s.VehicleId == id)
                .OrderByDescending(s => s.ServiceDate).ThenByDescending(s => s.RecordedAt).Take(Limit + 1)
                .Select(s => new { s.Id, s.Title, s.ServiceDate, s.Mileage, s.Parts, s.Cost, s.Currency, s.RecordedAt }).ToListAsync(ct);
            var rawSchedules = await db.Set<MaintenanceSchedule>().AsNoTracking().Where(s => s.VehicleId == id && !s.Closed)
                .OrderBy(s => s.Id).Take(Limit + 1).ToListAsync(ct);
            var schedules = rawSchedules.Select(s => {
                DateOnly? dueDate = s.IntervalDays is int days ? s.BaselineDate.AddDays(days) : s.IntervalKm is null ? s.BaselineDate : null;
                decimal? dueMileage = s.IntervalKm is decimal km ? s.BaselineMileage + km : null;
                int? daysLeft = dueDate is DateOnly d ? d.DayNumber - today.DayNumber : null;
                decimal? kmLeft = dueMileage - vehicle.CurrentMileage;
                var status = daysLeft is < 0 || kmLeft is < 0 ? "Overdue" : daysLeft is 0 || kmLeft is 0 ? "Due" : daysLeft is <= 30 || kmLeft is <= 500 ? "Upcoming" : "Scheduled";
                return new { s.Id, s.Title, s.DiagnosticCode, dueDate, dueMileage, daysLeft, kmLeft, status, s.EstimatedCost, s.Currency };
            }).ToList();
            var costs = await db.Set<MaintenanceRecord>().AsNoTracking().Where(s => s.VehicleId == id && s.Cost != null)
                .GroupBy(s => s.Currency).Select(g => new { currency = g.Key, total = g.Sum(s => s.Cost), records = g.Count() }).ToListAsync(ct);
            var deviceIds = db.Set<VehicleDevice>().Where(d => d.VehicleId == id).Select(d => d.Id);
            var devices = await db.Set<VehicleDevice>().AsNoTracking().Where(d => d.VehicleId == id)
                .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id).Take(Limit + 1)
                .Select(d => new { deviceId = d.Id, d.Label, sourceKind = d.Kind, d.CreatedAt, d.RevokedAt, d.LastSeenAt, d.LastSampleAt }).ToListAsync(ct);
            var events = await db.Set<VehicleBlackBoxEvent>().AsNoTracking().Where(e => deviceIds.Contains(e.DeviceId))
                .OrderByDescending(e => e.ObservedAt).ThenByDescending(e => e.Id).Take(Limit + 1)
                .Select(e => new { e.Id, e.DeviceId, e.SourceKind, e.Kind, e.ObservedAt, e.Sequence, e.Value, e.Unit, e.Detail }).ToListAsync(ct);
            var faults = await (from f in db.Set<DiagnosticFault>().AsNoTracking() join d in db.Set<VehicleDevice>().AsNoTracking() on f.DeviceId equals d.Id
                where d.VehicleId == id orderby f.LastReportedAt descending, f.DeviceId, f.Code
                select new { f.DeviceId, sourceKind = d.Kind, d.RevokedAt, f.Code, f.State, f.FirstReportedAt, f.LastReportedAt, f.StateChangedAt }).Take(Limit + 1).ToListAsync(ct);
            var samples = await db.Set<TelemetrySample>().AsNoTracking().Where(s => deviceIds.Contains(s.DeviceId) && s.ReceivedAt >= since)
                .OrderByDescending(s => s.ReceivedAt).ThenByDescending(s => s.Id).Take(Limit + 1)
                .Select(s => new { s.DeviceId, s.SourceKind, s.Sequence, s.ReceivedAt, s.SpeedKph, s.EngineRpm, s.CoolantCelsius, s.BatteryVolts }).ToListAsync(ct);
            // Separate each device/source pair: overlapping device trails must not be summed as an odometer.
            var usage = await db.Set<GpsPoint>().AsNoTracking().Where(p => deviceIds.Contains(p.DeviceId) && p.ReceivedAt >= since)
                .GroupBy(p => new { p.DeviceId, p.SourceKind }).Select(g => new { g.Key.DeviceId, g.Key.SourceKind,
                    fixes = g.Count(), segments = g.Select(p => p.TripId).Distinct().Count(), recordedDistanceKm = g.Sum(p => p.SegmentMeters) / 1000.0,
                    firstFix = g.Min(p => p.ReceivedAt), lastFix = g.Max(p => p.ReceivedAt) })
                .OrderByDescending(g => g.lastFix).ThenBy(g => g.DeviceId).Take(Limit + 1).ToListAsync(ct);
            return Results.Ok(new {
                schemaVersion = 1, passportId = $"AX-VEH-{id:D8}", generatedAt = now, windowStart = since,
                verification = "Application database records; not independently verified or signed. No guarantee of complete history. Gateway readings are reported, not certified. Multi-query report may reflect concurrent changes.",
                vehicle, owner, transfers = Window(transfers), lifecycle = Window(lifecycle), assignments = Window(assignments),
                services = Window(services), schedules = Window(schedules), costs, devices = Window(devices), events = Window(events),
                faults = Window(faults), samples = Window(samples), usage = Window(usage)
            });
        });
    }
}
