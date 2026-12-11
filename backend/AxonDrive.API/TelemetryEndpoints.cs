using AxonDrive.Domain.Entities;
using AxonDrive.Domain.Enums;
using AxonDrive.Infrastructure.Data;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AxonDrive.API;

// No public hub commands or telemetry payloads. Notifications are invalidation hints only;
// the browser must make an independently authorized HTTP request to read any data.
public sealed class TelemetryHub : Hub { }

internal static class TelemetryEndpoints
{
    internal static void MapTelemetryEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/telemetry").RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(p => p.RequireRole("Administrator"));
        app.MapHub<TelemetryHub>("/api/telemetry/live", options => options.CloseOnAuthenticationExpiration = true)
            .RequireAuthorization("FleetRegistryRead").RequireAuthorization(p => p.RequireRole("Administrator"));

        // Restrict the new history view to the same unallocated vehicles as the gateway.
        group.MapGet("/devices", async (FleetProDbContext db, CancellationToken ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            var devices = await VisibleDevices(db).OrderBy(x => x.Label).Select(x => new
            {
                x.Id, x.VehicleId, x.Label, x.Kind, x.PairedAt, x.RevokedAt, x.LastSeenAt, x.LastSampleAt,
                x.LastSequence, x.SpeedKph, x.EngineRpm, x.CoolantCelsius, x.BatteryVolts,
                Vehicle = db.Vehicles.Where(v => v.VehicleId == x.VehicleId).Select(v => v.RegistrationNumber + " · " + v.Brand + " " + v.Model).FirstOrDefault()
            }).ToListAsync(ct);
            return Results.Ok(new { serverTime = now, devices });
        });
        group.MapGet("/devices/{id:guid}/history", async Task<IResult> (Guid id, int? hours, FleetProDbContext db, CancellationToken ct) =>
        {
            var window = hours ?? 1;
            if (window is not (1 or 6 or 24)) return Results.BadRequest(new { message = "Choose 1, 6 or 24 hours." });
            var now = DateTimeOffset.UtcNow;
            var visible = VisibleDevices(db).Where(d => d.Id == id);
            if (!await visible.AnyAsync(ct)) return Results.NotFound();
            // Recheck visibility in the query itself. Never expose credentials or EF entities.
            var rows = await db.Set<TelemetrySample>().AsNoTracking()
                .Where(s => s.DeviceId == id && s.ReceivedAt >= now.AddHours(-window) && s.ReceivedAt <= now && visible.Any())
                .OrderByDescending(s => s.ReceivedAt).ThenByDescending(s => s.Id).Take(1001)
                .Select(s => new { s.Sequence, s.ReceivedAt, s.SourceKind, s.SpeedKph, s.EngineRpm, s.CoolantCelsius, s.BatteryVolts })
                .ToListAsync(ct);
            return Results.Ok(new { serverTime = now, hours = window, truncated = rows.Count > 1000, samples = rows.Take(1000).Reverse() });
        });
    }
    private static IQueryable<VehicleDevice> VisibleDevices(FleetProDbContext db) => db.Set<VehicleDevice>().AsNoTracking().Where(d =>
        db.Vehicles.Any(v => v.VehicleId == d.VehicleId && v.Status != VehicleStatus.Sold && v.Status != VehicleStatus.Retired) &&
        !db.Set<VehicleOwnership>().Any(o => o.VehicleId == d.VehicleId));
}
