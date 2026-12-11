using AxonDrive.Application.Interfaces;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AxonDrive.API;

internal static class DriverDirectoryEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    internal static void MapDriverDirectoryEndpoints(this WebApplication app)
    {
        // Legacy driver records are not organization-scoped. Never grant this
        // directory to organization administrators or fleet managers by role alone.
        var group = app.MapGroup("/api/drivers")
            .RequireAuthorization("FleetRegistryRead")
            .RequireAuthorization(policy => policy.RequireRole("Administrator"));

        DriverOperationsEndpoints.Map(group, app);

        group.MapGet("", async (IDriverService service) =>
            Results.Json(await service.GetAllAsync(), JsonOptions));

        group.MapGet("/{id:int}", async (int id, IDriverService service) =>
        {
            if (id <= 0) return Results.BadRequest(new { message = "Invalid driver ID." });
            var driver = await service.GetByIdAsync(id);
            return driver is null ? Results.NotFound() : Results.Json(driver, JsonOptions);
        });

        group.MapGet("/branches", async (IDriverService service) =>
            Results.Json(await service.GetBranchesAsync(), JsonOptions));

        // Status is a preliminary screening criterion, not assignment eligibility.
        // Do not expose purchase details or claim that a vehicle can be assigned.
        group.MapGet("/available-vehicles", async (IVehicleService service) =>
        {
            var vehicles = await service.GetAllAsync();
            return Results.Json(vehicles.Where(v => v.Status == "Available").Select(v => new
            {
                v.VehicleId, v.RegistrationNumber, v.Brand, v.Model,
                v.BranchId, v.Branch, v.VehicleType, v.CurrentMileage, v.Status
            }), JsonOptions);
        });
    }
}
