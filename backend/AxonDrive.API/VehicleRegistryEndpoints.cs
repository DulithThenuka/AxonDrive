using AxonDrive.Application.Interfaces;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AxonDrive.API;

internal static class VehicleRegistryEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    internal static void MapVehicleRegistryEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/vehicles")
            .RequireAuthorization("FleetRegistryRead");

        // Return the existing application DTOs, not EF entities. The existing
        // service deliberately remains unchanged and this slice is read-only.
        group.MapGet("", async (IVehicleService service) =>
            Results.Json(await service.GetAllAsync(), JsonOptions));

        group.MapGet("/statistics", async (IVehicleService service) =>
            Results.Json(await service.GetStatisticsAsync(), JsonOptions));

        group.MapGet("/{id:int}", async (int id, IVehicleService service) =>
        {
            if (id <= 0) return Results.BadRequest(new { message = "Invalid vehicle ID." });
            var vehicle = await service.GetByIdAsync(id);
            return vehicle is null ? Results.NotFound() : Results.Json(vehicle, JsonOptions);
        });
    }
}
