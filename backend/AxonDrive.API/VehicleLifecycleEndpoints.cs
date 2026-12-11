using AxonDrive.Domain.Entities;
using AxonDrive.Domain.Enums;
using AxonDrive.Domain.Rules;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace AxonDrive.API;

internal sealed record LifecycleChangeRequest(string? ExpectedStatus, string? NewStatus, string? Reason);

internal static class VehicleLifecycleEndpoints
{
    internal static void Map(RouteGroupBuilder read, RouteGroupBuilder write, string? writeRole)
    {
        read.MapGet("/{id:int}/lifecycle", (int id, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
            ReadAsync(id, db, !string.IsNullOrWhiteSpace(writeRole) && user.IsInRole(writeRole), ct));
        write.MapPost("/{id:int}/lifecycle", ChangeAsync);
    }

    private static async Task<IResult> ReadAsync(int id, FleetProDbContext db, bool canWrite, CancellationToken ct)
    {
        var vehicle = await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.VehicleId == id, ct);
        if (vehicle is null) return Results.NotFound(new { message = "Vehicle not found." });
        var history = await db.Set<VehicleLifecycleEvent>().AsNoTracking()
            .Where(x => x.VehicleId == id).OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id)
            .Take(100).ToListAsync(ct);
        return Results.Ok(new
        {
            currentStatus = vehicle.Status.ToString(),
            canWrite,
            allowedStatuses = canWrite ? VehicleLifecycleRules.AllowedFrom(vehicle.Status).Select(x => x.ToString()).ToArray() : Array.Empty<string>(),
            events = history.Select(x => new { id = x.Id.ToString(), previousStatus = x.PreviousStatus.ToString(),
                newStatus = x.NewStatus.ToString(), x.Reason, x.ActorUsername, x.OccurredAt })
        });
    }

    private static bool TryStatus(string? value, out VehicleStatus status) =>
        Enum.TryParse(value, false, out status) && Enum.IsDefined(status) && status.ToString() == value;

    private static async Task<IResult> ChangeAsync(int id, LifecycleChangeRequest request, FleetProDbContext db,
        ClaimsPrincipal user, CancellationToken ct)
    {
        if (!TryStatus(request.ExpectedStatus, out var expected) || !TryStatus(request.NewStatus, out var target))
            return Results.BadRequest(new { message = "Select a supported status." });
        var reason = request.Reason?.Trim();
        if (reason is null || reason.Length < 3 || reason.Length > 500)
            return Results.BadRequest(new { message = "Enter a reason between 3 and 500 characters." });
        var actor = user.Identity?.Name;
        if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId <= 0 ||
            string.IsNullOrWhiteSpace(actor) || actor.Length > 256)
            return Results.Unauthorized();
        if (!VehicleLifecycleRules.AllowedFrom(expected).Contains(target))
            return Results.BadRequest(new { message = "This lifecycle transition is not permitted." });

        // Atomic conditional update + append-only history. Never trust an actor supplied by the client.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var changed = await db.Vehicles.Where(x => x.VehicleId == id && x.Status == expected)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, target)
                .SetProperty(x => x.UpdatedAt, (DateTime?)now.UtcDateTime), ct);
        if (changed != 1)
        {
            await transaction.RollbackAsync(ct);
            if (!await db.Vehicles.AnyAsync(x => x.VehicleId == id, ct))
                return Results.NotFound(new { message = "Vehicle not found." });
            return Results.Conflict(new { message = "The vehicle status changed. Refresh before trying again." });
        }
        db.Set<VehicleLifecycleEvent>().Add(new VehicleLifecycleEvent
        {
            VehicleId = id, PreviousStatus = expected, NewStatus = target, Reason = reason,
            ActorUserId = userId, ActorUsername = actor, OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { message = "Vehicle lifecycle updated.", currentStatus = target.ToString() });
    }
}
