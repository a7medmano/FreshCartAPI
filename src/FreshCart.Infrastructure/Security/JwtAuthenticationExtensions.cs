using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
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

        var signingKey = options.SigningKey;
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
                        var expired = context.AuthenticateFailure is SecurityTokenExpiredException;
                        var code = expired ? "token-expired" : "unauthorized";

                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.ContentType = "application/problem+json";
                        await context.Response.WriteAsJsonAsync(new
                        {
                            type = $"urn:freshcart:error:{code}",
                            title = expired ? "Access token expired" : "Authentication required",
                            status = StatusCodes.Status401Unauthorized,
                            detail = expired
                                ? "The access token has expired; refresh it and replay the request."
                                : "This endpoint requires a valid bearer token.",
                            instance = context.Request.Path.Value,
                            code,
                            traceId = context.HttpContext.TraceIdentifier,
                        });
                    },
                };
            });

        services.AddAuthorization();

        return services;
    }
}
