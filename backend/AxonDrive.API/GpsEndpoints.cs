using AxonDrive.Domain.Entities;
using AxonDrive.Domain.Enums;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AxonDrive.API;

internal static class GpsEndpoints
{
    // Called only inside the existing authenticated, serializable gateway transaction.
    internal static async Task AppendAsync(FleetProDbContext db, VehicleDevice device,
        int sequence, double latitude, double longitude, DateTimeOffset now, CancellationToken ct)
    {
        var previous = await db.Set<GpsPoint>().AsNoTracking().Where(p => p.DeviceId == device.Id)
            .OrderByDescending(p => p.Sequence).FirstOrDefaultAsync(ct);
        double meters = 0;
        bool continuation = false;
        if (previous is not null)
        {
            var seconds = (now - previous.ReceivedAt).TotalSeconds;
            meters = Distance(previous.Latitude, previous.Longitude, latitude, longitude);
            // Never bridge large signal gaps or implausible jumps. Bound every segment to 1000 fixes.
            continuation = seconds > 0 && seconds <= 120 && previous.Ordinal < 1000 &&
                meters <= 30 + seconds * (400.0 / 3.6);
        }
        db.Add(new GpsPoint { DeviceId = device.Id, TripId = continuation ? previous!.TripId : Guid.NewGuid(),
            Ordinal = continuation ? previous!.Ordinal + 1 : 1, Sequence = sequence, ReceivedAt = now,
            SourceKind = device.Kind, Latitude = latitude, Longitude = longitude,
            SegmentMeters = continuation ? meters : 0 });
    }

    private static double Distance(double a, double b, double c, double d)
    {
        const double r = Math.PI / 180;
        var x = Math.Sin((c-a)*r/2); var y = Math.Sin((d-b)*r/2);
        var h = x*x + Math.Cos(a*r)*Math.Cos(c*r)*y*y;
        return 6371000 * 2 * Math.Asin(Math.Sqrt(Math.Clamp(h, 0, 1)));
    }

    // Only unallocated, non-terminal fleet assets are visible. No organization/owner access yet.
    private static IQueryable<VehicleDevice> Allowed(FleetProDbContext db) =>
        db.Set<VehicleDevice>().AsNoTracking().Where(d => d.PairedAt != null &&
            db.Vehicles.Any(v => v.VehicleId == d.VehicleId && v.Status != VehicleStatus.Sold && v.Status != VehicleStatus.Retired) &&
            !db.Set<VehicleOwnership>().Any(o => o.VehicleId == d.VehicleId));

    internal static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/connectivity/gps").RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(p => p.RequireRole("Administrator"));
        group.MapGet("/devices", async (FleetProDbContext db, CancellationToken ct) =>
            Results.Ok(await (from d in Allowed(db) join v in db.Vehicles.AsNoTracking() on d.VehicleId equals v.VehicleId
                orderby v.RegistrationNumber, d.Label
                select new { d.Id, d.Label, d.Kind, d.RevokedAt, d.LastSeenAt, v.RegistrationNumber, v.Brand, v.Model }).ToListAsync(ct)));
        group.MapGet("/devices/{id:guid}/trips", async Task<IResult> (Guid id, FleetProDbContext db, CancellationToken ct) =>
        {
            var allowed = Allowed(db).Where(d => d.Id == id);
            if (!await allowed.AnyAsync(ct)) return Results.NotFound();
            var rows = await db.Set<GpsPoint>().AsNoTracking().Where(p => p.DeviceId == id && allowed.Any())
                .GroupBy(p => p.TripId).Select(g => new { tripId = g.Key, startedAt = g.Min(p => p.ReceivedAt),
                    lastFixAt = g.Max(p => p.ReceivedAt), points = g.Count(), distanceMeters = g.Sum(p => p.SegmentMeters) })
                .OrderByDescending(t => t.lastFixAt).Take(30).ToListAsync(ct);
            return Results.Ok(rows);
        });
        group.MapGet("/devices/{id:guid}/trips/{tripId:guid}", async Task<IResult> (Guid id, Guid tripId, FleetProDbContext db, CancellationToken ct) =>
        {
            var allowed = Allowed(db).Where(d => d.Id == id);
            if (!await allowed.AnyAsync(ct)) return Results.NotFound();
            var points = await db.Set<GpsPoint>().AsNoTracking().Where(p => p.DeviceId == id && p.TripId == tripId && allowed.Any())
                .OrderBy(p => p.Ordinal).Take(1000).Select(p => new { p.Ordinal, p.ReceivedAt, p.Latitude, p.Longitude, p.SourceKind, p.SegmentMeters }).ToListAsync(ct);
            return points.Count == 0 ? Results.NotFound() : Results.Ok(points);
        });
    }
}
