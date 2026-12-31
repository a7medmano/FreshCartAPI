using System.Security.Claims;
using FreshCart.Api.Application;
using FreshCart.Api.Common;
using FreshCart.Api.Contracts;

namespace FreshCart.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Auth");

        group.MapPost("/register", async (
            RegisterRequest request,
            HttpContext http,
            AuthService auth,
            CancellationToken ct) =>
        {
            if (Validation.Validate(request, http) is { } invalid)
            {
                return invalid;
            }

            var (result, error) = await auth.RegisterAsync(request, ct);
            if (error is not null)
            {
                return Problems.Create(http, StatusCodes.Status409Conflict, error,
                    "An account with this email already exists.");
            }

            return Results.Created("/api/v1/auth/me", result!.Response);
        })
        .WithName("Register")
        .WithSummary("Create a customer account")
        .RequireRateLimiting(RateLimitingExtensions.AuthPolicy)
        .Produces<AuthResponse>(StatusCodes.Status201Created)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", async (
            LoginRequest request,
            HttpContext http,
            AuthService auth,
            CancellationToken ct) =>
        {
            if (Validation.Validate(request, http) is { } invalid)
            {
                return invalid;
            }

            var (result, error) = await auth.LoginAsync(request, ct);
            if (error is not null)
            {
                return Problems.Create(http, StatusCodes.Status401Unauthorized, error,
                    "Email or password is incorrect.");
            }

            return Results.Ok(result!.Response);
        })
        .WithName("Login")
        .WithSummary("Exchange credentials for tokens")
        .RequireRateLimiting(RateLimitingExtensions.AuthPolicy)
        .Produces<AuthResponse>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/refresh", async (
            RefreshRequest request,
            HttpContext http,
            AuthService auth,
            CancellationToken ct) =>
        {
            if (Validation.Validate(request, http) is { } invalid)
            {
                return invalid;
            }

            var (result, error) = await auth.RefreshAsync(request.RefreshToken, ct);
            if (error is not null)
            {
                return Problems.Create(http, StatusCodes.Status401Unauthorized, error,
                    "The refresh token is unknown, expired, revoked or already used.");
            }

            return Results.Ok(result!.Response);
        })
        .WithName("Refresh")
        .WithSummary("Rotate a refresh token for a new pair")
        .RequireRateLimiting(RateLimitingExtensions.AuthPolicy)
        .Produces<AuthResponse>()
        .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/logout", async (
            RefreshRequest request,
            AuthService auth,
            CancellationToken ct) =>
        {
            await auth.LogoutAsync(request.RefreshToken, ct);
            return Results.NoContent();
        })
        .WithName("Logout")
        .WithSummary("Revoke a refresh token")
        .RequireRateLimiting(RateLimitingExtensions.AuthPolicy)
        .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/me", async (
            ClaimsPrincipal principal,
            HttpContext http,
            AuthService auth,
            CancellationToken ct) =>
        {
            string? subject = principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("sub");
            if (!Guid.TryParse(subject, out var userId))
            {
                return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized,
                    "The token does not identify a user.");
            }

            var me = await auth.GetMeAsync(userId, ct);
            return me is null
                ? Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "The user no longer exists.")
                : Results.Ok(me);
        })
        .WithName("Me")
        .WithSummary("Read the current user")
        .RequireAuthorization()
        .Produces<UserResponse>()
        .ProducesProblem(StatusCodes.Status401Unauthorized);

        return app;
    }
}
