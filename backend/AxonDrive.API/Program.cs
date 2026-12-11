
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();

// Database configuration

var connectionString = builder.Configuration
    .GetConnectionString("AxonDrive");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "AxonDrive database connection is not configured.");
}

builder.Services.AddDbContext<FleetProDbContext>(options =>
    options.UseSqlServer(connectionString));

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
    options.FallbackPolicy =
        new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
});

// Application pipeline

var app = builder.Build();

app.UseExceptionHandler();

app.UseAuthentication();
app.UseAuthorization();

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

// Protected session endpoint

app.MapGet("/api/auth/session", (ClaimsPrincipal user) =>
{
    return Results.Ok(new
    {
        authenticated = true,
        userId = user.FindFirst(
            ClaimTypes.NameIdentifier)?.Value,
        username = user.Identity?.Name,
        roles = user.FindAll(ClaimTypes.Role)
            .Select(role => role.Value)
    });
}).RequireAuthorization();

app.Run();
