using AxonDrive.Domain.Entities;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Data;

namespace AxonDrive.API;

internal sealed record NewOrganization(string? Name);
internal sealed record AddOrganizationMember(int UserId, string? Role);
internal sealed record AssignVehicleOwnership(int VehicleId, int? OwnerUserId, int? OrganizationId);

internal static class WorkspaceEndpoints
{
    private static int UserId(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    internal static void MapWorkspaceEndpoints(this WebApplication app)
    {
        var readRole = app.Configuration["AxonDrive:FleetAccess:Role"]?.Trim();
        var writeRole = app.Configuration["AxonDrive:FleetAccess:WriteRole"]?.Trim();
        var adminRole = app.Configuration["AxonDrive:Ownership:AdminRole"]?.Trim();
        bool CanManage(ClaimsPrincipal user) => user.IsInRole("Administrator") && !string.IsNullOrWhiteSpace(readRole) && user.IsInRole(readRole) &&
            !string.IsNullOrWhiteSpace(writeRole) && user.IsInRole(writeRole) &&
            !string.IsNullOrWhiteSpace(adminRole) && user.IsInRole(adminRole);

        var group = app.MapGroup("/api/workspaces").RequireAuthorization();
        group.MapGet("", async (FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var id = UserId(user);
            if (id <= 0) return Results.Unauthorized();
            var memberships = db.Set<OrganizationMembership>().AsNoTracking().Where(x => x.UserId == id);
            var organizations = await db.Set<FleetOrganization>().AsNoTracking()
                .Where(o => memberships.Any(m => m.OrganizationId == o.Id))
                .OrderBy(o => o.Name).Select(o => new { o.Id, o.Name, Role = memberships.Where(m => m.OrganizationId == o.Id).Select(m => m.Role).First() }).ToListAsync(ct);
            // The access predicate is applied in SQL to every vehicle, not in the browser.
            var vehicles = await (from s in db.Set<VehicleOwnership>().AsNoTracking()
                                  join v in db.Vehicles.AsNoTracking() on s.VehicleId equals v.VehicleId
                                  where s.OwnerUserId == id || (s.OrganizationId != null && memberships.Any(m => m.OrganizationId == s.OrganizationId))
                                  orderby v.Brand, v.Model, v.VehicleId
                                  select new { v.VehicleId, v.Brand, v.Model, v.RegistrationNumber, v.ManufacturingYear,
                                      v.Status, v.FuelType, v.CurrentMileage, s.OrganizationId }).ToListAsync(ct);
            return Results.Ok(new { organizations, vehicles = vehicles.Select(v => new { v.VehicleId, v.Brand, v.Model,
                v.RegistrationNumber, v.ManufacturingYear, status = v.Status.ToString(), fuel = v.FuelType.ToString(),
                v.CurrentMileage, v.OrganizationId }), canManage = CanManage(user) });
        });

        var admin = group.MapGroup("/admin").RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(p => p.RequireAssertion(c => CanManage(c.User)));
        admin.MapGet("", async (FleetProDbContext db, CancellationToken ct) => Results.Ok(new
        {
            organizations = await db.Set<FleetOrganization>().AsNoTracking().OrderBy(o => o.Name).Select(o => new { o.Id, o.Name }).ToListAsync(ct),
            users = await db.Users.AsNoTracking().Where(u => u.IsActive).OrderBy(u => u.Username)
                .Select(u => new { id = u.UserId, name = u.Username }).ToListAsync(ct),
            memberships = await db.Set<OrganizationMembership>().AsNoTracking().Select(m => new { m.OrganizationId, m.UserId, m.Role }).ToListAsync(ct),
            vehicles = await db.Vehicles.AsNoTracking().OrderBy(v => v.RegistrationNumber)
                .Select(v => new { id = v.VehicleId, name = v.RegistrationNumber + " / " + v.Brand + " " + v.Model }).ToListAsync(ct),
            ownerships = await db.Set<VehicleOwnership>().AsNoTracking().Select(s => new { s.VehicleId, s.OwnerUserId, s.OrganizationId, s.AssignedAt }).ToListAsync(ct)
        }));
        admin.MapPost("/organizations", async (NewOrganization request, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var name = request.Name?.Trim();
            var actor = UserId(user);
            if (actor <= 0) return Results.Unauthorized();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 120) return Results.BadRequest(new { message = "Enter an organization name (1–120 characters)." });
            if (await db.Set<FleetOrganization>().AnyAsync(o => o.Name == name, ct)) return Results.Conflict(new { message = "Organization already exists." });
            db.Set<FleetOrganization>().Add(new FleetOrganization { Name = name, CreatedByUserId = actor, CreatedAt = DateTimeOffset.UtcNow });
            return await SaveAsync(db, ct);
        });
        admin.MapPost("/organizations/{orgId:int}/members", async (int orgId, AddOrganizationMember request, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var actor = UserId(user);
            if (actor <= 0) return Results.Unauthorized();
            var role = request.Role ?? "Member";
            if (!OrganizationAccess.ValidRole(role)) return Results.BadRequest(new { message = "Invalid organization role." });
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (!await db.Set<FleetOrganization>().AnyAsync(o => o.Id == orgId, ct) ||
                !await db.Users.AnyAsync(u => u.UserId == request.UserId && u.IsActive, ct)) return Results.BadRequest(new { message = "Choose an existing organization and active user." });
            if (await db.Set<OrganizationMembership>().AnyAsync(m => m.OrganizationId == orgId && m.UserId == request.UserId, ct)) return Results.Conflict(new { message = "Membership already exists." });
            await db.Set<OrganizationInvitation>().Where(i => i.OrganizationId == orgId && i.UserId == request.UserId).ExecuteDeleteAsync(ct);
            db.Set<OrganizationMembership>().Add(new OrganizationMembership { OrganizationId = orgId, UserId = request.UserId, Role = role, AddedByUserId = actor, AddedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { message = "Membership granted." });
        });
        admin.MapDelete("/organizations/{orgId:int}/members/{memberId:int}", (int orgId, int memberId, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
            OrganizationAccess.ChangeMember(db, UserId(user), orgId, memberId, null, true, ct));
        OrganizationAccess.Map(group, admin);
        admin.MapPost("/ownerships", async (AssignVehicleOwnership request, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var actor = UserId(user);
            if (actor <= 0) return Results.Unauthorized();
            if ((request.OwnerUserId is null) == (request.OrganizationId is null)) return Results.BadRequest(new { message = "Select exactly one owner." });
            if (!await db.Vehicles.AnyAsync(v => v.VehicleId == request.VehicleId, ct)) return Results.NotFound(new { message = "Vehicle not found." });
            if (request.OwnerUserId is int owner && !await db.Users.AnyAsync(u => u.UserId == owner && u.IsActive, ct)) return Results.BadRequest(new { message = "Select an active owner." });
            if (request.OrganizationId is int org && !await db.Set<FleetOrganization>().AnyAsync(o => o.Id == org, ct)) return Results.BadRequest(new { message = "Select an existing organization." });
            if (await db.Set<VehicleOwnership>().AnyAsync(s => s.VehicleId == request.VehicleId, ct)) return Results.Conflict(new { message = "Vehicle already has an owner. Use the controlled transfer workflow." });
            db.Set<VehicleOwnership>().Add(new VehicleOwnership { VehicleId = request.VehicleId, OwnerUserId = request.OwnerUserId, OrganizationId = request.OrganizationId, AssignedByUserId = actor, AssignedAt = DateTimeOffset.UtcNow });
            return await SaveAsync(db, ct);
        });
    }

    private static async Task<IResult> SaveAsync(FleetProDbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return Results.Ok(new { message = "Workspace updated." }); }
        catch (DbUpdateException) { return Results.Conflict(new { message = "The change could not be saved. Refresh and check the existing records." }); }
    }
}
