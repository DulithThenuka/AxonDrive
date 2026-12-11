using System.Globalization;
using System.Security.Claims;
using AxonDrive.Application.DTOs;
using AxonDrive.Application.Interfaces;
using AxonDrive.Domain.Entities;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;

namespace AxonDrive.API;

internal static class IdentityEndpoints
{
    private const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    private const string FullNameClaim = "axondrive:full_name";

    internal static void MapIdentityEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapGet("/csrf", (HttpContext http, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(http);
            return Results.Ok(new { requestToken = tokens.RequestToken });
        }).AllowAnonymous();

        group.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting("identity-login");

        group.MapGet("/session", (ClaimsPrincipal user) => Results.Ok(Session(user)))
            .RequireAuthorization();

        group.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(Scheme);
            return Results.NoContent();
        }).RequireAuthorization();
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, HttpContext http,
        AxonDrive.Application.Interfaces.IAuthenticationService authentication, IUserRepository users)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > 256 ||
            string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024)
        {
            return Results.BadRequest(new { message = "Enter a valid username and password." });
        }

        if (http.User.Identity?.IsAuthenticated == true)
            return Results.Conflict(new { message = "An account is already signed in. Sign out first." });

        request.Username = request.Username.Trim();
        var result = await authentication.LoginAsync(request);
        if (!result.Success || string.IsNullOrEmpty(result.Username))
            return InvalidCredentials();

        // The legacy response includes only one role; load the complete role set.
        var user = await users.GetByUsernameAsync(result.Username);
        if (user is null || !user.IsActive)
            return InvalidCredentials();

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.UserId.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, user.Username),
            new(FullNameClaim, user.FullName)
        };
        claims.AddRange(Roles(user).Select(role => new Claim(ClaimTypes.Role, role)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
        await http.SignInAsync(Scheme, principal, new AuthenticationProperties
        {
            IsPersistent = false,
            AllowRefresh = false
        });
        return Results.Ok(Session(principal));
    }

    private static IResult InvalidCredentials() => Results.Json(
        new { message = "Invalid username or password." }, statusCode: StatusCodes.Status401Unauthorized);

    private static IEnumerable<string> Roles(User user) => user.UserRoles
        .Select(link => link.Role.RoleName)
        .Where(role => !string.IsNullOrWhiteSpace(role))
        .Distinct(StringComparer.Ordinal);

    private static object Session(ClaimsPrincipal user) => new
    {
        authenticated = true,
        userId = user.FindFirstValue(ClaimTypes.NameIdentifier),
        username = user.Identity?.Name,
        fullName = user.FindFirstValue(FullNameClaim),
        roles = user.FindAll(ClaimTypes.Role).Select(role => role.Value).ToArray()
    };

    // Reject a cookie if its account is removed, disabled or its roles have changed.
    internal static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var username = principal?.Identity?.Name;
        var users = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
        var user = string.IsNullOrEmpty(username) ? null : await users.GetByUsernameAsync(username);
        if (user is null || !user.IsActive || principal is null ||
            principal.FindFirstValue(ClaimTypes.NameIdentifier) != user.UserId.ToString(CultureInfo.InvariantCulture) ||
            !Roles(user).ToHashSet(StringComparer.Ordinal).SetEquals(principal.FindAll(ClaimTypes.Role).Select(c => c.Value)))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(Scheme);
        }
    }
}
