using AxonDrive.Domain.Entities;
using AxonDrive.Domain.Enums;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace AxonDrive.API;

internal static class BlackBoxEndpoints
{
    internal static IQueryable<VehicleDevice> Allowed(FleetProDbContext db) =>
        db.Set<VehicleDevice>().Where(d => d.PairedAt != null &&
            db.Vehicles.Any(v => v.VehicleId == d.VehicleId && v.Status != VehicleStatus.Sold && v.Status != VehicleStatus.Retired) &&
            !db.Set<VehicleOwnership>().Any(o => o.VehicleId == d.VehicleId));

    internal static void Record(FleetProDbContext db, VehicleDevice d, string kind, DateTimeOffset now,
        string detail, int? sequence = null, int? previous = null, double? value = null, string? unit = null,
        DateTimeOffset? anchor = null)
    {
        db.Add(new VehicleBlackBoxEvent { DeviceId = d.Id, SourceKind = d.Kind, Kind = kind,
            ObservedAt = now, Detail = detail, Sequence = sequence, PreviousSequence = previous,
            Value = value, Unit = unit, ContactAnchor = anchor });
    }

    internal static Task<bool> HasTimeout(FleetProDbContext db, Guid id, DateTimeOffset anchor, CancellationToken ct) =>
        db.Set<VehicleBlackBoxEvent>().AnyAsync(e => e.DeviceId == id && e.Kind == "ContactTimeout" && e.ContactAnchor == anchor, ct);

    // Must run inside the gateway's serializable transaction, before updating LastSeenAt.
    internal static async Task ContactAsync(FleetProDbContext db, VehicleDevice d, DateTimeOffset now, CancellationToken ct)
    {
        var anchor = d.LastSeenAt ?? d.PairedAt;
        if (anchor is null) return;
        if (now - anchor.Value > TimeSpan.FromSeconds(45))
        {
            if (!await HasTimeout(db, d.Id, anchor.Value, ct))
                Record(db, d, "ContactTimeout", now, "Contact gap inferred at next accepted request; exact disconnect time unknown.", anchor: anchor);
            Record(db, d, "ContactRestored", now, "Authenticated contact resumed after a gap greater than 45 seconds.", anchor: anchor);
        }
        else if (d.LastSeenAt is null)
            Record(db, d, "FirstContact", now, "First authenticated request after pairing.");
    }

    internal static void Evaluate(FleetProDbContext db, VehicleDevice d, DeviceGatewayEndpoints.SampleRequest sample, DateTimeOffset now)
    {
        var seconds = d.LastSampleAt is DateTimeOffset t ? (now - t).TotalSeconds : 0;
        var adjacent = d.LastSequence > 0 && sample.Sequence == (long)d.LastSequence + 1 && seconds >= 1 && seconds <= 15;
        if (adjacent && d.SpeedKph is double before && sample.SpeedKph is double after)
        {
            var rate = (after - before) / 3.6 / seconds;
            if (Math.Abs(rate) >= 3)
                Record(db, d, rate < 0 ? "RapidDeceleration" : "RapidAcceleration", now,
                    $"Average speed change over {seconds:F1} seconds of server receipt time; not an accelerometer or collision finding.",
                    sample.Sequence, d.LastSequence, rate, "m/s²");
        }
        // Demonstration thresholds, not manufacturer-approved limits. Record entry into a condition,
        // rather than every sample. A missing value or interrupted sequence breaks continuity.
        if (sample.CoolantCelsius is double coolant && coolant >= 110 &&
            (!adjacent || d.CoolantCelsius is not double oldCoolant || oldCoolant < 110))
            Record(db, d, "HighCoolantReading", now, "Illustrative coolant threshold reached (110 °C).", sample.Sequence, value: coolant, unit: "°C");
        if (sample.EngineRpm is >= 500 && sample.BatteryVolts is double volts && volts <= 11.5 &&
            (!adjacent || !(d.EngineRpm is >= 500 && d.BatteryVolts is <= 11.5)))
            Record(db, d, "LowVoltageReading", now, "Illustrative voltage threshold reached (11.5 V) while reported RPM is at least 500.", sample.Sequence, value: volts, unit: "V");
        if (sample.EngineRpm is double rpm && rpm >= 6500 && (!adjacent || d.EngineRpm is not >= 6500))
            Record(db, d, "HighRpmReading", now, "Illustrative RPM threshold reached (6500 RPM).", sample.Sequence, value: rpm, unit: "RPM");
    }

    internal static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/connectivity/black-box").RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(p => p.RequireRole("Administrator"));
        group.MapGet("/devices", async (FleetProDbContext db, CancellationToken ct) => Results.Ok(await
            (from d in Allowed(db).AsNoTracking() join v in db.Vehicles.AsNoTracking() on d.VehicleId equals v.VehicleId
             orderby v.RegistrationNumber, d.Label
             select new { d.Id, d.Label, d.Kind, d.RevokedAt, v.RegistrationNumber, v.Brand, v.Model }).ToListAsync(ct)));
        group.MapGet("/devices/{id:guid}/events", async Task<IResult> (Guid id, long? before, FleetProDbContext db, CancellationToken ct) =>
        {
            var allowed = Allowed(db).Where(d => d.Id == id);
            if (!await allowed.AnyAsync(ct)) return Results.NotFound();
            return Results.Ok(await db.Set<VehicleBlackBoxEvent>().AsNoTracking()
                .Where(e => e.DeviceId == id && allowed.Any() && (!before.HasValue || e.Id < before.Value))
                .OrderByDescending(e => e.Id).Take(100).ToListAsync(ct));
        });
        group.MapGet("/devices/{id:guid}/events/{eventId:long}", async Task<IResult> (Guid id, long eventId, FleetProDbContext db, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var allowed = Allowed(db).Where(d => d.Id == id);
            var evt = await db.Set<VehicleBlackBoxEvent>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == eventId && e.DeviceId == id && allowed.Any(), ct);
            if (evt is null) return Results.NotFound();
            var start = evt.ObservedAt.AddSeconds(-60); var end = evt.ObservedAt.AddSeconds(60);
            var q = db.Set<TelemetrySample>().AsNoTracking().Where(s => s.DeviceId == id && s.ReceivedAt >= start && s.ReceivedAt <= end);
            var earlier = await q.Where(s => s.ReceivedAt <= evt.ObservedAt).OrderByDescending(s => s.ReceivedAt).ThenByDescending(s => s.Id).Take(151).ToListAsync(ct);
            var later = await q.Where(s => s.ReceivedAt > evt.ObservedAt).OrderBy(s => s.ReceivedAt).ThenBy(s => s.Id).Take(151).ToListAsync(ct);
            var truncated = earlier.Count > 150 || later.Count > 150;
            var samples = earlier.Take(150).Concat(later.Take(150)).OrderBy(s => s.ReceivedAt).ThenBy(s => s.Id).ToList();
            var sequences = samples.Select(s => s.Sequence).ToArray();
            var gps = await db.Set<GpsPoint>().AsNoTracking().Where(p => p.DeviceId == id && sequences.Contains(p.Sequence))
                .Select(p => new { p.Sequence, p.Latitude, p.Longitude, p.TripId }).ToDictionaryAsync(p => p.Sequence, ct);
            var frames = samples.Select(s => new { s.Sequence, s.ReceivedAt, s.SourceKind, s.SpeedKph, s.EngineRpm,
                s.CoolantCelsius, s.BatteryVolts, gps = gps.GetValueOrDefault(s.Sequence) }).ToArray();
            await tx.CommitAsync(ct);
            return Results.Ok(new { @event = evt, windowStart = start, windowEnd = end, truncated, frames,
                disclaimer = "Server-received samples and illustrative event rules. Not a certified event data recorder, collision finding or reconstruction of cause." });
        });
    }
}

// A timeout is observed by the server, not a claim about physical disconnection.
internal sealed class BlackBoxContactMonitor(IServiceScopeFactory scopes, ILogger<BlackBoxContactMonitor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<FleetProDbContext>();
                var cutoff = DateTimeOffset.UtcNow.AddSeconds(-45);
                var ids = await BlackBoxEndpoints.Allowed(db).AsNoTracking().Where(d => d.RevokedAt == null &&
                    (d.LastSeenAt ?? d.PairedAt) < cutoff && !db.Set<VehicleBlackBoxEvent>().Any(e => e.DeviceId == d.Id &&
                        e.Kind == "ContactTimeout" && e.ContactAnchor == (d.LastSeenAt ?? d.PairedAt)))
                    .OrderBy(d => d.Id).Select(d => d.Id).Take(100).ToListAsync(stoppingToken);
                foreach (var id in ids)
                {
                    await using var itemScope = scopes.CreateAsyncScope();
                    var itemDb = itemScope.ServiceProvider.GetRequiredService<FleetProDbContext>();
                    await using var tx = await itemDb.Database.BeginTransactionAsync(IsolationLevel.Serializable, stoppingToken);
                    var d = await BlackBoxEndpoints.Allowed(itemDb).SingleOrDefaultAsync(x => x.Id == id && x.RevokedAt == null, stoppingToken);
                    var now = DateTimeOffset.UtcNow;
                    if (d is not null && (d.LastSeenAt ?? d.PairedAt) is DateTimeOffset anchor && now - anchor > TimeSpan.FromSeconds(45) &&
                        !await BlackBoxEndpoints.HasTimeout(itemDb, id, anchor, stoppingToken))
                    {
                        BlackBoxEndpoints.Record(itemDb, d, "ContactTimeout", now, "Server observed no accepted contact for over 45 seconds; exact disconnect time unknown.", anchor: anchor);
                        await itemDb.SaveChangesAsync(stoppingToken);
                    }
                    await tx.CommitAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogWarning(ex, "Black Box contact monitor scan failed; will retry."); }
        }
    }
}
