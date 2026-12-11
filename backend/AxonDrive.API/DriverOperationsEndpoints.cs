using AxonDrive.Application.DTOs;
using AxonDrive.Application.Interfaces;
using AxonDrive.Domain.Entities;
using AxonDrive.Domain.Enums;
using AxonDrive.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Claims;

namespace AxonDrive.API;

internal static class DriverOperationsEndpoints
{
    internal sealed record AssignRequest(int VehicleId, decimal? StartMileage, string? Notes, bool LicenseCategoryConfirmed);
    internal sealed record CompleteRequest(decimal? EndMileage, string? Notes);
    private static IResult Bad(string message) => Results.BadRequest(new { message });
    private static IResult Conflict(string message) => Results.Conflict(new { message });
    private static IResult Saved(string message) => Results.Ok(new { message });
    private static bool Fits(string? value, int length) => value is null || value.Length <= length;
    private static bool Required(string? value, int length) => !string.IsNullOrWhiteSpace(value) && Fits(value, length);
    private static bool Mileage(decimal? value) => value is null || (value >= 0 && value <= 99999999999.9m && decimal.Round(value.Value, 1) == value.Value);
    private static DateTime Today => DateTime.Today;
    private static bool ValidDriver(string? employee, string? name, string? license, string? nic, string? phone, string? address, string? category, DateTime? expiry, DateTime? joining) =>
        Required(employee, 30) && Required(name, 150) && Required(license, 50) && Fits(nic, 20) && Fits(phone, 20) && Fits(address, 255) && Fits(category, 50) &&
        (expiry is null || expiry.Value.Date >= Today && expiry.Value.Date >= DateTime.UtcNow.Date) && (joining is null || joining.Value.Date <= Today);
    private static string? Ineligible(Driver d) => d.Status != DriverStatus.Active ? "Driver is not active." :
        d.LicenseExpiryDate is null ? "Record the license expiry date first." :
        d.LicenseExpiryDate.Value.Date < Today || d.LicenseExpiryDate.Value.Date < DateTime.UtcNow.Date ? "Driver license has expired." :
        string.IsNullOrWhiteSpace(d.LicenseCategory) ? "Record the license category first." : null;

    // Use the same SQL Server context and transaction as the legacy repository. A failed
    // validation or audit insert rolls back the entire operation. Filtered unique indexes
    // in the existing schema also prevent duplicate active assignments.
    private static async Task<IResult> Write(FleetProDbContext db, Func<Task<IResult>> action, CancellationToken ct)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await action();
            if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 }) await tx.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateException) { return Conflict("Database rejected the change. Refresh and check for duplicate or conflicting records."); }
        catch (SqlException ex) when (ex.Number is 1205 or 2601 or 2627) { return Conflict("A conflicting operation occurred. Refresh and try again."); }
    }

    private static async Task AddEvent(FleetProDbContext db, ClaimsPrincipal user, int vehicleId, VehicleStatus from, VehicleStatus to, string reason, CancellationToken ct)
    {
        if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) || actor <= 0) throw new InvalidOperationException("Invalid actor.");
        db.Add(new VehicleLifecycleEvent { VehicleId = vehicleId, PreviousStatus = from, NewStatus = to, Reason = reason, ActorUserId = actor, ActorUsername = user.Identity?.Name ?? "Unknown", OccurredAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
    }

    internal static void Map(RouteGroupBuilder read, WebApplication app)
    {
        var role = app.Configuration["AxonDrive:FleetAccess:WriteRole"]?.Trim();
        var write = read.MapGroup("").RequireAuthorization(p => {
            if (string.IsNullOrWhiteSpace(role)) p.RequireAssertion(_ => false); else p.RequireRole(role);
        });
        write.MapGet("/write-access", () => Results.Ok(new { allowed = true }));
        write.MapGet("/{id:int}/editor", async (int id, FleetProDbContext db, CancellationToken ct) =>
        {
            var row = await db.Drivers.AsNoTracking().Where(d => d.DriverId == id).Select(d => new { d.DriverId, d.EmployeeNumber, d.FullName, d.NIC, d.Phone, d.Address, d.LicenseNumber, d.LicenseCategory, d.LicenseExpiryDate, d.JoiningDate, d.BranchId }).SingleOrDefaultAsync(ct);
            return row is null ? Results.NotFound() : Results.Ok(row);
        });
        write.MapPost("", (CreateDriverRequest req, IDriverService service, FleetProDbContext db, CancellationToken ct) => Write(db, async () =>
        {
            if (!ValidDriver(req.EmployeeNumber, req.FullName, req.LicenseNumber, req.NIC, req.Phone, req.Address, req.LicenseCategory, req.LicenseExpiryDate, req.JoiningDate)) return Bad("Check required fields, lengths and dates.");
            if (!await db.Branches.AnyAsync(b => b.BranchId == req.BranchId && b.IsActive, ct)) return Bad("Select an active branch.");
            var result = await service.CreateAsync(req);
            return result.Success ? Saved(result.Message) : Bad(result.Message);
        }, ct));
        write.MapPut("/{id:int}", (int id, UpdateDriverRequest req, IDriverService service, FleetProDbContext db, CancellationToken ct) => Write(db, async () =>
        {
            if (id <= 0 || id != req.DriverId || !ValidDriver(req.EmployeeNumber, req.FullName, req.LicenseNumber, req.NIC, req.Phone, req.Address, req.LicenseCategory, req.LicenseExpiryDate, req.JoiningDate)) return Bad("Check required fields, lengths and dates.");
            var driver = await db.Drivers.SingleOrDefaultAsync(d => d.DriverId == id, ct);
            if (driver is null) return Results.NotFound();
            if (!await db.Branches.AnyAsync(b => b.BranchId == req.BranchId && b.IsActive, ct)) return Bad("Select an active branch.");
            if (await db.VehicleAssignments.AnyAsync(a => a.DriverId == id && a.Status == AssignmentStatus.Active, ct)) return Conflict("Complete the active assignment before editing this driver.");
            req.EmployeeNumber = req.EmployeeNumber.Trim(); req.LicenseNumber = req.LicenseNumber.Trim();
            try { await service.UpdateAsync(req); } catch (InvalidOperationException) { return Bad("Driver validation rejected the update. Check unique identifiers and license dates."); }
            return Saved("Driver updated.");
        }, ct));
        read.MapGet("/{id:int}/assignments", async (int id, FleetProDbContext db, CancellationToken ct) =>
        {
            if (!await db.Drivers.AnyAsync(d => d.DriverId == id, ct)) return Results.NotFound();
            var rows = await db.VehicleAssignments.AsNoTracking().Where(a => a.DriverId == id).OrderByDescending(a => a.Status == AssignmentStatus.Active).ThenByDescending(a => a.AssignmentId).Take(200).Select(a => new { a.AssignmentId, a.VehicleId, a.Vehicle.RegistrationNumber, a.Vehicle.Brand, a.Vehicle.Model, a.StartDate, a.EndDate, a.StartMileage, a.EndMileage, status = a.Status.ToString(), a.Notes }).ToListAsync(ct);
            return Results.Ok(rows);
        });
        write.MapGet("/{id:int}/recommendations", async (int id, FleetProDbContext db, CancellationToken ct) =>
        {
            var driver = await db.Drivers.AsNoTracking().SingleOrDefaultAsync(d => d.DriverId == id, ct);
            if (driver is null) return Results.NotFound();
            var reason = Ineligible(driver);
            if (reason is null && await db.VehicleAssignments.AnyAsync(a => a.DriverId == id && a.Status == AssignmentStatus.Active, ct)) reason = "Driver already has an active assignment.";
            if (reason is null && !await db.Branches.AnyAsync(b => b.BranchId == driver.BranchId && b.IsActive, ct)) reason = "Driver branch is inactive.";
            var rows = await db.Vehicles.AsNoTracking().Where(v => reason == null && v.BranchId == driver.BranchId && v.Status == VehicleStatus.Available && !db.Set<VehicleOwnership>().Any(o => o.VehicleId == v.VehicleId) && !db.VehicleAssignments.Any(a => a.VehicleId == v.VehicleId && a.Status == AssignmentStatus.Active)).OrderBy(v => v.RegistrationNumber).Select(v => new { v.VehicleId, v.RegistrationNumber, v.Brand, v.Model, vehicleType = v.VehicleType.Name, v.CurrentMileage }).ToListAsync(ct);
            return Results.Ok(new { reason, driver.LicenseCategory, today = Today.ToString("yyyy-MM-dd"), candidates = rows });
        });
        write.MapPost("/{id:int}/assignments", (int id, AssignRequest req, IDriverService service, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) => Write(db, async () =>
        {
            if (id <= 0 || req.VehicleId <= 0 || !req.LicenseCategoryConfirmed || !Mileage(req.StartMileage) || !Fits(req.Notes, 500)) return Bad("Confirm license compatibility and check mileage and notes.");
            var driver = await db.Drivers.SingleOrDefaultAsync(d => d.DriverId == id, ct);
            var vehicle = await db.Vehicles.SingleOrDefaultAsync(v => v.VehicleId == req.VehicleId, ct);
            if (driver is null || vehicle is null) return Results.NotFound();
            if (Ineligible(driver) is string reason) return Conflict(reason);
            if (vehicle.BranchId != driver.BranchId || !await db.Branches.AnyAsync(b => b.BranchId == driver.BranchId && b.IsActive, ct)) return Conflict("Choose a vehicle in the driver's active branch.");
            if (await db.Set<VehicleOwnership>().AnyAsync(o => o.VehicleId == vehicle.VehicleId, ct)) return Conflict("Owned vehicles require organization- or owner-scoped driver operations.");
            if (vehicle.Status != VehicleStatus.Available || await db.VehicleAssignments.AnyAsync(a => a.Status == AssignmentStatus.Active && (a.DriverId == id || a.VehicleId == vehicle.VehicleId), ct)) return Conflict("Driver or vehicle is no longer available.");
            var result = await service.AssignVehicleAsync(new AssignVehicleRequest { DriverId = id, VehicleId = req.VehicleId, StartDate = Today, StartMileage = req.StartMileage, Notes = req.Notes });
            if (!result.Success) return Bad(result.Message);
            vehicle.UpdatedAt = DateTime.UtcNow;
            await AddEvent(db, user, vehicle.VehicleId, VehicleStatus.Available, VehicleStatus.Assigned, "Driver assignment started.", ct);
            return Saved(result.Message);
        }, ct));
        write.MapPost("/{id:int}/assignments/{assignmentId:int}/complete", (int id, int assignmentId, CompleteRequest req, IDriverService service, FleetProDbContext db, ClaimsPrincipal user, CancellationToken ct) => Write(db, async () =>
        {
            if (req.EndMileage is null || !Mileage(req.EndMileage) || !Fits(req.Notes, 500)) return Bad("Enter valid end mileage and notes.");
            var a = await db.VehicleAssignments.Include(x => x.Vehicle).SingleOrDefaultAsync(x => x.AssignmentId == assignmentId && x.DriverId == id, ct);
            if (a is null) return Results.NotFound();
            if (a.Status != AssignmentStatus.Active || a.Vehicle.Status != VehicleStatus.Assigned) return Conflict("Assignment or vehicle status changed. Review the records before completing.");
            if (a.StartDate.Date > Today || req.EndMileage < a.StartMileage || req.EndMileage < a.Vehicle.CurrentMileage) return Bad("End date or mileage conflicts with the current assignment.");
            var extra = req.Notes?.Trim() ?? "";
            if ((a.Notes?.Length ?? 0) + (extra.Length == 0 ? 0 : extra.Length + 1) > 500) return Bad("Combined assignment notes must fit within 500 characters.");
            try { await service.CompleteAssignmentAsync(assignmentId, Today, req.EndMileage, extra); } catch (InvalidOperationException) { return Conflict("Assignment validation rejected completion. Refresh and check dates and mileage."); }
            a.Vehicle.UpdatedAt = DateTime.UtcNow;
            await AddEvent(db, user, a.VehicleId, VehicleStatus.Assigned, VehicleStatus.Available, "Driver assignment completed.", ct);
            return Saved("Assignment completed and vehicle released.");
        }, ct));
    }
}
