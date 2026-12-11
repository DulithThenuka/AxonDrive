using System.Data;
using System.Net;
using System.Security.Cryptography;
using AxonDrive.Domain.Entities;
using AxonDrive.Domain.Enums;
using AxonDrive.Infrastructure.Data;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AxonDrive.API;

// Only these explicitly marked, non-cookie-authenticated endpoints bypass browser CSRF.
internal sealed class DeviceCredentialEndpoint { }

internal static class DeviceGatewayEndpoints
{
    internal sealed record ProvisionRequest(int VehicleId, string? Label, string? Kind);
    internal sealed record PairRequest(string? Code);
    internal sealed record SampleRequest(int Sequence, double? SpeedKph, double? EngineRpm, double? CoolantCelsius, double? BatteryVolts, double? Latitude = null, double? Longitude = null, DiagnosticEndpoints.ScanRequest? Diagnostics = null);
    private static string Secret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Convert.FromHexString(value)));
    private static bool Matches(string? candidate, string? stored)
    {
        if (candidate?.Length != 64 || stored?.Length != 64) return false;
        try { return CryptographicOperations.FixedTimeEquals(SHA256.HashData(Convert.FromHexString(candidate)), Convert.FromHexString(stored)); }
        catch (FormatException) { return false; }
    }
    private static string? Bearer(HttpContext http)
    {
        var header = http.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] : null;
    }
    private static bool TransportOk(HttpContext http, IWebHostEnvironment env) => http.Request.IsHttps ||
        (env.IsDevelopment() && http.Connection.RemoteIpAddress is IPAddress ip && IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip));
    private static IQueryable<Vehicle> Eligible(FleetProDbContext db) => db.Vehicles.Where(v =>
        v.Status != VehicleStatus.Sold && v.Status != VehicleStatus.Retired &&
        !db.Set<VehicleOwnership>().Any(o => o.VehicleId == v.VehicleId));
    private static IResult Bad(string message) => Results.BadRequest(new { message });
    private static IResult Conflict(string message) => Results.Conflict(new { message });
    private static bool InRange(double? value, double min, double max) => value is null || (double.IsFinite(value.Value) && value.Value >= min && value.Value <= max);
    private static bool ValidSample(SampleRequest s) => s.Sequence > 0 &&
        (s.SpeedKph.HasValue || s.EngineRpm.HasValue || s.CoolantCelsius.HasValue || s.BatteryVolts.HasValue || s.Latitude.HasValue) &&
        s.Latitude.HasValue == s.Longitude.HasValue && InRange(s.Latitude, -90, 90) && InRange(s.Longitude, -180, 180) &&
        InRange(s.SpeedKph, 0, 400) && InRange(s.EngineRpm, 0, 20000) &&
        InRange(s.CoolantCelsius, -60, 200) && InRange(s.BatteryVolts, 0, 60);
    internal static void MapDeviceGatewayEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/connectivity").RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(p => p.RequireRole("Administrator"));
        var role = app.Configuration["AxonDrive:FleetAccess:WriteRole"]?.Trim();
        var write = admin.MapGroup("").RequireAuthorization(p =>
        {
            if (string.IsNullOrWhiteSpace(role)) p.RequireAssertion(_ => false);
            else p.RequireRole(role);
        });
        admin.MapGet("/write-access", (HttpContext http) => Results.Ok(new { allowed = !string.IsNullOrWhiteSpace(role) && http.User.IsInRole(role) }));
        admin.MapGet("", async (FleetProDbContext db, CancellationToken ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            var vehicles = await Eligible(db).AsNoTracking().OrderBy(v => v.RegistrationNumber)
                .Select(v => new { v.VehicleId, v.RegistrationNumber, v.Brand, v.Model }).ToListAsync(ct);
            var eligible = vehicles.Select(v => v.VehicleId).ToHashSet();
            // Never select or serialize credential hashes to the browser.
            var records = await (from d in db.Set<VehicleDevice>().AsNoTracking()
                join v in db.Vehicles.AsNoTracking() on d.VehicleId equals v.VehicleId
                orderby d.CreatedAt descending
                select new { d.Id, d.VehicleId, d.Label, d.Kind, v.RegistrationNumber, v.Brand, v.Model,
                    d.CreatedAt, d.PairedAt, d.PairingExpiresAt, d.RevokedAt, d.LastSeenAt, d.LastSampleAt,
                    d.LastSequence, d.SpeedKph, d.EngineRpm, d.CoolantCelsius, d.BatteryVolts }).ToListAsync(ct);
            var devices = records.Select(d => new { d.Id, d.VehicleId, d.Label, d.Kind, d.RegistrationNumber, d.Brand, d.Model,
                d.CreatedAt, d.PairedAt, d.PairingExpiresAt, d.RevokedAt, d.LastSeenAt, d.LastSampleAt, d.LastSequence,
                d.SpeedKph, d.EngineRpm, d.CoolantCelsius, d.BatteryVolts,
                status = d.RevokedAt.HasValue ? "Revoked" : !eligible.Contains(d.VehicleId) ? "Blocked" :
                    !d.PairedAt.HasValue ? (d.PairingExpiresAt > now ? "Awaiting pairing" : "Pairing expired") :
                    d.LastSeenAt >= now.AddSeconds(-45) ? "Online" : "Offline" });
            return Results.Ok(new { devices, vehicles, serverTime = now });
        });
        write.MapPost("/devices", async Task<IResult> (ProvisionRequest req, FleetProDbContext db, CancellationToken ct) =>
        {
            var label = req.Label?.Trim();
            if (req.VehicleId <= 0 || string.IsNullOrWhiteSpace(label) || label.Length > 80 || req.Kind is not ("Simulator" or "ObdGateway"))
                return Bad("Select a vehicle, device type and label (1–80 characters).");
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (!await Eligible(db).AnyAsync(v => v.VehicleId == req.VehicleId, ct)) return Conflict("Vehicle is not eligible for this administrator-only gateway.");
            var code = Secret(); var now = DateTimeOffset.UtcNow;
            var device = new VehicleDevice { Id = Guid.NewGuid(), VehicleId = req.VehicleId, Label = label, Kind = req.Kind!,
                CreatedAt = now, PairingHash = Hash(code), PairingExpiresAt = now.AddMinutes(10) };
            db.Add(device); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return Results.Json(new { deviceId = device.Id, pairingCode = code, expiresAt = device.PairingExpiresAt }, statusCode: 201);
        });
        write.MapPost("/devices/{id:guid}/revoke", async Task<IResult> (Guid id, FleetProDbContext db, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var d = await db.Set<VehicleDevice>().SingleOrDefaultAsync(d => d.Id == id, ct);
            if (d is null) return Results.NotFound();
            if (d.RevokedAt is null) BlackBoxEndpoints.Record(db, d, "DeviceRevoked", DateTimeOffset.UtcNow, "Administrator revoked device credentials.");
            d.RevokedAt ??= DateTimeOffset.UtcNow; d.TokenHash = null; d.PairingHash = null; d.PairingExpiresAt = null;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return Results.Ok(new { message = "Device revoked." });
        });
        GpsEndpoints.Map(app);
        BlackBoxEndpoints.Map(app);
        DiagnosticEndpoints.Map(app);
        var gateway = app.MapGroup("/api/device-gateway").AllowAnonymous().WithMetadata(new DeviceCredentialEndpoint());
        gateway.MapPost("/{id:guid}/pair", async Task<IResult> (Guid id, PairRequest req, FleetProDbContext db, HttpContext http, IWebHostEnvironment env, CancellationToken ct) =>
        {
            if (!TransportOk(http, env)) return Results.StatusCode(403);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var d = await db.Set<VehicleDevice>().SingleOrDefaultAsync(d => d.Id == id, ct);
            var now = DateTimeOffset.UtcNow;
            if (d is null || d.RevokedAt.HasValue || d.PairedAt.HasValue || !(d.PairingExpiresAt > now) || !Matches(req.Code, d.PairingHash)) return Results.Unauthorized();
            if (!await Eligible(db).AnyAsync(v => v.VehicleId == d.VehicleId, ct)) return Results.StatusCode(403);
            var token = Secret(); d.TokenHash = Hash(token); d.PairingHash = null; d.PairingExpiresAt = null; d.PairedAt = now;
            BlackBoxEndpoints.Record(db, d, "DevicePaired", now, "One-time pairing completed.");
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return Results.Ok(new { deviceId = id, deviceToken = token, kind = d.Kind, nextSequence = 1 });
        }).RequireRateLimiting("device-pair");
        gateway.MapPost("/{id:guid}/heartbeat", (Guid id, FleetProDbContext db, HttpContext http, IWebHostEnvironment env, CancellationToken ct) => Receive(id, null, db, http, env, ct)).RequireRateLimiting("device-ingest");
        gateway.MapPost("/{id:guid}/telemetry", (Guid id, SampleRequest req, FleetProDbContext db, HttpContext http, IWebHostEnvironment env, CancellationToken ct) => Receive(id, req, db, http, env, ct)).RequireRateLimiting("device-ingest");
    }
    private static async Task<IResult> Receive(Guid id, SampleRequest? sample, FleetProDbContext db, HttpContext http, IWebHostEnvironment env, CancellationToken ct)
    {
        if (!TransportOk(http, env)) return Results.StatusCode(403);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var d = await db.Set<VehicleDevice>().SingleOrDefaultAsync(d => d.Id == id, ct);
        if (d is null || d.RevokedAt.HasValue || !d.PairedAt.HasValue || !Matches(Bearer(http), d.TokenHash)) return Results.Unauthorized();
        if (!await Eligible(db).AnyAsync(v => v.VehicleId == d.VehicleId, ct)) return Results.StatusCode(403);
        var now = DateTimeOffset.UtcNow;
        if (sample is not null)
        {
            if (!ValidSample(sample)) return Bad("Invalid sample. Supply at least one reading within gateway bounds.");
            if (!DiagnosticEndpoints.Valid(sample.Diagnostics)) return Bad("Invalid diagnostic scan. Supply complete confirmed and pending lists (up to 32 unique uppercase five-character codes each).");
            if (sample.Sequence <= d.LastSequence) return Conflict("Duplicate or out-of-order sequence.");
            if (sample.Latitude is double lat && sample.Longitude is double lon)
                await GpsEndpoints.AppendAsync(db, d, sample.Sequence, lat, lon, now, ct);
            BlackBoxEndpoints.Evaluate(db, d, sample, now);
            if (sample.Diagnostics is not null)
                await DiagnosticEndpoints.AppendAsync(db, d, sample.Sequence, sample.Diagnostics, now, ct);
            d.LastSequence = sample.Sequence; d.LastSampleAt = now;
            d.SpeedKph = sample.SpeedKph; d.EngineRpm = sample.EngineRpm;
            d.CoolantCelsius = sample.CoolantCelsius; d.BatteryVolts = sample.BatteryVolts;
            // Append only after authentication, eligibility, bounds and sequence validation.
            db.Add(new TelemetrySample { DeviceId = id, Sequence = sample.Sequence, ReceivedAt = now,
                SourceKind = d.Kind, SpeedKph = sample.SpeedKph, EngineRpm = sample.EngineRpm,
                CoolantCelsius = sample.CoolantCelsius, BatteryVolts = sample.BatteryVolts });
        }
        await BlackBoxEndpoints.ContactAsync(db, d, now, ct);
        d.LastSeenAt = now; await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        // Persistence is authoritative. A lost notification must not turn a committed sample into a failed request.
        try
        {
            var hub = http.RequestServices.GetRequiredService<IHubContext<TelemetryHub>>();
            await hub.Clients.All.SendAsync("TelemetryChanged");
        }
        catch (Exception ex)
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("AxonDrive.Telemetry")
                .LogWarning(ex, "Telemetry notification failed after commit.");
        }
        return Results.Ok(new { accepted = true, receivedAt = now, lastSequence = d.LastSequence });
    }
}
