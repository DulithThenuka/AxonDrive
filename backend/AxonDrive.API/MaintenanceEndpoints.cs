using AxonDrive.Domain.Entities;
using AxonDrive.Domain.Enums;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace AxonDrive.API;

internal static class MaintenanceEndpoints
{
    internal sealed record ScheduleRequest(string? Title, int? IntervalDays, decimal? IntervalKm,
        DateOnly BaselineDate, decimal BaselineMileage, decimal? EstimatedCost, string? Currency, string? DiagnosticCode);
    internal sealed record ServiceRequest(Guid RequestId, int? ScheduleId, string? Title, DateOnly ServiceDate,
        decimal Mileage, string? Parts, string? Notes, decimal? Cost, string? Currency);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static IResult Bad(string message) => Results.BadRequest(new { message });
    private static IResult Conflict(string message) => Results.Conflict(new { message });
    private static int Actor(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    private static bool Mileage(decimal value) => value >= 0 && value <= 99999999999.9m && decimal.Round(value, 1) == value;
    private static bool Cost(decimal? amount, string? currency) => amount is null ? string.IsNullOrEmpty(currency) :
        amount >= 0 && amount <= 999999999999.99m && decimal.Round(amount.Value, 2) == amount && currency is not null && Regex.IsMatch(currency, "^[A-Z]{3}$");
    private static bool DateValid(DateOnly date) => date.Year >= 1900 && date <= Today;
    private static bool Operational(Vehicle v) => v.Status != VehicleStatus.Sold && v.Status != VehicleStatus.Retired;

    // Estimate usage only from recorded maintenance odometer observations, not simulator GPS or speed.
    private static decimal? UsageRate(IReadOnlyList<MaintenanceRecord> history, DateOnly today)
    {
        if (history.Count < 2) return null;
        var newest = history[0];
        if (today.DayNumber - newest.ServiceDate.DayNumber > 90) return null;
        var older = history.FirstOrDefault(r => newest.ServiceDate.DayNumber - r.ServiceDate.DayNumber >= 7);
        if (older is null || newest.Mileage <= older.Mileage) return null;
        return (newest.Mileage - older.Mileage) / (newest.ServiceDate.DayNumber - older.ServiceDate.DayNumber);
    }

    private static object Due(MaintenanceSchedule s, decimal mileage, decimal? rate, DateOnly today)
    {
        var oneOff = s.IntervalDays is null && s.IntervalKm is null;
        DateOnly? dueDate = oneOff ? s.BaselineDate : s.IntervalDays is int days ? s.BaselineDate.AddDays(days) : null;
        decimal? dueMileage = s.IntervalKm is decimal km ? s.BaselineMileage + km : null;
        int? daysLeft = dueDate is DateOnly date ? date.DayNumber - today.DayNumber : null;
        decimal? kmLeft = dueMileage - mileage;
        int? forecastDays = null;
        if (rate is > 0 && kmLeft is decimal remaining)
            {
            var estimate = remaining <= 0 ? 0 : decimal.Ceiling(remaining / rate.Value);
            if (estimate <= 36500m) forecastDays = (int)estimate;
        }
        var status = s.Closed ? "Completed" : daysLeft is < 0 || kmLeft is < 0 ? "Overdue" :
            daysLeft is 0 || kmLeft is 0 ? "Due" : daysLeft is <= 30 || kmLeft is <= 500 || forecastDays is <= 30 ? "Upcoming" : "Scheduled";
        return new { s.Id, s.Title, s.DiagnosticCode, s.IntervalDays, s.IntervalKm, s.BaselineDate, s.BaselineMileage,
            s.EstimatedCost, s.Currency, s.Closed, dueDate, dueMileage, daysLeft, kmLeft, forecastDays, status };
    }

    internal static void MapMaintenanceEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/connectivity/maintenance").RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(p => p.RequireRole("Administrator"));
        var role = app.Configuration["AxonDrive:FleetAccess:WriteRole"]?.Trim();
        var write = group.MapGroup("").RequireAuthorization(p => {
            if (string.IsNullOrWhiteSpace(role)) p.RequireAssertion(_ => false); else p.RequireRole(role);
        });
        group.MapGet("/write-access", (HttpContext h) => Results.Ok(new { allowed = !string.IsNullOrWhiteSpace(role) && h.User.IsInRole(role) }));
        group.MapGet("/vehicles", async (FleetProDbContext db, CancellationToken ct) => Results.Ok(await db.Vehicles.AsNoTracking()
            .OrderBy(v => v.RegistrationNumber).Select(v => new { v.VehicleId, v.RegistrationNumber, v.Brand, v.Model, v.CurrentMileage, Status = v.Status.ToString() }).ToListAsync(ct)));
        group.MapGet("/overview", async (FleetProDbContext db, CancellationToken ct) => {
            var today = Today;
            var rows = await (from s in db.Set<MaintenanceSchedule>().AsNoTracking() join v in db.Vehicles.AsNoTracking() on s.VehicleId equals v.VehicleId
                where !s.Closed && v.Status != VehicleStatus.Sold && v.Status != VehicleStatus.Retired
                select new { Schedule = s, v.VehicleId, v.RegistrationNumber, v.Brand, v.Model, v.CurrentMileage }).ToListAsync(ct);
            return Results.Ok(rows.Select(r => new { r.VehicleId, r.RegistrationNumber, r.Brand, r.Model, schedule = Due(r.Schedule, r.CurrentMileage, null, today) }));
        });
        group.MapGet("/vehicles/{id:int}", async Task<IResult> (int id, FleetProDbContext db, CancellationToken ct) => {
            var v = await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.VehicleId == id, ct);
            if (v is null) return Results.NotFound();
            var today = Today;
            var schedules = await db.Set<MaintenanceSchedule>().AsNoTracking().Where(x => x.VehicleId == id).OrderBy(x => x.Closed).ThenBy(x => x.Id).ToListAsync(ct);
            var history = await db.Set<MaintenanceRecord>().AsNoTracking().Where(x => x.VehicleId == id).OrderByDescending(x => x.ServiceDate).ThenByDescending(x => x.RecordedAt).Take(201).ToListAsync(ct);
            var rate = UsageRate(history, today);
            var totals = await db.Set<MaintenanceRecord>().Where(x => x.VehicleId == id && x.Cost != null).GroupBy(x => x.Currency)
                .Select(g => new { currency = g.Key, total = g.Sum(x => x.Cost), count = g.Count() }).ToListAsync(ct);
            return Results.Ok(new { vehicleId = id, v.CurrentMileage, operational = Operational(v), usageKmPerDay = rate, today,
                schedules = schedules.Select(s => Due(s, v.CurrentMileage, rate, today)), history = history.Take(200), olderHistory = history.Count > 200, totals });
        });
        // Explicit per-device selection keeps synthetic and gateway-reported evidence separate.
        group.MapGet("/vehicles/{id:int}/devices", async (int id, FleetProDbContext db, CancellationToken ct) => Results.Ok(await db.Set<VehicleDevice>().AsNoTracking()
            .Where(d => d.VehicleId == id).OrderByDescending(d => d.CreatedAt).Select(d => new { d.Id, d.Label, d.Kind, d.RevokedAt }).ToListAsync(ct)));
        group.MapGet("/vehicles/{id:int}/devices/{deviceId:guid}/evidence", async Task<IResult> (int id, Guid deviceId, FleetProDbContext db, CancellationToken ct) => {
            var device = await db.Set<VehicleDevice>().AsNoTracking().Where(d => d.Id == deviceId && d.VehicleId == id).Select(d => new { d.Id, d.Kind, d.RevokedAt }).SingleOrDefaultAsync(ct);
            if (device is null) return Results.NotFound();
            var cutoff = DateTimeOffset.UtcNow.AddDays(-7);
            var samples = await db.Set<TelemetrySample>().AsNoTracking().Where(s => s.DeviceId == deviceId && s.ReceivedAt >= cutoff)
                .OrderByDescending(s => s.ReceivedAt).ThenByDescending(s => s.Id).Take(501).Select(s => new { s.ReceivedAt, s.SourceKind, s.CoolantCelsius, s.BatteryVolts, s.EngineRpm }).ToListAsync(ct);
            var faults = await db.Set<DiagnosticFault>().AsNoTracking().Where(f => f.DeviceId == deviceId && f.State != "Resolved")
                .OrderByDescending(f => f.LastReportedAt).Take(100).Select(f => new { f.Code, f.State, f.LastReportedAt }).ToListAsync(ct);
            return Results.Ok(new { device, samples = samples.Take(500).Reverse(), truncated = samples.Count > 500, faults });
        });
        write.MapPost("/vehicles/{id:int}/schedules", async Task<IResult> (int id, ScheduleRequest req, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) => {
            var actor = Actor(user); if (actor <= 0) return Results.Unauthorized();
            var title = req.Title?.Trim(); var currency = req.Currency?.Trim().ToUpperInvariant(); var code = req.DiagnosticCode?.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(title) || title.Length > 120 || !DateValid(req.BaselineDate) || !Mileage(req.BaselineMileage) ||
                req.IntervalDays is < 1 or > 3650 || (req.IntervalKm is decimal km && (!Mileage(km) || km <= 0)) || !Cost(req.EstimatedCost, currency) ||
                (!string.IsNullOrEmpty(code) && !Regex.IsMatch(code, "^[PBCU][0-3][0-9A-F]{3}$"))) return Bad("Check title, date, mileage, interval, currency and diagnostic code.");
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var v = await db.Vehicles.SingleOrDefaultAsync(x => x.VehicleId == id, ct);
            if (v is null) return Results.NotFound();
            if (!Operational(v) || req.BaselineMileage > v.CurrentMileage) return Conflict("Vehicle is terminal or baseline exceeds recorded odometer.");
            var s = new MaintenanceSchedule { VehicleId = id, Title = title, IntervalDays = req.IntervalDays, IntervalKm = req.IntervalKm,
                BaselineDate = req.BaselineDate, BaselineMileage = req.BaselineMileage, EstimatedCost = req.EstimatedCost,
                Currency = string.IsNullOrEmpty(currency) ? null : currency, DiagnosticCode = string.IsNullOrEmpty(code) ? null : code, CreatedByUserId = actor };
            db.Add(s); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return Results.Ok(new { s.Id, message = "Maintenance schedule created." });
        });
        write.MapPost("/vehicles/{id:int}/records", async Task<IResult> (int id, ServiceRequest req, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) => {
            var actor = Actor(user); if (actor <= 0) return Results.Unauthorized();
            var title = req.Title?.Trim(); var currency = req.Currency?.Trim().ToUpperInvariant();
            if (req.RequestId == Guid.Empty || !DateValid(req.ServiceDate) || !Mileage(req.Mileage) || !Cost(req.Cost, currency) ||
                req.Parts?.Length > 500 || req.Notes?.Length > 1000) return Bad("Check date, odometer, cost and note lengths.");
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (await db.Set<MaintenanceRecord>().AnyAsync(r => r.Id == req.RequestId, ct)) return Conflict("Record already exists. Refresh history before retrying.");
            var v = await db.Vehicles.SingleOrDefaultAsync(x => x.VehicleId == id, ct);
            if (v is null) return Results.NotFound();
            if (!Operational(v) || req.Mileage > v.CurrentMileage) return Conflict("Vehicle is terminal or service mileage exceeds recorded odometer. Update the Garage odometer first if needed.");
            MaintenanceSchedule? schedule = null;
            if (req.ScheduleId is int sid) {
                schedule = await db.Set<MaintenanceSchedule>().SingleOrDefaultAsync(s => s.Id == sid && s.VehicleId == id, ct);
                if (schedule is null) return Results.NotFound();
                if (schedule.Closed || req.ServiceDate < schedule.BaselineDate || req.Mileage < schedule.BaselineMileage) return Conflict("Schedule is completed or service precedes its baseline.");
                title = schedule.Title;
            }
            if (string.IsNullOrWhiteSpace(title) || title.Length > 120) return Bad("Service title is required (max 120 characters).");
            db.Add(new MaintenanceRecord { Id = req.RequestId, VehicleId = id, ScheduleId = req.ScheduleId, Title = title, ServiceDate = req.ServiceDate,
                Mileage = req.Mileage, Parts = req.Parts?.Trim(), Notes = req.Notes?.Trim(), Cost = req.Cost,
                Currency = string.IsNullOrEmpty(currency) ? null : currency, ActorUserId = actor, RecordedAt = DateTimeOffset.UtcNow });
            if (schedule is not null) {
                schedule.BaselineDate = req.ServiceDate; schedule.BaselineMileage = req.Mileage;
                if (schedule.IntervalDays is null && schedule.IntervalKm is null) schedule.Closed = true;
            }
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return Results.Ok(new { message = "Maintenance record saved." });
        });
    }
}
