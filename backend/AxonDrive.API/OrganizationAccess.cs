using AxonDrive.Domain.Entities;
using AxonDrive.Domain.Enums;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Claims;

namespace AxonDrive.API;

internal static class OrganizationAccess
{
    private const string Admin = "OrganizationAdmin";
    private const string Manager = "FleetManager";
    private const string Member = "Member";
    internal sealed record RoleChange(string? Role);
    internal sealed record InviteRequest(string? Username, string? Role);
    internal sealed record TransferRequest(int? ExpectedOwnerUserId, int? ExpectedOrganizationId, DateTimeOffset ExpectedAssignedAt, int? OwnerUserId, int? OrganizationId, string? Reason);
    internal static bool ValidRole(string? role) => role is Admin or Manager or Member;
    private static int Actor(ClaimsPrincipal u) => int.TryParse(u.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    private static IQueryable<OrganizationMembership> Members(FleetProDbContext db) => db.Set<OrganizationMembership>();
    private static Task<bool> IsAdmin(FleetProDbContext db, int org, int user, CancellationToken ct) => Members(db).AnyAsync(m => m.OrganizationId == org && m.UserId == user && m.Role == Admin && db.Users.Any(u => u.UserId == user && u.IsActive), ct);
    private static IResult Denied() => Results.StatusCode(403);
    private static IResult Conflict(string message) => Results.Conflict(new { message });
    private static IResult Bad(string message) => Results.BadRequest(new { message });
    private static IResult Saved() => Results.Ok(new { message = "Change saved." });

    // Re-evaluate membership inside each transaction, never trust a browser role or cookie claim.
    internal static async Task<IResult> ChangeMember(FleetProDbContext db, int actor, int org, int target, string? role, bool global, CancellationToken ct)
    {
        if (actor <= 0) return Results.Unauthorized();
        if (role is not null && !ValidRole(role)) return Bad("Invalid role.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!global && !await IsAdmin(db, org, actor, ct)) return Denied();
        var member = await Members(db).SingleOrDefaultAsync(m => m.OrganizationId == org && m.UserId == target, ct);
        if (member is null) return Results.NotFound();
        if (!global && (target == actor || member.Role == Admin || role == Admin)) return Denied();
        if (role is not null && !await db.Users.AnyAsync(u => u.UserId == target && u.IsActive, ct)) return Bad("Account is inactive.");
        if (member.Role == Admin && role != Admin && !await Members(db).AnyAsync(m => m.OrganizationId == org && m.UserId != target && m.Role == Admin && db.Users.Any(u => u.UserId == m.UserId && u.IsActive), ct))
            return Conflict("Assign another active organization administrator first.");
        // Revoke outstanding invitations when a member loses administrator authority.
        if (member.Role == Admin && role != Admin)
            await db.Set<OrganizationInvitation>().Where(i => i.OrganizationId == org && i.InvitedByUserId == target).ExecuteDeleteAsync(ct);
        if (role is null)
        {
            await db.Set<OrganizationInvitation>().Where(i => i.OrganizationId == org && i.UserId == target).ExecuteDeleteAsync(ct);
            db.Remove(member);
        }
        else member.Role = role;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Saved();
    }

    internal static void Map(RouteGroupBuilder group, RouteGroupBuilder admin)
    {
        admin.MapPut("/organizations/{orgId:int}/members/{memberId:int}/role", (int orgId, int memberId, RoleChange req, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
            ValidRole(req.Role) ? ChangeMember(db, Actor(user), orgId, memberId, req.Role, true, ct) : Task.FromResult(Bad("Invalid role.")));
        group.MapPut("/organizations/{orgId:int}/members/{memberId:int}/role", (int orgId, int memberId, RoleChange req, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
            ValidRole(req.Role) ? ChangeMember(db, Actor(user), orgId, memberId, req.Role, false, ct) : Task.FromResult(Bad("Invalid role.")));
        group.MapDelete("/organizations/{orgId:int}/members/{memberId:int}", (int orgId, int memberId, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) => ChangeMember(db, Actor(user), orgId, memberId, null, false, ct));
        group.MapGet("/organizations/{orgId:int}/team", async (int orgId, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var id = Actor(user);
            // Query includes the permission predicate, so a revoked member cannot read the directory.
            var authorized = Members(db).Where(m => m.OrganizationId == orgId && m.UserId == id && (m.Role == Admin || m.Role == Manager));
            if (!await authorized.AnyAsync(ct)) return Denied();
            var rows = await (from m in Members(db).AsNoTracking() join u in db.Users.AsNoTracking() on m.UserId equals u.UserId
                where m.OrganizationId == orgId && authorized.Any() orderby u.Username select new { m.UserId, u.Username, m.Role, u.IsActive }).ToListAsync(ct);
            return Results.Ok(rows);
        });
        group.MapPost("/organizations/{orgId:int}/invitations", async (int orgId, InviteRequest req, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var actor = Actor(user);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (!await IsAdmin(db, orgId, actor, ct)) return Denied();
            if (req.Role is not (Member or Manager) || string.IsNullOrWhiteSpace(req.Username) || req.Username.Length > 256) return Bad("Choose a valid account and role.");
            var target = await db.Users.SingleOrDefaultAsync(u => u.Username == req.Username.Trim() && u.IsActive, ct);
            if (target is null || await Members(db).AnyAsync(m => m.OrganizationId == orgId && m.UserId == target.UserId, ct)) return Bad("Account is unavailable for invitation.");
            var invitations = db.Set<OrganizationInvitation>();
            var invite = await invitations.SingleOrDefaultAsync(i => i.OrganizationId == orgId && i.UserId == target.UserId, ct);
            if (invite is not null && invite.ExpiresAt > DateTimeOffset.UtcNow) return Conflict("An invitation is already pending.");
            if (invite is null) { invite = new OrganizationInvitation { OrganizationId = orgId, UserId = target.UserId }; invitations.Add(invite); }
            invite.Role = req.Role; invite.InvitedByUserId = actor; invite.ExpiresAt = DateTimeOffset.UtcNow.AddDays(7);
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return Saved();
        });
        group.MapGet("/invitations", async (FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var id = Actor(user); var now = DateTimeOffset.UtcNow;
            return Results.Ok(await (from i in db.Set<OrganizationInvitation>().AsNoTracking() join o in db.Set<FleetOrganization>() on i.OrganizationId equals o.Id
                where i.UserId == id && i.ExpiresAt > now && Members(db).Any(m => m.OrganizationId == i.OrganizationId && m.UserId == i.InvitedByUserId && m.Role == Admin && db.Users.Any(u => u.UserId == m.UserId && u.IsActive))
                select new { i.Id, organizationName = o.Name, i.Role, i.ExpiresAt }).ToListAsync(ct));
        });
        group.MapPost("/invitations/{id:int}/accept", async (int id, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var actor = Actor(user);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var invite = await db.Set<OrganizationInvitation>().SingleOrDefaultAsync(i => i.Id == id && i.UserId == actor, ct);
            if (invite is null) return Results.NotFound();
            if (invite.ExpiresAt <= DateTimeOffset.UtcNow || !await IsAdmin(db, invite.OrganizationId, invite.InvitedByUserId, ct) || !await db.Users.AnyAsync(u => u.UserId == actor && u.IsActive, ct)) return Conflict("Invitation is no longer valid.");
            if (await Members(db).AnyAsync(m => m.OrganizationId == invite.OrganizationId && m.UserId == actor, ct)) return Conflict("Already a member.");
            db.Add(new OrganizationMembership { OrganizationId = invite.OrganizationId, UserId = actor, Role = invite.Role, AddedByUserId = invite.InvitedByUserId, AddedAt = DateTimeOffset.UtcNow });
            db.Remove(invite); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return Saved();
        });
        group.MapDelete("/invitations/{id:int}", async (int id, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var actor = Actor(user);
            var count = await db.Set<OrganizationInvitation>().Where(i => i.Id == id && i.UserId == actor).ExecuteDeleteAsync(ct);
            return count == 1 ? Saved() : Results.NotFound();
        });
        group.MapGet("/organizations/{orgId:int}/invitations", async (int orgId, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var actor = Actor(user);
            if (!await IsAdmin(db, orgId, actor, ct)) return Denied();
            return Results.Ok(await (from i in db.Set<OrganizationInvitation>().AsNoTracking() join u in db.Users on i.UserId equals u.UserId
                where i.OrganizationId == orgId && i.ExpiresAt > DateTimeOffset.UtcNow && Members(db).Any(m => m.OrganizationId == orgId && m.UserId == actor && m.Role == Admin)
                select new { i.Id, u.Username, i.Role, i.ExpiresAt }).ToListAsync(ct));
        });
        group.MapDelete("/organizations/{orgId:int}/invitations/{id:int}", async (int orgId, int id, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var actor = Actor(user);
            if (!await IsAdmin(db, orgId, actor, ct)) return Denied();
            var count = await db.Set<OrganizationInvitation>().Where(i => i.OrganizationId == orgId && i.Id == id && Members(db).Any(m => m.OrganizationId == orgId && m.UserId == actor && m.Role == Admin)).ExecuteDeleteAsync(ct);
            return count == 1 ? Saved() : Results.NotFound();
        });
        admin.MapPost("/ownerships/{vehicleId:int}/transfer", async (int vehicleId, TransferRequest req, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var actor = Actor(user); var reason = req.Reason?.Trim();
            if (actor <= 0) return Results.Unauthorized();
            if ((req.OwnerUserId is null) == (req.OrganizationId is null) || string.IsNullOrWhiteSpace(reason) || reason.Length > 500) return Bad("Choose one new owner and give a reason (1–500 characters).");
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var ownership = await db.Set<VehicleOwnership>().SingleOrDefaultAsync(s => s.VehicleId == vehicleId, ct);
            if (ownership is null) return Results.NotFound();
            if (ownership.OwnerUserId != req.ExpectedOwnerUserId || ownership.OrganizationId != req.ExpectedOrganizationId || ownership.AssignedAt != req.ExpectedAssignedAt) return Conflict("Ownership has changed. Refresh before transferring.");
            if (ownership.OwnerUserId == req.OwnerUserId && ownership.OrganizationId == req.OrganizationId) return Bad("Select a different owner.");
            if (!await db.Vehicles.AnyAsync(v => v.VehicleId == vehicleId && (v.Status == VehicleStatus.Available || v.Status == VehicleStatus.Inactive), ct)) return Conflict("Only Available or Inactive vehicles may be transferred.");
            if (req.OwnerUserId is int owner && !await db.Users.AnyAsync(u => u.UserId == owner && u.IsActive, ct)) return Bad("Select an active account.");
            if (req.OrganizationId is int org && !await db.Set<FleetOrganization>().AnyAsync(o => o.Id == org, ct)) return Bad("Select an existing organization.");
            var now = DateTimeOffset.UtcNow;
            db.Add(new OwnershipTransferEvent { VehicleId = vehicleId, PreviousOwnerUserId = ownership.OwnerUserId, PreviousOrganizationId = ownership.OrganizationId, NewOwnerUserId = req.OwnerUserId, NewOrganizationId = req.OrganizationId, ActorUserId = actor, Reason = reason, OccurredAt = now });
            ownership.OwnerUserId = req.OwnerUserId; ownership.OrganizationId = req.OrganizationId; ownership.AssignedAt = now; ownership.AssignedByUserId = actor;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return Saved();
        });
        admin.MapGet("/ownerships/{vehicleId:int}/history", async (int vehicleId, FleetProDbContext db, CancellationToken ct) => Results.Ok(await db.Set<OwnershipTransferEvent>().AsNoTracking().Where(e => e.VehicleId == vehicleId).OrderByDescending(e => e.Id).Take(100).ToListAsync(ct)));
    }
}
