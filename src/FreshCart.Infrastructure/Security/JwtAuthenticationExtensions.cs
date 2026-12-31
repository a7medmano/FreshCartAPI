using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace FreshCart.Infrastructure.Security;

public static class JwtAuthenticationExtensions
{
    /// <summary>
    /// Wires bearer authentication. The pipeline is in place from Phase 1, but no endpoint
    /// requires a token until Phase 3 (docs/architecture.md section 11).
    /// </summary>
    public static IServiceCollection AddJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var section = configuration.GetSection(JwtOptions.SectionName);
        var options = section.Get<JwtOptions>() ?? new JwtOptions();

        string signingKey = options.SigningKey;
        if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < JwtOptions.MinimumSigningKeyLength)
        {
            if (environment.IsProduction())
            {
                throw new InvalidOperationException(
                    "Jwt:SigningKey is missing or shorter than " +
                    $"{JwtOptions.MinimumSigningKeyLength} characters. Set Jwt__SigningKey (see .env.example).");
            }

            // Development and test only: an ephemeral key keeps the app runnable without a
            // secret on disk. Tokens do not survive a restart, which is the correct trade-off.
            signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        }

        services.Configure<JwtOptions>(configured =>
        {
            configured.Issuer = options.Issuer;
            configured.Audience = options.Audience;
            configured.SigningKey = signingKey;
            configured.AccessTokenMinutes = options.AccessTokenMinutes;
            configured.RefreshTokenDays = options.RefreshTokenDays;
        });

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(bearer =>
            {
                // The token carries short claim names ("sub", "email", "role"). The default
                // inbound mapping rewrites them to long WS-Federation URIs before any policy
                // runs, which silently defeats every RequireRole("Admin"): the token is valid,
                // the role is in it, and the request still gets a 403. Mapping stays off so the
                // names configured below are the names the pipeline actually sees.
                bearer.MapInboundClaims = false;

                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = options.Issuer,
                    ValidateAudience = true,
                    ValidAudience = options.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    // Claims are emitted as short names ("role"), so validation must look for
                    // the same name rather than the long WS-Federation URI.
                    RoleClaimType = "role",
                    NameClaimType = "sub",
                };

                // 401s are problem details too, so the client can tell "expired" from
                // "never authenticated" (docs/api-contract.md section 3.1).
                bearer.Events = new JwtBearerEvents
                {
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        bool expired = context.AuthenticateFailure is SecurityTokenExpiredException;

                        await WriteProblemAsync(
                            context.HttpContext,
                            StatusCodes.Status401Unauthorized,
                            expired ? "token-expired" : "unauthorized",
                            expired ? "Access token expired" : "Authentication required",
                            expired
                                ? "The access token has expired; refresh it and replay the request."
                                : "This endpoint requires a valid bearer token.");
                    },
                    OnForbidden = async context =>
                        await WriteProblemAsync(
                            context.HttpContext,
                            StatusCodes.Status403Forbidden,
                            "forbidden",
                            "Not allowed",
                            "Your account does not have permission to perform this action."),
                };
            });

        services.AddAuthorization();

        return services;
    }

    /// <summary>
    /// Writes the problem-details body the contract documents. The body is serialised by hand
    /// because <c>WriteAsJsonAsync</c> stamps <c>application/json</c> over the content type,
    /// and a client that switches on <c>application/problem+json</c> would miss every 401/403.
    /// </summary>
    private static Task WriteProblemAsync(HttpContext context, int status, string code, string title, string detail)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";

        string body = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = $"urn:freshcart:error:{code}",
            ["title"] = title,
            ["status"] = status,
            ["detail"] = detail,
            ["instance"] = context.Request.Path.Value,
            ["code"] = code,
            ["traceId"] = context.TraceIdentifier,
        });

        return context.Response.WriteAsync(body);
    }
}
