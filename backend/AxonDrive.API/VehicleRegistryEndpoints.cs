using AxonDrive.Application.Interfaces;
using AxonDrive.Application.DTOs;
using AxonDrive.Domain.Enums;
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
        // service remains the source of vehicle lifecycle and business rules.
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
        // Write access is independently configured and always requires fleet read access.
        var writeRole = app.Configuration["AxonDrive:FleetAccess:WriteRole"]?.Trim();
        var write = group.MapGroup("").RequireAuthorization(policy =>
        {
            if (string.IsNullOrWhiteSpace(writeRole)) policy.RequireAssertion(_ => false);
            else policy.RequireRole(writeRole);
        });

        write.MapGet("/lookups", async (IVehicleService service) => Results.Json(new
        {
            branches = await service.GetBranchesAsync(),
            vehicleTypes = await service.GetVehicleTypesAsync()
        }, JsonOptions));

        write.MapPost("", async (CreateVehicleRequest request, IVehicleService service) =>
        {
            var error = await ValidateAsync(service, request.RegistrationNumber, request.Brand,
                request.Model, request.VehicleTypeId, request.BranchId, request.ManufacturingYear,
                request.FuelType, request.Transmission, request.CurrentMileage, request.PurchasePrice);
            if (error is not null) return Results.BadRequest(new { message = error });
            var result = await service.CreateAsync(request);
            return result.Success
                ? Results.Json(new { message = "Vehicle registered." }, statusCode: 201)
                : Results.BadRequest(new { message = result.Message });
        });

        VehicleLifecycleEndpoints.Map(group, write, writeRole);

        // The existing update DTO identifies the target vehicle. Do not introduce a second ID.
        write.MapPut("", async (UpdateVehicleRequest request, IVehicleService service) =>
        {
            if (request.VehicleId <= 0) return Results.BadRequest(new { message = "Invalid vehicle ID." });
            var error = await ValidateAsync(service, request.RegistrationNumber, request.Brand,
                request.Model, request.VehicleTypeId, request.BranchId, request.ManufacturingYear,
                request.FuelType, request.Transmission, request.CurrentMileage, request.PurchasePrice);
            if (error is not null) return Results.BadRequest(new { message = error });
            var result = await service.UpdateAsync(request);
            return result.Success
                ? Results.Ok(new { message = "Vehicle updated." })
                : Results.BadRequest(new { message = result.Message });
        });
    }

    private static async Task<string?> ValidateAsync(IVehicleService service,
        string? registration, string? brand, string? model, int typeId, int branchId,
        int year, FuelType fuel, TransmissionType transmission, decimal mileage, decimal? price)
    {
        if (string.IsNullOrWhiteSpace(registration)) return "Registration number is required.";
        if (string.IsNullOrWhiteSpace(brand)) return "Brand is required.";
        if (string.IsNullOrWhiteSpace(model)) return "Model is required.";
        if (year < 1900 || year > DateTime.UtcNow.Year + 1) return "Invalid manufacturing year.";
        if (!Enum.IsDefined(fuel) || !Enum.IsDefined(transmission)) return "Select supported fuel and transmission types.";
        if (mileage < 0 || price is < 0) return "Mileage and purchase price cannot be negative.";
        if (!(await service.GetVehicleTypesAsync()).Any(x => x.Id == typeId)) return "Select an existing vehicle type.";
        if (!(await service.GetBranchesAsync()).Any(x => x.Id == branchId)) return "Select an existing branch.";
        return null;
    }
}
