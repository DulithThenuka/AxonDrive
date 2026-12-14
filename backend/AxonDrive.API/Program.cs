
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using AxonDrive.API;
using AxonDrive.Application.Interfaces;
using AxonDrive.Application.Services;
using AxonDrive.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddSignalR();
builder.Services.AddHostedService<BlackBoxContactMonitor>();

// Database configuration

var connectionString = builder.Configuration
    .GetConnectionString("AxonDrive");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "AxonDrive database connection is not configured.");
}

// Preserve the existing infrastructure registration and legacy configuration key.
builder.Configuration["ConnectionStrings:FleetProDatabase"] = connectionString;
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<IAuthenticationService, AuthenticationService>();
builder.Services.AddScoped<IVehicleService, VehicleService>();
builder.Services.AddScoped<IDriverService, DriverService>();

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "AxonDrive.Csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
});

// Local single-instance throttle. The development proxy shares one loopback IP.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Device routes use separate IP-based development throttles.
    options.AddPolicy("device-pair", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
    options.AddPolicy("device-ingest", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
    options.AddPolicy("identity-login", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 8,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
});

// Cookie authentication

builder.Services
    .AddAuthentication(
        CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "AxonDrive.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;

        options.Cookie.SecurePolicy =
            builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;

        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;

        options.Events.OnValidatePrincipal = IdentityEndpoints.ValidatePrincipalAsync;

        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = 401;
            return Task.CompletedTask;
        };

        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = 403;
            return Task.CompletedTask;
        };
    });

// Protect endpoints by default

builder.Services.AddAuthorization(options =>
{
    // Legacy vehicles are fleet-wide, not owner-scoped. Deny access until an
    // administrator explicitly configures the trusted fleet-wide role.
    options.AddPolicy("FleetRegistryRead", policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole("Administrator");
        var role = builder.Configuration["AxonDrive:FleetAccess:Role"]?.Trim();
        if (string.IsNullOrWhiteSpace(role))
            policy.RequireAssertion(_ => false);
        else
            policy.RequireRole(role);
    });

    options.FallbackPolicy =
        new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
});

// Application pipeline

var app = builder.Build();

app.UseExceptionHandler();

app.UseRouting();

// Never cache authentication responses, including 401 and 429 responses.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/auth") ||
        context.Request.Path.StartsWithSegments("/api/vehicles") ||
        context.Request.Path.StartsWithSegments("/api/workspaces") ||
        context.Request.Path.StartsWithSegments("/api/drivers") ||
        context.Request.Path.StartsWithSegments("/api/connectivity") ||
        context.Request.Path.StartsWithSegments("/api/telemetry") ||
        context.Request.Path.StartsWithSegments("/api/device-gateway"))
        context.Response.Headers.CacheControl = "no-store";
    await next(context);
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Require a request token for browser API mutations, including anonymous login.
app.Use(async (context, next) =>
{
    var request = context.Request;
    if (context.GetEndpoint()?.Metadata.GetMetadata<DeviceCredentialEndpoint>() is not null)
    {
        // The gateway does not trust browser sessions; each request authenticates its own credential.
        var limit = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = 8192;
        await next(context);
        return;
    }
    if (request.Path.StartsWithSegments("/api") &&
        !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) &&
        !HttpMethods.IsOptions(request.Method))
    {
        var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
        if (!request.Headers.ContainsKey("X-CSRF-TOKEN") ||
            !await antiforgery.IsRequestValidAsync(context))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { message = "Invalid security token. Retry the request." });
            return;
        }
    }
    await next(context);
});

app.MapControllers();

// Product information

app.MapGet("/", () => Results.Ok(new
{
    product = "AxonDrive",
    description = "Connected Vehicle Intelligence Platform",
    version = "0.2.0"
})).AllowAnonymous();

// Application health

app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "AxonDrive.API",
    timestamp = DateTimeOffset.UtcNow
})).AllowAnonymous();

// Database health - development only

if (app.Environment.IsDevelopment())
{
    app.MapGet("/health/database", async (
        FleetProDbContext db,
        CancellationToken cancellationToken) =>
    {
        try
        {
            var connected = await db.Database
                .CanConnectAsync(cancellationToken);

            if (!connected)
            {
                return Results.Json(new
                {
                    status = "unhealthy",
                    database = "disconnected"
                }, statusCode: 503);
            }

            var pendingMigrations = await db.Database
                .GetPendingMigrationsAsync(cancellationToken);

            return Results.Ok(new
            {
                status = "healthy",
                database = "connected",
                pendingMigrations = pendingMigrations.Count()
            });
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException)
        {
            app.Logger.LogError(
                ex, "Database health check failed.");

            return Results.Json(new
            {
                status = "unhealthy",
                database = "unavailable"
            }, statusCode: 503);
        }
    }).AllowAnonymous();
}

// Authentication endpoints
app.MapIdentityEndpoints();
app.MapVehicleRegistryEndpoints();
app.MapWorkspaceEndpoints();
app.MapDriverDirectoryEndpoints();
app.MapDeviceGatewayEndpoints();
app.MapTelemetryEndpoints();
app.MapMaintenanceEndpoints();
app.MapVehiclePassportEndpoints();
app.MapTripReadinessEndpoints();
app.MapCopilotEndpoints();

app.Run();
