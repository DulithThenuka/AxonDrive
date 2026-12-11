using AxonDrive.Domain.Entities;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AxonDrive.API;

internal static class DiagnosticEndpoints
{
    // A complete snapshot of both supported lists from ONE reporting gateway. Never send an
    // empty list for an unsuccessful/unsupported scan. No ECU clear or command capability.
    internal sealed record ScanRequest(bool Complete, string[]? Confirmed, string[]? Pending);
    private static readonly Regex CodePattern = new(@"\A[PCBU][0-3][0-9A-F]{3}\z", RegexOptions.CultureInvariant);
    internal static bool Valid(ScanRequest? scan) => scan is null ||
        (scan.Complete && ValidList(scan.Confirmed) && ValidList(scan.Pending));
    private static bool ValidList(string[]? codes) => codes is not null && codes.Length <= 32 &&
        codes.All(c => c is not null && c.Length == 5 && CodePattern.IsMatch(c)) &&
        codes.Distinct(StringComparer.Ordinal).Count() == codes.Length;

    // Called only after device authentication, sequence validation and vehicle eligibility,
    // in the same serializable transaction as the telemetry sample and Black Box events.
    internal static async Task AppendAsync(FleetProDbContext db, VehicleDevice d, int sequence,
        ScanRequest scan, DateTimeOffset now, CancellationToken ct)
    {
        var confirmed = scan.Confirmed!; var pending = scan.Pending!;
        var desired = pending.ToDictionary(c => c, _ => "Pending", StringComparer.Ordinal);
        foreach (var code in confirmed) desired[code] = "Active";
        var codes = desired.Keys.ToArray();
        var query = db.Set<DiagnosticFault>().Where(f => f.DeviceId == d.Id);
        var existing = await (codes.Length == 0 ? query.Where(f => f.State != "Resolved") :
            query.Where(f => f.State != "Resolved" || codes.Contains(f.Code))).ToListAsync(ct);
        var byCode = existing.ToDictionary(f => f.Code, StringComparer.Ordinal);
        var changed = 0;
        foreach (var (code, state) in desired)
        {
            if (!byCode.TryGetValue(code, out var fault))
            {
                db.Add(new DiagnosticFault { DeviceId = d.Id, Code = code, State = state,
                    FirstReportedAt = now, LastReportedAt = now, StateChangedAt = now, LastScanSequence = sequence });
                changed++;
            }
            else
            {
                if (fault.State != state) { fault.State = state; fault.StateChangedAt = now; changed++; }
                fault.LastReportedAt = now; fault.LastScanSequence = sequence;
            }
        }
        foreach (var fault in existing.Where(f => f.State != "Resolved" && !desired.ContainsKey(f.Code)))
        {
            fault.State = "Resolved"; fault.StateChangedAt = now; fault.LastScanSequence = sequence; changed++;
        }
        db.Add(new DiagnosticScan { DeviceId = d.Id, Sequence = sequence, ReceivedAt = now, SourceKind = d.Kind,
            ConfirmedJson = JsonSerializer.Serialize(confirmed.OrderBy(c => c)),
            PendingJson = JsonSerializer.Serialize(pending.OrderBy(c => c)) });
        if (changed > 0)
            BlackBoxEndpoints.Record(db, d, "DiagnosticStateChanged", now,
                $"Complete reported diagnostic snapshot changed {changed} code state(s). Not a verified repair or cause.", sequence);
    }

    private static string[] Codes(string json) => JsonSerializer.Deserialize<string[]>(json) ?? Array.Empty<string>();
    private static object Scan(DiagnosticScan s) => new { s.Sequence, s.ReceivedAt, s.SourceKind,
        confirmed = Codes(s.ConfirmedJson), pending = Codes(s.PendingJson) };
    internal static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/connectivity/diagnostics").RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(p => p.RequireRole("Administrator"));
        group.MapGet("/devices", async (FleetProDbContext db, CancellationToken ct) => Results.Ok(await
            (from d in BlackBoxEndpoints.Allowed(db).AsNoTracking() join v in db.Vehicles.AsNoTracking() on d.VehicleId equals v.VehicleId
             orderby v.RegistrationNumber, d.Label
             select new { d.Id, d.Label, d.Kind, d.RevokedAt, v.RegistrationNumber, v.Brand, v.Model }).ToListAsync(ct)));
        group.MapGet("/devices/{id:guid}/summary", async Task<IResult> (Guid id, FleetProDbContext db, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var d = await BlackBoxEndpoints.Allowed(db).AsNoTracking().Where(d => d.Id == id)
                .Select(d => new { d.Id, d.Kind, d.RevokedAt }).SingleOrDefaultAsync(ct);
            if (d is null) return Results.NotFound();
            var query = db.Set<DiagnosticFault>().AsNoTracking().Where(f => f.DeviceId == id);
            var open = await query.Where(f => f.State != "Resolved").OrderBy(f => f.Code).Take(64).ToListAsync(ct);
            var resolved = await query.Where(f => f.State == "Resolved").OrderByDescending(f => f.StateChangedAt).ThenBy(f => f.Code).Take(101).ToListAsync(ct);
            var scans = await db.Set<DiagnosticScan>().AsNoTracking().Where(s => s.DeviceId == id).OrderByDescending(s => s.Sequence).Take(51).ToListAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { device = d, serverTime = DateTimeOffset.UtcNow, faults = open.Concat(resolved.Take(100)),
                scans = scans.Take(50).Select(Scan), olderScans = scans.Count > 50, olderResolved = resolved.Count > 100 });
        });
        group.MapGet("/devices/{id:guid}/scans/{sequence:int}", async Task<IResult> (Guid id, int sequence, FleetProDbContext db, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (!await BlackBoxEndpoints.Allowed(db).AnyAsync(d => d.Id == id, ct)) return Results.NotFound();
            var s = await db.Set<DiagnosticScan>().AsNoTracking().SingleOrDefaultAsync(s => s.DeviceId == id && s.Sequence == sequence, ct);
            if (s is null) return Results.NotFound();
            var sample = await db.Set<TelemetrySample>().AsNoTracking().Where(t => t.DeviceId == id && t.Sequence == sequence)
                .Select(t => new { t.ReceivedAt, t.SpeedKph, t.EngineRpm, t.CoolantCelsius, t.BatteryVolts }).SingleOrDefaultAsync(ct);
            var events = await db.Set<VehicleBlackBoxEvent>().AsNoTracking().Where(e => e.DeviceId == id && e.Sequence == sequence)
                .OrderBy(e => e.Id).Select(e => new { e.Id, e.Kind, e.Detail, e.Value, e.Unit, e.ObservedAt }).ToListAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { scan = Scan(s), sample, events, disclaimer = "Same device and sequence only; correlation does not establish causation. Resolved means not reported in a later complete supported scan, not verified repair." });
        });
    }
}
