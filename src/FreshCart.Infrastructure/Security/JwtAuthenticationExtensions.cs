using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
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
                };
            });

        services.AddAuthorization();

        return services;
    }
}
